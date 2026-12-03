using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
// Alt+Up/Down moves the touched lines, Shift+Alt+Up/Down duplicates them (VS Code style). Pure source
// transformations like MarkdownCommands: the host applies the returned edits as one undo step.
// Units: the lines the selection touches (a selection ending at column 0 of a line does not touch it);
// a list item brings its nested child lines. Neighbours: a sibling list item with its children, a whole
// pipe table, otherwise one line. markdown=false (a TXT document) uses plain one-line rules only.
internal static class LineMoveCommands {
    // Work bound of the line scans (children, siblings, gaps); a longer run is read as ending there.
    const int ScanLimit = MarkdownLivePreview.KeystrokeBlockScanLimit;

    sealed class LineInfo {
        internal bool Blank;
        internal bool IsItem;
        internal bool Ordered;
        internal int Indent;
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
        // The first line is a line of a fenced block (code or a fence line): the unit is plain code lines.
        internal bool Fenced;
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

    internal static CommandResult Duplicate(TextDocument document, int selectionStart, int selectionLength, bool up) {
        return Duplicate(document, selectionStart, selectionLength, up, true);
    }

    #region Move
    internal static CommandResult Move(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown) {
        return MoveCore(document, selectionStart, selectionLength, up, markdown);
    }

    static CommandResult MoveCore(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown) {
        Unit unit = FindUnit(document, selectionStart, selectionLength, markdown);
        if (unit == null || unit.Blocked) return null;
        int nFirst;
        int nLast;
        if (!FindNeighbour(document, unit, up, out nFirst, out nLast)) return null;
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
        string upperText = document.GetText(upperStart, upperEnd - upperStart);
        string between = document.GetText(upperEnd, lowerStart - upperEnd);
        string lowerText = document.GetText(lowerStart, lowerEnd - lowerStart);
        string assembled = lowerText + between + upperText;

        // Ordered items of the unit's level swap places with the neighbour's: renumber them in the
        // region only when they were a plain 1,2,3.. run before (a lazily numbered list stays as it is).
        List<NumberEdit> marks = null;
        if (unit.Rich && unit.Info.Ordered) {
            LineInfo neighbourInfo = Parse(LineText(document, neighbourFirst));
            // A neighbour inside a code fence, front matter, <pre>, math, or HTML table is never a list number.
            if (neighbourInfo.Ordered && neighbourInfo.Indent == unit.Indent) {
                MarkdownLivePreview.LineBlockInfo neighbourBlock = BlockAtCommand(document, neighbourFirst, false);
                if (!neighbourBlock.StateKnown) return null;
                if (!IsLiteralBlock(neighbourBlock)) {
                    marks = RenumberMarks(upperText + between + lowerText, assembled, unit.Indent);
                }
            }
        }

        int selectionEnd = selectionStart + selectionLength;
        bool tail = selectionEnd > ue;
        int rel = selectionStart - us;
        int relEnd = (tail ? ue : selectionEnd) - us;
        int unitOffset = up ? 0 : lowerText.Length + between.Length;
        int a = MapMark(marks, unitOffset + rel);
        int b = MapMark(marks, unitOffset + relEnd);
        // The selection ran over the unit's line break: it keeps covering the break that now follows the
        // unit. Going up that is the first break of the text that sat between the two blocks (blank
        // lines there stay where they are, never in the selection); going down it is the neighbour's own
        // (a document with mixed CRLF/LF breaks has them differ in length).
        if (tail) b += up ? FirstBreakLength(between) : neighbourLast.DelimiterLength;

        CommandResult result = new CommandResult();
        result.Add(upperStart, lowerEnd - upperStart, ApplyMarks(assembled, marks));
        result.SelectionStart = upperStart + a;
        result.SelectionLength = Math.Max(0, b - a);
        result.SortEdits();
        return result;
    }

    // Length of the first line break of the text between two blocks (never empty there).
    static int FirstBreakLength(string between) {
        return between.Length >= 2 && between[0] == '\r' && between[1] == '\n' ? 2 : 1;
    }

    // The lines the key acts on. Null never happens for a valid document; Blocked = the key does nothing.
    static Unit FindUnit(TextDocument document, int start, int length, bool markdown) {
        if (document == null || start < 0 || length < 0 || length > document.TextLength - start) return null;
        DocumentLine firstLine = document.GetLineByOffset(start);
        DocumentLine lastLine = length == 0 ? firstLine : document.GetLineByOffset(start + length - 1);
        Unit unit = new Unit();
        unit.First = firstLine.LineNumber;
        unit.Last = lastLine.LineNumber;
        unit.Info = Parse(LineText(document, firstLine));
        unit.Indent = unit.Info.Indent;
        if (!markdown) return unit;
        MarkdownLivePreview.LineBlockInfo firstBlock = BlockAtCommand(document, firstLine, false);
        if (!firstBlock.StateKnown) { unit.Blocked = true; return unit; }
        if (firstBlock.InFence) {
            unit.Rich = false;
            unit.Fenced = true;
            return unit;
        }
        if (IsLiteralBlock(firstBlock)) {
            unit.Rich = false;
            return unit;
        }
        unit.Rich = true;

        int firstOfTable1;
        int lastOfTable1;
        bool truncated1;
        bool inTable1 = MarkdownTableCommands.FindTable(document, firstLine.Offset, out firstOfTable1, out lastOfTable1, out truncated1);
        int firstOfTable2 = firstOfTable1;
        int lastOfTable2 = lastOfTable1;
        bool truncated2 = truncated1;
        bool inTable2 = inTable1;
        // Pipe lines inside a code fence or literal block are not table rows: the last line's table is
        // only looked for outside them (a first line inside one never gets here: it is not Rich).
        if (lastLine != firstLine) {
            MarkdownLivePreview.LineBlockInfo lastBlock = BlockAtCommand(document, lastLine, false);
            if (!lastBlock.StateKnown) { unit.Blocked = true; return unit; }
            if (IsLiteralBlock(lastBlock)) {
                inTable2 = false;
                firstOfTable2 = 0;
                lastOfTable2 = 0;
                truncated2 = false;
            } else {
                inTable2 = MarkdownTableCommands.FindTable(document, lastLine.Offset, out firstOfTable2, out lastOfTable2, out truncated2);
            }
        }
        // A table too long to read, or a selection that runs across a table's edge, is not guessed at.
        if (truncated1 || truncated2) { unit.Blocked = true; return unit; }
        if (inTable1 || inTable2) {
            if (!(inTable1 && inTable2 && firstOfTable1 == firstOfTable2)) { unit.Blocked = true; return unit; }
            unit.InTable = true;
            unit.TableFirst = firstOfTable1;
            unit.TableLast = lastOfTable1;
            // Only body rows move or copy: the header and its delimiter row are the table's structure.
            if (unit.First <= unit.TableFirst + 1) unit.Blocked = true;
            return unit;
        }
        if (unit.Info.IsItem) {
            unit.Item = true;
            int selectedLast = unit.Last;
            int extended = ExtendChildren(document, unit.Last, unit.Indent);
            if (extended < 0) { unit.Blocked = true; return unit; }
            unit.Last = extended;
            if (extended != selectedLast) {
                // A table that starts among the children but runs on past them (its later rows are not
                // indented) is one block for the screen: the unit would tear it, so the key does nothing.
                if (TableRunsPast(document, extended)) {
                    unit.Blocked = true;
                    return unit;
                }
            }
        }
        // A unit that ends inside a code fence (a selection into the middle of one, or an item whose
        // fence never closes) would split it from its closing line: not guessed at.
        MarkdownLivePreview.LineBlockInfo unitEndBlock = BlockAtCommand(document, document.GetLineByNumber(unit.Last), false);
        if (!unitEndBlock.StateKnown || unitEndBlock.After.Fence != '\0') unit.Blocked = true;
        return unit;
    }

    static MarkdownLivePreview.LineBlockInfo BlockAtCommand(TextDocument document, DocumentLine line, bool includePair) {
        return MarkdownLivePreview.BlockAt(document, line, includePair, MarkdownLivePreview.CommandBlockScanLimit);
    }

    // The shared verbatim rule (also counts the <pre> / </pre> tag lines as literal).
    static bool IsLiteralBlock(MarkdownLivePreview.LineBlockInfo info) {
        return info.IsVerbatim;
    }

    // True when the table that holds `line` goes on below it (or is too long to read): the block that ends at
    // `line` would tear it.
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
        if (unit.InTable) {
            // Body rows stay in the body: the delimiter row above the first one, and the first line
            // past the last row, are not places a row can go.
            if (up) return unit.First > unit.TableFirst + 2;
            return unit.Last < unit.TableLast;
        }
        if (!unit.Rich) {
            // Code lines move among code lines: a fence line of the block (opening or closing) is never
            // swapped with, and a unit holding one is never moved (Sol 11: the first code line went above
            // its opener, a fence line went into the block above or below).
            if (unit.Fenced && !FencedMoveAllowed(document, unit, nFirst)) return false;
            return true;
        }
        DocumentLine adjacent = document.GetLineByNumber(nFirst);
        MarkdownLivePreview.LineBlockInfo adjacentBlock = BlockAtCommand(document, adjacent, true);
        if (!adjacentBlock.StateKnown) return false;
        if (adjacentBlock.InFence) {
            // The unit lies outside every fence (FindUnit), so this line is the closing line (above) or the
            // opening line (below) of a whole fenced block: that block, or the sibling item holding it,
            // is the neighbour. One line would leave the unit between the fence lines. When the block
            // cannot be followed to its other end, the single line is moved as before.
            if (!unit.Info.Blank && FindSibling(document, unit, up, ref nFirst, ref nLast, ref torn)) return true;
            if (torn) return false;
            int blockFirst;
            int blockLast;
            // A block that cannot be followed to its other end is not a place the unit can go: one line
            // would put it inside the block (or tear a fence line away from it).
            if (!FenceBlock(adjacentBlock, out blockFirst, out blockLast)) return false;
            nFirst = blockFirst;
            nLast = blockLast;
            return true;
        }

        // Going up past a line indented deeper than the unit: that is the end of a previous sibling's
        // children (a table inside them included), so the sibling block is looked for first.
        if (up && !unit.Info.Blank) {
            LineInfo adjacentInfo = Parse(LineText(document, adjacent));
            if (!adjacentInfo.Blank && adjacentInfo.Indent > unit.Indent) {
                if (FindSibling(document, unit, true, ref nFirst, ref nLast, ref torn)) return true;
                if (torn) return false;
            }
        }

        if (IsLiteralBlock(adjacentBlock)) {
            if (unit.Info.Blank) return true;
            FindSibling(document, unit, up, ref nFirst, ref nLast, ref torn);
            return !torn;
        }

        int tableFirst;
        int tableLast;
        bool truncated;
        bool isTable = MarkdownTableCommands.FindTable(document, adjacent.Offset, out tableFirst, out tableLast, out truncated);
        if (truncated) return false;
        if (isTable) {
            // A table that starts indented under an item but whose last row is not (its later rows are not
            // indented) is one block for the screen with that item: jumping it would tear it from its head.
            if (up && !unit.Info.Blank && tableLast == nFirst && tableFirst < tableLast
                && Parse(LineText(document, tableFirst)).Indent > unit.Indent && Parse(LineText(document, tableLast)).Indent <= unit.Indent) return false;
            // A table next to the unit is one block: the unit jumps over all of it.
            if (up ? tableLast == nFirst : tableFirst == nFirst) {
                nFirst = tableFirst;
                nLast = tableLast;
            }
            return true;
        }

        // A blank line moves one line at a time; it never carries a list item across with it.
        if (unit.Info.Blank) return true;
        FindSibling(document, unit, up, ref nFirst, ref nLast, ref torn);
        return !torn;
    }

    // The sibling list item (with its children) next to the unit in the move direction; false and
    // untouched nFirst/nLast when there is none, so the neighbour stays the one adjacent line.
    // torn = true (with a false result): the sibling's children end in a table that runs on past them, so
    // neither the sibling nor the single adjacent line is a place the unit can go (FindUnit blocks the same shape).
    static bool FindSibling(TextDocument document, Unit unit, bool up, ref int nFirst, ref int nLast, ref bool torn) {
        int total = document.LineCount;
        if (up) {
            int k = unit.First - 1;
            int limit = Math.Max(1, unit.First - ScanLimit);
            LineInfo info = null;
            int jumpedFrom = 0;
            MarkdownLivePreview.LineBlockInfo candidateBlock = new MarkdownLivePreview.LineBlockInfo();
            while (k >= limit) {
                info = Parse(LineText(document, k));
                if (info.Blank || info.Indent > unit.Indent) { k--; continue; }
                // Code of a fenced block that belongs to a sibling's children (a line at column 0, or the
                // block's own fence line) is passed together with the whole block, not read as a line.
                DocumentLine candidate = document.GetLineByNumber(k);
                candidateBlock = BlockAtCommand(document, candidate, true);
                if (!candidateBlock.StateKnown) { torn = true; return false; }
                if (candidateBlock.InFence) {
                    if (candidateBlock.FenceOpener == null) return false;
                    if (jumpedFrom == 0) jumpedFrom = k;
                    k = candidateBlock.FenceOpener.LineNumber - 1;
                    info = null;
                    continue;
                }
                break;
            }
            if (k < limit && k >= 1) { torn = true; return false; }
            if (k >= limit && info != null && info.IsItem && info.Indent == unit.Indent
                && !IsLiteralBlock(candidateBlock)) {
                int childEnd = ExtendChildren(document, k, unit.Indent);
                // Blank lines between the sibling and the unit stay where they are; only an item
                // moves across them, a plain line moves one line like any other. A sibling whose
                // fence cannot be followed to its end (childEnd < 0) is not taken as a block.
                // A fenced block passed on the way up must lie inside the sibling's children, else it is a
                // block of its own between the two and the sibling is not next to the unit.
                if (childEnd < 0) { torn = true; return false; }
                if (jumpedFrom > 0 && childEnd < jumpedFrom) return false;
                if (childEnd < unit.First && (childEnd == unit.First - 1 || unit.Item)) {
                    if (childEnd > k && TableRunsPast(document, childEnd)) { torn = true; return false; }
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
                if (info.IsItem && info.Indent == unit.Indent && (n == unit.Last + 1 || unit.Item)) {
                    MarkdownLivePreview.LineBlockInfo nextBlock = BlockAtCommand(document, document.GetLineByNumber(n), false);
                    if (!nextBlock.StateKnown) { torn = true; return false; }
                    if (!IsLiteralBlock(nextBlock)) {
                        int childEnd = ExtendChildren(document, n, unit.Indent);
                        if (childEnd < 0) { torn = true; return false; }
                        if (childEnd > n && TableRunsPast(document, childEnd)) { torn = true; return false; }
                        nFirst = n;
                        nLast = childEnd;
                        return true;
                    }
                }
            }
        }
        return false;
    }

    static bool IsOwnedLiteralBlock(MarkdownLivePreview.BlockState before) {
        return before.Fence != '\0' || before.Math > 0 || before.HtmlTable > 0 || MarkdownLivePreview.IsHtmlPre(before);
    }

    // The last line of the block that starts above lastLine: the following lines indented deeper than
    // baseIndent, with the blank lines between them when a deeper line follows. A literal block (fence,
    // <pre>, <table>, $$) belongs to the item only when its opener is indented deeper than baseIndent;
    // once owned, it is followed to its closing line whatever the indent of the lines inside it.
    // -1 when an owned block or continuation run cannot be followed to its end within ScanLimit.
    static int ExtendChildren(TextDocument document, int lastLine, int baseIndent) {
        int total = document.LineCount;
        int last = lastLine;
        int n = lastLine + 1;
        int scanned = 0;
        MarkdownLivePreview.LineBlockInfo startBlock = BlockAtCommand(document, document.GetLineByNumber(lastLine), false);
        if (!startBlock.StateKnown) return -1;
        MarkdownLivePreview.BlockState state = startBlock.After;
        while (n <= total && scanned < ScanLimit) {
            DocumentLine line = document.GetLineByNumber(n);
            string text = LineText(document, line);
            MarkdownLivePreview.BlockState nextState = MarkdownLivePreview.Step(document, line, state);
            if (IsOwnedLiteralBlock(state)) {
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
                if (Parse(deeper).Indent > baseIndent) {
                    for (int s = n; s <= p; s++) {
                        state = MarkdownLivePreview.Step(document, document.GetLineByNumber(s), state);
                    }
                    scanned += p - n + 1;
                    last = p;
                    n = p + 1;
                    continue;
                }
                break;
            }
            if (info.Indent > baseIndent) {
                state = nextState;
                last = n;
                n++;
                scanned++;
                continue;
            }
            break;
        }
        if (n <= total) {
            if (IsOwnedLiteralBlock(state)) return -1;
            if (scanned >= ScanLimit) {
                LineInfo nextInfo = Parse(LineText(document, n));
                if (nextInfo.Blank || nextInfo.Indent > baseIndent) return -1;
            }
        }
        return last;
    }

    // The fenced block whose edge is `edge` (its closing line going up, or its opening line going down).
    // False when the other end is unclosed or out of reach.
    static bool FenceBlock(MarkdownLivePreview.LineBlockInfo edge, out int first, out int last) {
        first = 0;
        last = 0;
        if (!edge.StateKnown || edge.Fence != MarkdownLivePreview.FenceStatus.Closed || edge.FenceOpener == null || edge.FenceCloser == null) return false;
        first = edge.FenceOpener.LineNumber;
        last = edge.FenceCloser.LineNumber;
        return last > first;
    }

    static bool UnitTouchesFenceEdge(TextDocument document, Unit unit) {
        DocumentLine firstLine = document.GetLineByNumber(unit.First);
        MarkdownLivePreview.LineBlockInfo firstBlock = BlockAtCommand(document, firstLine, false);
        if (!firstBlock.StateKnown || firstBlock.IsFenceLine) return true;
        char openFence = firstBlock.After.Fence;
        int openLength = firstBlock.After.FenceLength;
        DocumentLine line = firstLine.NextLine;
        for (int n = unit.First + 1; n <= unit.Last && line != null; n++) {
            bool isFenceLine;
            MarkdownLivePreview.StepFence(document, line, ref openFence, ref openLength, out isFenceLine);
            if (isFenceLine) return true;
            line = line.NextLine;
        }
        return false;
    }

    // The unit starts inside a fenced block: it may move only when none of its lines is a fence line of the
    // block and the line it would swap with (neighbour) is not one either.
    static bool FencedMoveAllowed(TextDocument document, Unit unit, int neighbour) {
        if (UnitTouchesFenceEdge(document, unit)) return false;
        MarkdownLivePreview.LineBlockInfo neighbourBlock = BlockAtCommand(document, document.GetLineByNumber(neighbour), false);
        if (!neighbourBlock.StateKnown) return false;
        return !neighbourBlock.IsFenceLine;
    }
    #endregion

    #region Duplicate
    internal static CommandResult Duplicate(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown) {
        return DuplicateCore(document, selectionStart, selectionLength, up, markdown);
    }

    static CommandResult DuplicateCore(TextDocument document, int selectionStart, int selectionLength, bool up, bool markdown) {
        Unit unit = FindUnit(document, selectionStart, selectionLength, markdown);
        if (unit == null || unit.Blocked) return null;
        if (unit.Fenced && UnitTouchesFenceEdge(document, unit)) return null;
        DocumentLine unitFirst = document.GetLineByNumber(unit.First);
        DocumentLine unitLast = document.GetLineByNumber(unit.Last);
        int us = unitFirst.Offset;
        int ue = unitLast.EndOffset;
        string text = document.GetText(us, ue - us);
        string newline = NewlineFor(document, unitLast);

        // Ordered items: the copy and every later sibling of the run count on by the copied items.
        List<NumberEdit> shift = null;
        List<SourceEdit> following = null;
        if (unit.Rich && !unit.InTable && unit.Info.Ordered) DuplicateShift(document, unit, text, out shift, out following);

        int selectionEnd = selectionStart + selectionLength;
        bool tail = selectionEnd > ue;
        int rel = selectionStart - us;
        int relEnd = (tail ? ue : selectionEnd) - us;
        CommandResult result = new CommandResult();
        if (up) {
            // The copy goes above and the selection stays at its offsets, so it is on the copy.
            if (shift == null) {
                result.Add(us, 0, text + newline);
            } else {
                result.Add(us, ue - us, text + newline + ApplyMarks(text, shift));
            }
            result.SelectionStart = selectionStart;
            result.SelectionLength = selectionLength;
        } else {
            // The copy goes below and the selection follows it.
            result.Add(ue, 0, newline + ApplyMarks(text, shift));
            int copyAt = ue + newline.Length;
            int a = copyAt + MapMark(shift, rel);
            int b = copyAt + MapMark(shift, relEnd);
            if (tail) b += unitLast.DelimiterLength;
            result.SelectionStart = a;
            result.SelectionLength = Math.Max(0, b - a);
        }
        if (following != null) {
            for (int i = 0; i < following.Count; i++) result.Add(following[i].Offset, following[i].Length, following[i].Text);
        }
        result.SortEdits();
        return result;
    }

    // Renumbering is only done for a plain run (the unit's own ordered items count on by one, and the
    // siblings after it continue that count to the end of the run); anything else is copied as written.
    static void DuplicateShift(TextDocument document, Unit unit, string text, out List<NumberEdit> shift, out List<SourceEdit> following) {
        shift = null;
        following = null;
        List<NumberEdit> spots = Spots(text, unit.Indent);
        int count = spots.Count;
        if (count == 0) return;
        for (int i = 0; i < count; i++) if (spots[i].Number != spots[0].Number + i) return;
        List<SourceEdit> later = new List<SourceEdit>();
        int expected = spots[0].Number + count;
        int total = document.LineCount;
        int bound = Math.Min(total, unit.Last + ScanLimit);
        int n = unit.Last + 1;
        // The unit ends outside a literal block (FindUnit); an indented fence, <pre>, <table> or $$ below
        // it holds the lines up to its closing line, numbered-looking ones included, and they are not siblings.
        MarkdownLivePreview.LineBlockInfo startBlock = BlockAtCommand(document, document.GetLineByNumber(unit.Last), false);
        if (!startBlock.StateKnown) return;
        MarkdownLivePreview.BlockState state = startBlock.After;
        for (; n <= bound; n++) {
            DocumentLine line = document.GetLineByNumber(n);
            string lineText = LineText(document, line);
            MarkdownLivePreview.BlockState nextState = MarkdownLivePreview.Step(document, line, state);
            if (IsOwnedLiteralBlock(state)) {
                state = nextState;
                continue;
            }
            LineInfo info = Parse(lineText);
            if (info.Blank || info.Indent > unit.Indent) {
                state = nextState;
                continue;
            }
            if (info.Ordered && info.Indent == unit.Indent) {
                if (info.Number != expected) return;
                later.Add(new SourceEdit(line.Offset + info.NumberAt, info.NumberLength, (info.Number + count).ToString(CultureInfo.InvariantCulture)));
                expected++;
                state = nextState;
                continue;
            }
            break;
        }
        // The scan stopped at its bound with the run still going: leave the numbers alone.
        if (n > bound && bound < total) return;
        List<NumberEdit> marks = new List<NumberEdit>();
        for (int i = 0; i < count; i++) {
            marks.Add(new NumberEdit(spots[i].At, spots[i].Length, (spots[i].Number + count).ToString(CultureInfo.InvariantCulture), spots[i].Number + count));
        }
        shift = marks;
        following = later;
    }
    #endregion

    #region Line parsing and text marks
    static string LineText(TextDocument document, DocumentLine line) {
        return document.GetText(line.Offset, line.Length);
    }

    static string LineText(TextDocument document, int lineNumber) {
        return LineText(document, document.GetLineByNumber(lineNumber));
    }

    // The unit's own line break; the last line of a document has none, so the previous line's (or "\n").
    static string NewlineFor(TextDocument document, DocumentLine line) {
        if (line.DelimiterLength > 0) return document.GetText(line.EndOffset, line.DelimiterLength);
        DocumentLine previous = line.PreviousLine;
        if (previous != null && previous.DelimiterLength > 0) return document.GetText(previous.EndOffset, previous.DelimiterLength);
        return "\n";
    }

    // Indent width (a tab counts 4) and the list marker the structural keys read: "- ", "* ", "+ ",
    // "1. ", "1) ". A quoted line ("> ...") is not a list item here.
    static LineInfo Parse(string text) {
        LineInfo info = new LineInfo();
        int i = 0;
        int width = 0;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) {
            width += text[i] == '\t' ? 4 : 1;
            i++;
        }
        info.Indent = width;
        if (i >= text.Length || text[i] == '\r') {
            info.Blank = true;
            return info;
        }
        char c = text[i];
        if ((c == '-' || c == '*' || c == '+') && i + 1 < text.Length && (text[i + 1] == ' ' || text[i + 1] == '\t')) {
            info.IsItem = true;
        } else if (c >= '0' && c <= '9') {
            int j = i;
            while (j < text.Length && j - i < 9 && text[j] >= '0' && text[j] <= '9') j++;
            if (j < text.Length && (text[j] == '.' || text[j] == ')') && j + 1 < text.Length && (text[j + 1] == ' ' || text[j + 1] == '\t')) {
                info.IsItem = true;
                info.Ordered = true;
                info.NumberAt = i;
                info.NumberLength = j - i;
                info.Number = int.Parse(text.Substring(i, j - i), NumberStyles.None, CultureInfo.InvariantCulture);
            }
        }
        return info;
    }

    // The ordered items at exactly this indent, in text order (At is the offset of the number). Lines
    // inside a fence, <pre>, <table>, or $$ block of the text are literal and never counted.
    static List<NumberEdit> Spots(string text, int indent) {
        List<NumberEdit> spots = new List<NumberEdit>();
        TextDocument snippet = new TextDocument(text);
        MarkdownLivePreview.BlockState state = new MarkdownLivePreview.BlockState();
        int total = snippet.LineCount;
        for (int n = 1; n <= total; n++) {
            DocumentLine line = snippet.GetLineByNumber(n);
            string lineText = LineText(snippet, line);
            MarkdownLivePreview.BlockState nextState = MarkdownLivePreview.Step(snippet, line, state);
            bool inLiteral = state.Fence != '\0' || nextState.Fence != '\0'
                || state.Math > 0 || nextState.Math > 0
                || state.HtmlTable > 0 || nextState.HtmlTable > 0 || nextState.HtmlTableOne
                || MarkdownLivePreview.ClassifyLineBlock(snippet, line, ref lineText, 0, state, nextState) == MarkdownLivePreview.LineBlockKind.Code;
            state = nextState;
            if (inLiteral) continue;
            LineInfo info = Parse(lineText);
            if (info.Ordered && info.Indent == indent) spots.Add(new NumberEdit(line.Offset + info.NumberAt, info.NumberLength, null, info.Number));
        }
        return spots;
    }

    // Edits that make the ordered items at `indent` in the moved text count on from the same number as
    // before (ascending offsets in `assembled`); null when there is nothing to change.
    static List<NumberEdit> RenumberMarks(string original, string assembled, int indent) {
        List<NumberEdit> before = Spots(original, indent);
        if (before.Count < 2) return null;
        for (int i = 0; i < before.Count; i++) if (before[i].Number != before[0].Number + i) return null;
        List<NumberEdit> after = Spots(assembled, indent);
        if (after.Count != before.Count) return null;
        List<NumberEdit> edits = new List<NumberEdit>();
        for (int i = 0; i < after.Count; i++) {
            int expected = before[0].Number + i;
            if (after[i].Number != expected) edits.Add(new NumberEdit(after[i].At, after[i].Length, expected.ToString(CultureInfo.InvariantCulture), expected));
        }
        return edits.Count == 0 ? null : edits;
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

    // Where an offset of the text before the marks lands after them.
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

// The test for the "paste a web address over selected text" rule (a link instead of a replacement).
internal static class LinkPasteRules {
    // One http/https address and nothing else: no space or line break inside (a trailing line break or
    // blank is allowed), and it must parse as an absolute web address with a host.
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

    // A "HTML Format" clipboard that is only a link to the address (a browser copying a link or the
    // address): either one <a> whose href is the address with nothing else around it (the link's
    // text may be a page title), or markup whose visible text is the address itself. No image.
    // Without the fragment markers the HTML is not read at all.
    // Line text and selection [from, to) of one line: true when the selection cuts an inline pair, so a
    // link (or a replacement) around it would trap one half of the pair in its label ("**hel[lo** wo](u)rld").
    // The whole line is read, not only the selection: the markers are paired like the live preview pairs them
    // (CommonMark flanking, nearest opener of the same kind; a marker that has no partner is plain text, so
    // "2 * 3" or "~10 min" is never a cut), and a selection cuts a pair when it holds some of the pair's
    // marker characters but not all of both ends ("**a** and **b**" over "a** and **b"). Code spans (a
    // backtick run closes at the next run of the same length) and HTML tag pairs are cut the same way; an end
    // inside a tag or an autolink is a cut. A selection wholly inside a pair, or holding whole pairs, is not.
    internal static bool CutsInlinePair(string line, int from, int to) {
        if (String.IsNullOrEmpty(line) || from < 0 || to > line.Length || to <= from) return false;
        List<InlineRun> runs = new List<InlineRun>();
        List<int[]> codes = new List<int[]>();
        List<InlineTag> tags = new List<InlineTag>();
        bool noMoreGreater = false;
        int codeBudget = Math.Max(4096, line.Length * 4);
        int i = 0;
        while (i < line.Length) {
            char c = line[i];
            if (c == '\\') { i += 2; continue; }
            if (c == '`') {
                int n;
                int closeAt;
                if (MarkdownLivePreview.MatchCodeSpan(line, i, line.Length, ref codeBudget, out n, out closeAt)) {
                    codes.Add(new int[] { i, n, closeAt + n });
                    i = closeAt + n;
                } else {
                    i += n;
                }
                continue;
            }
            if (c == '<' && i + 1 < line.Length && (Char.IsLetter(line[i + 1]) || line[i + 1] == '/') && !noMoreGreater) {
                int gt = line.IndexOf('>', i + 1);
                if (gt < 0) { noMoreGreater = true; i++; continue; }
                if ((from > i && from <= gt) || (to > i && to <= gt)) return true;
                if (tags.Count >= MaxInlineMarks) return true;
                ReadTag(line, i, gt, tags);
                i = gt + 1;
                continue;
            }
            if (c == '*' || c == '_' || c == '~' || c == '=') {
                int run = 1;
                while (i + run < line.Length && line[i + run] == c) run++;
                // Strike and sub/superscript marks come in runs of one or two, highlight as exactly two.
                if (c == '*' || c == '_' || (c == '~' && run <= 2) || (c == '=' && run == 2)) {
                    if (runs.Count >= MaxInlineMarks) return true;
                    runs.Add(NewRun(line, c, i, run));
                }
                i += run;
                continue;
            }
            i++;
        }

        // Emphasis, strike, highlight: nearest opener of the same kind, characters taken from the inside out.
        List<InlineRun> stack = new List<InlineRun>();
        for (int r = 0; r < runs.Count; r++) {
            InlineRun closer = runs[r];
            if (closer.CanClose) {
                while (closer.Rest > 0) {
                    int found = -1;
                    for (int s = stack.Count - 1; s >= 0; s--) {
                        InlineRun candidate = stack[s];
                        if (candidate.Mark != closer.Mark) continue;
                        if ((closer.Mark == '~' || closer.Mark == '=') && candidate.Rest != closer.Rest) continue;
                        found = s;
                        break;
                    }
                    if (found < 0) break;
                    InlineRun opener = stack[found];
                    int k;
                    if (closer.Mark == '*' || closer.Mark == '_') k = opener.Rest >= 2 && closer.Rest >= 2 ? 2 : 1;
                    else k = opener.Rest;
                    int openAt = opener.Start + opener.Rest - k;
                    int closeFrom = closer.Start + (closer.Length - closer.Rest);
                    if (PairCut(openAt, closeFrom, k, from, to)) return true;
                    opener.Rest -= k;
                    closer.Rest -= k;
                    // Openers above the match are left unpaired (text).
                    stack.RemoveRange(found + 1, stack.Count - found - 1);
                    if (opener.Rest == 0) stack.RemoveAt(found);
                }
            }
            if (closer.Rest > 0 && closer.CanOpen) stack.Add(closer);
        }

        // Code spans: the opening and the closing backtick run are the pair.
        for (int s = 0; s < codes.Count; s++) {
            int[] span = codes[s];
            if (PairCut(span[0], span[2] - span[1], span[1], from, to)) return true;
        }

        // HTML tags: an opening tag with the nearest closing tag of its name; one without a partner that the
        // selection holds (or touches) is a cut too.
        List<InlineTag> open = new List<InlineTag>();
        for (int t = 0; t < tags.Count; t++) {
            InlineTag tag = tags[t];
            if (!tag.Closing) { open.Add(tag); continue; }
            for (int s = open.Count - 1; s >= 0; s--) {
                if (open[s].Name != tag.Name) continue;
                InlineTag head = open[s];
                head.Matched = true;
                tag.Matched = true;
                if (TagInside(head, from, to) != TagInside(tag, from, to)) return true;
                open.RemoveRange(s, open.Count - s);
                break;
            }
        }
        for (int t = 0; t < tags.Count; t++) {
            if (!tags[t].Matched && tags[t].Start < to && tags[t].End > from) return true;
        }
        return false;
    }

    // Upper bound of delimiter runs / tags read in one line: a line past it is not guessed at (reads as cut).
    const int MaxInlineMarks = 2048;

    sealed class InlineRun {
        internal char Mark;
        internal int Start;
        internal int Length;
        internal int Rest;
        internal bool CanOpen;
        internal bool CanClose;
    }

    sealed class InlineTag {
        internal int Start;
        internal int End;
        internal string Name;
        internal bool Closing;
        internal bool Matched;
    }

    static bool IsMarkPunctuation(char c) {
        return Char.IsPunctuation(c) || Char.IsSymbol(c);
    }

    // A delimiter run with CommonMark's flanking rules (underscore also needs to be outside a word).
    static InlineRun NewRun(string line, char mark, int start, int length) {
        char before = start > 0 ? line[start - 1] : ' ';
        char after = start + length < line.Length ? line[start + length] : ' ';
        bool beforeSpace = Char.IsWhiteSpace(before);
        bool afterSpace = Char.IsWhiteSpace(after);
        bool beforePunct = IsMarkPunctuation(before);
        bool afterPunct = IsMarkPunctuation(after);
        bool left = !afterSpace && (!afterPunct || beforeSpace || beforePunct);
        bool right = !beforeSpace && (!beforePunct || afterSpace || afterPunct);
        InlineRun run = new InlineRun();
        run.Mark = mark;
        run.Start = start;
        run.Length = length;
        run.Rest = length;
        if (mark == '_') {
            run.CanOpen = left && (!right || beforePunct);
            run.CanClose = right && (!left || afterPunct);
        } else {
            run.CanOpen = left;
            run.CanClose = right;
        }
        return run;
    }

    // line[open] is "<" and line[gt] its ">": an opening or closing tag with a name that has a partner
    // (not void, not self-closing, not an autolink "<https://...>") is noted for pairing.
    static void ReadTag(string line, int open, int gt, List<InlineTag> tags) {
        bool closing = line[open + 1] == '/';
        int nameStart = closing ? open + 2 : open + 1;
        int nameEnd = nameStart;
        while (nameEnd < gt && Char.IsLetterOrDigit(line[nameEnd])) nameEnd++;
        if (nameEnd == nameStart) return;
        if (!closing && nameEnd < gt && line[nameEnd] == ':') return;
        if (line[gt - 1] == '/') return;
        string name = line.Substring(nameStart, nameEnd - nameStart).ToLowerInvariant();
        if (name == "br" || name == "hr" || name == "img") return;
        InlineTag tag = new InlineTag();
        tag.Start = open;
        tag.End = gt + 1;
        tag.Name = name;
        tag.Closing = closing;
        tags.Add(tag);
    }

    static bool TagInside(InlineTag tag, int from, int to) {
        return tag.Start >= from && tag.End <= to;
    }

    // How many characters of [at, at + length) the selection holds.
    static int Covered(int at, int length, int from, int to) {
        int low = Math.Max(at, from);
        int high = Math.Min(at + length, to);
        return high > low ? high - low : 0;
    }

    // A pair of `length` marker characters at openAt and closeAt is cut when the selection holds some of
    // them but not all of both ends.
    static bool PairCut(int openAt, int closeAt, int length, int from, int to) {
        int a = Covered(openAt, length, from, to);
        int b = Covered(closeAt, length, from, to);
        return (a > 0 || b > 0) && !(a == length && b == length);
    }

    // Line text and selection [from, to): true when the selection overlaps a link, an image or a
    // reference construct of the line ("[text](address)", "![alt](src)", "[text][ref]", "[^note]", a
    // "[ref]: address" definition) or an autolink ("<https://...>"), so a pasted address never nests a link
    // inside a link or inside an image. A bare "[text]" (no "(", "[" or ":" after it) is plain text here: a link
    // label escapes its brackets. Works on the text alone (the 원문 view has no drawn links to ask). A bracket
    // pair is looked for within 2048 characters.
    internal static bool TouchesLinkOrReference(string line, int from, int to) {
        if (String.IsNullOrEmpty(line) || to <= from) return false;
        int i = 0;
        while (i < line.Length) {
            char c = line[i];
            if (c == '\\') { i += 2; continue; }
            if (c == '<') {
                int gt = AutolinkEnd(line, i);
                if (gt >= 0) {
                    if (from <= gt && to > i) return true;
                    i = gt + 1;
                } else {
                    i++;
                }
                continue;
            }
            if (c != '[') { i++; continue; }
            int close = MatchClosing(line, i, '[', ']');
            if (close < 0) { i++; continue; }
            int end = close;
            bool construct = false;
            if (close + 1 < line.Length && line[close + 1] == '(') {
                construct = true;
                int paren = MatchClosing(line, close + 1, '(', ')');
                if (paren >= 0) end = paren;
            } else if (close + 1 < line.Length && line[close + 1] == '[') {
                construct = true;
                int label = MatchClosing(line, close + 1, '[', ']');
                if (label >= 0) end = label;
            } else if (i + 1 < line.Length && line[i + 1] == '^') {
                construct = true;
            } else if (close + 1 < line.Length && line[close + 1] == ':' && i <= 3 && line.Substring(0, i).Trim(' ').Length == 0) {
                construct = true;
            }
            if (!construct) { i++; continue; }
            int start = i > 0 && line[i - 1] == '!' ? i - 1 : i;
            if (from <= end && to > start) return true;
            i = end + 1;
        }
        return false;
    }

    // The index of the ">" of an autolink "<scheme:...>" that starts at line[open]; -1 when it is not one.
    static int AutolinkEnd(string line, int open) {
        int i = open + 1;
        if (i >= line.Length || !Char.IsLetter(line[i])) return -1;
        while (i < line.Length && (Char.IsLetterOrDigit(line[i]) || line[i] == '+' || line[i] == '.' || line[i] == '-')) i++;
        if (i >= line.Length || line[i] != ':' || i - open - 1 < 2) return -1;
        for (i++; i < line.Length; i++) {
            char c = line[i];
            if (c == '>') return i;
            if (Char.IsWhiteSpace(c) || c == '<') return -1;
        }
        return -1;
    }

    static int MatchClosing(string line, int open, char opener, char closer) {
        int depth = 0;
        int limit = Math.Min(line.Length, open + 2048);
        for (int i = open; i < limit; i++) {
            char c = line[i];
            if (c == '\\') { i++; continue; }
            if (c == opener) {
                depth++;
            } else if (c == closer) {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    // A link copy is a few hundred bytes: a bigger clipboard fragment is a page selection, never "only the
    // address", and is not read (the patterns below must not be fed a megabyte of malformed markup).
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
        string visible = System.Net.WebUtility.HtmlDecode(StripTags(fragment)).Trim();
        if (String.Equals(visible, wanted, StringComparison.Ordinal)) return true;
        try {
            // A match budget: lazy patterns over a fragment of many unclosed <a ...> tags are quadratic.
            System.Text.RegularExpressions.MatchCollection anchors = System.Text.RegularExpressions.Regex.Matches(fragment, "<a\\s[^>]*?href\\s*=\\s*[\"']([^\"']*)[\"'][^>]*>.*?</a\\s*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline, TimeSpan.FromMilliseconds(150));
            if (anchors.Count != 1) return false;
            string href = System.Net.WebUtility.HtmlDecode(anchors[0].Groups[1].Value).Trim();
            if (!String.Equals(href, wanted, StringComparison.Ordinal)) return false;
            // Nothing but markup and blanks around the anchor.
            string outside = fragment.Remove(anchors[0].Index, anchors[0].Length);
            outside = System.Net.WebUtility.HtmlDecode(StripTags(outside)).Trim();
            return outside.Length == 0;
        } catch (System.Text.RegularExpressions.RegexMatchTimeoutException) {
            return false;
        }
    }

    // The text without its <...> tags, in one pass: the same result as removing "<[^>]*>" matches (a "<"
    // with no ">" after it stays as text), without that pattern's quadratic scan over many unclosed "<".
    static string StripTags(string text) {
        StringBuilder builder = new StringBuilder(text.Length);
        int pos = 0;
        while (pos < text.Length) {
            int open = text.IndexOf('<', pos);
            if (open < 0) break;
            int close = text.IndexOf('>', open + 1);
            if (close < 0) break;
            builder.Append(text, pos, open - pos);
            pos = close + 1;
        }
        builder.Append(text, pos, text.Length - pos);
        return builder.ToString();
    }
}

public partial class MainWindow {
    // Both editors' text area (basic/live/source views edit the one source document) and TXT mode.
    bool LineEditAllowed() {
        return source != null && CodeMode && editing && !documentOperationBusy && source.Visibility == System.Windows.Visibility.Visible;
    }

    // Probe seam (like ShortcutModifiersProbe): the modifier state LineMoveKeys reads instead of the real keyboard.
    internal static System.Windows.Input.ModifierKeys? LineMoveModifiersProbe = null;

    // Alt+Up/Down move, Shift+Alt+Up/Down duplicate. A gesture that is ours is always handled, before
    // any IME or editing check (the vendor editor would otherwise start a box selection on
    // Shift+Alt+Up/Down, and a bare Alt+Up/Down would reach the window's Alt menu handling); while an IME
    // composition or commit is in flight, or editing is off, it then does nothing.
    void LineMoveKeys(object sender, System.Windows.Input.KeyEventArgs e) {
        if (e.Handled || source == null || !Object.ReferenceEquals(sender, source.TextArea)) return;
        System.Windows.Input.Key key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        System.Windows.Input.ModifierKeys modifiers = LineMoveModifiersProbe.HasValue ? LineMoveModifiersProbe.Value : System.Windows.Input.Keyboard.Modifiers;
        // 2.6.0 (user 11-28 "둘 다 빼"): AvalonEdit's default Ctrl+D DeleteLine was never documented and
        // means "select next match" in VS Code, so it does nothing here.
        if (key == System.Windows.Input.Key.D && modifiers == System.Windows.Input.ModifierKeys.Control) { e.Handled = true; return; }
        if (key != System.Windows.Input.Key.Up && key != System.Windows.Input.Key.Down) return;
        // Shift+Alt+Up/Down now duplicates lines (VS Code layout); keyboard box selection up/down moves
        // to Ctrl+Shift+Alt+Up/Down like VS Code. Left/Right box selection keeps its vendor keys.
        if (modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift | System.Windows.Input.ModifierKeys.Alt)) {
            e.Handled = true;
            if (LineMoveImeBusy()) return;
            // The vendor command exactly as its own Alt+Shift binding ran it: with rectangle selection
            // off (the basic view, MarkdownLivePreview.ApplyHideMarkersInteraction) it extends the
            // ordinary selection, like Alt+drag does there; no extra restriction is added here.
            System.Windows.Input.RoutedCommand box = key == System.Windows.Input.Key.Up ? (System.Windows.Input.RoutedCommand)ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine : ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine;
            if (box.CanExecute(null, source.TextArea)) box.Execute(null, source.TextArea);
            return;
        }
        bool move = modifiers == System.Windows.Input.ModifierKeys.Alt;
        bool copy = modifiers == (System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift);
        if (!move && !copy) return;
        // The gesture is ours even when editing is off or an IME is busy: it must not start the vendor
        // box selection or reach the Alt menu handling.
        e.Handled = true;
        bool up = key == System.Windows.Input.Key.Up;
        SourceEditor owner = source;
        if (owner.ImeComposing) return;
        if (owner.ImeBusy) {
            // A commit result is still on its way into the document: the move reads the selection only
            // after it landed (the same wait every toolbar command makes), or the syllable would drop onto
            // the wrong line.
            TextDocument document = owner.Document;
            owner.RunAfterComposition(delegate {
                if (!Object.ReferenceEquals(owner, source) || !Object.ReferenceEquals(document, source.Document)) return;
                RunLineMove(copy, up);
            });
            return;
        }
        RunLineMove(copy, up);
    }

    // True while an IME composition is open or its result has not reached the document yet.
    bool LineMoveImeBusy() {
        return source.ImeComposing || source.ImeBusy || source.ImeCompositionActive();
    }

    bool RunLineMove(bool duplicate, bool up) {
        if (!LineEditAllowed() || LineMoveImeBusy()) return false;
        TextDocument document = source.Document;
        int start = source.SelectionStart;
        int length = source.SelectionLength;
        bool markdown = LiveFormat;
        CommandResult result = duplicate
            ? LineMoveCommands.Duplicate(document, start, length, up, markdown)
            : LineMoveCommands.Move(document, start, length, up, markdown);
        if (result != null) ApplyCommandResult(result, start, length);
        return true;
    }
}
}
