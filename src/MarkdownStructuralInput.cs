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
        return MarkdownLivePreview.ContainerBlockAt(document, line, MarkdownLivePreview.CommandBlockScanLimit).IsFenceLine;
    }

#if PROBES
    internal static bool IsInsideFence(TextDocument document, DocumentLine line) {
        if (document == null || line == null) return false;
        MarkdownLivePreview.LineBlockInfo info = MarkdownLivePreview.ContainerBlockAt(document, line, MarkdownLivePreview.CommandBlockScanLimit);
        return !info.StateKnown || info.InFence;
    }
#endif

    static bool IsVerbatim(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.IsVerbatimLine(document, line);
    }

    static bool TouchesVerbatim(TextDocument document, List<DocumentLine> lines) {
        return MarkdownLivePreview.TouchesVerbatim(document, lines);
    }
    #endregion

    #region Enter
    static string ContinuationFor(TextDocument document, DocumentLine line, string text, LineSlots slots, int column, out int nextNumber) {
        if (IsVerbatim(document, line)) {
            nextNumber = 0;
            if (column < slots.IndentEnd) return null;
            return text.Substring(0, slots.IndentEnd);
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

    internal static void RenumberAfterPaste(TextDocument document, CommandResult result, string prefix, int deleteAt = -1, int deleteEnd = -1, bool includeAnchor = false) {
        if (result.Edits.Count != 1) return;
        SourceEdit edit = result.Edits[0];
        if (includeAnchor) {
            int previousLength = edit.Text.Length;
            edit = NumberInsertedListRun(document, edit, prefix);
            result.Edits[0] = edit;
            result.SelectionStart += edit.Text.Length - previousLength;
        }
        int breakAt = edit.Text.LastIndexOfAny(new[] { '\r', '\n' });
        int end = edit.Offset + edit.Length;
        DocumentLine anchor = document.GetLineByOffset(end);
        if (end > anchor.EndOffset) return;
        DocumentLine first = document.GetLineByOffset(edit.Offset);
        string before = breakAt < 0 ? document.GetText(first.Offset, edit.Offset - first.Offset) : string.Empty;
        int insertedEnd = before.Length + edit.Text.Length - (breakAt + 1);
        string tail = before + edit.Text.Substring(breakAt + 1) + document.GetText(end, anchor.EndOffset - end);
        LineSlots prefixSlots = ParseSlots(prefix);
        int prefixLength = prefixSlots.ListStart;
        string head = prefix.Substring(0, prefixLength);
        bool removedOrderedItem = PasteRemovesOrderedItem(document, head, prefixSlots, deleteAt, deleteEnd);
        string blankHead = head.TrimEnd(' ', '\t');
        string line = tail;
        int insertedStart = before.Length, shallowestChild = int.MaxValue;
        string original = LineText(document, anchor);
        LineSlots originalSlots = ParseSlots(original);
        int originalWidth = originalSlots.HasList && originalSlots.Kind == ListKind.Number && SameListKind(prefixSlots, originalSlots) &&
            originalSlots.ListStart == prefixLength && original.StartsWith(head, StringComparison.Ordinal)
            ? MarkerContentWidth(original, originalSlots) : 0;
        while (true) {
            if (!IsBlankText(line) && (blankHead.Length == 0 || line.TrimEnd(' ', '\t') != blankHead)) {
                if (!line.StartsWith(head, StringComparison.Ordinal)) return;
                if (!IsBlankText(line.Substring(prefixLength))) {
                    LineSlots slots = ParseSlots(line);
                    int indentEnd;
                    if (!ListChildIndentEnd(line, head, slots, out indentEnd)) return;
                    int indent = IndentColumns(line, prefixLength, indentEnd);
                    if (indent == 0) {
                        if (!slots.HasList || slots.Kind != ListKind.Number || !SameListKind(prefixSlots, slots) ||
                            shallowestChild < MarkerContentWidth(line, slots)) return;
                        bool touched = PasteTouchesOrderedMarker(slots, insertedStart, insertedEnd, removedOrderedItem);
                        if (!touched) {
                            if (!includeAnchor || edit.Length != 0 || edit.Offset != anchor.Offset || breakAt < 0) return;
                        } else {
                            int delta = originalWidth == 0 ? 0 : MarkerContentWidth(line, slots) - originalWidth;
                            if (includeAnchor && edit.Length == 0 && edit.Offset == anchor.Offset &&
                                originalSlots.HasList && originalSlots.Kind == ListKind.Number && SameListKind(prefixSlots, originalSlots) &&
                                originalSlots.ListStart == prefixLength && original.StartsWith(head, StringComparison.Ordinal))
                                RenumberIncludingAnchor(document, result, anchor, head, ListNumber(line, slots) + 1, slots.OrderedSeparator);
                            else RenumberAfter(document, result, anchor, head, ListNumber(line, slots) + 1, originalWidth, delta, slots.OrderedSeparator);
                            result.SortEdits();
                            return;
                        }
                    } else shallowestChild = Math.Min(shallowestChild, indent);
                }
            }
            if (breakAt < 0) return;
            int stop = breakAt;
            if (edit.Text[stop] == '\n' && stop > 0 && edit.Text[stop - 1] == '\r') stop--;
            breakAt = stop > 0 ? edit.Text.LastIndexOfAny(new[] { '\r', '\n' }, stop - 1) : -1;
            line = edit.Text.Substring(breakAt + 1, stop - breakAt - 1);
            insertedStart = breakAt < 0 ? edit.Offset - first.Offset : 0;
            if (insertedStart > 0) line = document.GetText(first.Offset, insertedStart) + line;
            insertedEnd = line.Length;
        }
    }

    static SourceEdit NumberInsertedListRun(TextDocument document, SourceEdit edit, string prefix) {
        if (edit.Length != 0 || String.IsNullOrEmpty(edit.Text)) return edit;
        DocumentLine anchor = document.GetLineByOffset(edit.Offset);
        if (edit.Offset != anchor.Offset || (edit.Text[edit.Text.Length - 1] != '\r' && edit.Text[edit.Text.Length - 1] != '\n')) return edit;
        string original = LineText(document, anchor);
        LineSlots target = ParseSlots(original), prefixSlots = ParseSlots(prefix);
        if (!target.HasList || target.Kind != ListKind.Number || !SameListKind(prefixSlots, target) ||
            IsListRunBoundary(MarkdownLivePreview.BlockAt(document, anchor, false, MarkdownLivePreview.CommandBlockScanLimit))) return edit;
        string head = original.Substring(0, target.ListStart);
        if (prefixSlots.ListStart != head.Length || !prefix.StartsWith(head, StringComparison.Ordinal)) return edit;
        int remaining = NeighbourLimit + 1;
        bool complete;
        var previous = new List<DocumentLine>();
        ScanListRun(document, anchor, true, Math.Max(1, anchor.LineNumber - NeighbourLimit), head, null, previous, ref remaining, out complete, target.OrderedSeparator);
        if (!complete || previous.Count == 0) return edit;
        string previousText = LineText(document, previous[0]);
        int expected = ListNumber(previousText, ParseSlots(previousText)) + 1;
        var built = new StringBuilder(edit.Text.Length);
        int at = 0, childWidth = 0, childDelta = 0, items = 0;
        while (at < edit.Text.Length) {
            int end = at;
            while (end < edit.Text.Length && edit.Text[end] != '\r' && edit.Text[end] != '\n') end++;
            string line = edit.Text.Substring(at, end - at);
            if (!IsBlankText(line)) {
                LineSlots slots = ParseSlots(line);
                int indentEnd;
                if (!ListChildIndentEnd(line, head, slots, out indentEnd)) return edit;
                int indent = IndentColumns(line, head.Length, indentEnd);
                if (indent == 0) {
                    if (!slots.HasList || slots.Kind != ListKind.Number || !SameListKind(target, slots) || expected >= MaxListNumber) return edit;
                    string digits = expected.ToString(CultureInfo.InvariantCulture);
                    childWidth = MarkerContentWidth(line, slots);
                    childDelta = digits.Length - slots.NumberLength;
                    if (childDelta < 0 && InsertedChildrenCross(edit.Text, end, head, childWidth, childDelta)) childDelta = 0;
                    built.Append(line, 0, slots.ListStart).Append(digits).Append(line, slots.ListStart + slots.NumberLength, line.Length - slots.ListStart - slots.NumberLength);
                    expected++;
                    items++;
                } else {
                    if (items == 0 || indent < childWidth) return edit;
                    built.Append(ShiftIndent(line.Substring(0, indentEnd), childDelta)).Append(line.Substring(indentEnd));
                }
            } else built.Append(line);
            if (end < edit.Text.Length && edit.Text[end] == '\r') built.Append(edit.Text[end++]);
            if (end < edit.Text.Length && edit.Text[end] == '\n') built.Append(edit.Text[end++]);
            at = end;
        }
        return items == 0 ? edit : new SourceEdit(edit.Offset, edit.Length, built.ToString());
    }

    static bool InsertedChildrenCross(string text, int afterLine, string head, int childWidth, int childDelta) {
        if (childDelta >= 0) return false;
        int at = afterLine;
        if (at < text.Length && text[at] == '\r') at++;
        if (at < text.Length && text[at] == '\n') at++;
        while (at < text.Length) {
            int end = at;
            while (end < text.Length && text[end] != '\r' && text[end] != '\n') end++;
            string line = text.Substring(at, end - at);
            if (!IsBlankText(line)) {
                LineSlots slots = ParseSlots(line);
                int indentEnd;
                if (!ListChildIndentEnd(line, head, slots, out indentEnd)) return false;
                int indent = IndentColumns(line, head.Length, indentEnd);
                if (indent < childWidth) return false;
                int origin = indentEnd < slots.QuoteEnd ? 0 : ListIndentOrigin(slots);
                if (ChildShiftCrosses(line, origin, indentEnd, childDelta)) return true;
            }
            at = end;
            if (at < text.Length && text[at] == '\r') at++;
            if (at < text.Length && text[at] == '\n') at++;
        }
        return false;
    }

    static bool PasteRemovesOrderedItem(TextDocument document, string head, LineSlots prefixSlots, int deleteAt, int deleteEnd) {
        if (deleteAt < 0 || deleteEnd <= deleteAt) return false;
        DocumentLine first = document.GetLineByOffset(deleteAt);
        int remaining = NeighbourLimit;
        for (DocumentLine line = first.NextLine; line != null && line.Offset <= deleteEnd && remaining-- > 0; line = line.NextLine) {
            if (deleteAt > line.PreviousLine.EndOffset) continue;
            string text = LineText(document, line);
            if (IsBlankText(text)) continue;
            LineSlots slots = ParseSlots(text);
            int indentEnd;
            if (!ListChildIndentEnd(text, head, slots, out indentEnd)) break;
            if (indentEnd != head.Length) continue;
            if (IsVerbatim(document, line)) break;
            if (!slots.HasList || !SameListKind(prefixSlots, slots)) continue;
            return true;
        }
        return false;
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

    internal static CommandResult Enter(TextDocument document, int selectionStart, int selectionLength, bool endEmptyItem, bool markerEdge, string selectedNewline = NewlineConverter.DefaultNewline) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        bool selected = selectionLength > 0;
        int selectionEnd = selectionStart + selectionLength;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        string text = LineText(document, line);
        int column = selectionStart - line.Offset;
        bool moved = false;
        if (markerEdge && !selected && !IsVerbatim(document, line)) {
            int edge = MarkerRunEdge(text, column);
            if (edge != column) { column = edge; selectionStart = line.Offset + edge; moved = true; }
        }
        LineSlots slots = ParseSlots(text);
        int contentStart = slots.HasList ? slots.ListEnd : slots.QuoteEnd;
        if (!selected && slots.QuoteEnd > slots.IndentEnd && column >= contentStart && !IsVerbatim(document, line)) {
            CommandResult exit = ExitEmptyQuote(line, text, slots);
            if (exit != null) return exit;
        }
        if (endEmptyItem && !selected && slots.HasList && slots.QuoteEnd == slots.IndentEnd
            && column >= slots.ListEnd && IsBlankText(text.Substring(slots.ListEnd))
            && !IsVerbatim(document, line)) {
            CommandResult emptyItem = ExitEmptyListItem(document, line, text, slots, selectionStart);
            if (emptyItem != null) return emptyItem;
        }
        int nextNumber;
        string continuation = ContinuationFor(document, line, text, slots, column, out nextNumber);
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
        string inserted = newline + (continuation == null ? string.Empty : continuation);
        CommandResult result = new CommandResult();
        if (selected) result.Add(selectionStart, selectionLength, inserted);
        else result.Add(selectionStart, 0, inserted);

        if (nextNumber > 0) {
            DocumentLine remainder = selected ? document.GetLineByOffset(selectionEnd) : line;
            string prefix = text.Substring(0, slots.ListStart);
            string tail = remainder == line ? text : LineText(document, remainder);
            LineSlots tailSlots = remainder == line ? slots : ParseSlots(tail);
            int width = 0, delta = 0;
            if (tailSlots.HasList && tailSlots.Kind == ListKind.Number && tailSlots.ListStart == prefix.Length
                && tail.StartsWith(prefix, StringComparison.Ordinal)) {
                width = MarkerContentWidth(tail, tailSlots);
                int split = (selected ? selectionEnd : selectionStart) - remainder.Offset;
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

    static CommandResult ExitEmptyQuote(DocumentLine line, string text, LineSlots slots) {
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
        result.SortEdits();
        return result;
    }

    static CommandResult ExitEmptyListItem(TextDocument document, DocumentLine line, string text, LineSlots slots, int caret) {
        CommandResult result = new CommandResult();
        if (slots.IndentEnd > 0) {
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
    static string TabIndentUnit(TextDocument document, DocumentLine line, string text, LineSlots slots, Dictionary<int, string> units) {
        string unit = ScanTabIndentUnit(document, line, text, slots, units);
        units[line.LineNumber] = unit;
        return unit;
    }
    static int ListIndentOrigin(LineSlots slots) {
        return slots.QuoteEnd > slots.IndentEnd ? slots.QuoteEnd : 0;
    }
    static char ListMarker(LineSlots slots) { return slots.Kind == ListKind.Number ? slots.OrderedSeparator : slots.BulletChar; }
    static bool SameTabIndentContainer(string text, LineSlots own, int origin, string other, LineSlots slots) {
        return slots.HasList && origin == ListIndentOrigin(slots)
            && (origin == 0 || string.CompareOrdinal(text, 0, other, 0, origin) == 0)
            && (IndentColumns(text, origin, own.ListStart) != IndentColumns(other, origin, slots.ListStart)
                || MarkdownLivePreview.SameListKind(own.Kind == ListKind.Number, false, ListMarker(own),
                    slots.Kind == ListKind.Number, false, ListMarker(slots)));
    }
    static bool SameListKind(LineSlots left, LineSlots right) {
        return MarkdownLivePreview.SameListKind(left.Kind == ListKind.Number, left.Kind == ListKind.Task, ListMarker(left),
            right.Kind == ListKind.Number, right.Kind == ListKind.Task, ListMarker(right));
    }
    static string ScanTabIndentUnit(TextDocument document, DocumentLine line, string text, LineSlots slots, Dictionary<int, string> units) {
        int origin = ListIndentOrigin(slots);
        string unit = slots.ListStart > origin && text[origin] == '\t' ? "\t" : "  ";
        int indent = IndentColumns(text, origin, slots.ListStart);
        int childIndent = -1;
        DocumentLine previous = line.PreviousLine;
        for (int i = 0; previous != null && i < NeighbourScan; i++, previous = previous.PreviousLine) {
            string other = LineText(document, previous);
            if (other.Trim().Length == 0) continue;
            LineSlots slot = ParseSlots(other);
            if (!SameTabIndentContainer(text, slots, origin, other, slot) ||
                IsListRunBoundary(MarkdownLivePreview.BlockAt(document, previous, false, MarkdownLivePreview.CommandBlockScanLimit))) break;
            int otherIndent = IndentColumns(other, origin, slot.ListStart);
            if (otherIndent < indent) break;
            if (otherIndent > indent) {
                if (!units.ContainsKey(previous.LineNumber) && (childIndent < 0 || otherIndent < childIndent)) childIndent = otherIndent;
                continue;
            }
            string moved;
            if (units.TryGetValue(previous.LineNumber, out moved)) return moved;
            int width = Math.Max(2, MarkerContentWidth(other, slot));
            int step = childIndent - indent;
            if (step < width || step > 8) step = width;
            return unit == "\t" && step <= 4 ? unit : new string(' ', step);
        }
        return unit;
    }
    static int TabRemoveLength(TextDocument document, DocumentLine line, string text, LineSlots slots) {
        int origin = ListIndentOrigin(slots);
        int end = slots.ListStart;
        if (end == origin) return 0;
        int remove = origin == 0 ? IndentRemoveLength(text, end)
            : text[end - 1] == '\t' || end - origin == 1 || text[end - 2] == '\t' ? 1 : 2;
        int indent = IndentColumns(text, origin, end);
        DocumentLine previous = line.PreviousLine;
        for (int i = 0; previous != null && i < NeighbourScan; i++, previous = previous.PreviousLine) {
            string other = LineText(document, previous);
            if (other.Trim().Length == 0) continue;
            LineSlots slot = ParseSlots(other);
            if (!SameTabIndentContainer(text, slots, origin, other, slot) ||
                IsListRunBoundary(MarkdownLivePreview.BlockAt(document, previous, false, MarkdownLivePreview.CommandBlockScanLimit))) break;
            int otherIndent = IndentColumns(other, origin, slot.ListStart);
            if (otherIndent >= indent) continue;
            int lift = indent - otherIndent;
            for (int k = 0; k < end - origin; k++) {
                lift -= text[origin == 0 ? k : end - 1 - k] == '\t' ? 4 : 1;
                if (lift == 0) return k + 1;
                if (lift < 0) break;
            }
            break;
        }
        return remove;
    }

    internal static CommandResult Tab(TextDocument document, int selectionStart, int selectionLength, bool shift) {
        bool swallowed;
        return Tab(document, selectionStart, selectionLength, shift, out swallowed);
    }

    internal static CommandResult Tab(TextDocument document, int selectionStart, int selectionLength, bool shift, out bool swallowed,
        Func<DocumentLine, int> navigableCells = null, Func<DocumentLine, bool> isTableHeader = null) {
        swallowed = false;
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (selectionLength == 0) {
            CommandResult cell = TableTab(document, selectionStart, shift, navigableCells);
            if (cell != null) return cell;
        } else {
            CommandResult cell = TableTabFromSelection(document, selectionStart, selectionLength, shift, navigableCells, isTableHeader, out swallowed);
            if (cell != null) return cell;
        }
        List<DocumentLine> lines = TouchedLines(document, selectionStart, selectionLength);
        if (lines.Count == 0) return null;
        if (TouchesVerbatim(document, lines)) {
            List<DocumentLine> ordinary = MarkdownLivePreview.NonVerbatimLines(document, lines);
            if (ordinary.Count > 0 && ordinary.Count < lines.Count) {
                swallowed = true;
                return KeepSelection(selectionStart, selectionLength);
            }
            return null;
        }
        for (int i = 0; i < lines.Count; i++) {
            LineSlots slots = ParseSlots(LineText(document, lines[i]));
            if (!slots.HasList) return null;
        }

        CommandResult result = new CommandResult();
        var units = new Dictionary<int, string>();
        var moved = new Dictionary<int, ListMove>();
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            string prefix = AddTabIndentEdit(document, result, line, text, ParseSlots(text), shift, units);
            if (prefix != null) moved.Add(line.LineNumber, new ListMove { Prefix = prefix, EditIndex = result.Edits.Count - 1 });
        }
        RenumberTabRuns(document, result, lines, moved);
        MapSelection(result, selectionStart, selectionStart + selectionLength);
        return result;
    }
    const int TabRunLimit = 2 * NeighbourLimit + 1;

    struct ListMove {
        internal string Prefix;
        internal int EditIndex;
    }

    static void RenumberTabRuns(TextDocument document, CommandResult result, List<DocumentLine> touched, Dictionary<int, ListMove> moved) {
        if (moved.Count == 0) return;
        var anchors = new SortedDictionary<string, List<DocumentLine>>(StringComparer.Ordinal);
        for (int i = 0; i < touched.Count; i++) {
            DocumentLine line = touched[i];
            ListMove move;
            if (!moved.TryGetValue(line.LineNumber, out move)) continue;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            if (slots.Kind != ListKind.Number) continue;
            AddTabRunAnchor(anchors, text.Substring(0, slots.ListStart), line);
            AddTabRunAnchor(anchors, move.Prefix, line);
        }
        int min = Math.Max(1, touched[0].LineNumber - NeighbourLimit);
        int last = touched[touched.Count - 1].LineNumber;
        int max = last + Math.Min(NeighbourLimit, document.LineCount - last);
        int remaining = 2 * NeighbourLimit + 8 * touched.Count;
        var childIndents = new Dictionary<ChildIndentKey, int>();
        foreach (var level in anchors) {
            if (remaining == 0) break;
            string prefix = level.Key;
            List<DocumentLine> at = level.Value;
            var run = new List<DocumentLine>();
            int scannedThrough = 0;
            for (int i = 0; i < at.Count && remaining > 0;) {
                DocumentLine anchor = at[i];
                int number = anchor.LineNumber;
                string own = moved[number].Prefix;
                bool inRun = InListRun(own, prefix);
                run.Clear();
                bool upperComplete = true, lowerComplete;
                int first = number;
                if (inRun || number - 1 > scannedThrough) {
                    first = ScanListRun(document, anchor, true, min, prefix, moved, run, ref remaining, out upperComplete);
                    if (remaining == 0) break;
                    run.Reverse();
                }
                if (!inRun) {
                    if (upperComplete && number - first <= TabRunLimit)
                        PlanListRenumber(document, result, run, prefix, moved, 0, null, 0, 0, max, ref remaining, childIndents);
                    run.Clear();
                    first = number + 1;
                    upperComplete = true;
                } else if (own.Length == prefix.Length && run.Count < TabRunLimit) run.Add(anchor);
                int end = ScanListRun(document, anchor, false, max, prefix, moved, run, ref remaining, out lowerComplete);
                if (upperComplete && lowerComplete && end - first < TabRunLimit)
                    PlanListRenumber(document, result, run, prefix, moved, 0, null, 0, 0, max, ref remaining, childIndents);
                scannedThrough = end;
                do { i++; } while (i < at.Count && at[i].LineNumber <= end);
            }
        }
        ApplyChildIndents(document, result, moved, childIndents);
    }

    static void AddTabRunAnchor(SortedDictionary<string, List<DocumentLine>> anchors, string prefix, DocumentLine line) {
        List<DocumentLine> lines;
        if (!anchors.TryGetValue(prefix, out lines)) anchors.Add(prefix, lines = new List<DocumentLine>());
        lines.Add(line);
    }
    static string AddTabIndentEdit(TextDocument document, CommandResult result, DocumentLine line, string text, LineSlots slots, bool shift, Dictionary<int, string> units) {
        string prefix = text.Substring(0, slots.ListStart);
        if (!shift) {
            string unit = TabIndentUnit(document, line, text, slots, units);
            result.Add(line.Offset + slots.ListStart, 0, unit);
            return prefix + unit;
        }
        int remove = TabRemoveLength(document, line, text, slots);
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

    static bool InListRun(string own, string prefix) {
        if (!own.StartsWith(prefix, StringComparison.Ordinal)) return false;
        for (int i = prefix.Length; i < own.Length; i++) if (!IsSpaceOrTab(own[i])) return false;
        return true;
    }

    static bool ListChildIndentEnd(string line, string head, LineSlots slots, out int end) {
        if (slots.ListStart >= head.Length && InListRun(line.Substring(0, slots.ListStart), head)) {
            end = slots.ListStart;
            return true;
        }
        if (slots.Quote.Depth > 0 && slots.IndentEnd > head.Length && InListRun(line.Substring(0, slots.IndentEnd), head)) {
            end = slots.IndentEnd;
            return true;
        }
        end = 0;
        return false;
    }

    internal static bool ChildShiftCrosses(string line, int origin, int indentEnd, int delta) {
        if (delta >= 0 || line == null || origin < 0 || indentEnd <= origin || indentEnd >= line.Length) return false;
        int before = IndentColumns(line, origin, indentEnd);
        return before > 3 && before + delta <= 3 && MarkdownLivePreview.StartsShallowBlock(line, indentEnd);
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
            MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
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

    static MarkdownLivePreview.ListState ListLevel(MarkdownLivePreview.ListState list, int indent, char delimiter) {
        for (; list != null; list = list.Parent)
            if (list.Indent == indent && list.Ordered && list.Delimiter == delimiter) return list;
        return null;
    }

    static int ScanListRun(TextDocument document, DocumentLine anchor, bool up, int limit, string prefix,
        Dictionary<int, ListMove> moved, List<DocumentLine> run, ref int remaining, out bool complete, char delimiter = '\0') {
        if (delimiter == '\0') delimiter = ParseSlots(LineText(document, anchor)).OrderedSeparator;
        int edge = anchor.LineNumber;
        var quote = MarkdownLivePreview.QuoteMarkers(prefix);
        int indent = IndentColumns(prefix, quote.Depth == 0 ? 0 : quote.BodyStart, prefix.Length);
        bool crossedGap = false;
        MarkdownLivePreview.ListState anchorLevel = null;
        complete = true;
        for (DocumentLine line = up ? anchor.PreviousLine : anchor.NextLine; line != null; line = up ? line.PreviousLine : line.NextLine) {
            if (remaining == 0) { complete = false; break; }
            remaining--;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            bool gap = !slots.HasList && slots.ListStart == text.Length;
            bool continuation = !slots.HasList && !gap;
            bool sameLevel = false;
            if (!gap && !continuation) {
                string own = ListPrefixAt(line, text, slots, moved);
                if (!InListRun(own, prefix)) break;
                sameLevel = own.Length == prefix.Length;
                if (sameLevel && !MarkdownLivePreview.SameListKind(true, false, delimiter,
                    slots.Kind == ListKind.Number, slots.Kind == ListKind.Task, ListMarker(slots))) break;
            }
            int number = line.LineNumber;
            MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
            if (IsListRunBoundary(block)) { complete = block.StateKnown; break; }
            if (continuation) {
                var anchorBlock = MarkdownLivePreview.BlockAt(document, anchor, false, MarkdownLivePreview.CommandBlockScanLimit);
                var expected = ListLevel(anchorBlock.After.List, indent, delimiter);
                var level = ListLevel(block.After.List, indent, delimiter);
                if (!anchorBlock.StateKnown || expected == null || level == null || level.Start != expected.Start ||
                    block.After.Quote != quote.Depth) break;
            }
            if (gap) {
                if (!IsListGap(block, quote.Depth)) break;
                if (!crossedGap && moved == null) {
                    var anchorBlock = MarkdownLivePreview.BlockAt(document, anchor, false, MarkdownLivePreview.CommandBlockScanLimit);
                    anchorLevel = ListLevel(anchorBlock.After.List, indent, delimiter);
                }
                crossedGap = true;
            }
            if (anchorLevel != null) {
                var level = ListLevel(block.After.List, indent, delimiter);
                if (level == null || level.Start != anchorLevel.Start) break;
            }
            if (!gap && (up ? number < limit : number > limit)) { complete = false; break; }
            edge = number;
            if (sameLevel && run.Count < TabRunLimit) run.Add(line);
        }
        return edge;
    }

    static void RenumberAfter(TextDocument document, CommandResult result, DocumentLine anchor, string prefix,
        int expected, int anchorWidth, int anchorDelta, char delimiter) {
        int max = anchor.LineNumber + Math.Min(NeighbourLimit, document.LineCount - anchor.LineNumber);
        int remaining = 2 * (NeighbourLimit + 1) + 1;
        var run = new List<DocumentLine>();
        bool complete;
        ScanListRun(document, anchor, false, max, prefix, null, run, ref remaining, out complete, delimiter);
        if (!complete) return;
        var childIndents = new Dictionary<ChildIndentKey, int>();
        PlanListRenumber(document, result, run, prefix, null, expected, anchor, anchorWidth, anchorDelta, max, ref remaining, childIndents);
        ApplyChildIndents(document, result, null, childIndents);
    }

    static void RenumberIncludingAnchor(TextDocument document, CommandResult result, DocumentLine anchor, string prefix,
        int expected, char delimiter) {
        int max = anchor.LineNumber + Math.Min(NeighbourLimit, document.LineCount - anchor.LineNumber);
        int remaining = 2 * (NeighbourLimit + 1) + 1;
        var run = new List<DocumentLine>();
        bool complete;
        ScanListRun(document, anchor, false, max, prefix, null, run, ref remaining, out complete, delimiter);
        if (!complete || IsListRunBoundary(MarkdownLivePreview.BlockAt(document, anchor, false, MarkdownLivePreview.CommandBlockScanLimit))) return;
        run.Insert(0, anchor);
        var childIndents = new Dictionary<ChildIndentKey, int>();
        PlanListRenumber(document, result, run, prefix, null, expected, null, 0, 0, max, ref remaining, childIndents);
        ApplyChildIndents(document, result, null, childIndents);
    }

    static int ListNumber(string text, LineSlots slots) {
        return int.Parse(slots.RawNumber, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    static int MarkerContentWidth(string text, LineSlots slots) {
        int width;
        MarkdownPlainText.ListContentColumn(text.Substring(slots.ListStart), out width);
        return width;
    }

    static int IndentColumns(string text, int start, int end) {
        int columns = 0;
        for (int i = start; i < end; i++) columns += text[i] == '\t' ? 4 : 1;
        return columns;
    }

    static bool StageChildIndents(TextDocument document, DocumentLine parent, string prefix, int width, int delta,
        Dictionary<int, ListMove> moved, int max, ref int remaining, Dictionary<ChildIndentKey, int> staged) {
        return StageChildIndents(document, parent, prefix, width, delta, moved, max, ref remaining, staged, false);
    }

    static bool StageChildIndents(TextDocument document, DocumentLine parent, string prefix, int width, int delta,
        Dictionary<int, ListMove> moved, int max, ref int remaining, Dictionary<ChildIndentKey, int> staged, bool strict) {
        if (delta == 0) return true;
        LineSlots parentSlots = strict ? ParseSlots(LineText(document, parent)) : null;
        int quoteDepth = MarkdownLivePreview.QuoteMarkers(prefix).Depth;
        int parentIndent = strict ? IndentColumns(prefix, 0, parentSlots.IndentEnd) + IndentColumns(prefix, parentSlots.QuoteEnd, prefix.Length) : 0;
        var local = new List<KeyValuePair<ChildIndentKey, int>>();
        for (DocumentLine line = parent.NextLine; line != null; line = line.NextLine) {
            if (remaining == 0) return false;
            remaining--;
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            if (slots.ListStart == text.Length && slots.Quote.Depth <= quoteDepth) {
                if (!strict) {
                    var gap = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
                    if (IsListRunBoundary(gap) || !IsListGap(gap, quoteDepth)) break;
                }
                if (line.LineNumber > max) return false;
                continue;
            }
            string own = ListPrefixAt(line, text, slots, moved);
            int end;
            bool inRun;
            if (InListRun(own, prefix)) {
                end = slots.ListStart;
                inRun = true;
            } else if (ListChildIndentEnd(text, prefix, slots, out end)) {
                own = text.Substring(0, end);
                inRun = true;
            } else {
                inRun = false;
            }
            if (!inRun) {
                int indent = IndentColumns(text, 0, slots.IndentEnd) + IndentColumns(text, slots.QuoteEnd, slots.ListStart);
                if (strict && indent >= parentIndent + width) return false;
                break;
            }
            if (IndentColumns(own, prefix.Length, own.Length) < width || end == text.Length) break;
            MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
            if (IsListRunBoundary(block)) return !strict && block.StateKnown;
            if (!slots.HasList && block.After.List == null) { if (strict) return false; break; }
            if (line.LineNumber > max) return false;
            var key = new ChildIndentKey { Line = line, End = end };
            if (delta < 0) {
                int origin = end < slots.QuoteEnd ? 0 : ListIndentOrigin(slots);
                string effective = end == slots.ListStart && moved != null && moved.ContainsKey(line.LineNumber)
                    ? own + text.Substring(end) : text;
                int effectiveEnd = ReferenceEquals(effective, text) ? end : own.Length;
                int priorDelta;
                staged.TryGetValue(key, out priorDelta);
                if (ChildShiftCrosses(effective, origin, effectiveEnd, priorDelta + delta)) return true;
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

    static void PlanListRenumber(TextDocument document, CommandResult result, List<DocumentLine> run, string prefix,
        Dictionary<int, ListMove> moved, int expected, DocumentLine anchor, int anchorWidth, int anchorDelta,
        int max, ref int remaining, Dictionary<ChildIndentKey, int> childIndents) {
        int firstEdit = result.Edits.Count;
        var staged = new Dictionary<ChildIndentKey, int>();
        if (anchorDelta != 0 && !StageChildIndents(document, anchor, prefix, anchorWidth, anchorDelta, moved, max, ref remaining, staged)) return;
        for (int i = 0; i < run.Count; i++) {
            DocumentLine line = run[i];
            string text = LineText(document, line);
            LineSlots slots = ParseSlots(text);
            int current = ListNumber(text, slots);
            if (expected == 0) expected = i == 0 && moved != null && moved.ContainsKey(line.LineNumber) ? 1 : Math.Max(1, current);
            if (expected > MaxListNumber) {
                result.Edits.RemoveRange(firstEdit, result.Edits.Count - firstEdit);
                return;
            }
            if (current != expected) {
                string digits = expected.ToString(CultureInfo.InvariantCulture);
                int delta = digits.Length - slots.NumberLength;
                if (delta != 0 && !StageChildIndents(document, line, prefix, MarkerContentWidth(text, slots), delta, moved, max, ref remaining, staged)) {
                    result.Edits.RemoveRange(firstEdit, result.Edits.Count - firstEdit);
                    return;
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
        MarkdownLivePreview.LineBlockInfo lineInfo = MarkdownLivePreview.ContainerBlockAt(document, line, MarkdownLivePreview.CommandBlockScanLimit);
        DocumentLine fence = pairFences ? BackspaceFenceLine(document, line, lineInfo, text, column) : null;
        if (fence != null) return MarkdownCommands.DeleteFenceBlockAtLine(document, fence, caretOffset);
        if (!lineInfo.StateKnown || lineInfo.IsVerbatim) return null;
        LineSlots slots = ParseSlots(text);

        if (slots.HasList && column == slots.ListEnd) {
            CommandResult result = new CommandResult();
            result.Add(line.Offset + slots.ListStart, slots.ListEnd - slots.ListStart, string.Empty);
            result.SelectionStart = line.Offset + slots.ListStart;
            result.SelectionLength = 0;
            MarkdownCommands.GuardSetextAfterEdits(document, result, true);
            result.SortEdits();
            return result;
        }

        if (!slots.HasList && column == slots.IndentEnd && slots.IndentEnd > 0) {
            int remove = IndentRemoveLength(text, slots.IndentEnd);
            if (remove <= 0) return null;
            CommandResult result = new CommandResult();
            result.Add(line.Offset, remove, string.Empty);
            result.SelectionStart = caretOffset - remove;
            result.SelectionLength = 0;
            MarkdownCommands.GuardSetextAfterEdits(document, result, true);
            result.SortEdits();
            return result;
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

    internal static CommandResult JoinOrdered(TextDocument document, int caretOffset, bool back) {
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
        string upperText = LineText(document, upper);
        LineSlots slots = ParseSlots(upperText);
        if (!slots.HasList || slots.Kind != ListKind.Number) return null;
        if (IsVerbatim(document, upper)) return null;
        MarkdownLivePreview.LineBlockInfo lowerBlock = MarkdownLivePreview.ContainerBlockAt(document, lower, MarkdownLivePreview.CommandBlockScanLimit);
        if (!lowerBlock.StateKnown || lowerBlock.IsFenceLine) return null;
        if (lowerBlock.IsVerbatim) return StayAt(caretOffset);
        LineSlots lowerSlots = ParseSlots(LineText(document, lower));
        if (lowerSlots.HasList && lowerSlots.ListStart == slots.ListStart &&
            !SameListKind(slots, lowerSlots)) return null;
        int number = ListNumber(upperText, slots);
        CommandResult result = new CommandResult();
        result.Add(upper.EndOffset, upper.DelimiterLength, string.Empty);
        RenumberAfter(document, result, lower, upperText.Substring(0, slots.ListStart), number + 1, 0, 0, slots.OrderedSeparator);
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
