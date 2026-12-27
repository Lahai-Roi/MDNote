using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal static class LineMoveCommands {
    const int ScanLimit = MarkdownLivePreview.KeystrokeBlockScanLimit;

    sealed class LineInfo {
        internal bool Blank;
        internal bool IsItem;
        internal bool Ordered, Task;
        internal char Delimiter;
        internal int Indent;
        internal int Content;
        internal int QuoteDepth;
        internal int NumberAt;
        internal int NumberLength;
        internal int Number;
    }

    sealed class Unit {
        internal int First;
        internal int Last;
        internal bool Rich;
        internal bool Item;
        internal bool InTable;
        internal bool Blocked;
        internal int VerbatimFirst;
        internal int VerbatimLast;
        internal int Indent;
        internal int TableFirst;
        internal int TableLast;
        internal LineInfo Info;
    }

    sealed class NumberEdit {
        internal int At;
        internal int Length;
        internal string Text;
        internal int Number;
        internal NumberEdit(int at, int length, string text, int number) {
            At = at;
            Length = length;
            Text = text;
            Number = number;
        }
    }

    internal static CommandResult Move(TextDocument document, int selectionStart, int selectionLength, bool up) {
        return Move(document, selectionStart, selectionLength, up, true);
    }

    static bool CreatesFrontMatterOnMove(TextDocument document, int lowerEnd, string assembled) {
        if (string.IsNullOrEmpty(assembled) || !assembled.StartsWith("---", StringComparison.Ordinal)) return false;
        if (assembled.Length > 3 && assembled[3] != '\r' && assembled[3] != '\n') return false;
        var builder = new StringBuilder(assembled);
        if (lowerEnd < document.TextLength) {
            DocumentLine tail = document.GetLineByOffset(lowerEnd);
            int limit = Math.Min(document.LineCount, tail.LineNumber + 200);
            int tailEnd = document.GetLineByNumber(limit).EndOffset;
            if (tailEnd > lowerEnd) builder.Append(document.GetText(lowerEnd, tailEnd - lowerEnd));
        }
        return MarkdownLivePreview.FrontMatterEnd(new TextDocument(builder.ToString())) > 0;
    }

    #region Move
    internal static CommandResult Move(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown, int lastSelectedLine = 0) {
        return Prepare(document, selectionStart, selectionLength, up, markdown, lastSelectedLine, false, null).Command;
    }

    internal sealed class LinePlan {
        internal CommandResult Command;
        internal int First, Last, UpperLast, LowerFirst, InsertBefore;
        internal DocumentHistory.ChapterMoveDescriptor Remap() {
            return InsertBefore != 0 ? DocumentHistory.ChapterMoveDescriptor.Insert(InsertBefore, Last - First + 1) :
                DocumentHistory.ChapterMoveDescriptor.Swap(First, UpperLast - First + 1, LowerFirst - UpperLast - 1, Last - LowerFirst + 1);
        }

        internal Func<int, int> RotationOffsetMap(TextDocument document) {
            if (!Command.RotatedNeighbour) return null;
            int start = document.GetLineByNumber(First).Offset;
            int upperEnd = document.GetLineByNumber(UpperLast).EndOffset;
            int lowerStart = document.GetLineByNumber(LowerFirst).Offset;
            DocumentLine last = document.GetLineByNumber(Last);
            int end = last.EndOffset, stop = last.NextLine == null ? int.MaxValue : last.NextLine.Offset;
            return delegate(int offset) {
                if (offset < start) return Math.Min(offset, document.TextLength);
                if (offset >= stop) return -1;
                int moved = offset < lowerStart ? Math.Min(offset, upperEnd) + (end - upperEnd)
                    : Math.Min(offset, end) - (lowerStart - start);
                return Math.Min(moved, document.GetLineByOffset(moved).EndOffset);
            };
        }
    }

    internal static LinePlan Prepare(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown,
        int lastSelectedLine, bool duplicate, string selectedNewline) {
        var plan = new LinePlan();
        bool plain = markdown && !duplicate && lastSelectedLine == 0 &&
            PlainRotation(document, selectionStart, selectionLength, up);
        if (plain) markdown = false;
        Unit unit = FindUnit(document, selectionStart, selectionLength, markdown, lastSelectedLine);
        if (unit == null) return plan;
        plan.First = unit.First;
        plan.Last = unit.Last;
        if (unit.Blocked) return plan;
        if (duplicate) {
            plan.InsertBefore = up ? unit.First : unit.Last + 1;
            plan.Command = DuplicateCore(document, selectionStart, selectionLength, up, markdown, selectedNewline, unit);
        } else {
            int nFirst, nLast;
            if (!FindNeighbour(document, unit, up, out nFirst, out nLast)) return plan;
            plan.First = up ? nFirst : unit.First;
            plan.UpperLast = up ? nLast : unit.Last;
            plan.LowerFirst = up ? unit.First : nFirst;
            plan.Last = up ? unit.Last : nLast;
            plan.Command = MoveCore(document, selectionStart, selectionLength, up, markdown, unit, nFirst, nLast);
            if (plain && plan.Command != null) plan.Command.ClosedRotation = plan.Command.RotatedNeighbour;
        }
        return plan;
    }

    static bool PlainRotation(TextDocument document, int start, int length, bool up) {
        if (document == null || start < 0 || length <= 0 || length > document.TextLength - start) return false;
        DocumentLine first = document.GetLineByOffset(start), last = document.GetLineByOffset(start + length - 1);
        if (first == last) return false;
        DocumentLine adjacent = up ? first.PreviousLine : last.NextLine;
        if (adjacent == null) return false;
        DocumentLine head = up ? adjacent : first, tail = up ? last : adjacent;
        if (tail.LineNumber > MarkdownLivePreview.CommandBlockScanLimit) return false;
        if (up && adjacent.Length == 0 && first.Length != 0 && head.PreviousLine != null &&
            (head.PreviousLine.Length == 0 || !char.IsLetter(document.GetCharAt(head.PreviousLine.Offset)))) return false;
        int from = head.Offset, to = tail.EndOffset;
        if (from <= to - from) from = 0;
        else {
            var block = BlockAtCommand(document, head);
            var before = block.Before;
            if (block.BlocksStructuralEditing || before.HtmlDepth != 0 || before.Table ||
                before.Quote != 0 || before.List != null) return false;
        }
        DocumentLine next = tail.NextLine;
        if (next != null && next.Length > 0) {
            char leadNext = document.GetCharAt(next.Offset);
            if (!char.IsLetterOrDigit(leadNext) && leadNext != '#') return false;
        }
        bool lead = true, digits = false;
        using (var reader = document.CreateReader(from, to - from)) {
            var buffer = new char[Math.Min(to - from, MarkdownLivePreview.ParseLimit)];
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) != 0) {
                for (int i = 0; i < read; i++) {
                    char c = buffer[i];
                    if (c == '\r' || c == '\n') { lead = true; continue; }
                    if (lead) {
                        if (!char.IsLetterOrDigit(c) && c != '#') return false;
                        digits = c >= '0' && c <= '9';
                        lead = false;
                    } else if (digits) {
                        if (c == '.' || c == ')') return false;
                        digits = c >= '0' && c <= '9';
                    }
                    if (c == '|' || c == '<') return false;
                }
            }
        }
        return true;
    }

    static CommandResult MoveCore(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown,
        Unit unit, int nFirst, int nLast) {
        DocumentLine unitFirst = document.GetLineByNumber(unit.First);
        DocumentLine unitLast = document.GetLineByNumber(unit.Last);
        DocumentLine neighbourFirst = document.GetLineByNumber(nFirst);
        DocumentLine neighbourLast = document.GetLineByNumber(nLast);
        int us = unitFirst.Offset;
        int ue = unitLast.EndOffset;
        int ns = neighbourFirst.Offset;
        int ne = neighbourLast.EndOffset;
        int upperStart = up ? ns : us;
        int upperEnd = up ? ne : ue;
        int lowerStart = up ? us : ns;
        int lowerEnd = up ? ue : ne;
        if (upperEnd >= lowerStart) return null;
        if (markdown && upperStart == 0 && MarkdownLivePreview.FrontMatterEnd(document) > 0) return null;
        DocumentLine upperFirstLine = up ? neighbourFirst : unitFirst;
        DocumentLine upperLastLine = up ? neighbourLast : unitLast;
        DocumentLine lowerFirstLine = up ? unitFirst : neighbourFirst;
        DocumentLine lowerLastLine = up ? unitLast : neighbourLast;
        string upperRule = null, lowerRule = null;
        DocumentLine afterRuleLine = null;
        string afterRuleStars = null;
        if (unit.Rich) {
            DocumentLine beforeLine = upperFirstLine.PreviousLine;
            if (beforeLine != null && MarkdownLivePreview.IsThematicBreakAt(document, lowerFirstLine, MarkdownLivePreview.CommandBlockScanLimit)) {
                string stars = MarkdownLivePreview.NeutralizeDashRule(LineText(document, lowerFirstLine));
                if (stars != null && BlockAtCommand(document, beforeLine).After.Setext) lowerRule = stars;
            }
            if (MarkdownLivePreview.IsThematicBreakAt(document, upperFirstLine, MarkdownLivePreview.CommandBlockScanLimit)) {
                string stars = MarkdownLivePreview.NeutralizeDashRule(LineText(document, upperFirstLine));
                if (stars != null && BlockAtCommand(document, lowerLastLine).After.Setext) upperRule = stars;
            }
            DocumentLine afterLine = lowerLastLine.NextLine;
            if (afterLine != null && MarkdownLivePreview.IsThematicBreakAt(document, afterLine, MarkdownLivePreview.CommandBlockScanLimit)) {
                string stars = MarkdownLivePreview.NeutralizeDashRule(LineText(document, afterLine));
                if (stars != null && BlockAtCommand(document, upperLastLine).After.Setext) {
                    afterRuleLine = afterLine;
                    afterRuleStars = stars;
                }
            }
        }
        string between = document.GetText(upperEnd, lowerStart - upperEnd);
        if (unitFirst != unitLast && neighbourFirst == neighbourLast && between.Length == upperLastLine.DelimiterLength &&
            ((neighbourFirst.Length > 0 && unitFirst.Length > 0 && unitLast.Length > 0) ||
             (CharAt(document, upperStart - 1) != '\r' && CharAt(document, upperEnd - 1) != '\r' &&
              CharAt(document, lowerEnd - 1) != '\r' && between[between.Length - 1] != '\r')) &&
            upperRule == null && lowerRule == null && afterRuleLine == null && (!unit.Rich || !unit.Info.Ordered) &&
            !(markdown && upperStart == 0 && lowerFirstLine.Length == 3 && LineText(document, lowerFirstLine) == "---") &&
            (!up || (long)document.TextLength + between.Length + neighbourFirst.Length <= int.MaxValue)) {
            return RotateNeighbour(document, selectionStart, selectionLength, up, unitFirst, unitLast, neighbourFirst, between);
        }
        string upperText = document.GetText(upperStart, upperEnd - upperStart);
        string lowerText = document.GetText(lowerStart, lowerEnd - lowerStart);
        if (upperRule != null) upperText = ReplaceFirstLine(upperText, upperFirstLine, upperRule);
        if (lowerRule != null) lowerText = ReplaceFirstLine(lowerText, lowerFirstLine, lowerRule);
        string assembled = lowerText + between + upperText;
        if (markdown && upperStart == 0 && CreatesFrontMatterOnMove(document, lowerEnd, assembled)) return null;

        List<NumberEdit> marks = null;
        if (unit.Rich && unit.Info.Ordered) {
            LineInfo neighbourInfo = Parse(LineText(document, neighbourFirst));
            if (SameListKind(neighbourInfo, unit.Info) && neighbourInfo.Indent == unit.Indent && neighbourInfo.QuoteDepth == unit.Info.QuoteDepth) {
                MarkdownLivePreview.LineBlockInfo neighbourBlock = BlockAtCommand(document, neighbourFirst);
                if (!neighbourBlock.StateKnown) return null;
                if (!MarkdownStructuralInput.IsListRunBoundary(neighbourBlock)) {
                    marks = RenumberMarks(upperText + between + lowerText, assembled, unit.Indent, unit.Info.QuoteDepth);
                }
            }
        }

        marks = MergeMarks(marks, NewlineSeamMarks(assembled, CharAt(document, upperStart - 1), CharAt(document, lowerEnd),
            0, lowerText.Length, lowerText.Length + between.Length, assembled.Length));

        int selectionEnd = selectionStart + selectionLength;
        bool tail = selectionEnd > ue;
        int rel = selectionStart - us;
        int relEnd = (tail ? ue : selectionEnd) - us;
        int unitOffset = up ? 0 : lowerText.Length + between.Length;
        if (tail) relEnd += up ? FirstBreakLength(between) : neighbourLast.DelimiterLength;
        int a = MapMark(marks, unitOffset + rel);
        int b = MapMark(marks, unitOffset + relEnd);

        CommandResult result = new CommandResult();
        result.Add(upperStart, lowerEnd - upperStart, ApplyMarks(assembled, marks));
        if (afterRuleLine != null) result.Add(afterRuleLine.Offset, afterRuleLine.Length, afterRuleStars);
        result.SelectionStart = upperStart + a;
        result.SelectionLength = Math.Max(0, b - a);
        result.SortEdits();
        return result;
    }

    static CommandResult RotateNeighbour(TextDocument document, int start, int length, bool up, DocumentLine first,
        DocumentLine last, DocumentLine adjacent, string between) {
        string neighbour = LineText(document, adjacent);
        int span = neighbour.Length + between.Length;
        int end = start + length;
        if (end > last.EndOffset) end = last.EndOffset + (up ? between.Length : adjacent.DelimiterLength);
        var result = new CommandResult {
            SelectionStart = start + (up ? -span : span),
            SelectionLength = Math.Max(0, end - start)
        };
        result.RotatedNeighbour = true;
        if (SameRows(document, first, last, neighbour, between)) return result;
        if (up) {
            result.Add(last.EndOffset, 0, between + neighbour);
            result.Add(adjacent.Offset, span, "");
        } else {
            result.Add(last.EndOffset, span, "");
            result.Add(first.Offset, 0, neighbour + between);
        }
        return result;
    }

    static bool SameRows(TextDocument document, DocumentLine first, DocumentLine last, string neighbour, string between) {
        int size = neighbour.Length + between.Length;
        int offset = first.Offset, length = last.EndOffset - offset;
        if (first.Length != neighbour.Length || last.Length != neighbour.Length ||
            length % size != neighbour.Length || first.DelimiterLength != between.Length) return false;
        for (int i = 0; i < neighbour.Length; i++) if (document.GetCharAt(offset + i) != neighbour[i]) return false;
        if (document.GetCharAt(offset + neighbour.Length) != between[0]) return false;
        using (var reader = document.CreateReader(offset + size, length - size)) {
            var buffer = new char[Math.Min(length - size, MarkdownLivePreview.ParseLimit)];
            int read, column = 0;
            while ((read = reader.Read(buffer, 0, buffer.Length)) != 0) {
                for (int i = 0; i < read; i++) {
                    char expected = column < neighbour.Length ? neighbour[column] : between[column - neighbour.Length];
                    if (buffer[i] != expected) return false;
                    if (++column == size) column = 0;
                }
            }
        }
        return true;
    }

    static string ReplaceFirstLine(string block, DocumentLine first, string replacement) {
        return replacement + block.Substring(first.Length);
    }

    static int FirstBreakLength(string between) {
        return between.Length >= 2 && between[0] == '\r' && between[1] == '\n' ? 2 : 1;
    }

    static Unit FindUnit(TextDocument document, int start, int length, bool markdown, int lastSelectedLine) {
        if (document == null || start < 0 || length < 0 || length > document.TextLength - start) return null;
        DocumentLine firstLine = document.GetLineByOffset(start);
        DocumentLine lastLine = lastSelectedLine > 0 && lastSelectedLine <= document.LineCount
            ? document.GetLineByNumber(lastSelectedLine)
            : length == 0 ? firstLine : document.GetLineByOffset(start + length - 1);
        Unit unit = new Unit();
        unit.First = firstLine.LineNumber;
        unit.Last = lastLine.LineNumber;
        unit.Info = Parse(LineText(document, firstLine));
        unit.Indent = unit.Info.Indent;
        if (!markdown) return unit;
        bool unknown, atomic;
        if (MarkdownLivePreview.TryVerbatimBlockExtent(document, firstLine, MarkdownLivePreview.CommandBlockScanLimit,
            out unit.VerbatimFirst, out unit.VerbatimLast, out unknown, out atomic)) {
            if (atomic) {
                unit.First = unit.VerbatimFirst;
                unit.Last = Math.Max(unit.Last, unit.VerbatimLast);
                unit.Info = Parse(LineText(document, unit.First));
                unit.Indent = unit.Info.Indent;
                unit.Rich = true;
                if (unit.Last > unit.VerbatimLast) {
                    DocumentLine tail = document.GetLineByNumber(unit.Last);
                    if (tail.NextLine != null && MarkdownLivePreview.IsSetextUnderline(document, tail.NextLine, MarkdownLivePreview.CommandBlockScanLimit))
                        unit.Last = tail.NextLine.LineNumber;
                    unit.Last = LazyQuoteEnd(document, unit.Last);
                    unit.Blocked = !RangeKeepsVerbatim(document, unit.VerbatimLast, unit.Last) || TableRunsPast(document, unit.Last);
                }
            } else {
                unit.Blocked = unit.First <= unit.VerbatimFirst || unit.Last >= unit.VerbatimLast;
            }
            return unit;
        }
        if (unknown) { unit.Blocked = true; return unit; }
        unit.Rich = true;
        if (firstLine.PreviousLine != null && MarkdownLivePreview.IsSetextUnderline(document, firstLine, MarkdownLivePreview.CommandBlockScanLimit)) {
            firstLine = firstLine.PreviousLine;
            unit.First = firstLine.LineNumber;
            unit.Info = Parse(LineText(document, firstLine));
            unit.Indent = unit.Info.Indent;
        }
        if (lastLine.NextLine != null && MarkdownLivePreview.IsSetextUnderline(document, lastLine.NextLine, MarkdownLivePreview.CommandBlockScanLimit)) {
            lastLine = lastLine.NextLine;
            unit.Last = lastLine.LineNumber;
        }

        int firstOfTable1;
        int lastOfTable1;
        bool truncated1;
        bool inTable1 = MarkdownTableCommands.FindTable(document, firstLine.Offset, out firstOfTable1, out lastOfTable1, out truncated1);
        int firstOfTable2 = firstOfTable1;
        int lastOfTable2 = lastOfTable1;
        bool truncated2 = truncated1;
        bool inTable2 = inTable1;
        MarkdownLivePreview.ListState tailList = null;
        if (lastLine != firstLine) {
            MarkdownLivePreview.LineBlockInfo lastBlock = BlockAtCommand(document, lastLine);
            if (!lastBlock.StateKnown) { unit.Blocked = true; return unit; }
            tailList = lastBlock.After.List;
            if (IsLiteralBlock(lastBlock)) {
                inTable2 = false;
                firstOfTable2 = 0;
                lastOfTable2 = 0;
                truncated2 = false;
            } else {
                inTable2 = MarkdownTableCommands.FindTable(document, lastLine.Offset, out firstOfTable2, out lastOfTable2, out truncated2);
            }
        }
        if (truncated1 || truncated2 || !RangeKeepsVerbatim(document, unit.First, unit.Last)) { unit.Blocked = true; return unit; }
        if (inTable1 || inTable2) {
            if (!(inTable1 && inTable2 && firstOfTable1 == firstOfTable2)) { unit.Blocked = true; return unit; }
            unit.InTable = true;
            unit.TableFirst = firstOfTable1;
            unit.TableLast = lastOfTable1;
            if (unit.First <= unit.TableFirst + 1) unit.Blocked = true;
            return unit;
        }
        int quoteFirst = LazyQuoteStart(document, unit.First);
        if (quoteFirst != unit.First) {
            unit.First = quoteFirst;
            unit.Info = Parse(LineText(document, document.GetLineByNumber(quoteFirst)));
            unit.Indent = unit.Info.Indent;
        }
        if (!unit.Info.IsItem) unit.Last = LazyQuoteEnd(document, unit.Last);
        if (unit.Info.IsItem) {
            unit.Item = true;
            if (lastLine != firstLine && tailList == null) return unit;
            int selectedLast = unit.Last;
            int content = unit.Info.Content;
            if (tailList != null) {
                var head = BlockAtCommand(document, document.GetLineByNumber(unit.First)).After.List;
                if (head != null) {
                    while (tailList != null && (tailList.QuoteDepth > head.QuoteDepth ||
                        tailList.QuoteDepth == head.QuoteDepth && tailList.Depth > head.Depth)) tailList = tailList.Parent;
                    if (tailList != null && tailList.QuoteDepth == head.QuoteDepth)
                        content = unit.Indent - head.Indent + tailList.Content;
                }
            }
            int extended = ExtendChildren(document, selectedLast, content, unit.Info.QuoteDepth);
            if (extended < 0) { unit.Blocked = true; return unit; }
            unit.Last = extended;
            if (extended != selectedLast && (TableRunsPast(document, extended) ||
                !RangeKeepsVerbatim(document, selectedLast, extended))) unit.Blocked = true;
        }
        return unit;
    }

    static bool IsLazyQuoteLine(TextDocument document, int number) {
        DocumentLine line = document.GetLineByNumber(number);
        LineInfo info = Parse(LineText(document, line));
        if (info.Blank || info.QuoteDepth > 0) return false;
        MarkdownLivePreview.LineBlockInfo block = BlockAtCommand(document, line);
        return block.StateKnown && !block.IsVerbatim && block.Before.Quote > 0 && block.Before.QuoteParagraph && block.After.Quote > 0;
    }

    static int LazyQuoteStart(TextDocument document, int first) {
        int n = first;
        int limit = Math.Max(1, first - ScanLimit);
        while (n > limit && IsLazyQuoteLine(document, n)) n--;
        return n;
    }

    static int LazyQuoteEnd(TextDocument document, int last) {
        int n = last;
        int bound = Math.Min(document.LineCount, last + ScanLimit);
        while (n < bound && IsLazyQuoteLine(document, n + 1)) n++;
        return n;
    }

    static bool RangeKeepsVerbatim(TextDocument document, int first, int last) {
        int limit = MarkdownLivePreview.CommandBlockScanLimit;
        if (last - first >= limit) return false;
        if (last <= first) return true;
        DocumentLine line = document.GetLineByNumber(first + 1);
        if (first + 1 < last) {
            DocumentLine tail = document.GetLineByNumber(last);
            int start = line.Offset, length = tail.EndOffset - start;
            if (document.IndexOf('`', start, length) < 0 && document.IndexOf('~', start, length) < 0 &&
                document.IndexOf('<', start, length) < 0 && document.IndexOf('$', start, length) < 0) {
                MarkdownLivePreview.LineBlockInfo head = BlockAtCommand(document, line);
                if (!head.BlocksStructuralEditing && !MarkdownLivePreview.HasDetailsContainer(head.Before) &&
                    !MarkdownLivePreview.HasDetailsContainer(head.After) && BlockAtCommand(document, tail).StateKnown) return true;
            }
        }
        for (int n = first + 1; n <= last; n++, line = line.NextLine) {
            int blockFirst, blockLast;
            bool unknown;
            if (MarkdownLivePreview.TryVerbatimBlockExtent(document, line, limit, out blockFirst, out blockLast, out unknown)) {
                if (blockFirst < first || blockLast > last) return false;
                if (n != blockLast) line = document.GetLineByNumber(blockLast);
                n = blockLast;
            } else if (unknown) return false;
        }
        return true;
    }

    static MarkdownLivePreview.LineBlockInfo BlockAtCommand(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
    }

    static bool IsLiteralBlock(MarkdownLivePreview.LineBlockInfo info) {
        return info.IsVerbatim;
    }

    static bool TableRunsPast(TextDocument document, int line) {
        int first;
        int last;
        bool truncated;
        if (!MarkdownTableCommands.FindTable(document, document.GetLineByNumber(line).Offset, out first, out last, out truncated)) return false;
        return truncated || last > line;
    }

    static bool FindNeighbour(TextDocument document, Unit unit, bool up, out int nFirst, out int nLast) {
        nFirst = 0;
        nLast = 0;
        bool torn = false;
        int total = document.LineCount;
        if (up) {
            if (unit.First <= 1) return false;
            nFirst = unit.First - 1;
        } else {
            if (unit.Last >= total) return false;
            nFirst = unit.Last + 1;
        }
        nLast = nFirst;
        if (unit.InTable && (up ? unit.First <= unit.TableFirst + 2 : unit.Last >= unit.TableLast)) {
            return false;
        }
        if (!unit.Rich) {
            return unit.VerbatimFirst == 0 || (nFirst > unit.VerbatimFirst && nFirst < unit.VerbatimLast);
        }
        DocumentLine adjacent = document.GetLineByNumber(nFirst);
        int blockFirst, blockLast;
        bool unknown;
        bool verbatim = MarkdownLivePreview.TryVerbatimBlockExtent(document, adjacent, MarkdownLivePreview.CommandBlockScanLimit,
            out blockFirst, out blockLast, out unknown);
        if (verbatim && (unit.InTable || (up ? blockLast : blockFirst) != nFirst)) return false;
        if (!verbatim && unknown) return false;
        if (!unit.InTable && up && !unit.Info.Blank) {
            LineInfo adjacentInfo = Parse(LineText(document, verbatim ? blockFirst : nFirst));
            if (!adjacentInfo.Blank && adjacentInfo.Indent > unit.Indent) {
                if (FindSibling(document, unit, true, ref nFirst, ref nLast, ref torn)) return true;
                if (torn) return false;
            }
        }
        if (verbatim) {
            nFirst = blockFirst;
            nLast = blockLast;
            return true;
        }
        if (unit.InTable) return true;
        if (up && adjacent.PreviousLine != null && MarkdownLivePreview.IsSetextUnderline(document, adjacent, MarkdownLivePreview.CommandBlockScanLimit)) {
            nFirst = adjacent.PreviousLine.LineNumber;
            return true;
        }
        if (!up && adjacent.NextLine != null && MarkdownLivePreview.IsSetextUnderline(document, adjacent.NextLine, MarkdownLivePreview.CommandBlockScanLimit)) {
            nLast = adjacent.NextLine.LineNumber;
            return true;
        }

        int tableFirst;
        int tableLast;
        bool truncated;
        bool isTable = MarkdownTableCommands.FindTable(document, adjacent.Offset, out tableFirst, out tableLast, out truncated);
        if (truncated) return false;
        if (isTable) {
            if (up && !unit.Info.Blank && tableLast == nFirst && tableFirst < tableLast
                && Parse(LineText(document, tableFirst)).Indent > unit.Indent && Parse(LineText(document, tableLast)).Indent <= unit.Indent) return false;
            if (up ? tableLast == nFirst : tableFirst == nFirst) {
                nFirst = tableFirst;
                nLast = tableLast;
            }
            return true;
        }

        if (up) {
            int quoteFirst = LazyQuoteStart(document, nFirst);
            if (quoteFirst != nFirst) { nFirst = quoteFirst; return true; }
        } else {
            int quoteLast = LazyQuoteEnd(document, nLast);
            if (quoteLast != nLast) { nLast = quoteLast; return true; }
        }
        if (unit.Info.Blank) return true;
        FindSibling(document, unit, up, ref nFirst, ref nLast, ref torn);
        return !torn;
    }

    static bool IsSiblingBlock(TextDocument document, int number, ref bool torn) {
        MarkdownLivePreview.LineBlockInfo block = BlockAtCommand(document, document.GetLineByNumber(number));
        if (!block.StateKnown) { torn = true; return false; }
        return !IsLiteralBlock(block) && !block.InTable;
    }

    static bool FindSibling(TextDocument document, Unit unit, bool up, ref int nFirst, ref int nLast, ref bool torn) {
        int total = document.LineCount;
        if (up) {
            int k = unit.First - 1;
            int limit = Math.Max(1, unit.First - ScanLimit);
            LineInfo info = null;
            int jumpedFrom = 0;
            while (k >= limit) {
                DocumentLine candidate = document.GetLineByNumber(k);
                int blockFirst, blockLast;
                bool unknown;
                if (MarkdownLivePreview.TryVerbatimBlockExtent(document, candidate, MarkdownLivePreview.CommandBlockScanLimit,
                    out blockFirst, out blockLast, out unknown)) {
                    if (Parse(LineText(document, blockFirst)).Indent <= unit.Indent) return false;
                    jumpedFrom = Math.Max(jumpedFrom, blockLast);
                    k = blockFirst - 1;
                    info = null;
                    continue;
                }
                if (unknown) { torn = true; return false; }
                info = Parse(LineText(document, candidate));
                if (info.Blank) { k--; continue; }
                if (info.Indent > unit.Indent) {
                    MarkdownLivePreview.LineBlockInfo candidateBlock = BlockAtCommand(document, candidate);
                    if (!candidateBlock.StateKnown) { torn = true; return false; }
                    if (!InsideQuoteScope(candidateBlock.After, unit.Info.QuoteDepth)) break;
                    k--; continue;
                }
                break;
            }
            if (k < limit && k >= 1) { torn = true; return false; }
            if (k >= limit && info != null && info.IsItem && info.Indent == unit.Indent && info.QuoteDepth == unit.Info.QuoteDepth) {
                if (!IsSiblingBlock(document, k, ref torn)) return false;
                int childEnd = ExtendChildren(document, k, info.Content, info.QuoteDepth);
                if (childEnd < 0) { torn = true; return false; }
                if (jumpedFrom > 0 && childEnd < jumpedFrom) return false;
                if (childEnd < unit.First && (childEnd == unit.First - 1 || unit.Item)) {
                    for (int gap = childEnd + 1; gap < unit.First; gap++)
                        if (!Parse(LineText(document, gap)).Blank) return false;
                    if (childEnd > k && (TableRunsPast(document, childEnd) ||
                        !RangeKeepsVerbatim(document, k, childEnd))) { torn = true; return false; }
                    nFirst = k;
                    nLast = childEnd;
                    return true;
                }
            }
        } else {
            int n = unit.Last + 1;
            int bound = Math.Min(total, unit.Last + ScanLimit);
            while (n <= bound && Parse(LineText(document, n)).Blank) n++;
            if (n <= bound) {
                LineInfo info = Parse(LineText(document, n));
                if (info.IsItem && info.Indent == unit.Indent && info.QuoteDepth == unit.Info.QuoteDepth && (n == unit.Last + 1 || unit.Item)) {
                    if (!IsSiblingBlock(document, n, ref torn)) return false;
                    int childEnd = ExtendChildren(document, n, info.Content, info.QuoteDepth);
                    if (childEnd < 0) { torn = true; return false; }
                    if (childEnd > n && (TableRunsPast(document, childEnd) ||
                        !RangeKeepsVerbatim(document, n, childEnd))) { torn = true; return false; }
                    nFirst = n;
                    nLast = childEnd;
                    return true;
                }
            }
        }
        return false;
    }

    static bool IsOwnedBlock(MarkdownLivePreview.BlockState before) {
        return before.Fence != '\0' || before.Math > 0 || before.HtmlTable > 0 || MarkdownLivePreview.IsHtmlPre(before) ||
            MarkdownLivePreview.HasDetailsContainer(before);
    }

    static bool InsideQuoteScope(MarkdownLivePreview.BlockState state, int quoteDepth) {
        return quoteDepth == 0 || Math.Max(state.Quote, state.ItemQuote) >= quoteDepth;
    }

    static int ExtendChildren(TextDocument document, int lastLine, int contentIndent, int quoteDepth) {
        int total = document.LineCount;
        int last = lastLine;
        int n = lastLine + 1;
        int scanned = 0;
        MarkdownLivePreview.LineBlockInfo startBlock = BlockAtCommand(document, document.GetLineByNumber(lastLine));
        if (!startBlock.StateKnown) return -1;
        MarkdownLivePreview.BlockState state = startBlock.After;
        while (n <= total && scanned < ScanLimit) {
            DocumentLine line = document.GetLineByNumber(n);
            string text = LineText(document, line);
            MarkdownLivePreview.BlockState nextState = MarkdownLivePreview.Step(document, line, state);
            if (IsOwnedBlock(state)) {
                state = nextState;
                last = n;
                n++;
                scanned++;
                continue;
            }
            LineInfo info = Parse(text);
            if (info.Blank) {
                int p = n + 1;
                while (p <= total && p - n < ScanLimit && Parse(LineText(document, p)).Blank) p++;
                if (p > total) break;
                if (p - n >= ScanLimit) return -1;
                DocumentLine deeperLine = document.GetLineByNumber(p);
                string deeper = LineText(document, deeperLine);
                MarkdownLivePreview.BlockState deeperState = state;
                for (int s = n; s <= p; s++)
                    deeperState = MarkdownLivePreview.Step(document, document.GetLineByNumber(s), deeperState);
                if (Parse(deeper).Indent >= contentIndent && InsideQuoteScope(deeperState, quoteDepth)) {
                    state = deeperState;
                    scanned += p - n + 1;
                    last = p;
                    n = p + 1;
                    continue;
                }
                break;
            }
            if (info.Indent >= contentIndent && InsideQuoteScope(nextState, quoteDepth)) {
                state = nextState;
                last = n;
                n++;
                scanned++;
                continue;
            }
            break;
        }
        if (n <= total) {
            if (IsOwnedBlock(state)) return -1;
            if (scanned >= ScanLimit) {
                LineInfo nextInfo = Parse(LineText(document, n));
                if (nextInfo.Blank || nextInfo.Indent >= contentIndent &&
                    InsideQuoteScope(MarkdownLivePreview.Step(document, document.GetLineByNumber(n), state), quoteDepth)) return -1;
            }
        }
        return last;
    }

    #endregion

    #region Duplicate
    internal static CommandResult Duplicate(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown, string selectedNewline, int lastSelectedLine = 0) {
        return Prepare(document, selectionStart, selectionLength, up, markdown, lastSelectedLine, true, selectedNewline).Command;
    }

    static CommandResult DuplicateCore(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown,
        string selectedNewline, Unit unit) {
        DocumentLine unitFirst = document.GetLineByNumber(unit.First);
        DocumentLine unitLast = document.GetLineByNumber(unit.Last);
        int us = unitFirst.Offset;
        int ue = unitLast.EndOffset;
        string text = document.GetText(us, ue - us);
        string newline = NewlineConverter.ForLine(document, unitLast, selectedNewline);

        List<NumberEdit> shift = null;
        List<SourceEdit> following = null;
        if (unit.Rich && !unit.InTable && unit.Info.Ordered) DuplicateShift(document, unit, text, out shift, out following);

        string lowerText = text;
        if (unit.Rich && MarkdownLivePreview.IsThematicBreakAt(document, unitFirst, MarkdownLivePreview.CommandBlockScanLimit)) {
            string stars = MarkdownLivePreview.NeutralizeDashRule(LineText(document, unitFirst));
            if (stars != null && BlockAtCommand(document, unitLast).After.Setext) lowerText = ReplaceFirstLine(text, unitFirst, stars);
        }

        int selectionEnd = selectionStart + selectionLength;
        bool tail = selectionEnd > ue;
        int rel = selectionStart - us;
        int relEnd = (tail ? ue : selectionEnd) - us;
        CommandResult result = new CommandResult();
        if (up) {
            string copy = text + newline;
            List<NumberEdit> seams = NewlineSeamMarks(copy, CharAt(document, us - 1), CharAt(document, us), 0, text.Length, copy.Length);
            copy = ApplyMarks(copy, seams);
            string lowerFinal = ApplyMarks(lowerText, shift);
            if (markdown && us == 0 && CreatesFrontMatterOnMove(document, ue, copy + lowerFinal)) return null;
            if (shift == null && lowerText == text) {
                result.Add(us, 0, copy);
            } else {
                result.Add(us, ue - us, copy + lowerFinal);
            }
            int a = us + MapMark(seams, rel);
            int b = us + MapMark(seams, selectionEnd - us);
            result.SelectionStart = a;
            result.SelectionLength = Math.Max(0, b - a);
        } else {
            string copy = newline + ApplyMarks(lowerText, shift);
            List<NumberEdit> seams = NewlineSeamMarks(copy, CharAt(document, ue - 1), CharAt(document, ue), 0, newline.Length, copy.Length);
            string finalCopy = ApplyMarks(copy, seams);
            if (markdown && us == 0 && CreatesFrontMatterOnMove(document, ue, text + finalCopy)) return null;
            result.Add(ue, 0, finalCopy);
            int a = MapMark(seams, newline.Length + MapMark(shift, rel));
            int b = MapMark(seams, newline.Length + MapMark(shift, relEnd) + (tail ? unitLast.DelimiterLength : 0));
            a += ue;
            b += ue;
            result.SelectionStart = a;
            result.SelectionLength = Math.Max(0, b - a);
        }
        if (following != null) {
            for (int i = 0; i < following.Count; i++) result.Add(following[i].Offset, following[i].Length, following[i].Text);
        }
        result.SortEdits();
        return result;
    }

    static void DuplicateShift(TextDocument document, Unit unit, string text, out List<NumberEdit> shift, out List<SourceEdit> following) {
        shift = null;
        following = null;
        List<NumberEdit> spots = Spots(text, unit.Indent, unit.Info.QuoteDepth);
        if (spots == null) return;
        int count = spots.Count;
        if (count == 0) return;
        for (int i = 0; i < count; i++) {
            if (spots[i].Number != (long)spots[0].Number + i || spots[i].Number + (long)count > 999999999) return;
        }
        List<SourceEdit> later = new List<SourceEdit>();
        int expected = spots[0].Number + count;
        int bound = Math.Min(document.LineCount, unit.Last + ScanLimit);
        List<DocumentLine> run;
        if (!MarkdownStructuralInput.ScanMovedListRun(document, document.GetLineByNumber(unit.First),
            document.GetLineByNumber(unit.Last), bound, out run)) return;
        for (int i = 0; i < run.Count; i++) {
            DocumentLine line = run[i];
            LineInfo info = Parse(LineText(document, line));
            if (info.Number != expected || info.Number + (long)count > 999999999) return;
            later.Add(new SourceEdit(line.Offset + info.NumberAt, info.NumberLength, (info.Number + count).ToString(CultureInfo.InvariantCulture)));
            expected++;
        }
        List<NumberEdit> marks = new List<NumberEdit>();
        for (int i = 0; i < count; i++) {
            marks.Add(new NumberEdit(spots[i].At, spots[i].Length, (spots[i].Number + count).ToString(CultureInfo.InvariantCulture), spots[i].Number + count));
        }
        List<NumberEdit> planned = PlanMarks(text, marks);
        List<SourceEdit> plannedLater;
        if (planned == null || !MarkdownStructuralInput.PlanMovedListNumbers(document, later, bound, 2 * ScanLimit + 1, out plannedLater)) return;
        shift = planned;
        following = plannedLater;
    }
    #endregion

    #region Line parsing and text marks
    static string LineText(TextDocument document, DocumentLine line) {
        return document.GetText(line.Offset, line.Length);
    }

    static string LineText(TextDocument document, int lineNumber) {
        return LineText(document, document.GetLineByNumber(lineNumber));
    }

    static LineInfo Parse(string text) {
        LineInfo info = new LineInfo();
        int i = 0;
        int width = 0;
        MarkdownLivePreview.QuotePrefix quote = MarkdownLivePreview.QuoteMarkers(text);
        for (; i < quote.IndentEnd; i++) width += text[i] == '\t' ? 4 : 1;
        info.QuoteDepth = quote.Depth;
        i = quote.BodyStart;
        MarkdownLivePreview.ListPrefix list;
        info.IsItem = MarkdownLivePreview.ReadList(text, i, out list);
        info.Indent = width + list.Indent;
        info.Content = width + list.Content;
        info.Blank = list.Start >= text.Length || text[list.Start] == '\r';
        info.Ordered = info.IsItem && list.Ordered;
        info.Task = list.Task;
        info.Delimiter = list.Delimiter;
        if (info.Ordered) {
            string raw = list.RawNumber;
            info.NumberAt = list.Start;
            info.NumberLength = raw.Length;
            info.Number = int.Parse(raw, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        return info;
    }

    static bool SameListKind(LineInfo a, LineInfo b) {
        return a.IsItem && b.IsItem && MarkdownLivePreview.SameListKind(a.Ordered, a.Task, a.Delimiter, b.Ordered, b.Task, b.Delimiter);
    }

    static List<NumberEdit> Spots(string text, int indent, int quoteDepth) {
        List<NumberEdit> spots = new List<NumberEdit>();
        bool boundary = false;
        LineInfo owner = null;
        MarkdownLivePreview.ListState level = null;
        TextDocument snippet = new TextDocument(text);
        MarkdownLivePreview.WalkBlocks(snippet.CreateSnapshot(), System.Threading.CancellationToken.None, delegate(MarkdownLivePreview.StreamBlockLine entry) {
            if (boundary) return;
            var block = entry.Block;
            string lineText = entry.Text;
            if (lineText == null || lineText.Length != entry.Length) lineText = snippet.GetText(entry.Offset, entry.Length);
            LineInfo info = Parse(lineText);
            if (MarkdownStructuralInput.IsListRunBoundary(block)) {
                if (block.InTable || (!IsOwnedBlock(block.Before) && info.Indent <= indent)) boundary = true;
                return;
            }
            if (MarkdownLivePreview.HasDetailsContainer(block.Before) || MarkdownLivePreview.HasDetailsContainer(block.After)) return;
            if (info.Indent != indent || info.QuoteDepth != quoteDepth || !info.IsItem) {
                if (owner != null) {
                    var parent = block.After.List;
                    while (parent != null && parent != level) parent = parent.Parent;
                    if (parent == null) boundary = true;
                }
                return;
            }
            if (owner != null && !SameListKind(owner, info)) { boundary = true; return; }
            if (info.Ordered) {
                if (owner == null) owner = info;
                level = block.After.List;
                spots.Add(new NumberEdit(entry.Offset + info.NumberAt, info.NumberLength, null, info.Number));
            }
        });
        return boundary ? null : spots;
    }

    static List<NumberEdit> RenumberMarks(string original, string assembled, int indent, int quoteDepth) {
        List<NumberEdit> before = Spots(original, indent, quoteDepth);
        if (before == null || before.Count < 2) return null;
        for (int i = 0; i < before.Count; i++) if (before[i].Number != before[0].Number + i) return null;
        List<NumberEdit> after = Spots(assembled, indent, quoteDepth);
        if (after == null || after.Count != before.Count) return null;
        List<NumberEdit> edits = new List<NumberEdit>();
        for (int i = 0; i < after.Count; i++) {
            int expected = before[0].Number + i;
            if (after[i].Number != expected) edits.Add(new NumberEdit(after[i].At, after[i].Length, expected.ToString(CultureInfo.InvariantCulture), expected));
        }
        return edits.Count == 0 ? null : PlanMarks(assembled, edits);
    }

    static List<NumberEdit> PlanMarks(string text, List<NumberEdit> marks) {
        TextDocument snippet = new TextDocument(text);
        var numbers = new List<SourceEdit>();
        for (int i = 0; i < marks.Count; i++) numbers.Add(new SourceEdit(marks[i].At, marks[i].Length, marks[i].Text));
        List<SourceEdit> planned;
        if (!MarkdownStructuralInput.PlanMovedListNumbers(snippet, numbers, snippet.LineCount, 2 * ScanLimit + 1, out planned)) return null;
        var result = new List<NumberEdit>();
        for (int i = planned.Count - 1; i >= 0; i--) {
            SourceEdit edit = planned[i];
            result.Add(new NumberEdit(edit.Offset, edit.Length, edit.Text, 0));
        }
        return result;
    }

    static char CharAt(TextDocument document, int offset) {
        return offset >= 0 && offset < document.TextLength ? document.GetCharAt(offset) : '\0';
    }

    static List<NumberEdit> NewlineSeamMarks(string text, char left, char right, params int[] junctions) {
        List<int> sorted = new List<int>(junctions);
        sorted.Sort();
        List<NumberEdit> seams = new List<NumberEdit>();
        int previous = -1;
        for (int i = 0; i < sorted.Count; i++) {
            int j = sorted[i];
            if (j == previous || j < 0 || j > text.Length) continue;
            previous = j;
            char l = j == 0 ? left : text[j - 1];
            char r = j == text.Length ? right : text[j];
            if (l != '\r' || r != '\n') continue;
            if (j < text.Length) seams.Add(new NumberEdit(j, 1, "\r\n", 0));
            else if (j > 0) seams.Add(new NumberEdit(j - 1, 1, "\r\n", 0));
        }
        return seams.Count == 0 ? null : seams;
    }

    static List<NumberEdit> MergeMarks(List<NumberEdit> first, List<NumberEdit> second) {
        if (first == null) return second;
        if (second == null) return first;
        List<NumberEdit> merged = new List<NumberEdit>(first);
        merged.AddRange(second);
        merged.Sort(delegate(NumberEdit x, NumberEdit y) { return x.At.CompareTo(y.At); });
        return merged;
    }

    static string ApplyMarks(string text, List<NumberEdit> marks) {
        if (marks == null || marks.Count == 0) return text;
        StringBuilder builder = new StringBuilder(text.Length + 8);
        int pos = 0;
        for (int i = 0; i < marks.Count; i++) {
            builder.Append(text, pos, marks[i].At - pos);
            builder.Append(marks[i].Text);
            pos = marks[i].At + marks[i].Length;
        }
        builder.Append(text, pos, text.Length - pos);
        return builder.ToString();
    }

    static int MapMark(List<NumberEdit> marks, int position) {
        if (marks == null) return position;
        int delta = 0;
        for (int i = 0; i < marks.Count; i++) {
            NumberEdit mark = marks[i];
            if (position >= mark.At + mark.Length) {
                delta += mark.Text.Length - mark.Length;
            } else if (position > mark.At) {
                return mark.At + delta + Math.Min(position - mark.At, mark.Text.Length);
            } else {
                break;
            }
        }
        return position + delta;
    }
    #endregion
}

internal static class LinkPasteRules {
    internal static bool IsSingleWebAddress(string text) {
        if (text == null) return false;
        string address = text.Trim();
        if (address.Length < 8 || address.Length > 2048) return false;
        if (!address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !address.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
        for (int i = 0; i < address.Length; i++) {
            if (Char.IsWhiteSpace(address[i]) || Char.IsControl(address[i])) return false;
        }
        Uri uri;
        if (!Uri.TryCreate(address, UriKind.Absolute, out uri)) return false;
        if (!String.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) && !String.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        return uri.Host.Length > 0;
    }

    internal static bool CutsInlinePair(string line, int from, int to, bool table = false) {
        if (String.IsNullOrEmpty(line) || from < 0 || to > line.Length || to <= from) return false;
        if (line.Length > MarkdownLivePreview.CodeLineLimit) return true;
        if (line.IndexOfAny(PairMarkers) < 0) return false;
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.InlineTokens(line, table: table, conservativeReferences: true)) {
            if (token.Start >= to) break;
            if (MarkdownLivePreview.InlineMathOverlaps(token, from, to)) return true;
            if (token.End <= from || (from <= token.Start && to >= token.End)) {
                if (token.Kind != MarkdownLivePreview.InlineTokenKind.HtmlLiteral || token.Tag.Void || token.End <= from) continue;
            }
            switch (token.Kind) {
                case MarkdownLivePreview.InlineTokenKind.Code:
                    if (from < token.Start + token.DelimiterLength || to > token.End - token.DelimiterLength) return true;
                    break;
                case MarkdownLivePreview.InlineTokenKind.Emphasis:
                case MarkdownLivePreview.InlineTokenKind.Strong:
                case MarkdownLivePreview.InlineTokenKind.Strike:
                case MarkdownLivePreview.InlineTokenKind.Highlight:
                case MarkdownLivePreview.InlineTokenKind.Html:
                    if (from < token.BodyStart || to > token.BodyEnd) return true;
                    break;
                case MarkdownLivePreview.InlineTokenKind.Autolink:
                case MarkdownLivePreview.InlineTokenKind.HtmlLiteral:
                    return true;
            }
        }
        return false;
    }

    static readonly char[] PairMarkers = { '*', '_', '~', '=', '`', '<', '$' };

    internal static bool TouchesLinkOrReference(string line, int from, int to, bool table = false) {
        if (String.IsNullOrEmpty(line) || to <= from) return false;
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.InlineTokens(line, table: table, conservativeReferences: true)) {
            switch (token.Kind) {
                case MarkdownLivePreview.InlineTokenKind.Link:
                case MarkdownLivePreview.InlineTokenKind.Image:
                case MarkdownLivePreview.InlineTokenKind.Reference:
                case MarkdownLivePreview.InlineTokenKind.Footnote:
                case MarkdownLivePreview.InlineTokenKind.Autolink:
                    if (token.Start < to && token.End > from) return true;
                    break;
            }
        }
        bool note;
        int idStart, idEnd, colon, bodyStart, end;
        int definition = MarkdownPlainText.DefinitionStart(line);
        return MarkdownPlainText.DefinitionAt(line, definition, out note, out idStart, out idEnd, out colon, out bodyStart, out end)
            && from < end && to > definition;
    }

    const int MaxHtmlLength = 128 * 1024;
    const int MaxFragmentLength = 16 * 1024;

    internal static bool HtmlIsOnlyAddress(string html, string address) {
        if (String.IsNullOrEmpty(html) || html.Length > MaxHtmlLength || address == null) return false;
        const string startMark = "<!--StartFragment-->";
        const string endMark = "<!--EndFragment-->";
        int start = html.IndexOf(startMark, StringComparison.Ordinal);
        int end = html.IndexOf(endMark, StringComparison.Ordinal);
        if (start < 0 || end < start) return false;
        int fragmentLength = end - start - startMark.Length;
        if (fragmentLength < 0 || fragmentLength > MaxFragmentLength) return false;
        string fragment = html.Substring(start + startMark.Length, fragmentLength);
        if (fragment.IndexOf("<img", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        string wanted = address.Trim();
        string visible = System.Net.WebUtility.HtmlDecode(InlineHtml.StripTags(fragment)).Trim();
        if (String.Equals(visible, wanted, StringComparison.Ordinal)) return true;
        try {
            System.Text.RegularExpressions.MatchCollection anchors = System.Text.RegularExpressions.Regex.Matches(fragment, "<a\\s[^>]*?href\\s*=\\s*[\"']([^\"']*)[\"'][^>]*>.*?</a\\s*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline, TimeSpan.FromMilliseconds(150));
            if (anchors.Count != 1) return false;
            string href = System.Net.WebUtility.HtmlDecode(anchors[0].Groups[1].Value).Trim();
            if (!String.Equals(href, wanted, StringComparison.Ordinal)) return false;
            string outside = fragment.Remove(anchors[0].Index, anchors[0].Length);
            outside = System.Net.WebUtility.HtmlDecode(InlineHtml.StripTags(outside)).Trim();
            return outside.Length == 0;
        } catch (System.Text.RegularExpressions.RegexMatchTimeoutException) {
            return false;
        }
    }
}

public partial class MainWindow {
    bool LineEditAllowed() {
        return source != null && CodeMode && editing && !documentOperationBusy && source.Visibility == System.Windows.Visibility.Visible;
    }

#if PROBES
    internal static System.Windows.Input.ModifierKeys? LineMoveModifiersProbe = null;
#endif

    void LineMoveKeys(object sender, System.Windows.Input.KeyEventArgs e) {
        if (e.Handled || source == null || !Object.ReferenceEquals(sender, source.TextArea)) return;
        System.Windows.Input.Key key = ShortcutGesture.EventKey(e, false);
        if (key == System.Windows.Input.Key.None || source.ImeComposing || source.NativeEditorCompositionActive()) return;
#if PROBES
        System.Windows.Input.ModifierKeys modifiers = LineMoveModifiersProbe.HasValue ? LineMoveModifiersProbe.Value : System.Windows.Input.Keyboard.Modifiers;
#else
        System.Windows.Input.ModifierKeys modifiers = System.Windows.Input.Keyboard.Modifiers;
#endif
        if (key == System.Windows.Input.Key.D && modifiers == System.Windows.Input.ModifierKeys.Control) { e.Handled = true; return; }
        if (key != System.Windows.Input.Key.Up && key != System.Windows.Input.Key.Down) return;
        bool rectangle = modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift | System.Windows.Input.ModifierKeys.Alt);
        bool move = modifiers == System.Windows.Input.ModifierKeys.Alt;
        bool copy = modifiers == (System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift);
        if (!rectangle && !move && !copy) return;
        e.Handled = true;
        bool up = key == System.Windows.Input.Key.Up;
        Action run = delegate {
            if (LineMoveImeBusy()) return;
            if (!rectangle) { RunLineMove(copy, up); return; }
            System.Windows.Input.RoutedCommand box = up ? (System.Windows.Input.RoutedCommand)ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine : ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine;
            if (box.CanExecute(null, source.TextArea)) box.Execute(null, source.TextArea);
        };
        if (source.PendingCommitOnly || source.HasQueuedCompositionActions) RunAfterEditorComposition("line move", run, captureCommitTarget:false);
        else run();
    }

    bool LineMoveImeBusy() {
        return source.OwnsActiveComposition;
    }

    static bool CommandChangesText(TextDocument document, CommandResult command) {
        if (command == null || command.Edits.Count == 0) return false;
        foreach (var edit in command.Edits) {
            if (edit.Offset < 0 || edit.Length < 0 || edit.Offset > document.TextLength - edit.Length) return false;
            string inserted = edit.Text ?? "";
            if (inserted.Length != edit.Length || String.CompareOrdinal(document.GetText(edit.Offset, edit.Length), inserted) != 0) return true;
        }
        return false;
    }

    bool RunLineMove(bool duplicate, bool up) {
        TextDocument document = source.Document;
        int start = source.SelectionStart;
        int length = source.SelectionLength;
        int lastSelectedLine = 0;
        var rectangle = source.TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if (rectangle != null && MultiRowRectangle()) {
            if (source.RefusesRectangleEdit()) return true;
            int firstNumber = Math.Min(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            int lastNumber = Math.Max(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            DocumentLine first = document.GetLineByNumber(firstNumber);
            DocumentLine last = document.GetLineByNumber(lastNumber);
            start = first.Offset;
            int end = last.EndOffset;
            if (end == last.Offset && last.DelimiterLength > 0) end += last.DelimiterLength;
            length = end - start;
            lastSelectedLine = lastNumber;
        }
        if (LivePreviewAttached && livePreview != null &&
            !livePreview.ResolveEditThrough(Math.Min(start + length, document.TextLength), MarkdownLivePreview.CommandBlockScanLimit)) return true;
        bool markdown = LiveFormat;
        var plan = LineMoveCommands.Prepare(document, start, length, up, markdown, lastSelectedLine, duplicate, documentNewline);
        if (plan.Command == null) return true;
        if (markdown && LivePreviewAttached && livePreview != null && livePreview.ExpandLineMoveHeadings(plan.First, plan.Last)) return true;
        var moved = plan.Remap();
        bool unchanged = !duplicate && !source.IsReadOnly && plan.Command.TypingOpen == null && !CommandChangesText(document, plan.Command);
        ApplyLineRemap(document, moved, delegate { return ApplyCommandResultCore(plan.Command, start, length, chapterMove: moved) || unchanged; },
            plan.RotationOffsetMap(document));
        return true;
    }
}
}
