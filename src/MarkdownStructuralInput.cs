using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal static class MarkdownStructuralInput {
    const int NeighbourLimit = 200;
    const int MaxListNumber = 999999999;
    const int FenceScanLimit = 400;

    sealed class LineSlots {
        internal MarkdownLivePreview.QuotePrefix Quote;
        internal int IndentEnd { get { return Quote.IndentEnd; } }
        internal int QuoteEnd { get { return Quote.BodyStart; } }
        internal int ListStart;
        internal int ListEnd;
        internal bool HasList;
        internal ListKind Kind;
        internal char BulletChar;
        internal char OrderedSeparator;
        internal int NumberLength;
        internal string RawNumber;
    }

    #region Shared helpers
    static bool Validate(TextDocument document, int start, int length) {
        if (document == null || start < 0 || length < 0) return false;
        int total = document.TextLength;
        return start <= total && length <= total - start;
    }

    static string LineText(TextDocument document, DocumentLine line) {
        return document.GetText(line.Offset, line.Length);
    }

    static List<DocumentLine> TouchedLines(TextDocument document, int start, int length) {
        List<DocumentLine> lines = new List<DocumentLine>();
        DocumentLine first = document.GetLineByOffset(start);
        DocumentLine last;
        if (length == 0) last = first;
        else last = document.GetLineByOffset(start + length - 1);
        DocumentLine current = first;
        while (current != null) {
            lines.Add(current);
            if (current == last) break;
            current = current.NextLine;
        }
        return lines;
    }

    static bool IsSpaceOrTab(char c) {
        return c == ' ' || c == '\t';
    }

    static LineSlots ParseSlots(string text) {
        LineSlots slots = new LineSlots();
        slots.Quote = MarkdownLivePreview.QuoteMarkers(text);
        MarkdownLivePreview.ListPrefix list;
        slots.HasList = MarkdownLivePreview.ReadList(text, slots.QuoteEnd, out list);
        slots.ListStart = list.Start;
        slots.ListEnd = slots.HasList ? list.Body : list.Start;
        if (slots.HasList) {
            slots.Kind = list.Ordered ? ListKind.Number : list.Task ? ListKind.Task : ListKind.Bullet;
            if (list.Ordered) {
                slots.OrderedSeparator = list.Delimiter;
                slots.RawNumber = list.RawNumber;
                slots.NumberLength = slots.RawNumber.Length;
            } else slots.BulletChar = text[list.Start];
        }
        return slots;
    }

    static int MapPosition(List<SourceEdit> edits, int position, bool includeInsertionAtPosition) {
        int delta = 0;
        for (int i = edits.Count - 1; i >= 0; i--) {
            SourceEdit edit = edits[i];
            if (edit.Offset + edit.Length <= position) {
                if (edit.Length > 0 || includeInsertionAtPosition || edit.Offset + edit.Length < position) {
                    delta += edit.Text.Length - edit.Length;
                }
            } else if (edit.Offset >= position) {
                break;
            } else {
                return edit.Offset + delta;
            }
        }
        return position + delta;
    }

    static void MapSelection(CommandResult result, int originalStart, int originalEnd) {
        result.SortEdits();
        bool caret = originalStart == originalEnd;
        int start = MapPosition(result.Edits, originalStart, true);
        int end = MapPosition(result.Edits, originalEnd, caret);
        if (end < start) end = start;
        result.SelectionStart = start;
        result.SelectionLength = end - start;
    }

    static bool IsFenceLine(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.ContainerBlockAt(document, line, MarkdownLivePreview.KeystrokeBlockScanLimit).IsFenceLine;
    }

#if PROBES
    internal static bool IsInsideFence(TextDocument document, DocumentLine line) {
        if (document == null || line == null) return false;
        MarkdownLivePreview.LineBlockInfo info = MarkdownLivePreview.ContainerBlockAt(document, line, MarkdownLivePreview.KeystrokeBlockScanLimit);
        return !info.StateKnown || info.InFence;
    }
#endif

    static bool IsVerbatim(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.IsVerbatimLine(document, line, MarkdownLivePreview.KeystrokeBlockScanLimit);
    }

    #endregion

    #region Enter
    static string ContinuationFor(string text, LineSlots slots, int column, bool verbatim, out int nextNumber) {
        if (verbatim) {
            nextNumber = 0;
            int indent = slots.IndentEnd;
            if (column < indent) return null;
            while (indent < column && indent < text.Length && IsSpaceOrTab(text[indent])) indent++;
            return text.Substring(0, indent);
        }
        return ContinuationForText(text, slots, column, out nextNumber);
    }

    static string ContinuationForText(string text, LineSlots slots, int column, out int nextNumber) {
        nextNumber = 0;
        bool quoted = slots.QuoteEnd > slots.IndentEnd;
        if (column == 0 && (slots.HasList || quoted)) return null;
        if (slots.HasList) {
            int markerEnd = slots.ListEnd;
            if (column < markerEnd) {
                if (quoted && column >= slots.QuoteEnd) return text.Substring(0, slots.QuoteEnd);
                return null;
            }
            return ListContinuation(text, slots, out nextNumber);
        }
        if (quoted) {
            if (column >= slots.QuoteEnd) return text.Substring(0, slots.QuoteEnd);
            return null;
        }
        return null;
    }

    static string ListContinuation(string text, LineSlots slots, out int nextNumber) {
        nextNumber = 0;
        string head = text.Substring(0, slots.ListStart);
        if (slots.Kind == ListKind.Task) return head + slots.BulletChar.ToString() + " [ ] ";
        if (slots.Kind == ListKind.Number) {
            int current = ListNumber(text, slots);
            nextNumber = NextListNumber(current);
            return OrderedListPrefix(head, nextNumber, slots.OrderedSeparator);
        }
        return head + slots.BulletChar.ToString() + " ";
    }

    internal static int NextListNumber(int current) {
        return Math.Min(current + 1, MaxListNumber);
    }

    internal static string OrderedListPrefix(string head, int number, char separator) {
        return head + number.ToString(CultureInfo.InvariantCulture) + separator.ToString() + " ";
    }

    internal static string PasteContinuationPrefix(string text, int column, out int nextNumber) {
        return ContinuationForText(text, ParseSlots(text), column, out nextNumber);
    }

    struct PastedLine {
        internal string Text;
        internal int InsertedStart;
        internal int InsertedEnd;
        internal bool InVerbatim;
        internal bool IsVerbatimOpener;
        internal bool IsOwnedVerbatimOpener;
    }

    static void SplitLinesWithBreaks(string text, out string[] lines, out string[] breaks) {
        var lineList = new List<string>();
        var breakList = new List<string>();
        int at = 0;
        while (at < text.Length) {
            int end = at;
            while (end < text.Length && text[end] != '\r' && text[end] != '\n') end++;
            lineList.Add(text.Substring(at, end - at));
            int breakStart = end;
            if (end < text.Length && text[end] == '\r') end++;
            if (end < text.Length && text[end] == '\n') end++;
            breakList.Add(text.Substring(breakStart, end - breakStart));
            at = end;
        }
        lines = lineList.ToArray();
        breaks = breakList.ToArray();
    }

    static List<PastedLine> CollectPastedLines(TextDocument document, DocumentLine first, DocumentLine anchor, SourceEdit edit, int end,
        int quoteDepth, int headIndent, out bool unclosedVerbatim) {
        var lines = new List<PastedLine>();
        var rawTexts = new List<string>();
        string text = edit.Text;
        int at = 0;
        string leading = edit.Offset > first.Offset ? document.GetText(first.Offset, edit.Offset - first.Offset) : string.Empty;
        string trailing = document.GetText(end, anchor.EndOffset - end);
        while (true) {
            int segEnd = at;
            while (segEnd < text.Length && text[segEnd] != '\r' && text[segEnd] != '\n') segEnd++;
            bool isLast = segEnd >= text.Length;
            string line = text.Substring(at, segEnd - at);
            int insertedStart = 0;
            if (lines.Count == 0 && leading.Length > 0) {
                insertedStart = leading.Length;
                line = leading + line;
            }
            int insertedEnd = line.Length;
            if (isLast && trailing.Length > 0) line = line + trailing;
            lines.Add(new PastedLine { Text = line, InsertedStart = insertedStart, InsertedEnd = insertedEnd });
            rawTexts.Add(line);
            if (isLast) break;
            at = segEnd + 1;
            if (text[segEnd] == '\r' && at < text.Length && text[at] == '\n') at++;
        }
        string[] fullLines = rawTexts.ToArray();
        var firstBlock = MarkdownLivePreview.BlockAt(document, first, false, MarkdownLivePreview.CommandBlockScanLimit);
        if (!firstBlock.StateKnown) { unclosedVerbatim = true; return lines; }
        var state = firstBlock.Before;
        for (int i = 0; i < fullLines.Length; i++) {
            PastedLine entry = lines[i];
            bool wasOpen = MarkdownLivePreview.IsVerbatimOpen(state);
            bool openedVerbatim;
            state = MarkdownLivePreview.StepPastedBlock(fullLines, i, null, -1, state, out openedVerbatim, document, anchor.NextLine, first.LineNumber);
            if (wasOpen) {
                entry.InVerbatim = true;
            } else if (openedVerbatim) {
                entry.IsVerbatimOpener = true;
                entry.IsOwnedVerbatimOpener = quoteDepth == 0 && MarkdownLivePreview.HasListAtIndent(state.List, headIndent);
            }
            lines[i] = entry;
        }
        unclosedVerbatim = MarkdownLivePreview.IsVerbatimOpen(state);
        return lines;
    }

    internal static void RenumberAfterPaste(TextDocument document, CommandResult result, string prefix, int deleteAt = -1, int deleteEnd = -1, bool includeAnchor = false) {
        if (result.Edits.Count != 1) return;
        SourceEdit edit = result.Edits[0], pastedEdit = edit;
        int pastedCaret = result.SelectionStart;
        if (includeAnchor) {
            bool unknown;
            edit = NumberInsertedListRun(document, edit, prefix, out unknown);
            if (unknown) return;
            result.Edits[0] = edit;
            result.SelectionStart += edit.Text.Length - pastedEdit.Text.Length;
        }
        int end = edit.Offset + edit.Length;
        DocumentLine anchor = document.GetLineByOffset(end);
        if (end > anchor.EndOffset) return;
        DocumentLine first = document.GetLineByOffset(edit.Offset);
        LineSlots prefixSlots = ParseSlots(prefix);
        int prefixLength = prefixSlots.ListStart;
        string head = prefix.Substring(0, prefixLength);
        bool unclosedVerbatim;
        List<PastedLine> pastedLines = CollectPastedLines(document, first, anchor, edit, end,
            prefixSlots.Quote.Depth, IndentColumns(head, 0, head.Length), out unclosedVerbatim);
        if (unclosedVerbatim) return;
        bool removedOrderedItem = PasteRemovesOrderedItem(document, head, prefixSlots, deleteAt, deleteEnd);
        string blankHead = head.TrimEnd(' ', '\t');
        int shallowestChild = int.MaxValue;
        string original = LineText(document, anchor);
        LineSlots originalSlots = ParseSlots(original);
        bool originalAtLevel = originalSlots.HasList && originalSlots.Kind == ListKind.Number && SameListKind(prefixSlots, originalSlots) &&
            ListIndentDelta(original.Substring(0, originalSlots.ListStart), head) == 0;
        int originalWidth = originalAtLevel ? MarkerContentWidth(original, originalSlots) : 0;
        for (int i = pastedLines.Count - 1; i >= 0; i--) {
            PastedLine pasted = pastedLines[i];
            if (pasted.InVerbatim) continue;
            if (pasted.IsVerbatimOpener) {
                if (!pasted.IsOwnedVerbatimOpener) return;
                continue;
            }
            string line = pasted.Text;
            int insertedStart = pasted.InsertedStart;
            int insertedEnd = pasted.InsertedEnd;
            if (!IsListBlankLine(line, prefixSlots.Quote.Depth) && (blankHead.Length == 0 || line.TrimEnd(' ', '\t') != blankHead)) {
                LineSlots slots = ParseSlots(line);
                int indentEnd, indent;
                if (!ListChildIndentEnd(line, head, slots, out indentEnd, out indent)) return;
                if (indentEnd < line.Length) {
                    if (indent == 0) {
                        if (!slots.HasList || slots.Kind != ListKind.Number || !SameListKind(prefixSlots, slots) ||
                            shallowestChild < MarkerContentWidth(line, slots)) return;
                        bool touched = PasteTouchesOrderedMarker(slots, insertedStart, insertedEnd, removedOrderedItem);
                        if (!touched) {
                            if (!includeAnchor || edit.Length != 0 || edit.Offset != anchor.Offset || i == 0) return;
                        } else {
                            int delta = originalWidth == 0 ? 0 : MarkerContentWidth(line, slots) - originalWidth;
                            if (includeAnchor && edit.Length == 0 && edit.Offset == anchor.Offset && originalAtLevel) {
                                if (!RenumberIncludingAnchor(document, result, anchor, head, ListNumber(line, slots) + 1, slots.OrderedSeparator)) {
                                    result.Edits[0] = pastedEdit;
                                    result.SelectionStart = pastedCaret;
                                    return;
                                }
                            } else RenumberAfter(document, result, anchor, head, ListNumber(line, slots) + 1, originalWidth, delta, slots.OrderedSeparator, true);
                            result.SortEdits();
                            return;
                        }
                    } else shallowestChild = Math.Min(shallowestChild, indent);
                }
            }
        }
    }

    static SourceEdit NumberInsertedListRun(TextDocument document, SourceEdit edit, string prefix, out bool unknown) {
        unknown = false;
        if (edit.Length != 0 || String.IsNullOrEmpty(edit.Text)) return edit;
        DocumentLine anchor = document.GetLineByOffset(edit.Offset);
        if (edit.Offset != anchor.Offset || (edit.Text[edit.Text.Length - 1] != '\r' && edit.Text[edit.Text.Length - 1] != '\n')) return edit;
        string original = LineText(document, anchor);
        LineSlots target = ParseSlots(original), prefixSlots = ParseSlots(prefix);
        var anchorBlock = MarkdownLivePreview.BlockAt(document, anchor, false, MarkdownLivePreview.CommandBlockScanLimit);
        if (!anchorBlock.StateKnown) { unknown = true; return edit; }
        if (!target.HasList || target.Kind != ListKind.Number || !SameListKind(prefixSlots, target) ||
            IsListRunBoundary(anchorBlock)) return edit;
        string head = original.Substring(0, target.ListStart);
        if (ListIndentDelta(prefix.Substring(0, prefixSlots.ListStart), head) != 0) return edit;
        int remaining = MarkdownLivePreview.CommandBlockScanLimit + 1;
        bool complete;
        var previous = new List<DocumentLine>();
        ScanListRun(document, anchor, true, Math.Max(1, anchor.LineNumber - MarkdownLivePreview.CommandBlockScanLimit), head, null, previous, ref remaining, out complete, target.OrderedSeparator,
            0, true, 0, 0, 0, MarkdownLivePreview.CommandBlockScanLimit, 1);
        if (previous.Count == 0) { unknown = !complete; return edit; }
        string previousText = LineText(document, previous[0]);
        int expected = ListNumber(previousText, ParseSlots(previousText)) + 1;
        string[] rawLines, rawBreaks;
        SplitLinesWithBreaks(edit.Text, out rawLines, out rawBreaks);
        var built = new StringBuilder(edit.Text.Length);
        int childWidth = 0, childDelta = 0, items = 0;
        int headIndent = IndentColumns(head, 0, head.Length);
        bool renumberStopped = false;
        var state = anchorBlock.Before;
        for (int i = 0; i < rawLines.Length; i++) {
            string line = rawLines[i];
            int lineStart = built.Length;
            bool unusedOpened;
            if (MarkdownLivePreview.IsVerbatimOpen(state)) {
                built.Append(line);
                state = MarkdownLivePreview.StepPastedBlock(rawLines, i, line, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
            } else if (renumberStopped) {
                built.Append(line);
                state = MarkdownLivePreview.StepPastedBlock(rawLines, i, line, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
            } else if (IsListBlankLine(line, target.Quote.Depth)) {
                built.Append(line);
                state = MarkdownLivePreview.StepPastedBlock(rawLines, i, line, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
            } else {
                bool openedVerbatim;
                var nextState = MarkdownLivePreview.StepPastedBlock(rawLines, i, line, -1, state, out openedVerbatim, document, anchor, anchor.LineNumber);
                if (openedVerbatim) {
                    bool owned = target.Quote.Depth == 0 && items > 0 && MarkdownLivePreview.HasListAtIndent(nextState.List, headIndent);
                    if (!owned) return edit;
                    built.Append(line);
                    state = nextState;
                } else {
                    LineSlots slots = ParseSlots(line);
                    int indentEnd, indent;
                    if (!ListChildIndentEnd(line, head, slots, out indentEnd, out indent)) return edit;
                    if (indent == 0) {
                        if (!slots.HasList || slots.Kind != ListKind.Number || !SameListKind(target, slots) || expected >= MaxListNumber) return edit;
                        string digits = expected.ToString(CultureInfo.InvariantCulture);
                        childWidth = MarkerContentWidth(line, slots);
                        childDelta = digits.Length - slots.NumberLength;
                        built.Append(line, 0, slots.ListStart).Append(digits).Append(line, slots.ListStart + slots.NumberLength, line.Length - slots.ListStart - slots.NumberLength);
                        expected++;
                        items++;
                        string emitted = built.ToString(lineStart, built.Length - lineStart);
                        state = MarkdownLivePreview.StepPastedBlock(rawLines, i, emitted, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
                        if (childDelta < 0 && InsertedChildrenCross(rawLines, i + 1, head, target.Quote.Depth, headIndent, childWidth, childDelta, state, document, anchor)) childDelta = 0;
                    } else {
                        if (items == 0 || indent < childWidth) return edit;
                        if (childDelta > 0 && ChildShiftCrosses(line, indentEnd < slots.QuoteEnd ? 0 : ListIndentOrigin(slots), indentEnd, childDelta)) {
                            childDelta = 0;
                            renumberStopped = true;
                        }
                        built.Append(ShiftIndent(line.Substring(0, indentEnd), childDelta)).Append(line.Substring(indentEnd));
                        string emitted = built.ToString(lineStart, built.Length - lineStart);
                        state = MarkdownLivePreview.StepPastedBlock(rawLines, i, emitted, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
                    }
                }
            }
            built.Append(rawBreaks[i]);
        }
        return items == 0 || MarkdownLivePreview.IsVerbatimOpen(state) ? edit : new SourceEdit(edit.Offset, edit.Length, built.ToString());
    }

    static bool InsertedChildrenCross(string[] rawLines, int startIndex, string head, int quoteDepth, int headIndent, int childWidth, int childDelta,
        MarkdownLivePreview.BlockState state, TextDocument document, DocumentLine anchor) {
        if (childDelta >= 0) return false;
        for (int i = startIndex; i < rawLines.Length; i++) {
            string line = rawLines[i];
            bool unusedOpened;
            if (MarkdownLivePreview.IsVerbatimOpen(state)) {
                state = MarkdownLivePreview.StepPastedBlock(rawLines, i, line, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
                continue;
            }
            if (IsListBlankLine(line, quoteDepth)) {
                state = MarkdownLivePreview.StepPastedBlock(rawLines, i, line, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
                continue;
            }
            bool openedVerbatim;
            var nextState = MarkdownLivePreview.StepPastedBlock(rawLines, i, line, -1, state, out openedVerbatim, document, anchor, anchor.LineNumber);
            if (openedVerbatim) {
                if (!(quoteDepth == 0 && MarkdownLivePreview.HasListAtIndent(nextState.List, headIndent))) return false;
                state = nextState;
                continue;
            }
            LineSlots slots = ParseSlots(line);
            int indentEnd, indent;
            if (!ListChildIndentEnd(line, head, slots, out indentEnd, out indent)) return false;
            if (indent < childWidth) return false;
            int origin = indentEnd < slots.QuoteEnd ? 0 : ListIndentOrigin(slots);
            if (ChildShiftCrosses(line, origin, indentEnd, childDelta)) return true;
            string shifted = ShiftIndent(line.Substring(0, indentEnd), childDelta) + line.Substring(indentEnd);
            state = MarkdownLivePreview.StepPastedBlock(rawLines, i, shifted, -1, state, out unusedOpened, document, anchor, anchor.LineNumber);
        }
        return false;
    }

    static bool PasteRemovesOrderedItem(TextDocument document, string head, LineSlots prefixSlots, int deleteAt, int deleteEnd) {
        if (deleteAt < 0 || deleteEnd <= deleteAt) return false;
        DocumentLine first = document.GetLineByOffset(deleteAt);
        int remaining = MarkdownLivePreview.CommandBlockScanLimit;
        for (DocumentLine line = first.NextLine; line != null && line.Offset <= deleteEnd && remaining-- > 0; line = line.NextLine) {
            if (deleteAt > line.PreviousLine.EndOffset) continue;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            if (IsListBlankLine(text, slots, prefixSlots.Quote.Depth)) continue;
            int indentEnd, indent;
            if (!ListChildIndentEnd(text, head, slots, out indentEnd, out indent)) break;
            if (indent != 0) continue;
            if (MarkdownLivePreview.IsVerbatimLine(document, line, MarkdownLivePreview.CommandBlockScanLimit)) break;
            if (!slots.HasList || !SameListKind(prefixSlots, slots)) continue;
            return true;
        }
        return false;
    }

    static bool IsListBlankLine(string text, LineSlots slots, int quoteDepth) {
        return slots.Quote.Depth == quoteDepth && IsBlankText(text.Substring(slots.QuoteEnd));
    }

    static bool IsListBlankLine(string text, int quoteDepth) {
        if (quoteDepth == 0) return IsBlankText(text);
        return IsListBlankLine(text, ParseSlots(text), quoteDepth);
    }

    static bool PasteTouchesOrderedMarker(LineSlots slots, int insertedStart, int insertedEnd, bool removedOrderedItem) {
        int markerEnd = slots.ListStart + slots.NumberLength + 1;
        return (removedOrderedItem && markerEnd <= insertedStart) ||
            (insertedStart < insertedEnd && slots.ListStart < insertedEnd && markerEnd > insertedStart);
    }

    internal static int MarkerRunEdge(string text, int column) {
        return MarkerRunEdge(text, column, false);
    }
    internal static int MarkerRunEdge(string text, int column, bool singleMarkerEdge) {
        if (text == null || column <= 0 || column >= text.Length) return column;
        char c = text[column];
        int start, end;
        if (IsMarkerChar(c)) {
            start = column;
            while (start > 0 && text[start - 1] == c) start--;
            end = column;
            while (end < text.Length && text[end] == c) end++;
        } else {
            char before = text[column - 1];
            if (!IsMarkerChar(before)) return column;
            start = column;
            while (start > 0 && text[start - 1] == before) start--;
            if (singleMarkerEdge && char.IsWhiteSpace(text[column]) && !HasContentBefore(text, start))
                return start;
            return column;
        }
        if (end - start < 2) return column;
        if (column <= start || column >= end) return column;
        char after = end < text.Length ? text[end] : '\0';
        bool contentAfter = end < text.Length && !char.IsWhiteSpace(after);
        if (HasContentBefore(text, start)) return end;
        if (contentAfter) return start;
        return column - start <= end - column ? start : end;
    }
    static bool IsMarkerChar(char c) {
        return c == '*' || c == '~' || c == '`' || c == '_';
    }
    static bool HasContentBefore(string text, int start) {
        if (start <= 0) return false;
        char before = text[start - 1];
        return char.IsLetterOrDigit(before) || before == ')' || before == ']' || before == '}' || before == '!' || before == '?';
    }

    internal static CommandResult Enter(TextDocument document, int selectionStart, int selectionLength) {
        return Enter(document, selectionStart, selectionLength, true);
    }

    internal static CommandResult Enter(TextDocument document, int selectionStart, int selectionLength, bool endEmptyItem) {
        return Enter(document, selectionStart, selectionLength, endEmptyItem, true);
    }

    internal static CommandResult Enter(TextDocument document, int selectionStart, int selectionLength, bool endEmptyItem, bool markerEdge, string selectedNewline = NewlineConverter.DefaultNewline, int tailOffset = -1) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        bool selected = selectionLength > 0;
        int selectionEnd = selectionStart + selectionLength;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        DocumentLine remainder = selected ? document.GetLineByOffset(selectionEnd) : line;
        var remainderBlock = MarkdownLivePreview.StructuralBlockAt(document, remainder);
        if (remainder != line && !remainderBlock.StateKnown)
            return KeepSelection(selectionStart, selectionLength);
        var block = remainder == line ? remainderBlock : MarkdownLivePreview.StructuralBlockAt(document, line);
        if (!block.StateKnown) return KeepSelection(selectionStart, selectionLength);
        string text = LineText(document, line);
        LineSlots slots = ParseSlots(text);
        bool verbatim = block.IsVerbatim;
        int column = selectionStart - line.Offset;
        bool moved = false;
        if (markerEdge && !selected && !verbatim) {
            int edge = MarkerRunEdge(text, column);
            if (edge != column) { column = edge; selectionStart = line.Offset + edge; moved = true; }
        }
        int contentStart = slots.HasList ? slots.ListEnd : slots.QuoteEnd;
        if (endEmptyItem && !selected && slots.HasList && slots.QuoteEnd > slots.IndentEnd && slots.ListStart > slots.QuoteEnd
            && column >= slots.ListEnd && IsBlankText(text.Substring(slots.ListEnd)) && !verbatim) {
            CommandResult nested = ExitEmptyListItem(document, line, text, slots, selectionStart);
            if (nested != null) return nested;
        }
        if (endEmptyItem && !selected && slots.QuoteEnd > slots.IndentEnd && column >= contentStart && !verbatim) {
            CommandResult exit = ExitEmptyQuote(document, line, text, slots);
            if (exit != null) return exit;
        }
        if (endEmptyItem && !selected && slots.HasList && slots.QuoteEnd == slots.IndentEnd
            && column >= slots.ListEnd && IsBlankText(text.Substring(slots.ListEnd))
            && !verbatim) {
            CommandResult emptyItem = ExitEmptyListItem(document, line, text, slots, selectionStart);
            if (emptyItem != null) return emptyItem;
        }
        int nextNumber;
        string continuation = ContinuationFor(text, slots, column, verbatim, out nextNumber);
        if (continuation == null && !selected) {
            if (!moved) return null;
            string edgeNewline = NewlineConverter.ForLine(document, line, selectedNewline);
            CommandResult edgeResult = new CommandResult();
            edgeResult.Add(selectionStart, 0, edgeNewline);
            edgeResult.SelectionStart = selectionStart + edgeNewline.Length;
            edgeResult.SelectionLength = 0;
            return edgeResult;
        }

        string newline = NewlineConverter.ForLine(document, line, selectedNewline);
        if (remainder != line && continuation != null && !verbatim && !remainderBlock.IsVerbatim) {
            string next = LineText(document, remainder);
            LineSlots nextSlots = ParseSlots(next);
            int marker = nextSlots.HasList ? nextSlots.ListStart : nextSlots.QuoteEnd > nextSlots.IndentEnd ? nextSlots.IndentEnd : -1;
            if (selectionEnd - remainder.Offset <= marker)
                return EnterBeforeMarker(document, selectionStart, selectionEnd, newline, remainder, next, nextSlots,
                    text.Substring(0, slots.ListStart), nextNumber, slots.OrderedSeparator);
        }
        string inserted = newline + (continuation == null ? string.Empty : continuation);
        CommandResult result = new CommandResult();
        if (selected) result.Add(selectionStart, selectionLength, inserted);
        else result.Add(selectionStart, 0, inserted);

        if (nextNumber > 0) {
            string prefix = text.Substring(0, slots.ListStart);
            string tail = remainder == line ? text : LineText(document, remainder);
            LineSlots tailSlots = remainder == line ? slots : ParseSlots(tail);
            int width = 0, delta = 0;
            if (tailSlots.HasList && tailSlots.Kind == ListKind.Number &&
                ListIndentDelta(tail.Substring(0, tailSlots.ListStart), prefix) == 0) {
                width = MarkerContentWidth(tail, tailSlots);
                int splitAt = selected ? selectionEnd : selectionStart;
                if (!selected && tailOffset > splitAt && tailOffset <= remainder.EndOffset) splitAt = tailOffset;
                int split = splitAt - remainder.Offset;
                int newWidth = continuation.Length - prefix.Length;
                while (split < tail.Length && IsSpaceOrTab(tail[split])) newWidth += tail[split++] == '\t' ? 4 : 1;
                delta = newWidth - width;
            }
            RenumberAfter(document, result, remainder, prefix, nextNumber + 1, width, delta, slots.OrderedSeparator);
        }

        result.SortEdits();
        result.SelectionStart = selectionStart + inserted.Length;
        result.SelectionLength = 0;
        return result;
    }

    static CommandResult EnterBeforeMarker(TextDocument document, int start, int end, string newline, DocumentLine line, string text, LineSlots slots,
        string prefix, int number, char separator) {
        var result = new CommandResult();
        result.Add(start, end - start, newline + text.Substring(0, end - line.Offset));
        int indent = number > 0 && slots.HasList ? ListIndentDelta(text.Substring(0, slots.ListStart), prefix) : -1;
        if (indent >= 0) {
            int count = result.Edits.Count;
            if (indent > 0) RenumberAfter(document, result, line, prefix, number, 0, 0, separator);
            else if (slots.Kind == ListKind.Number && slots.OrderedSeparator == separator
                && !RenumberIncludingAnchor(document, result, line, prefix, number, separator))
                result.Edits.RemoveRange(count, result.Edits.Count - count);
        }
        int content = slots.HasList ? slots.ListEnd : slots.QuoteEnd;
        result.SelectionStart = start + newline.Length + content;
        foreach (SourceEdit edit in result.Edits)
            if (edit.Offset >= end && edit.Offset < line.Offset + content) result.SelectionStart += edit.Text.Length - edit.Length;
        result.SortEdits();
        return result;
    }

    static void RenumberAfterExit(TextDocument document, CommandResult result, DocumentLine line, string text, LineSlots slots) {
        if (!slots.HasList || slots.Kind != ListKind.Number) return;
        int number = ListNumber(text, slots);
        if (number < 1) return;
        RenumberAfter(document, result, line, text.Substring(0, slots.ListStart), number, 0, 0, slots.OrderedSeparator);
    }

    static CommandResult ExitEmptyQuote(TextDocument document, DocumentLine line, string text, LineSlots slots) {
        int from;
        if (slots.HasList) {
            if (!IsBlankText(text.Substring(slots.ListEnd))) return null;
            from = slots.ListStart;
        } else {
            if (!IsBlankText(text.Substring(slots.QuoteEnd))) return null;
            int levelStart;
            int levelEnd;
            if (!FindQuoteLevelEnd(slots, slots.QuoteEnd, out levelStart, out levelEnd)) return null;
            from = levelStart;
        }
        CommandResult result = new CommandResult();
        result.Add(line.Offset + from, text.Length - from, string.Empty);
        result.SelectionStart = line.Offset + from;
        result.SelectionLength = 0;
        if (slots.HasList) RenumberAfterExit(document, result, line, text, slots);
        result.SortEdits();
        return result;
    }

    static CommandResult ExitEmptyListItem(TextDocument document, DocumentLine line, string text, LineSlots slots, int caret) {
        CommandResult result = new CommandResult();
        if (slots.ListStart > ListIndentOrigin(slots)) {
            string prefix = AddTabIndentEdit(document, result, line, text, slots, true, null);
            if (slots.Kind == ListKind.Number && prefix != null) {
                var moved = new Dictionary<int, ListMove>();
                moved.Add(line.LineNumber, new ListMove { Prefix = prefix, EditIndex = result.Edits.Count - 1 });
                RenumberTabRuns(document, result, new List<DocumentLine> { line }, moved);
            }
            MapSelection(result, caret, caret);
            return result;
        }
        result.Add(line.Offset, text.Length, string.Empty);
        result.SelectionStart = line.Offset;
        result.SelectionLength = 0;
        RenumberAfterExit(document, result, line, text, slots);
        result.SortEdits();
        return result;
    }

    #endregion

    #region Autoformat
    internal static CommandResult AutoFormatListMarker(TextDocument document, int selectionStart, int selectionLength) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (selectionLength != 0) return null;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        int column = selectionStart - line.Offset;
        if (column < 1 || column > 10) return null;
        char first = document.GetCharAt(line.Offset);
        if (first != '*' && first != '+' && (first < '0' || first > '9')) return null;

        int replaced;
        string canonical;
        if (column == 1) {
            if (first != '*' && first != '+') return null;
            canonical = "-";
            replaced = 1;
        } else {
            MarkdownLivePreview.ListPrefix list;
            if (!MarkdownLivePreview.ReadList(document.GetText(line.Offset, column) + " ", out list)
                || !list.Ordered || list.Delimiter != '.' || list.MarkerEnd != column) return null;
            string raw = list.RawNumber;
            int value = int.Parse(raw, NumberStyles.None, CultureInfo.InvariantCulture);
            if (value < 1) return null;
            canonical = value.ToString(CultureInfo.InvariantCulture);
            if (canonical == raw) return null;
            replaced = raw.Length;
        }
        if (IsVerbatim(document, line)) return null;
        if (TableAtCaret(document, selectionStart)) return null;
        if (first == '*' && line.Length > column && line.Length <= MarkdownLivePreview.ParseLimit &&
            MarkdownLivePreview.RawInlineTokens(LineText(document, line), false).Exists(
                token => token.Start == 0 && (token.Kind == MarkdownLivePreview.InlineTokenKind.Emphasis ||
                    token.Kind == MarkdownLivePreview.InlineTokenKind.Strong))) return null;

        CommandResult result = new CommandResult();
        result.Add(line.Offset, replaced, canonical);
        result.Add(selectionStart, 0, " ");
        result.SelectionStart = selectionStart + 1 + canonical.Length - replaced;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region Tab
    static int IndentRemoveLength(string text, int indentEnd) {
        if (indentEnd <= 0) return 0;
        if (text[0] == '\t') return 1;
        int spaces = 0;
        while (spaces < indentEnd && spaces < 2 && text[spaces] == ' ') spaces++;
        return spaces;
    }

    const int NeighbourScan = 64;
    static string TabIndentUnit(TextDocument document, DocumentLine line, string text, LineSlots slots, Dictionary<int, string> units, Dictionary<int, int> owners) {
        string unit = ScanTabIndentUnit(document, line, text, slots, units, owners);
        units[line.LineNumber] = unit;
        return unit;
    }
    static int ListIndentOrigin(LineSlots slots) {
        return slots.QuoteEnd > slots.IndentEnd ? slots.QuoteEnd : 0;
    }
    static char ListMarker(LineSlots slots) { return slots.Kind == ListKind.Number ? slots.OrderedSeparator : slots.BulletChar; }
    static bool SameTabIndentContainer(string text, LineSlots own, int origin, string other, LineSlots slots, bool anyKind) {
        return slots.HasList && origin == ListIndentOrigin(slots)
            && (origin == 0 || string.CompareOrdinal(text, 0, other, 0, origin) == 0)
            && (anyKind || IndentColumns(text, origin, own.ListStart) != IndentColumns(other, origin, slots.ListStart)
                || MarkdownLivePreview.SameListKind(own.Kind == ListKind.Number, false, ListMarker(own),
                    slots.Kind == ListKind.Number, false, ListMarker(slots)));
    }
    static bool SameListKind(LineSlots left, LineSlots right) {
        return MarkdownLivePreview.SameListKind(left.Kind == ListKind.Number, left.Kind == ListKind.Task, ListMarker(left),
            right.Kind == ListKind.Number, right.Kind == ListKind.Task, ListMarker(right));
    }
    enum TabStep { Stop, Skip, Use }
    static int TabNeighbourQuote(TextDocument document, DocumentLine line) {
        MarkdownLivePreview.ListState own = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.KeystrokeBlockScanLimit).After.List;
        return own == null ? -1 : own.QuoteDepth;
    }
    static TabStep TabNeighbour(TextDocument document, DocumentLine previous, string text, LineSlots slots, int origin, int quote, bool anyKind,
        ref int owner, out string other, out LineSlots slot) {
        other = LineText(document, previous);
        slot = null;
        if (other.Trim().Length == 0) return TabStep.Skip;
        MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, previous, false, MarkdownLivePreview.KeystrokeBlockScanLimit);
        if (IsListRunBoundary(block) || block.IsThematicBreak) return TabStep.Stop;
        slot = ParseSlots(other);
        MarkdownLivePreview.ListState list = block.After.List;
        if (!slot.HasList) {
            if (list == null || list.QuoteDepth != quote || MarkdownLivePreview.IsHeadingLine(other)) return TabStep.Stop;
            owner = owner < 0 ? list.Indent : Math.Min(owner, list.Indent);
            return TabStep.Skip;
        }
        if (owner >= 0) {
            if (list != null && list.QuoteDepth == quote && list.Indent > owner) return TabStep.Skip;
            owner = -1;
        }
        return SameTabIndentContainer(text, slots, origin, other, slot, anyKind) ? TabStep.Use : TabStep.Stop;
    }
    static string ScanTabIndentUnit(TextDocument document, DocumentLine line, string text, LineSlots slots, Dictionary<int, string> units, Dictionary<int, int> owners) {
        int origin = ListIndentOrigin(slots);
        string unit = slots.ListStart > origin && text[origin] == '\t' ? "\t" : "  ";
        int indent = IndentColumns(text, origin, slots.ListStart);
        int childIndent = -1;
        int quote = TabNeighbourQuote(document, line), owner = -1;
        DocumentLine previous = line.PreviousLine;
        for (int i = 0; previous != null && i < NeighbourScan; i++, previous = previous.PreviousLine) {
            string other;
            LineSlots slot;
            TabStep step0 = TabNeighbour(document, previous, text, slots, origin, quote, true, ref owner, out other, out slot);
            if (step0 == TabStep.Stop) break;
            if (step0 == TabStep.Skip) continue;
            int otherIndent = IndentColumns(other, origin, slot.ListStart);
            string moved;
            if (otherIndent < indent) {
                if (owners != null && units.TryGetValue(previous.LineNumber, out moved)
                    && indent >= otherIndent + MarkerContentWidth(other, slot)) {
                    owners[line.LineNumber] = previous.LineNumber;
                    return moved == "\t" && unit != "\t" ? "    " : moved;
                }
                break;
            }
            if (otherIndent > indent) {
                if (!units.ContainsKey(previous.LineNumber) && (childIndent < 0 || otherIndent < childIndent)) childIndent = otherIndent;
                continue;
            }
            if (units.TryGetValue(previous.LineNumber, out moved)) {
                ShareTabOwner(owners, previous, line);
                return moved;
            }
            int width = Math.Max(2, MarkerContentWidth(other, slot));
            int step = childIndent - indent;
            if (step < width || step > 8) step = width;
            return unit == "\t" && step <= 4 ? unit : new string(' ', step);
        }
        return unit;
    }
    static void ShareTabOwner(Dictionary<int, int> owners, DocumentLine sibling, DocumentLine line) {
        int shared;
        if (owners != null && owners.TryGetValue(sibling.LineNumber, out shared)) owners[line.LineNumber] = shared;
    }
    static int MovedLiftLength(DocumentLine previous, string other, LineSlots slot, string text, int origin, int end, Dictionary<int, ListMove> moved) {
        ListMove move;
        if (moved == null || !moved.TryGetValue(previous.LineNumber, out move)) return 0;
        int lift = IndentColumns(other, 0, slot.ListStart) - IndentColumns(move.Prefix, 0, move.Prefix.Length);
        return lift > 0 ? RemoveColumnsLength(text, origin, end, lift) : 0;
    }
    static int TabRemoveLength(TextDocument document, DocumentLine line, string text, LineSlots slots) {
        return TabRemoveLength(document, line, text, slots, null, null);
    }
    static int TabRemoveLength(TextDocument document, DocumentLine line, string text, LineSlots slots,
        Dictionary<int, ListMove> moved, Dictionary<int, int> owners) {
        int origin = ListIndentOrigin(slots);
        int end = slots.ListStart;
        if (end == origin) return 0;
        int remove = origin == 0 ? IndentRemoveLength(text, end)
            : text[end - 1] == '\t' || end - origin == 1 || text[end - 2] == '\t' ? 1 : 2;
        int indent = IndentColumns(text, origin, end);
        int quote = TabNeighbourQuote(document, line), owner = -1, childIndent = -1;
        DocumentLine previous = line.PreviousLine;
        for (int i = 0; previous != null && i < NeighbourScan; i++, previous = previous.PreviousLine) {
            string other;
            LineSlots slot;
            TabStep step0 = TabNeighbour(document, previous, text, slots, origin, quote, true, ref owner, out other, out slot);
            if (step0 == TabStep.Stop) break;
            if (step0 == TabStep.Skip) continue;
            int otherIndent = IndentColumns(other, origin, slot.ListStart);
            if (otherIndent >= indent) {
                if (otherIndent == indent) {
                    int same = MovedLiftLength(previous, other, slot, text, origin, end, moved);
                    if (same > 0) {
                        ShareTabOwner(owners, previous, line);
                        return same;
                    }
                }
                if (childIndent < 0 || otherIndent < childIndent) childIndent = otherIndent;
                continue;
            }
            if (owners != null && indent >= otherIndent + MarkerContentWidth(other, slot)) {
                int inherited = MovedLiftLength(previous, other, slot, text, origin, end, moved);
                if (inherited > 0) {
                    owners[line.LineNumber] = previous.LineNumber;
                    return inherited;
                }
            }
            int width = Math.Max(2, MarkerContentWidth(other, slot));
            int childLevel = otherIndent + width;
            int step = childIndent - otherIndent;
            if (childIndent >= 0 && childIndent <= indent && step >= width && step <= 8) childLevel = childIndent;
            if (indent > childLevel) {
                int unitColumns = 0;
                for (int k = 0; k < remove; k++) unitColumns += text[origin == 0 ? k : end - 1 - k] == '\t' ? 4 : 1;
                int exact = RemoveColumnsLength(text, origin, end, indent - Math.Max(childLevel, indent - unitColumns));
                if (exact > 0) return exact;
            }
            int lifted = RemoveColumnsLength(text, origin, end, indent - otherIndent);
            return lifted > 0 ? lifted : remove;
        }
        return remove;
    }
    static int RemoveColumnsLength(string text, int origin, int end, int lift) {
        for (int k = 0; k < end - origin; k++) {
            lift -= text[origin == 0 ? k : end - 1 - k] == '\t' ? 4 : 1;
            if (lift == 0) return k + 1;
            if (lift < 0) break;
        }
        return 0;
    }

    static int ListIndentBackspaceRemove(TextDocument document, DocumentLine line, string text, LineSlots slots, int indentEnd, MarkdownLivePreview.ListState context) {
        LineSlots own = ParseSlots(text);
        own.HasList = true;
        own.ListStart = indentEnd;
        own.ListEnd = indentEnd;
        own.Kind = context.Ordered ? ListKind.Number : context.Task ? ListKind.Task : ListKind.Bullet;
        own.OrderedSeparator = context.Delimiter;
        own.BulletChar = context.Delimiter == '\0' ? '-' : context.Delimiter;
        return TabRemoveLength(document, line, text, own);
    }

    internal static CommandResult Tab(TextDocument document, int selectionStart, int selectionLength, bool shift) {
        bool swallowed;
        return Tab(document, selectionStart, selectionLength, shift, out swallowed);
    }

    static CommandResult FlatTabRows(TextDocument document, int start, int end, bool shift) {
        DocumentLine first = document.GetLineByOffset(start), last = document.GetLineByOffset(end - 1);
        if (first == last || (end > last.EndOffset && end != document.TextLength)) return null;
        bool top = first.PreviousLine == null;
        if (!top && MarkdownLivePreview.StructuralBlockAt(document, first,
            MarkdownLivePreview.CommandBlockScanLimit).BlocksStructuralEditing) return null;
        int origin = first.Offset, count = last.LineNumber - first.LineNumber + 1;
        string text = LineText(document, first);
        LineSlots slots = ParseSlots(text);
        if (!slots.HasList || slots.Quote.Depth != 0) return null;
        bool ordered = slots.Kind == ListKind.Number;
        if (ordered && (count <= TabRunLimit || !top || (last.NextLine != null && last.NextLine.Offset < document.TextLength))) return null;
        int indent = slots.ListStart;
        int remove = !shift ? 0 : top ? IndentRemoveLength(text, indent) : TabRemoveLength(document, first, text, slots);
        string insert = shift ? "" : top ? "  " : ScanTabIndentUnit(document, first, text, slots, new Dictionary<int, string>(), null);
        bool isolated = top && last.Offset + last.TotalLength == document.TextLength;
        string source = document.GetText(origin, isolated ? document.TextLength : last.EndOffset - origin);
        var splice = shift && remove == 0 ? null : new RowSplice(count, remove, insert.Length);
        int relative = shift ? 0 : indent;
        int row = 0;
        for (DocumentLine line = first; ; line = line.NextLine) {
            int limit = row + line.Length, p = row;
            if (line.Length > MarkdownLivePreview.ParseLimit) return null;
            while (p < limit && source[p] == ' ') p++;
            if (p - row != indent || p == limit) return null;
            if (ordered) {
                int number = p;
                while (p < limit && source[p] >= '0' && source[p] <= '9') p++;
                if (p == number || p - number > 9 || p == limit || source[p] != slots.OrderedSeparator) return null;
            } else if (source[p] != '-' && source[p] != '*' && source[p] != '+') return null;
            if (++p == limit || !IsSpaceOrTab(source[p])) return null;
            while (p < limit && IsSpaceOrTab(source[p])) p++;
            if (p == limit || (!char.IsLetterOrDigit(source[p]) && source[p] != '[')) return null;
            for (; p < limit; p++) {
                char c = source[p];
                if (c == '|' || c == '<' || c == '$' || c == '\\' || c == '`' || c == '~') return null;
            }
            if (splice != null) splice.Append(source, row + relative, remove, insert);
            if (line == last) break;
            row += line.TotalLength;
        }
        if (splice == null) return KeepSelection(start, end - start);
        int firstAt = origin + relative, lastAt = firstAt + row;
        int delta = insert.Length - remove;
        if (start >= firstAt + remove) start += delta;
        else if (start > firstAt) start = firstAt;
        if (end > lastAt) end = end >= lastAt + remove ? end + delta : lastAt;
        end += (count - 1) * delta;
        return splice.Finish(document, source, start, Math.Max(0, end - start), isolated, origin);
    }

    internal static CommandResult Tab(TextDocument document, int selectionStart, int selectionLength, bool shift, out bool swallowed,
        Func<DocumentLine, int> navigableCells = null, Func<DocumentLine, bool> isTableHeader = null) {
        swallowed = false;
        if (!Validate(document, selectionStart, selectionLength)) return null;
        int scanLimit = selectionLength == 0 ? MarkdownLivePreview.KeystrokeBlockScanLimit : MarkdownLivePreview.CommandBlockScanLimit;
        DocumentLine endLine = document.GetLineByOffset(selectionStart + selectionLength);
        if (selectionLength > 0 && endLine.LineNumber <= scanLimit) {
            CommandResult flat = FlatTabRows(document, selectionStart, selectionStart + selectionLength, shift);
            if (flat != null) return flat;
        }
        if (!MarkdownLivePreview.StructuralBlockAt(document, endLine, scanLimit).StateKnown)
            return SwallowSelection(selectionStart, selectionLength, out swallowed);
        if (selectionLength == 0) {
            CommandResult cell = TableTab(document, selectionStart, shift, navigableCells);
            if (cell != null) return cell;
        } else {
            CommandResult cell = TableTabFromSelection(document, selectionStart, selectionLength, shift, navigableCells, isTableHeader, out swallowed);
            if (cell != null) return cell;
        }
        List<DocumentLine> lines = TouchedLines(document, selectionStart, selectionLength);
        if (lines.Count == 0) return null;
        if (MarkdownLivePreview.TouchesVerbatim(document, lines, scanLimit)) {
            List<DocumentLine> ordinary = MarkdownLivePreview.NonVerbatimLines(document, lines, scanLimit);
            if (ordinary.Count > 0 && ordinary.Count < lines.Count) {
                swallowed = true;
                return KeepSelection(selectionStart, selectionLength);
            }
            return null;
        }
        CommandResult result = new CommandResult();
        var units = new Dictionary<int, string>();
        var moved = new Dictionary<int, ListMove>();
        var owners = new Dictionary<int, int>();
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            if (!slots.HasList) return null;
            string prefix = AddTabIndentEdit(document, result, line, text, slots, shift, units, moved, owners);
            if (prefix != null) moved.Add(line.LineNumber, new ListMove { Prefix = prefix, EditIndex = result.Edits.Count - 1 });
        }
        RenumberTabRuns(document, result, lines, moved, owners);
        MapSelection(result, selectionStart, selectionStart + selectionLength);
        return lines.Count > 1 ? result.CompactRows(document) : result;
    }
    const int TabRunLimit = 2 * NeighbourLimit + 1;

    struct ListMove {
        internal string Prefix;
        internal int EditIndex;
    }

    struct TabRunKey : IComparable<TabRunKey> {
        internal readonly string Prefix;
        internal readonly char Delimiter;
        readonly ListIndent indent;
        internal TabRunKey(string prefix, char delimiter) {
            Prefix = prefix;
            Delimiter = delimiter;
            indent = new ListIndent(prefix);
        }
        public int CompareTo(TabRunKey other) {
            int cmp = StringComparer.Ordinal.Compare(indent.Quote, other.indent.Quote);
            if (cmp == 0) cmp = indent.Columns.CompareTo(other.indent.Columns);
            return cmp != 0 ? cmp : Delimiter.CompareTo(other.Delimiter);
        }
    }

    static void RenumberTabRuns(TextDocument document, CommandResult result, List<DocumentLine> touched, Dictionary<int, ListMove> moved,
        Dictionary<int, int> owners = null) {
        if (moved.Count == 0) return;
        var anchors = new SortedDictionary<TabRunKey, List<DocumentLine>>();
        for (int i = 0; i < touched.Count; i++) {
            DocumentLine line = touched[i];
            ListMove move;
            if (!moved.TryGetValue(line.LineNumber, out move)) continue;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            if (slots.Kind != ListKind.Number) continue;
            AddTabRunAnchor(anchors, new TabRunKey(text.Substring(0, slots.ListStart), slots.OrderedSeparator), line);
            AddTabRunAnchor(anchors, new TabRunKey(move.Prefix, slots.OrderedSeparator), line);
        }
        int min = Math.Max(1, touched[0].LineNumber - NeighbourLimit);
        int last = touched[touched.Count - 1].LineNumber;
        int max = last + Math.Min(NeighbourLimit, document.LineCount - last);
        int remaining = 2 * NeighbourLimit + 8 * touched.Count;
        var childIndents = new Dictionary<ChildIndentKey, int>();
        foreach (var level in anchors) {
            if (remaining == 0) break;
            string prefix = level.Key.Prefix;
            char delimiter = level.Key.Delimiter;
            List<DocumentLine> at = level.Value;
            var run = new List<DocumentLine>();
            int scannedThrough = 0, priorFloor = 0;
            bool priorCommitted = true;
            for (int i = 0; i < at.Count && remaining > 0;) {
                DocumentLine anchor = at[i];
                int number = anchor.LineNumber;
                int indent = ListIndentDelta(moved[number].Prefix, prefix);
                bool inRun = indent >= 0;
                run.Clear();
                bool upperComplete = true, lowerComplete;
                int first = number;
                if (inRun || number - 1 > scannedThrough) {
                    first = ScanListRun(document, anchor, true, min, prefix, moved, run, ref remaining, out upperComplete, delimiter, priorFloor, priorCommitted);
                    if (remaining == 0) break;
                    run.Reverse();
                }
                int expected = 0;
                if (!inRun) {
                    if (upperComplete && number - first <= TabRunLimit)
                        PlanListRenumber(document, result, run, prefix, moved, 0, null, 0, 0, max, ref remaining, childIndents);
                    run.Clear();
                    first = number + 1;
                    upperComplete = true;
                } else if (indent == 0 && run.Count < TabRunLimit) {
                    run.Add(anchor);
                } else if (upperComplete && run.Count == 0 && indent > 0) {
                    string anchorText = LineText(document, anchor);
                    if (ListNumber(anchorText, ParseSlots(anchorText)) == 1) expected = 1;
                }
                int end = ScanListRun(document, anchor, false, max, prefix, moved, run, ref remaining, out lowerComplete, delimiter);
                bool committed = upperComplete && lowerComplete && end - first < TabRunLimit &&
                    PlanListRenumber(document, result, run, prefix, moved, expected, null, 0, 0, max, ref remaining, childIndents);
                priorFloor = end;
                priorCommitted = committed;
                scannedThrough = end;
                do { i++; } while (i < at.Count && at[i].LineNumber <= end);
            }
        }
        LimitInheritedGrowth(document, result, touched, owners, childIndents);
        ApplyChildIndents(document, result, moved, childIndents);
    }

    static void AddTabRunAnchor(SortedDictionary<TabRunKey, List<DocumentLine>> anchors, TabRunKey key, DocumentLine line) {
        List<DocumentLine> lines;
        if (!anchors.TryGetValue(key, out lines)) anchors.Add(key, lines = new List<DocumentLine>());
        lines.Add(line);
    }
    static void LimitInheritedGrowth(TextDocument document, CommandResult result, List<DocumentLine> touched,
        Dictionary<int, int> owners, Dictionary<ChildIndentKey, int> childIndents) {
        if (owners == null || owners.Count == 0 || childIndents.Count == 0) return;
        var replacements = new Dictionary<int, SourceEdit>();
        foreach (SourceEdit edit in result.Edits)
            if (edit.Length > 0 && !replacements.ContainsKey(edit.Offset)) replacements.Add(edit.Offset, edit);
        for (int i = 0; i < touched.Count; i++) {
            DocumentLine line = touched[i];
            int ownerNumber, staged;
            if (!owners.TryGetValue(line.LineNumber, out ownerNumber)) continue;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            var key = new ChildIndentKey { Line = line, End = slots.ListStart };
            if (!childIndents.TryGetValue(key, out staged) || staged <= 0) continue;
            DocumentLine parent = document.GetLineByNumber(ownerNumber);
            string parentText = LineText(document, parent);
            LineSlots parentSlots = ParseSlots(parentText);
            int parentStaged, growth = 0;
            childIndents.TryGetValue(new ChildIndentKey { Line = parent, End = parentSlots.ListStart }, out parentStaged);
            int numberAt = parent.Offset + parentSlots.ListStart;
            SourceEdit number;
            if (parentSlots.Kind == ListKind.Number && replacements.TryGetValue(numberAt, out number) &&
                number.Length == parentSlots.NumberLength) growth = number.Text.Length - number.Length;
            int slack = IndentColumns(text, ListIndentOrigin(slots), slots.ListStart)
                - IndentColumns(parentText, ListIndentOrigin(parentSlots), parentSlots.ListStart) - MarkerContentWidth(parentText, parentSlots);
            int wanted = parentStaged + Math.Max(0, growth - slack);
            if (staged > wanted) childIndents[key] = Math.Max(0, wanted);
        }
    }
    static string AddTabIndentEdit(TextDocument document, CommandResult result, DocumentLine line, string text, LineSlots slots, bool shift, Dictionary<int, string> units,
        Dictionary<int, ListMove> moved = null, Dictionary<int, int> owners = null) {
        string prefix = text.Substring(0, slots.ListStart);
        if (!shift) {
            string unit = TabIndentUnit(document, line, text, slots, units, owners);
            result.Add(line.Offset + slots.ListStart, 0, unit);
            return prefix + unit;
        }
        int remove = TabRemoveLength(document, line, text, slots, moved, owners);
        if (remove <= 0) return null;
        int at = ListIndentOrigin(slots) == 0 ? 0 : slots.ListStart - remove;
        result.Add(line.Offset + at, remove, string.Empty);
        return prefix.Remove(at, remove);
    }

    static string ListPrefixAt(DocumentLine line, string text, LineSlots slots, Dictionary<int, ListMove> moved) {
        ListMove move;
        if (moved != null && moved.TryGetValue(line.LineNumber, out move)) return move.Prefix;
        return text.Substring(0, slots.ListStart);
    }

    struct ListIndent {
        internal readonly string Quote;
        internal readonly int Columns;
        internal ListIndent(string prefix) {
            var quote = MarkdownLivePreview.QuoteMarkers(prefix);
            int origin = quote.Depth == 0 ? 0 : quote.BodyStart;
            Quote = prefix.Substring(0, origin);
            Columns = IndentColumns(prefix, origin, prefix.Length);
        }
    }

    static int ListIndentDelta(string own, string prefix) {
        var current = new ListIndent(own);
        var parent = new ListIndent(prefix);
        return current.Quote == parent.Quote ? current.Columns - parent.Columns : -1;
    }

    static bool ListChildIndentEnd(string line, string head, LineSlots slots, out int end, out int indent) {
        indent = ListIndentDelta(line.Substring(0, slots.ListStart), head);
        if (indent >= 0) {
            end = slots.ListStart;
            return true;
        }
        if (slots.Quote.Depth > 0 && (indent = ListIndentDelta(line.Substring(0, slots.IndentEnd), head)) > 0) {
            end = slots.IndentEnd;
            return true;
        }
        end = 0;
        return false;
    }

    internal static bool ChildShiftCrosses(string line, int origin, int indentEnd, int delta) {
        if (delta == 0 || line == null || origin < 0 || indentEnd <= origin || indentEnd >= line.Length) return false;
        int before = IndentColumns(line, origin, indentEnd);
        bool crosses = (before > 3 && before + delta <= 3) || (before <= 3 && before + delta > 3);
        return crosses && MarkdownLivePreview.StartsShallowBlock(line, indentEnd, delta < 0);
    }

    struct ChildIndentKey : IEquatable<ChildIndentKey> {
        internal DocumentLine Line;
        internal int End;
        public bool Equals(ChildIndentKey other) { return ReferenceEquals(Line, other.Line) && End == other.End; }
        public override bool Equals(object obj) { return obj is ChildIndentKey && Equals((ChildIndentKey)obj); }
        public override int GetHashCode() { return unchecked((Line == null ? 0 : Line.GetHashCode()) * 397 ^ End); }
    }

    internal static bool IsListRunBoundary(MarkdownLivePreview.LineBlockInfo block) {
        return !block.StateKnown || block.InTable || block.IsVerbatim || block.Kind != MarkdownLivePreview.LineBlockKind.None;
    }

    internal static bool ScanMovedListRun(TextDocument document, DocumentLine anchor, DocumentLine last, int limit, out List<DocumentLine> run) {
        run = new List<DocumentLine>();
        string anchorText = LineText(document, anchor);
        LineSlots anchorSlots = ParseSlots(anchorText);
        MarkdownLivePreview.ListPrefix list;
        if (!anchorSlots.HasList || anchorSlots.Kind != ListKind.Number ||
            !MarkdownLivePreview.ReadList(anchorText, anchorSlots.QuoteEnd, out list)) return false;
        int baseIndent = IndentColumns(anchorText, 0, anchorSlots.IndentEnd);
        int indent = baseIndent + list.Indent;
        int content = baseIndent + list.Content;
        int quoteDepth = anchorSlots.Quote.Depth;
        for (DocumentLine line = last.NextLine; line != null; line = line.NextLine) {
            if (line.LineNumber > limit) return false;
            MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.KeystrokeBlockScanLimit);
            if (!block.StateKnown) return false;
            MarkdownLivePreview.BlockState before = block.Before;
            if (before.Fence != '\0' || before.Math > 0 || before.HtmlTable > 0 ||
                MarkdownLivePreview.IsHtmlPre(before) || MarkdownLivePreview.HasDetailsContainer(before)) continue;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            MarkdownLivePreview.ListPrefix current;
            MarkdownLivePreview.ReadList(text, slots.QuoteEnd, out current);
            int currentIndent = IndentColumns(text, 0, slots.IndentEnd) + current.Indent;
            if (IsListRunBoundary(block) && (block.InTable || currentIndent < content)) break;
            if (slots.ListStart >= text.Length || currentIndent >= content) continue;
            if (!slots.HasList || !SameListKind(anchorSlots, slots) || currentIndent != indent || slots.Quote.Depth != quoteDepth) break;
            run.Add(line);
        }
        return true;
    }

    static bool IsListGap(MarkdownLivePreview.LineBlockInfo block, int quoteDepth) {
        return block.After.ListGap && block.Before.List != null && block.Before.List == block.After.List &&
            block.Before.Quote == quoteDepth && block.After.Quote == quoteDepth;
    }

    static bool IsAdoptedListContinuation(string text, LineSlots slots, MarkdownLivePreview.LineBlockInfo block, int quoteDepth, int requiredContent) {
        return requiredContent > 0 && block.After.Quote == quoteDepth && slots.Quote.Depth == quoteDepth &&
            MarkdownLivePreview.IsContinuationLineText(text, ListIndentOrigin(slots), requiredContent);
    }

    static bool IsContinuationGap(MarkdownLivePreview.LineBlockInfo block, LineSlots slots, int quoteDepth, bool adoptedContinuation) {
        return IsListGap(block, quoteDepth) ||
            (adoptedContinuation && block.After.Quote == quoteDepth && slots.Quote.Depth == quoteDepth);
    }

    static bool ResolveChildIndentEnd(DocumentLine line, string text, LineSlots slots, string prefix,
        Dictionary<int, ListMove> moved, out string own, out int end, out int indent) {
        own = ListPrefixAt(line, text, slots, moved);
        indent = ListIndentDelta(own, prefix);
        if (indent >= 0) {
            end = slots.ListStart;
            return true;
        }
        if (ListChildIndentEnd(text, prefix, slots, out end, out indent)) {
            own = text.Substring(0, end);
            return true;
        }
        return false;
    }

    static bool ChildLineCrossesShift(DocumentLine line, string text, LineSlots slots, string own, int end,
        Dictionary<int, ListMove> moved, int delta) {
        int origin = end < slots.QuoteEnd ? 0 : ListIndentOrigin(slots);
        string effective = end == slots.ListStart && moved != null && moved.ContainsKey(line.LineNumber)
            ? own + text.Substring(end) : text;
        int effectiveEnd = ReferenceEquals(effective, text) ? end : own.Length;
        return ChildShiftCrosses(effective, origin, effectiveEnd, delta);
    }

    static MarkdownLivePreview.ListState ListLevel(MarkdownLivePreview.ListState list, int indent, char delimiter) {
        for (; list != null; list = list.Parent)
            if (list.Indent == indent && list.Ordered && list.Delimiter == delimiter) return list;
        return null;
    }

    static int ScanListRun(TextDocument document, DocumentLine anchor, bool up, int limit, string prefix,
        Dictionary<int, ListMove> moved, List<DocumentLine> run, ref int remaining, out bool complete,
        char delimiter = '\0', int floor = 0, bool floorCommitted = true,
        int startExpected = 0, int startAnchorWidth = 0, int startAnchorDelta = 0,
        int blockLimit = MarkdownLivePreview.KeystrokeBlockScanLimit, int runLimit = TabRunLimit) {
        string anchorText = LineText(document, anchor);
        LineSlots anchorSlots = ParseSlots(anchorText);
        if (delimiter == '\0') delimiter = anchorSlots.OrderedSeparator;
        int edge = anchor.LineNumber;
        var quote = MarkdownLivePreview.QuoteMarkers(prefix);
        int indent = IndentColumns(prefix, quote.Depth == 0 ? 0 : quote.BodyStart, prefix.Length);
        bool crossedGap = false;
        var anchorBlock = MarkdownLivePreview.BlockAt(document, anchor, false, blockLimit);
        var runLevel = anchorBlock.StateKnown ? ListLevel(anchorBlock.After.List, indent, delimiter) : null;
        int nextExpected = 0, activePreContent = 0, activeDelta = 0;
        bool activeMoved = false, activeShiftStopped = false, adoptedContinuation = false;
        if (!up && moved != null) {
            if (run.Count > 0) {
                DocumentLine firstRun = run[0];
                int startNumber;
                if (moved.ContainsKey(firstRun.LineNumber)) startNumber = 1;
                else {
                    string firstText = LineText(document, firstRun);
                    startNumber = Math.Max(1, ListNumber(firstText, ParseSlots(firstText)));
                }
                nextExpected = startNumber + run.Count;
            }
            ListMove anchorMove;
            if (moved.TryGetValue(anchor.LineNumber, out anchorMove) && ListIndentDelta(anchorMove.Prefix, prefix) == 0) {
                int anchorExpected = run.Count > 0 && ReferenceEquals(run[run.Count - 1], anchor)
                    ? nextExpected - 1 : (nextExpected > 0 ? nextExpected : 1);
                activePreContent = indent + MarkerContentWidth(anchorText, anchorSlots);
                activeDelta = anchorExpected <= MaxListNumber
                    ? anchorExpected.ToString(CultureInfo.InvariantCulture).Length - anchorSlots.NumberLength : 0;
                activeMoved = true;
            }
        } else if (!up && moved == null && startExpected > 0) {
            nextExpected = startExpected;
            if (startAnchorWidth > 0 && startAnchorDelta > 0) {
                activePreContent = indent + startAnchorWidth;
                activeDelta = startAnchorDelta;
            }
        }
        complete = true;
        for (DocumentLine line = up ? anchor.PreviousLine : anchor.NextLine; line != null; line = up ? line.PreviousLine : line.NextLine) {
            if (up && line.LineNumber <= floor) {
                if (!floorCommitted) complete = false;
                break;
            }
            if (remaining == 0) { complete = false; break; }
            remaining--;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            bool gap = !slots.HasList && slots.ListStart == text.Length;
            bool continuation = !slots.HasList && !gap;
            bool sameLevel = false;
            string own = null;
            int relativeIndent = 0;
            if (!gap && !continuation) {
                own = ListPrefixAt(line, text, slots, moved);
                relativeIndent = ListIndentDelta(own, prefix);
                if (relativeIndent < 0) break;
                sameLevel = relativeIndent == 0;
                if (sameLevel && !MarkdownLivePreview.SameListKind(true, false, delimiter,
                    slots.Kind == ListKind.Number, slots.Kind == ListKind.Task, ListMarker(slots))) break;
            }
            int number = line.LineNumber;
            MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, line, false, blockLimit);
            if (IsListRunBoundary(block)) { complete = block.StateKnown; break; }
            var level = ListLevel(block.After.List, indent, delimiter);
            if (gap) {
                if (!IsContinuationGap(block, slots, quote.Depth, adoptedContinuation)) break;
                if (runLevel != null && moved == null && (level == null || level.Start != runLevel.Start)) break;
                crossedGap = true;
            } else if (continuation) {
                if (block.After.Quote != quote.Depth) break;
                if (level != null) {
                    if (runLevel != null && moved == null && level.Start != runLevel.Start) break;
                    if (runLevel == null) runLevel = level;
                    adoptedContinuation = false;
                } else {
                    if (up || moved == null || activePreContent <= 0) break;
                    int required = activeDelta < 0 ? activePreContent + activeDelta : (activeMoved ? activePreContent : 0);
                    if (!IsAdoptedListContinuation(text, slots, block, quote.Depth, required)) break;
                    adoptedContinuation = true;
                }
                if (!up && activeDelta > 0 && activePreContent > 0) {
                    string childOwn;
                    int childEnd, childIndent;
                    bool inChild = ResolveChildIndentEnd(line, text, slots, prefix, moved, out childOwn, out childEnd, out childIndent) &&
                        childIndent >= activePreContent - indent;
                    int origin = inChild && childEnd < slots.QuoteEnd ? 0 : ListIndentOrigin(slots);
                    int cols = IndentColumns(text, origin, inChild ? childEnd : slots.ListStart);
                    if (!activeShiftStopped && inChild) {
                        if (ChildLineCrossesShift(line, text, slots, childOwn, childEnd, moved, activeDelta)) activeShiftStopped = true;
                        else cols += activeDelta;
                    }
                    if (cols < activePreContent + activeDelta) break;
                }
            } else {
                if (crossedGap && runLevel != null && moved == null && (level == null || level.Start != runLevel.Start)) break;
                if (sameLevel && level != null && runLevel == null) runLevel = level;
                if (sameLevel && !up && (moved != null || nextExpected > 0)) {
                    int lineExpected = nextExpected > 0 ? nextExpected : (moved != null && moved.ContainsKey(number) ? 1 : Math.Max(1, ListNumber(text, slots)));
                    nextExpected = lineExpected + 1;
                    activePreContent = indent + MarkerContentWidth(text, slots);
                    activeDelta = lineExpected <= MaxListNumber
                        ? lineExpected.ToString(CultureInfo.InvariantCulture).Length - slots.NumberLength : 0;
                    activeMoved = moved != null && moved.ContainsKey(number);
                    activeShiftStopped = false;
                    adoptedContinuation = false;
                } else if (!sameLevel && !up) {
                    if (block.After.List != null) adoptedContinuation = false;
                    if (activeDelta > 0 && activePreContent > 0 && !activeShiftStopped) {
                        if (relativeIndent < activePreContent - indent) activeShiftStopped = true;
                        else if (ChildLineCrossesShift(line, text, slots, own, slots.ListStart, moved, activeDelta)) break;
                    }
                }
            }
            if (!gap && (up ? number < limit : number > limit)) { complete = false; break; }
            edge = number;
            if (sameLevel && run.Count < runLimit) run.Add(line);
            if (runLimit == 1 && run.Count == 1) break;
        }
        return edge;
    }

    static void RenumberAfter(TextDocument document, CommandResult result, DocumentLine anchor, string prefix,
        int expected, int anchorWidth, int anchorDelta, char delimiter, bool command = false) {
        int scanLimit = command ? MarkdownLivePreview.CommandBlockScanLimit : NeighbourLimit;
        int blockLimit = command ? MarkdownLivePreview.CommandBlockScanLimit : MarkdownLivePreview.KeystrokeBlockScanLimit;
        int max = anchor.LineNumber + Math.Min(scanLimit, document.LineCount - anchor.LineNumber);
        int remaining = 2 * (scanLimit + 1) + 1;
        var run = new List<DocumentLine>();
        bool complete;
        ScanListRun(document, anchor, false, max, prefix, null, run, ref remaining, out complete, delimiter,
            0, true, expected, anchorWidth, anchorDelta, blockLimit, 2 * scanLimit + 1);
        if (!complete) return;
        var childIndents = new Dictionary<ChildIndentKey, int>();
        PlanListRenumber(document, result, run, prefix, null, expected, anchor, anchorWidth, anchorDelta, max, ref remaining, childIndents, blockLimit);
        ApplyChildIndents(document, result, null, childIndents);
    }

    internal static bool RenumberAfterRemoval(TextDocument document, CommandResult result, DocumentLine last, int expected) {
        const int scanLimit = MarkdownLivePreview.CommandBlockScanLimit;
        string text = LineText(document, last);
        LineSlots slots = ParseSlots(text);
        MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, last, false, scanLimit);
        if (!block.StateKnown || block.After.List == null) return false;
        DocumentLine start = block.After.List.Start;
        int previous = ListNumber(text, slots), max = last.LineNumber + Math.Min(scanLimit, document.LineCount - last.LineNumber);
        var run = new List<DocumentLine>();
        for (DocumentLine line = last.NextLine; line != null; line = line.NextLine) {
            if (line.LineNumber > max) return false;
            block = MarkdownLivePreview.BlockAt(document, line, false, scanLimit);
            if (!block.StateKnown) return false;
            MarkdownLivePreview.ListState level = block.After.List;
            while (level != null && level.Start != start) level = level.Parent;
            if (level == null) break;
            if (level != block.After.List || block.InTable || block.IsVerbatim) continue;
            string row = LineText(document, line);
            LineSlots item = ParseSlots(row);
            if (!item.HasList || item.Quote.Depth != level.QuoteDepth) continue;
            int number = ListNumber(row, item);
            if (number != previous + 1) break;
            previous = number;
            run.Add(line);
        }
        int remaining = 2 * (scanLimit + 1) + 1;
        var childIndents = new Dictionary<ChildIndentKey, int>();
        if (!PlanListRenumber(document, result, run, text.Substring(0, slots.ListStart), null, expected, last, 0, 0, max, ref remaining, childIndents, scanLimit)) return false;
        ApplyChildIndents(document, result, null, childIndents);
        result.SortEdits();
        return true;
    }

    static bool RenumberIncludingAnchor(TextDocument document, CommandResult result, DocumentLine anchor, string prefix,
        int expected, char delimiter) {
        const int scanLimit = MarkdownLivePreview.CommandBlockScanLimit;
        int max = anchor.LineNumber + Math.Min(scanLimit, document.LineCount - anchor.LineNumber);
        int remaining = 2 * (scanLimit + 1) + 1;
        string anchorText = LineText(document, anchor);
        LineSlots anchorSlots = ParseSlots(anchorText);
        int anchorWidth = anchorSlots.HasList ? MarkerContentWidth(anchorText, anchorSlots) : 0;
        int anchorDelta = anchorSlots.HasList && expected <= MaxListNumber
            ? expected.ToString(CultureInfo.InvariantCulture).Length - anchorSlots.NumberLength : 0;
        var run = new List<DocumentLine>();
        bool complete;
        ScanListRun(document, anchor, false, max, prefix, null, run, ref remaining, out complete, delimiter,
            0, true, expected + 1, anchorWidth, anchorDelta, scanLimit, scanLimit);
        if (!complete) return false;
        if (IsListRunBoundary(MarkdownLivePreview.BlockAt(document, anchor, false, scanLimit))) return true;
        run.Insert(0, anchor);
        var childIndents = new Dictionary<ChildIndentKey, int>();
        if (!PlanListRenumber(document, result, run, prefix, null, expected, null, 0, 0, max, ref remaining, childIndents, scanLimit)) return false;
        ApplyChildIndents(document, result, null, childIndents);
        return true;
    }

    static int ListNumber(string text, LineSlots slots) {
        return int.Parse(slots.RawNumber, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    static int MarkerContentWidth(string text, LineSlots slots) {
        int width;
        MarkdownPlainText.ListContentColumn(text.Substring(slots.ListStart), out width);
        return width;
    }

    internal static int IndentColumns(string text, int start, int end) {
        int columns = 0;
        for (int i = start; i < end; i++) columns += text[i] == '\t' ? 4 : 1;
        return columns;
    }

    static bool StageChildIndents(TextDocument document, DocumentLine parent, string prefix, int width, int delta,
        Dictionary<int, ListMove> moved, int max, ref int remaining, Dictionary<ChildIndentKey, int> staged, bool strict,
        int blockLimit = MarkdownLivePreview.KeystrokeBlockScanLimit) {
        if (delta == 0) return true;
        LineSlots parentSlots = strict ? ParseSlots(LineText(document, parent)) : null;
        var quote = MarkdownLivePreview.QuoteMarkers(prefix);
        int quoteDepth = quote.Depth;
        int parentIndent = strict ? IndentColumns(prefix, 0, parentSlots.IndentEnd) + IndentColumns(prefix, parentSlots.QuoteEnd, prefix.Length) : 0;
        bool parentMoved = !strict && moved != null && moved.ContainsKey(parent.LineNumber);
        int parentContent = IndentColumns(prefix, quoteDepth == 0 ? 0 : quote.BodyStart, prefix.Length) + width;
        bool adoptedContinuation = false;
        var local = new List<KeyValuePair<ChildIndentKey, int>>();
        for (DocumentLine line = parent.NextLine; line != null; line = line.NextLine) {
            if (remaining == 0) return false;
            remaining--;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            if (slots.ListStart == text.Length && slots.Quote.Depth <= quoteDepth) {
                if (!strict) {
                    var gap = MarkdownLivePreview.BlockAt(document, line, false, blockLimit);
                    if (IsListRunBoundary(gap) || !IsContinuationGap(gap, slots, quoteDepth, adoptedContinuation)) break;
                }
                if (line.LineNumber > max) return false;
                continue;
            }
            string own;
            int end, relativeIndent;
            bool inRun = ResolveChildIndentEnd(line, text, slots, prefix, moved, out own, out end, out relativeIndent);
            if (!inRun) {
                int indent = IndentColumns(text, 0, slots.IndentEnd) + IndentColumns(text, slots.QuoteEnd, slots.ListStart);
                if (strict && indent >= parentIndent + width) return false;
                break;
            }
            if (relativeIndent < width || end == text.Length) break;
            MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, line, false, blockLimit);
            if (IsListRunBoundary(block)) { if (strict || !block.StateKnown) return false; break; }
            if (!slots.HasList && block.After.List == null) {
                if (strict) return false;
                if (!parentMoved || !IsAdoptedListContinuation(text, slots, block, quoteDepth, parentContent)) break;
                adoptedContinuation = true;
            } else if (block.After.List != null) adoptedContinuation = false;
            if (line.LineNumber > max) return false;
            var key = new ChildIndentKey { Line = line, End = end };
            if (delta != 0) {
                int priorDelta;
                staged.TryGetValue(key, out priorDelta);
                if (ChildLineCrossesShift(line, text, slots, own, end, moved, priorDelta + delta)) {
                    if (delta > 0) { if (strict) return false; break; }
                    return true;
                }
            }
            local.Add(new KeyValuePair<ChildIndentKey, int>(key, delta));
        }
        for (int i = 0; i < local.Count; i++) {
            var entry = local[i];
            int prior;
            staged.TryGetValue(entry.Key, out prior);
            staged[entry.Key] = prior + entry.Value;
        }
        return true;
    }

    internal static bool PlanMovedListNumbers(TextDocument document, List<SourceEdit> numbers, int max, int budget, out List<SourceEdit> edits) {
        edits = null;
        var staged = new Dictionary<ChildIndentKey, int>();
        for (int i = 0; i < numbers.Count; i++) {
            SourceEdit number = numbers[i];
            DocumentLine line = document.GetLineByOffset(number.Offset);
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            if (!slots.HasList || slots.Kind != ListKind.Number || line.Offset + slots.ListStart != number.Offset ||
                slots.NumberLength != number.Length) return false;
            int delta = number.Text.Length - number.Length;
            string prefix = text.Substring(0, slots.ListStart);
            if (!StageChildIndents(document, line, prefix, MarkerContentWidth(text, slots), delta, null, max, ref budget, staged, true)) return false;
        }
        CommandResult result = new CommandResult();
        result.Edits.AddRange(numbers);
        ApplyChildIndents(document, result, null, staged);
        result.SortEdits();
        edits = result.Edits;
        return true;
    }

    static bool PlanListRenumber(TextDocument document, CommandResult result, List<DocumentLine> run, string prefix,
        Dictionary<int, ListMove> moved, int expected, DocumentLine anchor, int anchorWidth, int anchorDelta,
        int max, ref int remaining, Dictionary<ChildIndentKey, int> childIndents, int blockLimit = MarkdownLivePreview.KeystrokeBlockScanLimit) {
        int firstEdit = result.Edits.Count;
        var staged = new Dictionary<ChildIndentKey, int>();
        if (anchorDelta != 0 && !StageChildIndents(document, anchor, prefix, anchorWidth, anchorDelta, moved, max, ref remaining, staged, false, blockLimit)) return false;
        for (int i = 0; i < run.Count; i++) {
            DocumentLine line = run[i];
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            int current = ListNumber(text, slots);
            if (expected == 0) expected = i == 0 && moved != null && moved.ContainsKey(line.LineNumber) ? 1 : Math.Max(1, current);
            if (expected > MaxListNumber) {
                result.Edits.RemoveRange(firstEdit, result.Edits.Count - firstEdit);
                return false;
            }
            if (current != expected) {
                string digits = expected.ToString(CultureInfo.InvariantCulture);
                int delta = digits.Length - slots.NumberLength;
                if (delta != 0 && !StageChildIndents(document, line, prefix, MarkerContentWidth(text, slots), delta, moved, max, ref remaining, staged, false, blockLimit)) {
                    result.Edits.RemoveRange(firstEdit, result.Edits.Count - firstEdit);
                    return false;
                }
                result.Add(line.Offset + slots.ListStart, slots.NumberLength, digits);
            }
            expected++;
        }
        foreach (var child in staged) {
            int prior;
            childIndents.TryGetValue(child.Key, out prior);
            childIndents[child.Key] = prior + child.Value;
        }
        return true;
    }

    internal static string ShiftIndent(string prefix, int delta) {
        if (delta > 0) return prefix + new string(' ', delta);
        int end = prefix.Length;
        while (delta < 0 && end > 0 && IsSpaceOrTab(prefix[end - 1])) delta += prefix[--end] == '\t' ? 4 : 1;
        return prefix.Substring(0, end) + new string(' ', Math.Max(0, delta));
    }

    static void ApplyChildIndents(TextDocument document, CommandResult result, Dictionary<int, ListMove> moved,
        Dictionary<ChildIndentKey, int> childIndents) {
        foreach (var child in childIndents) {
            if (child.Value == 0) continue;
            DocumentLine line = child.Key.Line;
            int indentEnd = child.Key.End;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            string before = text.Substring(0, indentEnd);
            string source = indentEnd == slots.ListStart ? ListPrefixAt(line, text, slots, moved) : before;
            string after = ShiftIndent(source, child.Value);
            int start = 0, end = before.Length, newEnd = after.Length;
            while (start < end && start < newEnd && before[start] == after[start]) start++;
            while (end > start && newEnd > start && before[end - 1] == after[newEnd - 1]) { end--; newEnd--; }
            var edit = new SourceEdit(line.Offset + start, end - start, after.Substring(start, newEnd - start));
            ListMove move;
            if (indentEnd == slots.ListStart && moved != null && moved.TryGetValue(line.LineNumber, out move)) result.Edits[move.EditIndex] = edit;
            else if (start < end || start < newEnd) result.Edits.Add(edit);
        }
    }
    #endregion

    #region Table navigation

    static bool FindTableLines(TextDocument document, int offset, out int firstLine, out int lastLine) {
        bool truncated;
        return FindTableLines(document, offset, out firstLine, out lastLine, out truncated);
    }

    static bool FindTableLines(TextDocument document, int offset, out int firstLine, out int lastLine, out bool truncated) {
        return MarkdownTableCommands.FindTable(document, offset, out firstLine, out lastLine, out truncated);
    }

    internal static bool TableAtCaret(TextDocument document, int offset) {
        int firstLine;
        int lastLine;
        return FindTableLines(document, offset, out firstLine, out lastLine);
    }

    static CommandResult TableTab(TextDocument document, int selectionStart, bool shift, Func<DocumentLine, int> navigableCells) {
        DocumentLine line = document.GetLineByOffset(selectionStart);
        if (IsVerbatim(document, line)) return null;
        int firstLine;
        int lastLine;
        bool truncated;
        bool found = FindTableLines(document, selectionStart, out firstLine, out lastLine, out truncated);
        if (truncated) return TableStay(selectionStart);
        if (!found) return null;
        return TableCellMove(document, firstLine, lastLine, line, selectionStart, 0, shift, navigableCells);
    }

    static CommandResult TableCellMove(TextDocument document, int firstLine, int lastLine, DocumentLine line,
        int selectionStart, int selectionLength, bool shift, Func<DocumentLine, int> navigableCells) {
        int anchor = shift ? selectionStart : selectionStart + selectionLength;
        int caret = anchor - line.Offset;
        DocumentLine target = line;
        string text = LineText(document, line);
        List<int[]> cells = RowCells(text);
        int count = NavigableCellCount(line, cells.Count, firstLine, navigableCells);
        int targetColumn;
        if (line.LineNumber == firstLine + 1) targetColumn = shift ? -1 : count;
        else {
            if (count == 0) return TableStay(anchor);
            int column = CellSpanAt(cells, caret);
            targetColumn = column >= 0 ? column + (shift ? -1 : 1)
                : shift ? CellBefore(cells, caret) : CellAtOrAfter(cells, caret);
            if (column < 0 && targetColumn < 0) return TableStay(anchor);
            if (shift) targetColumn = Math.Min(targetColumn, count - 1);
        }
        if (targetColumn < 0 || targetColumn >= count) {
            bool append = count > 0 && (selectionLength == 0 ||
                (selectionStart >= line.Offset + cells[count - 1][0] && selectionStart + selectionLength <= line.Offset + cells[count - 1][1]));
            for (target = shift ? line.PreviousLine : line.NextLine;
                 target != null && target.LineNumber >= firstLine && target.LineNumber <= lastLine;
                 target = shift ? target.PreviousLine : target.NextLine) {
                text = LineText(document, target);
                cells = RowCells(text);
                count = NavigableCellCount(target, cells.Count, firstLine, navigableCells);
                if (count > 0) break;
            }
            if (target == null || target.LineNumber < firstLine || target.LineNumber > lastLine) {
                if (!shift && append) {
                    CommandResult added = MarkdownTableCommands.AddRowAtEnd(document, line.Offset);
                    if (added != null) return added;
                }
                return TableStay(anchor);
            }
            targetColumn = shift ? count - 1 : 0;
        }
        int[] span = CellContent(text, cells[targetColumn]);
        CommandResult result = new CommandResult();
        result.SelectionStart = target.Offset + span[0];
        result.SelectionLength = Math.Max(0, span[1] - span[0]);
        return result;
    }

    static CommandResult TableTabFromSelection(TextDocument document, int selectionStart, int selectionLength, bool shift,
        Func<DocumentLine, int> navigableCells, Func<DocumentLine, bool> isTableHeader, out bool swallowed) {
        swallowed = false;
        int selectionEnd = selectionStart + selectionLength;
        int anchor = shift ? selectionStart : selectionEnd;
        DocumentLine anchorLine = document.GetLineByOffset(anchor);
        int firstLine = 0;
        int lastLine = 0;
        bool truncated = false;
        bool anchorVerbatim = IsVerbatim(document, anchorLine);
        if (!anchorVerbatim && FindTableLines(document, anchor, out firstLine, out lastLine, out truncated)) {
            if (truncated) return SwallowSelection(selectionStart, selectionLength, out swallowed);
            DocumentLine first = document.GetLineByNumber(firstLine);
            DocumentLine last = document.GetLineByNumber(lastLine);
            if (selectionStart < first.Offset || selectionEnd > last.EndOffset) return SwallowSelection(selectionStart, selectionLength, out swallowed);
            return TableCellMove(document, firstLine, lastLine, anchorLine, selectionStart, selectionLength, shift, navigableCells);
        }
        if (truncated) return SwallowSelection(selectionStart, selectionLength, out swallowed);
        if (!SelectionCoversTable(document, selectionStart, selectionLength, isTableHeader)) return null;
        return SwallowSelection(selectionStart, selectionLength, out swallowed);
    }

    static CommandResult SwallowSelection(int selectionStart, int selectionLength, out bool swallowed) {
        swallowed = true;
        return KeepSelection(selectionStart, selectionLength);
    }

    static int NavigableCellCount(DocumentLine row, int count, int firstLine, Func<DocumentLine, int> navigableCells) {
        if (row.LineNumber == firstLine + 1) return 0;
        int limit = navigableCells == null ? -1 : navigableCells(row);
        return limit < 0 ? count : Math.Min(count, limit);
    }

    static bool LooksLikeTableDelimiterRow(TextDocument document, DocumentLine line) {
        if (line == null || line.Length == 0 || line.Length > MarkdownLivePreview.ParseLimit) return false;
        int offset = line.Offset, len = line.Length, i = 0;
        while (i < len) {
            char c = document.GetCharAt(offset + i);
            if (c == ' ' || c == '\t' || c == '>') { i++; continue; }
            break;
        }
        bool hasDash = false;
        for (; i < len; i++) {
            char c = document.GetCharAt(offset + i);
            if (c == '-') { hasDash = true; continue; }
            if (c == ' ' || c == '\t' || c == '|' || c == ':') continue;
            return false;
        }
        return hasDash;
    }

    static bool SelectionCoversTable(TextDocument document, int selectionStart, int selectionLength, Func<DocumentLine, bool> isTableHeader) {
        int selectionEnd = selectionStart + selectionLength;
        int firstLine;
        int lastLine;
        bool truncated;
        bool found = FindTableLines(document, selectionStart, out firstLine, out lastLine, out truncated);
        if (found || truncated) return true;
        if (selectionEnd > selectionStart) {
            found = FindTableLines(document, selectionEnd - 1, out firstLine, out lastLine, out truncated);
            if (found || truncated) return true;
        }
        DocumentLine first = document.GetLineByOffset(selectionStart);
        DocumentLine last = document.GetLineByOffset(Math.Max(selectionStart, selectionEnd - 1));
        if (first.LineNumber + 1 >= last.LineNumber) return false;
        int pos = first.NextLine.Offset;
        int limit = last.Offset;
        while (pos < limit) {
            int pipe = document.IndexOf('|', pos, limit - pos);
            if (pipe < 0) return false;
            DocumentLine current = document.GetLineByOffset(pipe);
            DocumentLine next = current.NextLine;
            if (next != null && LooksLikeTableDelimiterRow(document, next)) {
                if (isTableHeader != null ? isTableHeader(current) : MarkdownTableCommands.IsHeaderRow(document, current))
                    return true;
            }
            pos = current.EndOffset + current.DelimiterLength;
        }
        return false;
    }

    static CommandResult TableStay(int caret) {
        return StayAt(caret);
    }

    static int CellSpanAt(List<int[]> cells, int column) {
        for (int i = 0; i < cells.Count; i++) if (column >= cells[i][0] && column <= cells[i][1]) return i;
        return -1;
    }

    static int CellAtOrAfter(List<int[]> cells, int column) {
        for (int i = 0; i < cells.Count; i++) if (cells[i][0] >= column) return i;
        return -1;
    }

    static int CellBefore(List<int[]> cells, int column) {
        for (int i = cells.Count - 1; i >= 0; i--) if (cells[i][1] <= column) return i;
        return -1;
    }

    static List<int[]> RowCells(string text) {
        List<int[]> cells = new List<int[]>();
        List<MarkdownLivePreview.Cell> spans = MarkdownLivePreview.SplitCells(text);
        for (int i = 0; i < spans.Count; i++) {
            int from, end;
            MarkdownLivePreview.CellBounds(spans, i, out from, out end);
            cells.Add(new int[] { from, end });
        }
        return cells;
    }

    static int[] CellContent(string text, int[] cell) {
        int[] span = TrimSpan(text, cell[0], cell[1]);
        if (span[0] != span[1]) return span;
        int stop = MarkdownTableCommands.EmptyCellStop(text, cell[0], cell[1]);
        return new int[] { stop, stop };
    }

    static int[] TrimSpan(string text, int start, int end) {
        while (start < end && (text[start] == ' ' || text[start] == '\t')) start++;
        while (end > start && (text[end - 1] == ' ' || text[end - 1] == '\t')) end--;
        return new int[] { start, end };
    }

    static bool IsBlankText(string text) {
        for (int i = 0; i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return false;
        return true;
    }

    #endregion

    #region Backspace
    static bool FindQuoteLevelEnd(LineSlots slots, int column, out int levelStart, out int levelEnd) {
        for (int i = 0; i < slots.Quote.Depth; i++) {
            if (slots.Quote.MarkerEnd(i) != column) continue;
            levelStart = slots.Quote.MarkerStart(i);
            levelEnd = column;
            return true;
        }
        levelStart = levelEnd = 0;
        return false;
    }

    internal static CommandResult Backspace(TextDocument document, int caretOffset) {
        return Backspace(document, caretOffset, MarkdownLivePreview.IsBasicView(document));
    }

    internal static CommandResult Backspace(TextDocument document, int caretOffset, bool pairFences) {
        if (!Validate(document, caretOffset, 0)) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        int column = caretOffset - line.Offset;
        string text = LineText(document, line);
        MarkdownLivePreview.LineBlockInfo lineInfo = MarkdownLivePreview.StructuralBlockAt(document, line);
        if (!lineInfo.StateKnown) return StayAt(caretOffset);
        DocumentLine fence = pairFences ? BackspaceFenceLine(document, line, lineInfo, text, column) : null;
        if (fence != null) return MarkdownCommands.DeleteFenceBlockAtLine(document, fence, caretOffset);
        if (lineInfo.IsVerbatim) return null;
        LineSlots slots = ParseSlots(text);

        if (slots.HasList && column == slots.ListEnd &&
            (!lineInfo.InTable || lineInfo.After.TableHeader && column < text.Length && text[column] == '|')) {
            CommandResult result = new CommandResult();
            result.Add(line.Offset + slots.ListStart, slots.ListEnd - slots.ListStart, string.Empty);
            result.SelectionStart = line.Offset + slots.ListStart;
            result.SelectionLength = 0;
            MarkdownCommands.GuardSetextAfterEdits(document, result, true);
            if (IsBlankText(text.Substring(slots.ListEnd))) RenumberAfterExit(document, result, line, text, slots);
            result.SortEdits();
            return result;
        }

        MarkdownLivePreview.ListState context = lineInfo.Before.List;
        if (!slots.HasList && column == slots.IndentEnd && slots.IndentEnd > 0) {
            bool orderedChild = slots.Quote.Depth == 0 && context != null && context.Ordered && context.QuoteDepth == 0;
            int remove = orderedChild ? ListIndentBackspaceRemove(document, line, text, slots, slots.IndentEnd, context) : IndentRemoveLength(text, slots.IndentEnd);
            if (remove <= 0) return null;
            CommandResult result = new CommandResult();
            result.Add(line.Offset, remove, string.Empty);
            result.SelectionStart = caretOffset - remove;
            result.SelectionLength = 0;
            MarkdownCommands.GuardSetextAfterEdits(document, result, true);
            result.SortEdits();
            return result;
        }

        int origin = ListIndentOrigin(slots);
        if (!slots.HasList && origin > 0) {
            int bodyIndentEnd = origin;
            while (bodyIndentEnd < text.Length && IsSpaceOrTab(text[bodyIndentEnd])) bodyIndentEnd++;
            if (bodyIndentEnd > origin && column == bodyIndentEnd) {
                int remove, at;
                if (context != null && context.QuoteDepth == slots.Quote.Depth) {
                    remove = ListIndentBackspaceRemove(document, line, text, slots, bodyIndentEnd, context);
                    at = bodyIndentEnd - remove;
                } else {
                    remove = text[origin] == '\t' ? 1 : (bodyIndentEnd - origin > 1 && text[origin + 1] == ' ' ? 2 : 1);
                    at = origin;
                }
                if (remove <= 0 || remove > bodyIndentEnd - origin) return null;
                CommandResult result = new CommandResult();
                result.Add(line.Offset + at, remove, string.Empty);
                result.SelectionStart = caretOffset - remove;
                result.SelectionLength = 0;
                MarkdownCommands.GuardSetextAfterEdits(document, result, true);
                result.SortEdits();
                return result;
            }
        }

        int levelStart;
        int levelEnd;
        if (FindQuoteLevelEnd(slots, column, out levelStart, out levelEnd)) {
            CommandResult result = new CommandResult();
            result.Add(line.Offset + levelStart, levelEnd - levelStart, string.Empty);
            result.SelectionStart = line.Offset + levelStart;
            result.SelectionLength = 0;
            MarkdownCommands.GuardSetextAfterEdits(document, result, true);
            result.SortEdits();
            return result;
        }
        return null;
    }

    internal static CommandResult JoinOrdered(TextDocument document, int caretOffset, bool back, bool protectVerbatim) {
        if (!Validate(document, caretOffset, 0)) return null;
        DocumentLine caretLine = document.GetLineByOffset(caretOffset);
        DocumentLine upper;
        DocumentLine lower;
        if (back) {
            if (caretOffset != caretLine.Offset || caretLine.PreviousLine == null) return null;
            upper = caretLine.PreviousLine;
            lower = caretLine;
        } else {
            if (caretOffset != caretLine.EndOffset || caretLine.NextLine == null) return null;
            upper = caretLine;
            lower = caretLine.NextLine;
        }
        if (upper.DelimiterLength == 0) return null;
        var lowerBlock = MarkdownLivePreview.StructuralBlockAt(document, lower);
        if (!lowerBlock.StateKnown) return StayAt(caretOffset);
        string upperText = LineText(document, upper);
        LineSlots slots = ParseSlots(upperText);
        if (!slots.HasList || slots.Kind != ListKind.Number) return null;
        if (IsVerbatim(document, upper)) return null;
        if (lowerBlock.IsFenceLine) return null;
        if (lowerBlock.IsVerbatim) return protectVerbatim ? StayAt(caretOffset) : null;
        string lowerText = LineText(document, lower);
        LineSlots lowerSlots = ParseSlots(lowerText);
        string prefix = upperText.Substring(0, slots.ListStart);
        if (lowerSlots.HasList && lowerSlots.Quote.Depth == slots.Quote.Depth &&
            ListIndentDelta(lowerText.Substring(0, lowerSlots.ListStart), prefix) == 0 && !SameListKind(slots, lowerSlots)) return null;
        int number = ListNumber(upperText, slots);
        CommandResult result = new CommandResult();
        result.Add(upper.EndOffset, upper.DelimiterLength, string.Empty);
        RenumberAfter(document, result, lower, prefix, number + 1, 0, 0, slots.OrderedSeparator);
        if (result.Edits.Count < 2) return null;
        result.SortEdits();
        result.SelectionStart = back ? caretOffset - upper.DelimiterLength : caretOffset;
        result.SelectionLength = 0;
        return result;
    }

    static DocumentLine BackspaceFenceLine(TextDocument document, DocumentLine line, MarkdownLivePreview.LineBlockInfo lineInfo, string text, int column) {
        if (column == 0) {
            DocumentLine previous = line.PreviousLine;
            if (previous == null) return null;
            if (IsFenceLine(document, previous)) return HasVisibleChar(text) ? previous : null;
            return lineInfo.IsFenceLine && previous.Length > 0 ? line : null;
        }
        if (!lineInfo.IsFenceLine) return null;
        int runStart, length;
        if (!MarkdownLivePreview.TryReadFence(document, line, out runStart, out length)) return null;
        return column > runStart && column <= runStart + length ? line : null;
    }

    static bool HasVisibleChar(string text) {
        for (int i = 0; i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return true;
        return false;
    }

    internal static bool DeleteAtFenceBoundary(TextDocument document, int caretOffset) {
        return DeleteAtFenceBoundary(document, caretOffset, MarkdownLivePreview.IsBasicView(document));
    }

    internal static bool DeleteAtFenceBoundary(TextDocument document, int caretOffset, bool pairFences) {
        return pairFences && ForwardDeleteFenceLine(document, caretOffset) != null;
    }

    internal static CommandResult DeleteFenceForward(TextDocument document, int caretOffset, bool pairFences) {
        DocumentLine fence = pairFences ? ForwardDeleteFenceLine(document, caretOffset) : null;
        return fence == null ? null : MarkdownCommands.DeleteFenceBlockAtLine(document, fence, caretOffset);
    }

    static DocumentLine ForwardDeleteFenceLine(TextDocument document, int caretOffset) {
        if (!Validate(document, caretOffset, 0)) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        int column = caretOffset - line.Offset;
        int start;
        int end;
        if (FenceRun(document, line, out start, out end)) {
            if (column >= start && column < end) return line;
            return line.NextLine != null && column >= line.Length && LineHasVisibleChar(document, line.NextLine) ? line : null;
        }
        DocumentLine next = line.NextLine;
        return next != null && column >= line.Length && line.Length > 0 && FenceRun(document, next, out start, out end) ? next : null;
    }

    static bool LineHasVisibleChar(TextDocument document, DocumentLine line) {
        for (int at = line.Offset; at < line.EndOffset; at++) {
            char c = document.GetCharAt(at);
            if (c != ' ' && c != '\t') return true;
        }
        return false;
    }

    static bool FenceRun(TextDocument document, DocumentLine line, out int start, out int end) {
        int length;
        bool found = MarkdownLivePreview.TryReadFence(document, line, out start, out length);
        end = found ? start + length : -1;
        return found && IsFenceLine(document, line);
    }

    static CommandResult StayAt(int caret) {
        CommandResult stay = new CommandResult();
        stay.SelectionStart = caret;
        stay.SelectionLength = 0;
        return stay;
    }

    static CommandResult KeepSelection(int selectionStart, int selectionLength) {
        CommandResult kept = new CommandResult();
        kept.SelectionStart = selectionStart;
        kept.SelectionLength = selectionLength;
        return kept;
    }
    #endregion
}
}
