using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal static class MarkdownTableCommands {
    internal const int MaxExpandLines = 200000;
    const string NewCell = "   ";
    const string NewDelimiterCell = " --- ";

    sealed class RowCells {
        internal readonly List<int> Starts = new List<int>();
        internal readonly List<int> Ends = new List<int>();
        internal readonly List<int> Pipes = new List<int>();
        internal int Count { get { return Starts.Count; } }
    }

    #region FindTable
#if PROBES
    internal static long DiagFindTableCalls, DiagFindTableLines;
#endif

    internal static bool FindTable(TextDocument document, int offset, out int firstLine, out int lastLine) {
        bool truncated;
        return FindTable(document, offset, out firstLine, out lastLine, out truncated);
    }

    internal static bool FindTable(TextDocument document, int offset, out int firstLine, out int lastLine, out bool truncated) {
        firstLine = 0;
        lastLine = 0;
        truncated = false;
        if (document == null || offset < 0 || offset > document.TextLength) return false;
#if PROBES
        DiagFindTableCalls++;
        DiagFindTableLines++;
#endif
        DocumentLine line = document.GetLineByOffset(offset);
        if (!IsTableRow(LineText(document, line))) return false;
        MarkdownLivePreview.TableExtentStatus status = MarkdownLivePreview.TryTableExtent(document, line, MaxExpandLines, out firstLine, out lastLine);
        if (status == MarkdownLivePreview.TableExtentStatus.Found) return true;
        if (status == MarkdownLivePreview.TableExtentStatus.Unknown) truncated = true;
        return false;
    }

    internal static bool IsHeaderRow(TextDocument document, DocumentLine header) {
        DocumentLine next = header.NextLine;
        if (next == null) return false;
        MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, header, false, MarkdownLivePreview.CommandBlockScanLimit);
        return !block.StateKnown || (block.InTable && block.After.TableHeader && !block.IsVerbatim);
    }

    internal static int CellCount(string text) {
        return SplitRow(text).Count;
    }

    internal static bool HasTablePipe(string text) {
        return MarkdownLivePreview.HasTablePipe(text);
    }

    static bool IsTableRow(string text) {
        return HasTablePipe(text);
    }

    static bool IsAsciiSpace(char c) {
        return c == ' ' || c == '\t';
    }
    #endregion

    #region CellIndexAt
    internal static int CellIndexAt(TextDocument document, int offset) {
        if (document == null || offset < 0 || offset > document.TextLength) return 0;
        DocumentLine line = document.GetLineByOffset(offset);
        string text = LineText(document, line);
        int caret = offset - line.Offset;
        if (caret > text.Length) caret = text.Length;
        return Math.Max(0, CellAt(MarkdownLivePreview.SplitCells(text), caret));
    }

    static bool DeclaredColumnAt(TextDocument document, int firstLine, int caretOffset, out int column) {
        column = -1;
        if (document == null || caretOffset < 0 || caretOffset > document.TextLength) return false;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        string text = LineText(document, line);
        List<MarkdownLivePreview.Cell> cells = MarkdownLivePreview.SplitCells(text);
        if (cells.Count == 0) return false;
        column = CellAt(cells, Math.Min(caretOffset - line.Offset, text.Length));
        return column >= 0 && column < ColumnCount(document, firstLine);
    }
    #endregion

    #region Cells
    static string LineText(TextDocument document, DocumentLine line) {
        return document.GetText(line.Offset, line.Length);
    }

    static int[] PipePositions(string text) {
        List<int> pipes = new List<int>();
        MarkdownLivePreview.SplitCells(text, pipes, null);
        return pipes.ToArray();
    }

    static bool IsSeparatorPipe(string text, int index) {
        int[] pipes = PipePositions(text);
        for (int i = 0; i < pipes.Length; i++) if (pipes[i] == index) return true;
        return false;
    }

    static RowCells SplitRow(string text) {
        RowCells cells = new RowCells();
        var pipes = new List<int>();
        List<MarkdownLivePreview.Cell> spans = MarkdownLivePreview.SplitCells(text, pipes, null);
        if (pipes.Count == 0) return cells;
        foreach (MarkdownLivePreview.Cell cell in spans) {
            cells.Starts.Add(cell.InnerStart);
            cells.Ends.Add(cell.InnerEnd);
            cells.Pipes.Add(cell.InnerEnd < text.Length ? cell.InnerEnd : -1);
        }
        return cells;
    }

    static int CellCaret(string text, int column) {
        List<MarkdownLivePreview.Cell> spans = MarkdownLivePreview.SplitCells(text);
        if (spans.Count == 0) return 0;
        if (column < 0) column = 0;
        if (column >= spans.Count) column = spans.Count - 1;
        return MarkdownLivePreview.CellEdge(spans[column], true);
    }

    internal static int EmptyCellStop(string text, int start, int end) {
        for (int i = start; i < end; i++) if (!IsAsciiSpace(text[i])) return end;
        return MarkdownLivePreview.CellCaretStart(new MarkdownLivePreview.Cell { Start=end, End=end, InnerStart=start, InnerEnd=end });
    }

    internal static int EmptyCellStopBefore(string text, int cellEnd) {
        if (text == null || cellEnd < 0 || cellEnd > text.Length) return cellEnd;
        foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
            if (cell.Start == cell.End && cell.End == cellEnd) return MarkdownLivePreview.CellCaretStart(cell);
        }
        return cellEnd;
    }

    static int CellCaretInRow(string text, RowCells cells, int column) {
        if (cells.Count == 0) return 0;
        if (column < 0) column = 0;
        if (column >= cells.Count) column = cells.Count - 1;
        int start = cells.Starts[column];
        int end = cells.Ends[column];
        bool empty = true;
        for (int i = start; i < end; i++) if (text[i] != ' ' && text[i] != '\t') { empty = false; break; }
        if (empty) return EmptyCellStop(text, start, end);
        return CellCaret(text, column);
    }

    static int ColumnCount(TextDocument document, int firstLine) {
        RowCells cells = SplitRow(LineText(document, document.GetLineByNumber(firstLine + 1)));
        if (cells.Count > 0) return cells.Count;
        return SplitRow(LineText(document, document.GetLineByNumber(firstLine))).Count;
    }

    #endregion

    #region AddRowBelow
    static string EmptyRowText(int columns, string headerText) {
        string cell = EmptyCellText(headerText);
        StringBuilder row = new StringBuilder();
        row.Append(TableIndent(headerText)).Append('|');
        for (int c = 0; c < columns; c++) row.Append(cell).Append('|');
        return row.ToString();
    }

    internal static CommandResult AddRowBelow(TextDocument document, int caretOffset) {
        int firstLine, lastLine;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine)) return null;
        DocumentLine caretLine = document.GetLineByOffset(caretOffset);
        DocumentLine insertAfter = caretLine;
        if (caretLine.LineNumber == firstLine || caretLine.LineNumber == firstLine + 1)
            insertAfter = document.GetLineByNumber(firstLine + 1);
        int columns = ColumnCount(document, firstLine);
        if (columns < 1) columns = 1;
        int column = CellIndexAt(document, caretOffset);
        int offset = insertAfter.Offset + insertAfter.Length;
        string newline = NewlineConverter.ForLine(document,insertAfter);
        string rowText = EmptyRowText(columns, LineText(document, document.GetLineByNumber(firstLine)));
        CommandResult result = new CommandResult();
        result.Add(offset, 0, newline + rowText);
        result.SelectionStart = offset + newline.Length + CellCaretInRow(rowText, SplitRow(rowText), column);
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region AddRowAtEnd
    internal static CommandResult AddRowAtEnd(TextDocument document, int caretOffset) {
        int firstLine, lastLine;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine)) return null;
        DocumentLine caretLine = document.GetLineByOffset(caretOffset);
        bool lastRow = caretLine.LineNumber == lastLine && caretLine.LineNumber != firstLine + 1;
        bool headerOnly = caretLine.LineNumber == firstLine && lastLine == firstLine + 1;
        if (!lastRow && !headerOnly) return null;
        int columns = ColumnCount(document, firstLine);
        if (columns < 1) columns = 1;
        DocumentLine header = document.GetLineByNumber(firstLine);
        string rowText = EmptyRowText(columns, LineText(document, header));
        DocumentLine last = document.GetLineByNumber(lastLine);
        string newline = NewlineConverter.ForLine(document,last);
        int offset = last.Offset + last.Length;
        CommandResult result = new CommandResult();
        result.Add(offset, 0, newline + rowText);
        result.SelectionStart = offset + newline.Length + CellCaretInRow(rowText, SplitRow(rowText), 0);
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static string EmptyCellText(string headerText) {
        RowCells cells = SplitRow(headerText);
        if (cells.Count == 0) return NewCell;
        int start = cells.Starts[0];
        int end = cells.Ends[0];
        if (end <= start) return string.Empty;
        int contentStart = start;
        while (contentStart < end && (headerText[contentStart] == ' ' || headerText[contentStart] == '\t')) contentStart++;
        int contentEnd = end;
        while (contentEnd > contentStart && (headerText[contentEnd - 1] == ' ' || headerText[contentEnd - 1] == '\t')) contentEnd--;
        if (contentStart == contentEnd) return new string(' ', end - start);
        return new string(' ', (contentStart - start) + (end - contentEnd));
    }
    #endregion

    #region RemoveRow
    internal static CommandResult RemoveRow(TextDocument document, int caretOffset) {
        int firstLine, lastLine;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine)) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        int number = line.LineNumber;
        if (number == firstLine || number == firstLine + 1) return null;
        int column = CellIndexAt(document, caretOffset);
        int removeStart = line.Offset;
        int removeEnd = line.Offset + line.Length + line.DelimiterLength;
        if (line.DelimiterLength == 0 && line.PreviousLine != null) removeStart = line.PreviousLine.EndOffset;
        DocumentLine target;
        int targetOffset;
        if (number < lastLine) {
            target = line.NextLine;
            targetOffset = removeStart;
        } else {
            target = line.PreviousLine;
            if (target.LineNumber == firstLine + 1) target = document.GetLineByNumber(firstLine);
            targetOffset = target.Offset;
        }
        string targetText = LineText(document, target);
        CommandResult result = new CommandResult();
        if (removeEnd > removeStart) result.Add(removeStart, removeEnd - removeStart, string.Empty);
        result.SelectionStart = targetOffset + CellCaretInRow(targetText, SplitRow(targetText), column);
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region InsertTableGap
    internal static CommandResult InsertTableSafely(TextDocument document, int caretOffset, int rows, int columns) {
        return InsertTableSafely(document, caretOffset, rows, columns, null);
    }

    internal static CommandResult InsertTableSafely(TextDocument document, int caretOffset, int rows, int columns, string header, string selectedNewline = NewlineConverter.DefaultNewline) {
        if (document == null || caretOffset < 0 || caretOffset > document.TextLength) return null;
        if (rows < 0 || columns < 1) return null;
        if (MarkdownLivePreview.IsVerbatimLine(document, document.GetLineByOffset(caretOffset))) return null;
        string head = String.IsNullOrEmpty(header) ? "제목" : header;
        int firstLine, lastLine;
        bool atTable = FindTable(document, caretOffset, out firstLine, out lastLine);
        if (!atTable && !LineAfterTable(document, caretOffset, out firstLine, out lastLine))
            return InsertTableOutside(document, caretOffset, rows, columns, head, selectedNewline);
        DocumentLine last = document.GetLineByNumber(lastLine);
        string newline = NewlineConverter.ForLine(document,last);
        int offset = last.EndOffset;
        StringBuilder text = new StringBuilder();
        AppendTableText(text, newline, rows, columns, head);
        if (last.NextLine == null) text.Append(newline);
        string payload = text.ToString();
        var result = MarkdownLivePreview.Session.PlanBlockPlacement(document, null, offset, 0, payload, newline, false, false, false, true);
        if (result == null || result.Edits.Count == 0) return null;
        result.SelectionStart = result.SelectionStart - payload.Length + 2;
        result.SelectionLength = head.Length + 1;
        result.SortEdits();
        return result;
    }

    static CommandResult InsertTableOutside(TextDocument document, int caretOffset, int rows, int columns, string head, string selectedNewline) {
        DocumentLine line = document.GetLineByOffset(caretOffset);
        string newline = NewlineConverter.ForLine(document, line, selectedNewline);
        int offset;
        string leading;
        MarkdownCommands.BlockStart(document, line, newline, out offset, out leading);
        StringBuilder text = new StringBuilder(leading);
        AppendTableText(text, newline, rows, columns, head);
        if (offset < document.TextLength) text.Append(newline);
        string payload = text.ToString();
        bool linewise = offset < document.TextLength && document.GetLineByOffset(offset).Offset == offset;
        CommandResult result = MarkdownLivePreview.Session.PlanBlockPlacement(document, null, offset, 0, payload, newline, false, false, linewise);
        if (result == null) {
            result = new CommandResult();
            result.Add(offset, 0, payload);
        } else if (result.Edits.Count == 0) return null;
        SourceEdit insertion = result.Edits[0];
        int payloadAt = insertion.Text.IndexOf(payload, StringComparison.Ordinal);
        if (payloadAt < 0) return null;
        result.SelectionStart = insertion.Offset + payloadAt + leading.Length + 2;
        result.SelectionLength = head.Length + 1;
        return result;
    }

    internal static bool LineAfterTable(TextDocument document, int caretOffset, out int firstLine, out int lastLine) {
        firstLine = 0;
        lastLine = 0;
        DocumentLine current = document.GetLineByOffset(caretOffset);
        DocumentLine above = current.PreviousLine;
        if (above == null || (caretOffset > current.Offset && !IsBlankText(LineText(document, current)))) return false;
        int first, last;
        if (!FindTable(document, above.Offset, out first, out last) || last != above.LineNumber) return false;
        firstLine = first;
        lastLine = last;
        return true;
    }

    static void AppendTableText(StringBuilder text, string newline, int rows, int columns, string header) {
        text.Append('|');
        for (int c = 1; c <= columns; c++) text.Append(' ').Append(header).Append(c.ToString(CultureInfo.InvariantCulture)).Append(" |");
        text.Append(newline).Append('|');
        for (int c = 0; c < columns; c++) text.Append("---|");
        for (int r = 0; r < rows; r++) {
            text.Append(newline).Append('|');
            for (int c = 0; c < columns; c++) text.Append("  |");
        }
    }
    #endregion

    #region AddColumnRight
    static int ColumnBounds(string text, int start, int end, int column, out int left, out int right) {
        int count = 0, cell = start;
        left = right = start;
        for (int p = start; p <= end; p++) {
            if (p < end) {
                if (text[p] == '\\' && p + 1 < end) { p++; continue; }
                if (text[p] != '|') continue;
            } else if (cell == start) return 0;
            if (cell == start || p == end) {
                int a = cell;
                while (a < p && IsAsciiSpace(text[a])) a++;
                if (a == p) { cell = p + 1; continue; }
            }
            left = cell;
            right = p;
            if (++count > column) break;
            cell = p + 1;
        }
        return count;
    }

    static bool IndependentTableLine(char c) {
        return c == '|' || char.IsLetter(c);
    }

    static string WholeTableCandidate(TextDocument document, int caretOffset, out int last) {
        last = 0;
        if (document != null && caretOffset >= 0 && caretOffset <= document.TextLength &&
            document.LineCount >= 2 && document.LineCount <= MarkdownLivePreview.CommandBlockScanLimit) {
            DocumentLine header = document.GetLineByNumber(1), delimiter = header.NextLine;
            DocumentLine tail = document.GetLineByNumber(document.LineCount);
            if (tail.Length == 0) tail = tail.PreviousLine;
            if (header.Length > 0 && delimiter.Length > 0 && tail.Length > 0 && (tail.NextLine == null || caretOffset < tail.NextLine.Offset) &&
                header.Length <= MarkdownLivePreview.ParseLimit && delimiter.Length <= MarkdownLivePreview.ParseLimit &&
                IndependentTableLine(document.GetCharAt(0)) && document.GetCharAt(delimiter.Offset) == '|' &&
                (tail == delimiter || IndependentTableLine(document.GetCharAt(tail.Offset))) &&
                MarkdownLivePreview.IsTableHeaderPair(LineText(document, header), LineText(document, delimiter))) {
                last = tail.LineNumber;
                return document.GetText(0, document.TextLength);
            }
        }
        return null;
    }

    static bool IndependentBodyRow(string text, int start, int length) {
        return length > 0 && length <= MarkdownLivePreview.ParseLimit && IndependentTableLine(text[start]);
    }

    static bool WholeTableBody(TextDocument document, string body) {
        DocumentLine delimiter = document.GetLineByNumber(2);
        int pos = delimiter.Offset + delimiter.TotalLength;
        for (DocumentLine row = delimiter.NextLine; row != null && pos < body.Length; row = row.NextLine) {
            int left, right;
            if (!IndependentBodyRow(body, pos, row.Length) ||
                (body[pos] != '|' && ColumnBounds(body, pos, pos + row.Length, 0, out left, out right) == 0)) return false;
            pos += row.TotalLength;
        }
        return true;
    }

    static bool ColumnRange(TextDocument document, int caretOffset, out int first, out int last, out string body) {
        body = WholeTableCandidate(document, caretOffset, out last);
        if (body != null && WholeTableBody(document, body)) { first = 1; return true; }
        body = null;
        return FindTable(document, caretOffset, out first, out last);
    }

    internal static CommandResult AddColumnRight(TextDocument document, int caretOffset) {
        int firstLine, lastLine, column;
        string source = WholeTableCandidate(document, caretOffset, out lastLine);
        if (source != null) {
            if (DeclaredColumnAt(document, 1, caretOffset, out column)) {
                CommandResult whole = InsertColumn(document, caretOffset, column, 1, lastLine, source);
                if (whole != null) return whole;
            } else if (WholeTableBody(document, source)) return null;
        }
        if (!FindTable(document, caretOffset, out firstLine, out lastLine) ||
            !DeclaredColumnAt(document, firstLine, caretOffset, out column)) return null;
        return InsertColumn(document, caretOffset, column, firstLine, lastLine, null);
    }

    static CommandResult InsertColumn(TextDocument document, int caretOffset, int column, int firstLine, int lastLine, string source) {
        DocumentLine line = document.GetLineByNumber(firstLine);
        int origin = line.Offset, offset = origin;
        bool candidate = source != null, isolated = candidate;
        if (source == null) source = document.GetText(origin, document.GetLineByNumber(lastLine).EndOffset - origin);
        var splice = new RowSplice(lastLine - firstLine + 1, 0, NewCell.Length + 1, NewDelimiterCell.Length - NewCell.Length);
        int shift = 0;
        int caret = caretOffset;
        int caretRow = document.GetLineByOffset(caretOffset).LineNumber;
        for (int n = firstLine; n <= lastLine; n++, offset += line.TotalLength, line = line.NextLine) {
            int start = offset - origin, end = start + line.Length;
            if (candidate && n > 2 && !IndependentBodyRow(source, start, line.Length)) return null;
            int left, right;
            int existing = ColumnBounds(source, start, end, column, out left, out right);
            if (existing == 0) {
                if (candidate && n > 2 && source[start] != '|') return null;
                isolated = false;
                if (n == caretRow) caret += shift;
                continue;
            }
            int at = right < end ? right + 1 : end;
            string cell = n == firstLine + 1 ? NewDelimiterCell + "|" : NewCell + "|";
            int missing = column + 1 - existing;
            if (candidate && missing > 0) {
                if (!WholeTableBody(document, source)) return null;
                candidate = false;
            }
            string prefix = "";
            if (right == end) {
                int p = end;
                while (p > start && source[p - 1] == '\\') p--;
                prefix = ((end - p) & 1) != 0 ? " |" : "|";
            }
            int added = prefix.Length + (missing + 1) * cell.Length;
            if (line.Length > MarkdownLivePreview.ParseLimit - added) isolated = false;
            splice.Append(source, at, 0, cell, prefix, missing + 1);
            if (n < caretRow) shift += added;
            else if (n == caretRow) caret = origin + at + shift + added - cell.Length + 1;
        }
        return splice.Finish(document, source, caret, 0, isolated, origin);
    }
    #endregion

    #region RemoveColumn
    static bool CanLeadTableRow(string text) {
        bool opened;
        var before = new MarkdownLivePreview.BlockState { Table = true };
        return MarkdownLivePreview.StepPastedBlock(new[] { text }, 0, null, 1, before, out opened).Table && !opened;
    }

    static bool HasSecondColumn(string source, DocumentLine line, int lastLine) {
        int row = 0;
        for (int n = line.LineNumber; n <= lastLine; n++, row += line.TotalLength, line = line.NextLine) {
            int left, right;
            int end = row + line.Length;
            if (ColumnBounds(source, row, end, 1, out left, out right) <= 1) continue;
            if (!IsBlankRange(source, left, right)) return true;
            for (int p = right + 1; p < end; p++)
                if (source[p] != '|' && !IsAsciiSpace(source[p])) return true;
        }
        return false;
    }

    internal static CommandResult RemoveColumn(TextDocument document, int caretOffset) {
        int firstLine, lastLine;
        string source;
        if (!ColumnRange(document, caretOffset, out firstLine, out lastLine, out source)) return null;
        int column;
        if (!DeclaredColumnAt(document, firstLine, caretOffset, out column)) return null;
        bool single = ColumnCount(document, firstLine) <= 1;
        DocumentLine caretLine = document.GetLineByOffset(caretOffset);
        DocumentLine line = document.GetLineByNumber(firstLine);
        int origin = line.Offset, offset = origin;
        bool isolated = source != null;
        if (source == null) source = document.GetText(origin, document.GetLineByNumber(lastLine).EndOffset - origin);
        if (single && !HasSecondColumn(source, line, lastLine)) return DeleteTable(document, caretOffset);
        var splice = isolated ? new RowSplice(lastLine - firstLine + 1, 0, 0) : null;
        CommandResult result = null;
        if (splice == null) {
            result = new CommandResult();
            result.Edits.Capacity = lastLine - firstLine + 1;
        }
        int shift = 0;
        int caret = caretOffset;
        for (int n = firstLine; n <= lastLine; n++, offset += line.TotalLength, line = line.NextLine) {
            if (single && n == firstLine + 1) {
                if (line == caretLine) caret += shift;
                continue;
            }
            int row = offset - origin, end = row + line.Length, left, right;
            if (ColumnBounds(source, row, end, column, out left, out right) <= column) {
                isolated = false;
                if (line == caretLine) caret += shift;
                continue;
            }
            if (line != caretLine && left > row &&
                (column > 0 || (right + 1 < end && source[end - 1] == '|' && source[end - 2] != '\\'))) {
                int removed = right - left + (right < end ? 1 : 0);
                if (splice != null) splice.Append(source, left, removed, "");
                else result.Add(origin + left, removed, "");
                if (offset < caretOffset) shift -= removed;
                continue;
            }
            string text = source.Substring(row, line.Length);
            int start = left - row;
            bool pipeless = column == 0 && start == 0 && (text.Length == 0 || text[0] != '|');
            if (pipeless) isolated = false;
            if (pipeless)
                while (start < right - row && (text[start] == ' ' || text[start] == '\t')) start++;
            int length = right - row - start;
            string replacement = string.Empty;
            if (right < end) {
                length++;
                if (pipeless) {
                    int next = start + length;
                    while (next < text.Length && (text[next] == ' ' || text[next] == '\t')) next++;
                    if (next == text.Length || text[next] == '|' || !CanLeadTableRow(text.Remove(start, next - start))) replacement = "|";
                    else length = next - start;
                }
            }
            string remaining = text.Remove(start, length);
            if (!HasTablePipe(remaining)) replacement = "|";
            string afterText = replacement.Length > 0 ? remaining.Insert(start, replacement) : remaining;
            bool repair = MarkdownLivePreview.SplitCells(afterText).Count == 0;
            if (repair) {
                start = 0;
                length = text.Length;
                afterText = replacement = EmptyRowText(1, text);
            }
            if (splice != null) splice.Append(source, row + start, length, replacement);
            else result.Add(offset + start, length, replacement);
            if (offset < caretLine.Offset) {
                shift += replacement.Length - length;
            } else if (line == caretLine) {
                caret = offset + shift + (repair ? CellCaretInRow(afterText, SplitRow(afterText), column) : CellCaret(afterText, column));
            }
        }
        if (splice != null) return splice.Finish(document, source, caret, 0, isolated, origin);
        result.SelectionStart = caret;
        result.Edits.Reverse();
        return result.CompactRows(document, source, origin);
    }
    #endregion

    #region DeleteTable
    internal static CommandResult DeleteTable(TextDocument document, int caretOffset) {
        int firstLine, lastLine;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine)) return null;
        DocumentLine first = document.GetLineByNumber(firstLine);
        DocumentLine last = document.GetLineByNumber(lastLine);
        int end = last.Offset + last.Length + last.DelimiterLength;
        CommandResult result = new CommandResult();
        if (end > first.Offset) result.Add(first.Offset, end - first.Offset, string.Empty);
        result.SelectionStart = first.Offset;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region TableLevel
    internal const int TableIndentUnit = 2;
    internal const string IndentNoListTip = "바로 위에 목록 항목이 없어 표를 들여쓸 수 없습니다.";
    internal const string IndentInsideTip = "표가 이미 목록 항목 안에 있어 더 들여쓸 수 없습니다.";
    internal const string OutdentNoIndentTip = "들여쓰기가 없어 표를 내어쓸 수 없습니다.";

    internal static void TableLevelState(TextDocument document, int offset, out bool canIndent, out bool canOutdent, out string indentTip, out string outdentTip) {
        canIndent = false;
        canOutdent = false;
        indentTip = null;
        outdentTip = null;
        if (document == null || offset < 0 || offset > document.TextLength) return;
        int firstLine, lastLine;
        if (!FindTable(document, offset, out firstLine, out lastLine)) return;
        TableLevelState(document, firstLine, lastLine, out canIndent, out canOutdent, out indentTip, out outdentTip);
    }

    internal static void TableLevelState(TextDocument document, int firstLine, int lastLine, out bool canIndent, out bool canOutdent, out string indentTip, out string outdentTip) {
        canIndent = false;
        canOutdent = false;
        indentTip = null;
        outdentTip = null;
        if (document == null || firstLine < 1 || lastLine < firstLine || lastLine > document.LineCount) return;
        MarkdownLivePreview.LineBlockInfo block;
        if (!TryTableListContext(document, firstLine, out block)) return;
        canIndent = PlanTableLevel(document, firstLine, lastLine, true, block) != null;
        canOutdent = PlanTableLevel(document, firstLine, lastLine, false, block) != null;
        if (!canIndent) indentTip = TableListCandidate(block) == null ? IndentNoListTip : IndentInsideTip;
        if (!canOutdent) outdentTip = OutdentNoIndentTip;
    }

    internal static bool CanIndentTable(TextDocument document, int offset) {
        bool canIndent, canOutdent;
        string indentTip, outdentTip;
        TableLevelState(document, offset, out canIndent, out canOutdent, out indentTip, out outdentTip);
        return canIndent;
    }

    internal static bool CanOutdentTable(TextDocument document, int offset) {
        bool canIndent, canOutdent;
        string indentTip, outdentTip;
        TableLevelState(document, offset, out canIndent, out canOutdent, out indentTip, out outdentTip);
        return canOutdent;
    }

    internal static CommandResult IndentTable(TextDocument document, int selectionStart, int selectionLength) {
        return TableLevelEdit(document, selectionStart, selectionStart, selectionLength, true);
    }

    internal static CommandResult OutdentTable(TextDocument document, int selectionStart, int selectionLength) {
        return TableLevelEdit(document, selectionStart, selectionStart, selectionLength, false);
    }

    internal static CommandResult IndentTable(TextDocument document, int targetOffset, int selectionStart, int selectionLength) {
        return TableLevelEdit(document, targetOffset, selectionStart, selectionLength, true);
    }

    internal static CommandResult OutdentTable(TextDocument document, int targetOffset, int selectionStart, int selectionLength) {
        return TableLevelEdit(document, targetOffset, selectionStart, selectionLength, false);
    }

    sealed class TableLevelPlan {
        internal int FirstLine;
        internal int LastLine;
        internal string New;
        internal bool DropUnit;
        internal int BlankLine;
        internal int BlankRemove;
        internal string BlankInsert;
    }

    static CommandResult TableLevelEdit(TextDocument document, int targetOffset, int selectionStart, int selectionLength, bool indent) {
        if (document == null || selectionStart < 0 || selectionLength < 0 || targetOffset < 0) return null;
        if (selectionStart > document.TextLength || selectionLength > document.TextLength - selectionStart || targetOffset > document.TextLength) return null;
        int firstLine, lastLine;
        if (!FindTable(document, targetOffset, out firstLine, out lastLine)) return null;
        MarkdownLivePreview.LineBlockInfo block;
        if (!TryTableListContext(document, firstLine, out block)) return null;
        TableLevelPlan plan = PlanTableLevel(document, firstLine, lastLine, indent, block);
        if (plan == null) return null;
        CommandResult result = new CommandResult();
        for (int number = plan.FirstLine; number <= plan.LastLine; number++) {
            DocumentLine line = document.GetLineByNumber(number);
            string text = LineText(document, line);
            int remove = LeadingIndentLength(text);
            string replacement;
            if (plan.DropUnit) replacement = DropIndentUnit(text.Substring(0, remove));
            else replacement = plan.New;
            if (remove == replacement.Length && string.CompareOrdinal(text.Substring(0, remove), replacement) == 0) continue;
            result.Add(line.Offset, remove, replacement);
        }
        if (plan.BlankLine > 0) {
            DocumentLine blank = document.GetLineByNumber(plan.BlankLine);
            result.Add(blank.Offset, plan.BlankRemove, plan.BlankInsert);
        }
        if (result.Edits.Count == 0) return null;
        MapTableSelection(result, selectionStart, selectionStart + selectionLength);
        return result;
    }

    static TableLevelPlan PlanTableLevel(TextDocument document, int firstLine, int lastLine, bool indent, MarkdownLivePreview.LineBlockInfo block) {
        if (firstLine < 1 || lastLine < firstLine || lastLine > document.LineCount) return null;
        DocumentLine first = document.GetLineByNumber(firstLine);
        string firstText = LineText(document, first);
        string oldIndent = TableIndent(firstText);
        TableLevelPlan plan = new TableLevelPlan();
        plan.FirstLine = firstLine;
        plan.LastLine = lastLine;
        int column = IndentWidth(oldIndent);
        MarkdownLivePreview.ListState candidate = TableListCandidate(block);
        if (indent) {
            if (candidate == null || column >= candidate.Content) return null;
            plan.New = TableListContentIndent(document, candidate);
        } else {
            if (column <= 0) return null;
            if (candidate == null) {
                plan.DropUnit = true;
                return plan;
            }
            MarkdownLivePreview.ListState owner = TableEditOwner(candidate, column);
            plan.New = owner == null || owner.Parent == null ? string.Empty : TableListContentIndent(document, owner.Parent);
            DocumentLine next = document.GetLineByNumber(lastLine).NextLine;
            if (next != null && next.Length > 0) {
                string text = LineText(document, next);
                if (IsBlankText(text) && IndentWidth(text) >= column) {
                    plan.BlankLine = next.LineNumber;
                    plan.BlankRemove = text.Length;
                    plan.BlankInsert = plan.New;
                }
            }
        }
        return plan;
    }

    static bool TryTableListContext(TextDocument document, int firstLine, out MarkdownLivePreview.LineBlockInfo block) {
        DocumentLine line = document.GetLineByNumber(firstLine);
        block = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
        return block.StateKnown && block.InTable && !block.IsVerbatim;
    }

    static MarkdownLivePreview.ListState TableListCandidate(MarkdownLivePreview.LineBlockInfo block) {
        return block.Before.Quote == 0 ? block.Before.List : null;
    }

    static MarkdownLivePreview.ListState TableEditOwner(MarkdownLivePreview.ListState candidate, int column) {
        for (var item = candidate; item != null; item = item.Parent)
            if (column >= item.Content) return item;
        return null;
    }

    static string TableListContentIndent(TextDocument document, MarkdownLivePreview.ListState item) {
        string indent = item.Start == null ? string.Empty : TableIndent(LineText(document, item.Start));
        if (IndentWidth(indent) != item.Indent) indent = new string(' ', item.Indent);
        return indent + new string(' ', item.Content - item.Indent);
    }

    internal static string TableIndent(string text) {
        return text.Substring(0, LeadingIndentLength(text));
    }

    static int LeadingIndentLength(string text) {
        int i = 0;
        while (i < text.Length && IsAsciiSpace(text[i])) i++;
        return i;
    }

    static bool IsBlankText(string text) {
        for (int i = 0; i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return false;
        return true;
    }

    static int IndentWidth(string indent) {
        int width = 0;
        for (int i = 0; i < indent.Length; i++) width += indent[i] == '\t' ? 4 : 1;
        return width;
    }

    static string DropIndentUnit(string indent) {
        if (indent.Length == 0) return string.Empty;
        if (indent[0] == '\t') return indent.Substring(1);
        int spaces = 0;
        while (spaces < indent.Length && spaces < TableIndentUnit && indent[spaces] == ' ') spaces++;
        return indent.Substring(spaces);
    }

    static int MapTablePosition(List<SourceEdit> edits, int position, bool includeInsertionAtPosition) {
        int delta = 0;
        for (int i = 0; i < edits.Count; i++) {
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

    static void MapTableSelection(CommandResult result, int originalStart, int originalEnd) {
        bool caret = originalStart == originalEnd;
        int start = MapTablePosition(result.Edits, originalStart, true);
        int end = MapTablePosition(result.Edits, originalEnd, caret);
        if (end < start) end = start;
        result.SelectionStart = start;
        result.SelectionLength = end - start;
        result.SortEdits();
    }
    #endregion

    #region ParagraphAfter
    internal static CommandResult ParagraphAfter(TextDocument document, int caretOffset) {
        int firstLine, lastLine;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine)) return null;
        DocumentLine last = document.GetLineByNumber(lastLine);
        string newline = NewlineConverter.ForLine(document,last);
        DocumentLine next = last.NextLine;
        CommandResult result = new CommandResult();
        int caret;
        if (next == null) {
            result.Add(last.EndOffset, 0, newline + newline);
            caret = last.EndOffset + newline.Length;
        } else if (next.Length == 0) {
            caret = next.Offset;
        } else {
            result.Add(last.EndOffset, last.DelimiterLength, newline + newline);
            caret = last.EndOffset + newline.Length;
        }
        result.SelectionStart = caret;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    internal static CommandResult ParagraphAfterGap(TextDocument document, int caretOffset) {
        int firstLine, lastLine;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine)) return null;
        DocumentLine last = document.GetLineByNumber(lastLine);
        string newline = NewlineConverter.ForLine(document,last);
        CommandResult result = new CommandResult();
        result.Add(last.EndOffset, 0, newline + newline);
        result.SelectionStart = last.EndOffset + newline.Length * 2;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region EnterOutsideTable
    internal static CommandResult EnterOutsideTable(TextDocument document, int selectionStart, int selectionLength) {
        return EnterOutsideTable(document, selectionStart, selectionLength, true);
    }
    internal static CommandResult EnterOutsideTable(TextDocument document, int selectionStart, int selectionLength, bool keyEnter, int drawnCells = -1) {
        if (document == null || selectionStart < 0 || selectionLength != 0) return null;
        if (selectionStart > document.TextLength) return null;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        int column = selectionStart - line.Offset;
        int firstLine, lastLine;
        if (!FindTable(document, selectionStart, out firstLine, out lastLine)) return null;
        string row = LineText(document, line);
        List<int> pipes = new List<int>();
        MarkdownLivePreview.SplitCells(row, pipes, null);
        bool leadingPipe = pipes.Count > 0 && IsBlankRange(row, 0, pipes[0]);
        bool trailingPipe = pipes.Count > 0 && IsBlankRange(row, pipes[pipes.Count - 1] + 1, row.Length);
        if (column == 0 && line.LineNumber <= firstLine + 1) {
            bool pipelessHeaderStart = !keyEnter && line.LineNumber == firstLine && !leadingPipe;
            if (!pipelessHeaderStart) return AboveTable(document, document.GetLineByNumber(firstLine));
        }
        if (line.LineNumber == lastLine || (keyEnter && line.LineNumber == firstLine && lastLine == firstLine + 1)) {
            DocumentLine last = document.GetLineByNumber(lastLine);
            if (column == line.Length && (keyEnter || trailingPipe || line.LineNumber == firstLine + 1)) return BelowTable(document, last);
            if (keyEnter) {
                RowCells cells = SplitRow(row);
                if (cells.Count > 0) {
                    int lastIndex = drawnCells > 0 && drawnCells < cells.Count ? drawnCells - 1 : cells.Count - 1;
                    int contentEnd = TrimEnd(row, cells.Starts[lastIndex], cells.Ends[lastIndex]);
                    if (column >= contentEnd && IsBlankRange(row, contentEnd, column)) return BelowTable(document, last);
                }
            }
        }
        if (column > 0 && line.LineNumber == firstLine + 1) return KeepCaret(selectionStart);
        return null;
    }

    static CommandResult KeepCaret(int caret) {
        CommandResult result = new CommandResult();
        result.SelectionStart = caret;
        result.SelectionLength = 0;
        return result;
    }

    static CommandResult AboveTable(TextDocument document, DocumentLine header) {
        CommandResult result = new CommandResult();
        result.Add(header.Offset, 0, NewlineConverter.ForLine(document,header));
        result.SelectionStart = header.Offset;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static CommandResult BelowTable(TextDocument document, DocumentLine last) {
        string newline = NewlineConverter.ForLine(document,last);
        DocumentLine next = last.NextLine;
        CommandResult result = new CommandResult();
        int at;
        int caret;
        if (next == null) {
            at = last.EndOffset;
            caret = at + newline.Length;
        } else {
            at = next.Offset;
            caret = at;
        }
        result.Add(at, 0, newline);
        result.SelectionStart = caret;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region CellEditing
    internal const string CellBreak = "<br>";

    internal static List<MarkdownLivePreview.Cell> CellsAt(TextDocument document, int offset) {
        if (document == null || offset < 0 || offset > document.TextLength) return null;
        DocumentLine line = document.GetLineByOffset(offset);
        string text = LineText(document, line);
        if (!IsTableRow(text)) return null;
        List<MarkdownLivePreview.Cell> cells = MarkdownLivePreview.SplitCells(text);
        return cells.Count == 0 ? null : cells;
    }

    static int CellAt(List<MarkdownLivePreview.Cell> cells, int relative) {
        int owned = MarkdownLivePreview.OwningCellAt(cells, relative);
        if (owned >= 0) return owned;
        for (int c = 0; c < cells.Count; c++) {
            int innerStart, innerEnd;
            MarkdownLivePreview.CellBounds(cells, c, out innerStart, out innerEnd);
            if (relative <= innerEnd) return c;
        }
        return cells.Count - 1;
    }

    internal static int CellIndexAtPadding(string text, List<MarkdownLivePreview.Cell> cells, int relative) {
        if (text == null || cells == null || cells.Count == 0) return -1;
        return MarkdownLivePreview.OwningCellAt(cells, relative);
    }

    static int ClampIntoCell(List<MarkdownLivePreview.Cell> cells, int relative) { return ClampIntoCell(cells, relative, null); }
    internal static int ClampIntoCell(List<MarkdownLivePreview.Cell> cells, int relative, string rowText) {
        if (cells == null || cells.Count == 0) return relative;
        int owned = MarkdownLivePreview.OwningCellAt(cells, relative);
        if (owned >= 0) {
            MarkdownLivePreview.Cell cell = cells[owned];
            if (cell.Start == cell.End) return MarkdownLivePreview.CellCaretStart(cell);
            return relative < cell.Start ? cell.Start : relative;
        }
        for (int c = 0; c < cells.Count; c++) {
            int innerStart, innerEnd;
            MarkdownLivePreview.CellBounds(cells, c, out innerStart, out innerEnd);
            if (relative < innerStart) return MarkdownLivePreview.CellCaretStart(cells[c]);
        }
        MarkdownLivePreview.Cell last = cells[cells.Count - 1];
        return last.Start == last.End ? MarkdownLivePreview.CellCaretStart(last) : last.End;
    }

    static CommandResult CaretOnly(int offset) {
        CommandResult result = new CommandResult();
        result.SelectionStart = offset;
        result.SelectionLength = 0;
        return result;
    }

    static CommandResult DeleteRange(int offset, int length) {
        CommandResult result = new CommandResult();
        if (length > 0) result.Add(offset, length, string.Empty);
        result.SelectionStart = offset;
        result.SelectionLength = 0;
        return result;
    }

    static int CellBreakBoundary(string text, int at, bool before) {
        if (before ? at == 0 || text[at - 1] != '>' : at == text.Length || text[at] != '<') return -1;
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.InlineTokens(text, 0, true)) {
            InlineHtml.Tag tag = token.Tag;
            if (tag == null || tag.Closing || tag.Name != "br") continue;
            if (before ? tag.End == at : tag.Start == at) return before ? tag.Start : tag.End;
        }
        return -1;
    }

    internal static bool HasPipeAfterBackslashes(TextDocument document, int lineEnd, int offset) {
        int p = offset;
        while (p < lineEnd && document.GetCharAt(p) == '\\') p++;
        return p < lineEnd && document.GetCharAt(p) == '|';
    }

    static bool HasPipeAfterBackslashes(string row, int offset) {
        int p = offset;
        while (p < row.Length && row[p] == '\\') p++;
        return p < row.Length && row[p] == '|';
    }

    internal static string EnsureCellReplacementPipeParity(string row, int replaceStart, int replaceEnd, string replacement, ref int caret) {
        if (row == null || replacement == null || replaceStart < 0 || replaceEnd < replaceStart || replaceEnd > row.Length) return replacement;
        if (!HasPipeAfterBackslashes(row, replaceEnd)) return replacement;
        int before = 0;
        for (int p = replaceEnd - 1; p >= 0 && row[p] == '\\'; p--) before++;
        int after = 0;
        for (int p = replacement.Length - 1; p >= 0 && replacement[p] == '\\'; p--) after++;
        if (after == replacement.Length)
            for (int p = replaceStart - 1; p >= 0 && row[p] == '\\'; p--) after++;
        if (((before ^ after) & 1) == 0) return replacement;
        if (caret >= replacement.Length) caret = replacement.Length + 1;
        return replacement + "\\";
    }

    internal static bool NeedsCellInsertGuard(TextDocument document, int selectionStart, int selectionLength, string value) {
        if (!string.IsNullOrEmpty(value) && (value.IndexOf('|') >= 0 || value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0 || value[value.Length - 1] == '\\')) return true;
        if (document == null || selectionStart < 0 || selectionStart > document.TextLength) return false;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        int lineEnd = line.Offset + line.Length;
        return HasPipeAfterBackslashes(document, lineEnd, Math.Min(selectionStart + Math.Max(0, selectionLength), lineEnd));
    }

    internal static string CellInsertText(TextDocument document, int selectionStart, int selectionLength, string value, List<MarkdownLivePreview.Cell> cells) {
        bool refused, hasCellBreak;
        return CellInsertCore(document, selectionStart, selectionLength, value, cells, true, out refused, out hasCellBreak);
    }

    internal static bool TryCellInsertText(TextDocument document, int selectionStart, int selectionLength, string value, out string serialized, bool trailingEmptyCheck = true) {
        bool hasCellBreak;
        return TryCellInsertText(document, selectionStart, selectionLength, value, out serialized, out hasCellBreak, trailingEmptyCheck);
    }

    internal static bool TryCellInsertText(TextDocument document, int selectionStart, int selectionLength, string value, out string serialized, out bool hasCellBreak, bool trailingEmptyCheck = true) {
        List<MarkdownLivePreview.Cell> cells = null;
        if (document != null && selectionStart >= 0 && selectionStart <= document.TextLength) {
            DocumentLine line = document.GetLineByOffset(selectionStart);
            cells = MarkdownLivePreview.SplitCells(LineText(document, line));
        }
        return TryCellInsertText(document, selectionStart, selectionLength, value, cells, out serialized, out hasCellBreak, trailingEmptyCheck);
    }

    internal static bool TryCellInsertText(TextDocument document, int selectionStart, int selectionLength, string value, List<MarkdownLivePreview.Cell> cells, out string serialized, bool trailingEmptyCheck = true) {
        bool hasCellBreak;
        return TryCellInsertText(document, selectionStart, selectionLength, value, cells, out serialized, out hasCellBreak, trailingEmptyCheck);
    }

    internal static bool TryCellInsertText(TextDocument document, int selectionStart, int selectionLength, string value, List<MarkdownLivePreview.Cell> cells, out string serialized, out bool hasCellBreak, bool trailingEmptyCheck = true) {
        bool refused;
        string text = CellInsertCore(document, selectionStart, selectionLength, value, cells, trailingEmptyCheck, out refused, out hasCellBreak);
        serialized = refused ? null : text;
        return !refused;
    }

    static string CellInsertCore(TextDocument document, int selectionStart, int selectionLength, string value, List<MarkdownLivePreview.Cell> cells, bool allowTrailingEmptyCheck, out bool refused, out bool hasCellBreak) {
        refused = false;
        hasCellBreak = false;
        if (value == null) return string.Empty;
        string canonical = value.Replace("\r\n", "\n").Replace('\r', '\n');
        bool trailingEmptyCheck = allowTrailingEmptyCheck && canonical.Length == 0 && selectionLength > 0 && document != null && cells != null && cells.Count > 0 && selectionStart >= 0 && selectionStart <= document.TextLength;
        if (NeedsCellInsertGuard(document, selectionStart, selectionLength, canonical) || trailingEmptyCheck) {
            int insertOffset = document != null ? Math.Min(selectionStart, document.TextLength) : 0;
            int lineOffset = 0;
            int lineEnd = document != null ? document.TextLength : 0;
            int replaceEnd = insertOffset;
            bool singleCellEmpty = false;
            bool located = false;
            if (document != null && cells != null && cells.Count > 0 && selectionStart >= 0 && selectionStart <= document.TextLength) {
                located = true;
                DocumentLine line = document.GetLineByOffset(selectionStart);
                lineOffset = line.Offset;
                lineEnd = line.Offset + line.Length;
                int relative = selectionStart - line.Offset;
                if (selectionLength <= 0) {
                    int at = ClampIntoCell(cells, relative, LineText(document, line));
                    insertOffset = line.Offset + at;
                    replaceEnd = insertOffset;
                } else {
                    int end = Math.Min(selectionStart + selectionLength, line.Offset + line.Length) - line.Offset;
                    int first = CellAt(cells, relative), last = CellAt(cells, end);
                    if (first >= 0 && first < cells.Count && first == last) {
                        int cellStart = Math.Max(0, Math.Min(line.Length, cells[first].Start));
                        int cellEnd = Math.Max(cellStart, Math.Min(line.Length, cells[first].End));
                        if (relative >= cellStart && end <= cellEnd) {
                            int clampedStart = Math.Max(cellStart, Math.Min(cellEnd, relative));
                            insertOffset = line.Offset + clampedStart;
                        }
                        singleCellEmpty = selectionStart + selectionLength <= lineEnd;
                    }
                    replaceEnd = Math.Min(selectionStart + selectionLength, lineEnd);
                }
            }
            if (!trailingEmptyCheck || singleCellEmpty) {
                int backslashes = 0;
                if (document != null) {
                    for (int p = insertOffset - 1; p >= lineOffset && document.GetCharAt(p) == '\\'; p--) {
                        backslashes++;
                    }
                }
                bool altersCode;
                string serialized = SerializeCellContent(canonical, ref backslashes, false, out altersCode, out hasCellBreak);
                bool padded = NeedsTrailingBackslashBeforePipe(document, lineOffset, lineEnd, replaceEnd, backslashes);
                if (padded) serialized += "\\";
                if (located && (altersCode || padded)) refused = BreaksCodeBackslashes(LineText(document, document.GetLineByOffset(lineOffset)), cells, insertOffset - lineOffset, replaceEnd - lineOffset, altersCode);
                return serialized;
            }
        }
        hasCellBreak = canonical.IndexOf('\n') >= 0;
        return canonical.Replace("\n", CellBreak);
    }

    static bool BreaksCodeBackslashes(string row, List<MarkdownLivePreview.Cell> cells, int start, int end, bool altersCode) {
        int cell = CellAt(cells, start);
        if (cell < 0 || cell >= cells.Count) return false;
        int openStart, openLen, closeStart;
        if (!CodeSpanAround(row, cells[cell].Start, cells[cell].End, start, out openStart, out openLen, out closeStart)) return false;
        if (altersCode) return true;
        if (end == closeStart + openLen) return true;
        int endOpen, endLen, endClose;
        return CodeSpanAround(row, cells[cell].Start, cells[cell].End, end, out endOpen, out endLen, out endClose) && endOpen == openStart && end < endClose;
    }

    internal static string SerializeTableCell(string value, bool beforeDelimiter = true) {
        int backslashes = 0;
        bool altersCode;
        string escaped = SerializeCellContent(value, ref backslashes, false, out altersCode);
        return beforeDelimiter && (backslashes & 1) != 0 ? escaped + "\\" : escaped;
    }

    internal static string SerializeCellContent(string value, ref int backslashes, bool replacesPipe, out bool altersCode) {
        bool hasCellBreak;
        return SerializeCellContent(value, ref backslashes, replacesPipe, out altersCode, out hasCellBreak);
    }

    internal static string SerializeCellContent(string value, ref int backslashes, bool replacesPipe, out bool altersCode, out bool hasCellBreak) {
        value = value.Replace("\r\n", "\n").Replace('\r', '\n');
        altersCode = false;
        hasCellBreak = false;
        var escaped = new StringBuilder(value.Length + 8);
        foreach (char c in value) {
            if (c == '|') {
                if ((backslashes & 1) == 0) escaped.Append('\\');
                else if (!replacesPipe) altersCode = true;
            }
            if (c == '\n') {
                if ((backslashes & 1) != 0) { escaped.Append('\\'); altersCode = true; }
                escaped.Append(CellBreak);
                hasCellBreak = true;
            } else escaped.Append(c);
            backslashes = c == '\\' ? backslashes + 1 : 0;
            replacesPipe = false;
        }
        return escaped.ToString();
    }

    internal static string SerializeTableRows(IEnumerable<string[]> rows, int columns) {
        var result = new StringBuilder();
        foreach (string[] row in rows) {
            bool first = result.Length == 0;
            if (!first) result.Append('\n');
            result.Append("| ");
            for (int i = 0; i < columns; i++) {
                if (i > 0) result.Append(" | ");
                if (!string.IsNullOrEmpty(row[i])) result.Append(SerializeTableCell(row[i]));
            }
            result.Append(" |");
            if (!first) continue;
            result.Append("\n| ");
            for (int i = 0; i < columns; i++) result.Append(i == 0 ? "---" : " | ---");
            result.Append(" |");
        }
        return result.ToString();
    }

    internal static bool NeedsTrailingBackslashBeforePipe(TextDocument document, int lineOffset, int lineEnd, int replaceEnd, int trailingBackslashes) {
        if (document == null || replaceEnd < lineOffset || replaceEnd >= lineEnd) return false;
        int afterBackslashes = 0;
        int p = replaceEnd;
        while (p < lineEnd && document.GetCharAt(p) == '\\') {
            afterBackslashes++;
            p++;
        }
        if (p >= lineEnd || document.GetCharAt(p) != '|') return false;
        int oldRun = 0;
        for (int q = p - 1; q >= lineOffset && document.GetCharAt(q) == '\\'; q--) oldRun++;
        int newRun = trailingBackslashes + afterBackslashes;
        return ((oldRun ^ newRun) & 1) != 0;
    }

    internal static bool CellParityChangesCode(string row, int position) {
        int open, run, close;
        return CodeSpanAround(row, 0, row.Length, position, out open, out run, out close);
    }

    static bool CodeSpanAround(string row, int cellStart, int cellEnd, int pos, out int openStart, out int openLen, out int closeStart) {
        openStart = -1; openLen = 0; closeStart = -1;
        if (row == null || pos < cellStart || pos > cellEnd || row.IndexOf('`') < 0) return false;
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.InlineTokens(row, cellStart, true)) {
            if (token.Start >= cellEnd) break;
            if (token.Kind != MarkdownLivePreview.InlineTokenKind.Code || token.End > cellEnd) continue;
            int run = token.DelimiterLength, close = token.End - run;
            if (pos < token.Start + run || pos > close) continue;
            openStart = token.Start; openLen = run; closeStart = close;
            return true;
        }
        return false;
    }

    static void SettleCodeSpanCaret(string row, int contentStart, int closeStart, ref int from, ref int to) {
        if (from != to) return;
        while (from > contentStart && from < closeStart && row[from - 1] == '`' && row[from] == '`') from--;
        to = from;
    }

    static CommandResult CodeSpanBreak(int lineOffset, string row, int innerStart, int innerEnd, int openStart, int openLen, int closeStart,
        int from, int to, string[] pasted = null) {
        string ticks = row.Substring(openStart, openLen);
        int contentStart = openStart + openLen;
        SettleCodeSpanCaret(row, contentStart, closeStart, ref from, ref to);
        int pad = MarkdownInlineSpans.CodePadding(row, contentStart, closeStart);
        int first = contentStart + pad, end = closeStart - pad;
        int headEnd = Math.Min(end, Math.Max(first, from)), tailStart = Math.Min(end, Math.Max(first, to));
        string head = row.Substring(first, headEnd - first), tail = row.Substring(tailStart, end - tailStart);
        string[] parts = pasted ?? new[] { "", "" };
        int last = parts.Length - 1;
        var body = new StringBuilder().Append(row, innerStart, openStart - innerStart);
        int cellCaret = 0;
        for (int i = 0; i <= last; i++) {
            if (i > 0) body.Append(CellBreak);
            string content = parts[i];
            if (i == 0) content = head + content;
            if (i == last) {
                content += tail;
                cellCaret = body.Length;
            }
            if (content.Length == 0) continue;
            string open, close;
            int width = MarkdownInlineSpans.CodeFence(content, out open, out close);
            if (width != openLen) {
                bool padded = open.Length > width;
                if (MarkdownInlineSpans.CodeFenceFits(padded ? " " + content + " " : content, openLen)) {
                    open = padded ? ticks + " " : ticks;
                    close = padded ? " " + ticks : ticks;
                } else if (parts[i].IndexOf('`') >= 0) return null;
            }
            if (i == last) cellCaret += open.Length + parts[i].Length;
            body.Append(open).Append(content).Append(close);
        }
        int after = closeStart + openLen;
        body.Append(row, after, innerEnd - after);
        string updated = EnforceCellPipeParity(body.ToString(), innerEnd < row.Length && row[innerEnd] == '|', ref cellCaret);
        if (pasted != null && (updated == null || updated.Length != body.Length)) return null;
        if (updated == null) return new CommandResult { SelectionStart=lineOffset + from, SelectionLength=to - from };
        CommandResult result = new CommandResult();
        AddMinimalDiff(result, lineOffset + innerStart, row.Substring(innerStart, innerEnd - innerStart), updated);
        result.SelectionStart = lineOffset + innerStart + cellCaret;
        return result;
    }

    static CommandResult PlanCodeSpanPaste(TextDocument document, int selectionStart, int selectionLength, string insert, List<MarkdownLivePreview.Cell> cells, out bool refused) {
        refused = false;
        bool multiline = insert.IndexOf('\n') >= 0 || insert.IndexOf('\r') >= 0;
        if (!multiline && (selectionLength > 0 || insert.IndexOf('`') < 0)) return null;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        int relative = selectionStart - line.Offset;
        int end = relative + selectionLength;
        if (selectionLength > 0 && document.GetLineByOffset(Math.Min(selectionStart + selectionLength, document.TextLength)).LineNumber != line.LineNumber) return null;
        int cell = CellAt(cells, relative);
        if (cell < 0 || cell >= cells.Count) return null;
        if (selectionLength > 0) {
            if (cell != CellAt(cells, end) || relative < cells[cell].Start || end > cells[cell].End) return null;
        } else {
            relative = ClampIntoCell(cells, relative, LineText(document, line));
            end = relative;
            cell = CellAt(cells, relative);
            if (cell < 0 || cell >= cells.Count) return null;
        }
        string row = LineText(document, line);
        int openStart, openLen, closeStart, endOpen, endLen, endClose;
        if (!CodeSpanAround(row, cells[cell].Start, cells[cell].End, relative, out openStart, out openLen, out closeStart)) return null;
        if (!CodeSpanAround(row, cells[cell].Start, cells[cell].End, end, out endOpen, out endLen, out endClose) || endOpen != openStart) return null;
        string[] parts = insert.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int last = parts.Length - 1;
        int backslashes = 0;
        for (int p = relative - 1; p >= 0 && row[p] == '\\'; p--) backslashes++;
        for (int i = 0; i <= last; i++) {
            int lead = i == 0 ? backslashes : 0;
            bool altersCode;
            parts[i] = SerializeCellContent(parts[i], ref lead, false, out altersCode);
            if (altersCode) { refused = true; return null; }
        }
        if (!multiline) {
            int contentStart = openStart + openLen;
            string raw = row.Substring(contentStart, relative - contentStart) + parts[0] + row.Substring(end, closeStart - end);
            refused = !MarkdownInlineSpans.CodeFenceFits(raw, openLen);
            return null;
        }
        int left, right;
        MarkdownLivePreview.CellBounds(cells, cell, out left, out right);
        CommandResult plan = CodeSpanBreak(line.Offset, row, left, right, openStart, openLen, closeStart, relative, end, parts);
        refused = plan == null;
        return plan;
    }

    internal static CommandResult EnterInCell(TextDocument document, int selectionStart, int selectionLength, List<MarkdownLivePreview.Cell> cells) {
        return EnterInCell(document, selectionStart, selectionLength, cells, -1, null);
    }

    static List<MarkdownLivePreview.Cell> CappedCells(DocumentLine line, List<MarkdownLivePreview.Cell> cells, Func<DocumentLine, int> editableCellCount) {
        if (cells == null || cells.Count == 0 || editableCellCount == null || line == null) return cells;
        int limit = editableCellCount(line);
        if (limit <= 0 || limit >= cells.Count) return cells;
        return cells.GetRange(0, limit);
    }

    internal static CommandResult EnterInCell(TextDocument document, int selectionStart, int selectionLength, List<MarkdownLivePreview.Cell> cells, int settledColumn,
        Func<DocumentLine, int> editableCellCount = null) {
        if (document == null || cells == null || cells.Count == 0) return null;
        if (selectionStart < 0 || selectionLength < 0) return null;
        if (selectionStart > document.TextLength || selectionLength > document.TextLength - selectionStart) return null;
        if (SelectionCoversWholeTables(document, selectionStart, selectionLength)) return null;
        int selectionEnd = selectionStart + selectionLength;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        cells = CappedCells(line, cells, editableCellCount);
        if (selectionLength > 0 && document.GetLineByOffset(Math.Min(selectionEnd, document.TextLength)).LineNumber != line.LineNumber)
            return EnterOverSelection(document, selectionStart, selectionLength, null, editableCellCount);
        if (selectionLength == 0) {
            string rowText = LineText(document, line);
            int at = line.Offset + ClampIntoCell(cells, settledColumn >= 0 ? Math.Min(settledColumn, rowText.Length) : selectionStart - line.Offset, rowText);
            if (settledColumn < 0) {
                int edge = MarkdownStructuralInput.MarkerRunEdge(rowText, at - line.Offset, true);
                if (edge != at - line.Offset) at = line.Offset + ClampIntoCell(cells, edge, rowText);
            }
            int cellIndex = CellAt(cells, at - line.Offset);
            if (cellIndex >= 0) {
                int openStart, openLen, closeStart;
                if (CodeSpanAround(rowText, cells[cellIndex].Start, cells[cellIndex].End, at - line.Offset, out openStart, out openLen, out closeStart)) {
                    int relative = at - line.Offset;
                    int pad = MarkdownInlineSpans.CodePadding(rowText, openStart + openLen, closeStart);
                    if (relative <= openStart + openLen + pad) at = line.Offset + openStart;
                    else if (relative >= closeStart - pad) at = line.Offset + closeStart + openLen;
                    else {
                        int codeCellStart, codeCellEnd;
                        MarkdownLivePreview.CellBounds(cells, cellIndex, out codeCellStart, out codeCellEnd);
                        return CodeSpanBreak(line.Offset, rowText, codeCellStart, codeCellEnd, openStart, openLen, closeStart, relative, relative);
                    }
                }
            }
            string cellBreak;
            if (!TryCellInsertText(document, at, 0, "\n", cells, out cellBreak)) return CaretOnly(selectionStart);
            return ReplaceInCell(line.Offset, rowText, cells, at - line.Offset, at - line.Offset, cellBreak.TrimEnd('\\'));
        }
        int firstCell = CellAt(cells, selectionStart - line.Offset);
        int lastCell = CellAt(cells, selectionEnd - line.Offset);
        int enterCellStart, enterCellEnd;
        MarkdownLivePreview.CellBounds(cells, firstCell, out enterCellStart, out enterCellEnd);
        if (firstCell == lastCell && selectionStart - line.Offset >= enterCellStart && selectionEnd - line.Offset <= enterCellEnd) {
            string spanRow = LineText(document, line);
            int spanOpen, spanLen, spanClose, endOpen, endLen, endClose;
            if (CodeSpanAround(spanRow, cells[firstCell].Start, cells[firstCell].End, selectionStart - line.Offset, out spanOpen, out spanLen, out spanClose)
                && CodeSpanAround(spanRow, cells[firstCell].Start, cells[firstCell].End, selectionEnd - line.Offset, out endOpen, out endLen, out endClose)
                && endOpen == spanOpen)
                return CodeSpanBreak(line.Offset, spanRow, enterCellStart, enterCellEnd, spanOpen, spanLen, spanClose, selectionStart - line.Offset, selectionEnd - line.Offset);
        }
        return EnterOverSelection(document, selectionStart, selectionLength, cells, editableCellCount);
    }

    static CommandResult EnterOverSelection(TextDocument document, int selectionStart, int selectionLength, List<MarkdownLivePreview.Cell> cells,
        Func<DocumentLine, int> editableCellCount) {
        CommandResult edit = CellSelectionEdit(document, selectionStart, selectionLength, "\n", cells, editableCellCount);
        if (edit != null) return edit;
        int firstLine, lastLine;
        if (!FindTable(document, selectionStart, out firstLine, out lastLine) ||
            selectionStart + selectionLength > document.GetLineByNumber(lastLine).EndOffset) return null;
        return new CommandResult { SelectionStart = selectionStart, SelectionLength = selectionLength };
    }

    internal static CommandResult PasteInCell(TextDocument document, int selectionStart, int selectionLength, string insert, List<MarkdownLivePreview.Cell> cells,
        MarkdownLivePreview.Session session = null, Func<DocumentLine, int> editableCellCount = null) {
        bool refused;
        return PasteInCell(document, selectionStart, selectionLength, insert, cells, out refused, session, editableCellCount);
    }

    internal static CommandResult PasteInCell(TextDocument document, int selectionStart, int selectionLength, string insert, List<MarkdownLivePreview.Cell> cells,
        out bool refused, MarkdownLivePreview.Session session = null, Func<DocumentLine, int> editableCellCount = null) {
        refused = false;
        if (document == null || cells == null || cells.Count == 0 || insert == null) return null;
        if (selectionStart < 0 || selectionLength < 0) return null;
        if (selectionStart > document.TextLength || selectionLength > document.TextLength - selectionStart) return null;
        if (session != null) {
            int end = selectionStart + selectionLength;
            session.CanonEscapeRange(ref selectionStart, ref end);
            selectionLength = end - selectionStart;
        }
        if (SelectionCoversWholeTables(document, selectionStart, selectionLength)) return null;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        Func<DocumentLine, int> editable = editableCellCount ?? (session != null ? (Func<DocumentLine, int>)session.EditableTableCellCount : null);
        cells = CappedCells(line, cells, editable);
        bool oneCell = selectionLength == 0 || !SpansCellBoundary(document, selectionStart, selectionLength, cells);
        string text = insert;
        bool hasCellBreak = false;
        if (oneCell) {
            CommandResult split = PlanCodeSpanPaste(document, selectionStart, selectionLength, insert, cells, out refused);
            if (split != null || refused) return split;
            if (!TryCellInsertText(document, selectionStart, selectionLength, insert, cells, out text, out hasCellBreak)) { refused = true; return null; }
        }
        CommandResult plan;
        if (selectionLength == 0) {
            int at = line.Offset + ClampIntoCell(cells, selectionStart - line.Offset, LineText(document, line));
            plan = new CommandResult { SelectionStart = at + text.Length };
            if (text.Length > 0) plan.Add(at, 0, text);
        } else plan = CellSelectionEdit(document, selectionStart, selectionLength, text, cells, editable, oneCell, hasCellBreak);
        if (plan == null) { refused = true; return null; }
        if (session == null || selectionLength > 0 || plan.Edits.Count != 1) return plan;
        SourceEdit cell = plan.Edits[0];
        int editStart, editLength, caret;
        string editText;
        if (!session.PlanGuardedReplace(cell.Offset, cell.Length, cell.Text, out editStart, out editLength, out editText, out caret, true, hasCellBreak)) return plan;
        var repaired = new CommandResult { SelectionStart = caret };
        if (editLength > 0 || editText.Length > 0) repaired.Add(editStart, editLength, editText);
        return repaired;
    }

    internal static CommandResult ClearCellSelection(TextDocument document, int selectionStart, int selectionLength, List<MarkdownLivePreview.Cell> cells,
        Func<DocumentLine, int> editableCellCount = null) {
        if (SelectionCoversWholeTables(document, selectionStart, selectionLength)) return null;
        return PasteInCell(document, selectionStart, selectionLength, string.Empty, cells, null, editableCellCount);
    }

    internal static CommandResult DeleteWholeTableSelection(TextDocument document, int selectionStart, int selectionLength) {
        if (!SelectionCoversWholeTables(document, selectionStart, selectionLength)) return null;
        return DeleteRange(selectionStart, selectionLength);
    }

    internal static bool SelectionCoversWholeTables(TextDocument document, int selectionStart, int selectionLength) {
        if (document == null || selectionLength <= 0) return false;
        if (selectionStart < 0 || selectionStart > document.TextLength - selectionLength) return false;
        int selectionEnd = selectionStart + selectionLength;
        if (selectionStart == 0 && selectionEnd >= document.TextLength) return true;
        if (!TableEdgeSelectedWhole(document, selectionStart, selectionStart, selectionEnd)) return false;
        return TableEdgeSelectedWhole(document, selectionEnd - 1, selectionStart, selectionEnd);
    }

    static bool TableEdgeSelectedWhole(TextDocument document, int offset, int selectionStart, int selectionEnd) {
        if (offset < 0) offset = 0;
        if (offset > document.TextLength) offset = document.TextLength;
        DocumentLine line = document.GetLineByOffset(offset);
        if (!IsTableRow(LineText(document, line))) return true;
        int firstLine, lastLine;
        bool truncated;
        if (!FindTable(document, line.Offset, out firstLine, out lastLine, out truncated)) return !truncated;
        if (truncated) return false;
        DocumentLine first = document.GetLineByNumber(firstLine);
        DocumentLine last = document.GetLineByNumber(lastLine);
        return selectionStart <= first.Offset && selectionEnd >= last.EndOffset;
    }

    internal static bool SpansCellBoundary(TextDocument document, int selectionStart, int selectionLength, List<MarkdownLivePreview.Cell> cells) {
        if (document == null || cells == null || cells.Count == 0 || selectionLength <= 0) return false;
        if (selectionStart < 0 || selectionStart > document.TextLength) return false;
        if (selectionLength > document.TextLength - selectionStart) return false;
        int selectionEnd = selectionStart + selectionLength;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        if (document.GetLineByOffset(Math.Min(selectionEnd, document.TextLength)).LineNumber != line.LineNumber) return true;
        int first = selectionStart - line.Offset;
        int last = selectionEnd - line.Offset;
        int c0 = MarkdownLivePreview.OwningCellAt(cells, first);
        int c1 = MarkdownLivePreview.OwningCellAt(cells, last);
        if (c0 < 0 || c1 < 0) return true;
        return c0 != c1;
    }

    static CommandResult CellSelectionEdit(TextDocument document, int selectionStart, int selectionLength, string insert,
        List<MarkdownLivePreview.Cell> cells = null, Func<DocumentLine, int> editableCellCount = null, bool insertEscaped = false, bool insertHasCellBreak = false) {
        int selectionEnd = selectionStart + selectionLength;
        DocumentLine row = document.GetLineByOffset(selectionStart);
        if (cells != null && selectionEnd <= row.EndOffset) {
            cells = CappedCells(row, cells, editableCellCount);
            int from = selectionStart - row.Offset, to = selectionEnd - row.Offset;
            int cell = CellAt(cells, from);
            int left, right;
            MarkdownLivePreview.CellBounds(cells, cell, out left, out right);
            if (cell == CellAt(cells, to) && from >= left && to <= right) {
                var single = new CommandResult();
                string singleInsert = insert;
                bool singleHasBreak = insertHasCellBreak;
                if (!insertEscaped && !TryCellInsertText(document, selectionStart, selectionLength, insert, cells, out singleInsert, out singleHasBreak)) return null;
                single.SelectionStart = AppendCellEdit(document, single, row.Offset, LineText(document, row), left, right, from, to, singleInsert, singleHasBreak);
                return single.SelectionStart < 0 ? null : single;
            }
        }
        int firstLine, lastLine;
        if (!FindTable(document, selectionStart, out firstLine, out lastLine)) return null;
        DocumentLine lastRow = document.GetLineByNumber(lastLine);
        if (selectionEnd > lastRow.Offset + lastRow.Length) return null;
        int anchor;
        bool insertedInCell;
        CommandResult result = new CommandResult();
        AppendTableCellEdits(document, firstLine, lastLine, selectionStart, selectionEnd, insert, result, out anchor, out insertedInCell, null, editableCellCount);
        if (anchor < 0) return null;
        if (!insertedInCell && insert != null && insert.Length > 0) {
            DocumentLine anchorLine = document.GetLineByOffset(anchor);
            List<MarkdownLivePreview.Cell> anchorCells = CappedCells(anchorLine, MarkdownLivePreview.SplitCells(LineText(document, anchorLine)), editableCellCount);
            string escaped;
            if (!TryCellInsertText(document, anchor, 0, insert, anchorCells, out escaped)) return null;
            result.Add(anchor, 0, escaped);
            result.SelectionStart = anchor + escaped.Length;
        } else result.SelectionStart = anchor;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    internal static CommandResult ClearBoundarySelection(TextDocument document, int selectionStart, int selectionLength,
        Func<DocumentLine, int> editableCellCount = null) {
        BoundarySelectionPlan plan = PlanBoundarySelection(document, selectionStart, selectionLength, editableCellCount);
        return plan == null || plan.Refused ? null : plan.Build(string.Empty);
    }

    internal sealed class BoundarySelectionPlan {
        internal int TargetStart, TargetLength;
        internal bool ReplacesLeadingTable;
        internal Func<string, CommandResult> Build;
        internal bool Refused { get { return Build == null; } }
    }

    internal static CommandResult ReplaceBoundarySelection(TextDocument document, int selectionStart, int selectionLength, string insert,
        Func<DocumentLine, int> editableCellCount = null) {
        BoundarySelectionPlan plan = PlanBoundarySelection(document, selectionStart, selectionLength, editableCellCount);
        if (plan == null) return null;
        return (plan.Refused ? null : plan.Build(insert ?? string.Empty)) ??
            new CommandResult { SelectionStart = selectionStart, SelectionLength = selectionLength };
    }

    internal static BoundarySelectionPlan PlanBoundarySelection(TextDocument document, int start, int length,
        Func<DocumentLine, int> editableCellCount = null) {
        if (document == null || start < 0 || length <= 0 || start > document.TextLength - length) return null;
        int end = start + length;
        DocumentLine first = document.GetLineByOffset(start);
        if (end <= first.EndOffset || (start == 0 && end == document.TextLength)) return null;
        int leftFirst, leftLast, rightFirst, rightLast;
        bool leftUnknown, rightUnknown;
        bool left = FindTable(document, start, out leftFirst, out leftLast, out leftUnknown);
        DocumentLine last = document.GetLineByOffset(end);
        bool right = FindTable(document, end, out rightFirst, out rightLast, out rightUnknown);
        if (!right && !rightUnknown && last.Offset == end && last.PreviousLine != null)
            right = FindTable(document, end - 1, out rightFirst, out rightLast, out rightUnknown);
        if (leftUnknown || rightUnknown) return new BoundarySelectionPlan();
        DocumentLine leftTail = left ? document.GetLineByNumber(leftLast) : null;
        if (left && end <= leftTail.EndOffset) return null;
        DocumentLine rightHead = right ? document.GetLineByNumber(rightFirst) : null;
        DocumentLine rightTail = right ? document.GetLineByNumber(rightLast) : null;
        bool keepLeft = left && start > document.GetLineByNumber(leftFirst).Offset;
        bool rightIsDistinct = right && (!left || rightFirst != leftFirst);
        bool keepRight = rightIsDistinct && end < rightTail.EndOffset;
        if (!keepLeft && (!keepRight || end <= rightHead.Offset)) return null;
        if ((keepLeft && first.LineNumber == leftFirst + 1) ||
            (keepRight && end > rightHead.EndOffset && end < document.GetLineByNumber(rightFirst + 1).EndOffset))
            return new BoundarySelectionPlan();
        DocumentLine outside = keepLeft ? document.GetLineByOffset(end - 1) : first;
        var block = MarkdownLivePreview.BlockAt(document, outside, false, MaxExpandLines);
        if (!block.StateKnown || block.IsVerbatim) return new BoundarySelectionPlan();

        var plan = new BoundarySelectionPlan { TargetStart = start, TargetLength = first.EndOffset - start };
        DocumentLine afterLeft = keepLeft ? leftTail.NextLine : null;
        if (keepLeft) {
            if (afterLeft == null || (keepRight && afterLeft.Offset >= rightHead.Offset)) return new BoundarySelectionPlan();
            string row = LineText(document, first);
            var cells = CappedCells(first, MarkdownLivePreview.SplitCells(row), editableCellCount);
            if (cells.Count == 0) return new BoundarySelectionPlan();
            int at = ClampIntoCell(cells, start - first.Offset, row);
            var cell = cells[CellAt(cells, at)];
            int from = Math.Min(at, cell.End);
            plan.TargetStart = first.Offset + from;
            plan.TargetLength = from < cell.Start ? 0 : cell.End - from;
        } else if (left) {
            plan.ReplacesLeadingTable = true;
            plan.TargetLength = 0;
        }
        CommandResult rightEdits = null;
        if (keepRight && end > rightHead.Offset) {
            rightEdits = new CommandResult();
            int unused;
            bool inserted;
            if (!AppendTableCellEdits(document, rightFirst, rightLast, rightHead.Offset, end, string.Empty,
                rightEdits, out unused, out inserted, -1, editableCellCount)) return new BoundarySelectionPlan();
        }
        plan.Build = delegate(string insert) {
            var result = new CommandResult();
            int anchor;
            bool inserted;
            if (keepLeft) {
                if (!AppendTableCellEdits(document, leftFirst, leftLast, start, leftTail.EndOffset, insert,
                    result, out anchor, out inserted, plan.TargetStart, editableCellCount)) return null;
                string gap = document.GetText(leftTail.EndOffset, leftTail.DelimiterLength);
                if (keepRight) {
                    result.Add(afterLeft.Offset, rightHead.Offset - afterLeft.Offset, gap);
                } else if (end > afterLeft.Offset) {
                    if (last.Offset > afterLeft.Offset) result.Add(afterLeft.Offset, last.Offset - afterLeft.Offset, string.Empty);
                    int unused;
                    AddRebalancedLineReplacement(document, result, last, LineText(document, last), 0, end - last.Offset, string.Empty, out unused, gap);
                }
            } else if (left) {
                DocumentLine previous = rightHead.PreviousLine;
                string newline = document.GetText(previous.EndOffset, previous.DelimiterLength);
                result.Add(start, rightHead.Offset - start, insert.Length == 0 ? insert : insert + newline + newline);
                anchor = start + insert.Length;
            } else {
                AddRebalancedLineReplacement(document, result, first, LineText(document, first), start - first.Offset, first.Length, insert, out anchor);
                int gapEnd = rightHead.PreviousLine.EndOffset;
                if (gapEnd > first.EndOffset) result.Add(first.EndOffset, gapEnd - first.EndOffset, string.Empty);
            }
            if (rightEdits != null) result.Edits.AddRange(rightEdits.Edits);
            result.SelectionStart = anchor;
            result.SortEdits();
            return result;
        };
        return plan;
    }

    static bool AppendTableCellEdits(TextDocument document, int firstLine, int lastLine, int rangeStart, int rangeEnd, string insert, CommandResult result, out int anchor, out bool insertedInCell, int? boundaryTarget = null,
        Func<DocumentLine, int> editableCellCount = null) {
        anchor = -1;
        insertedInCell = false;
        bool hasInsert = insert != null && insert.Length > 0;
        int firstCaret = -1;
        int firstEditedCellStart = -1;
        int insertCaret = -1;
        int fromLine = Math.Max(firstLine, document.GetLineByOffset(rangeStart).LineNumber);
        int toLine = Math.Min(lastLine, document.GetLineByOffset(rangeEnd).LineNumber);
        for (int number = fromLine; number <= toLine; number++) {
            if (number == firstLine + 1) continue;
            DocumentLine line = document.GetLineByNumber(number);
            if (line.Offset + line.Length < rangeStart || line.Offset > rangeEnd) continue;
            string rowText = LineText(document, line);
            List<MarkdownLivePreview.Cell> cells = MarkdownLivePreview.SplitCells(rowText);
            if (cells.Count == 0) {
                if (boundaryTarget.HasValue) return false;
                continue;
            }
            int rawCellCount = cells.Count;
            cells = CappedCells(line, cells, editableCellCount);
            int firstEdit = result.Edits.Count;
            if (anchor < 0) anchor = line.Offset + ClampIntoCell(cells, Math.Max(0, rangeStart - line.Offset), rowText);
            int insertCell = boundaryTarget.HasValue && hasInsert && boundaryTarget.Value >= line.Offset && boundaryTarget.Value <= line.EndOffset
                ? CellAt(cells, boundaryTarget.Value - line.Offset) : -1;
            for (int c = 0; c < cells.Count; c++) {
                MarkdownLivePreview.Cell cell = cells[c];
                int a = Math.Max(rangeStart, line.Offset + cell.Start);
                int b = Math.Min(rangeEnd, line.Offset + cell.End);
                if (c == insertCell) {
                    int at = boundaryTarget.Value - line.Offset;
                    int to = Math.Max(at, b - line.Offset);
                    string escaped;
                    bool escapedBreak;
                    if (!TryCellInsertText(document, line.Offset + at, to - at, insert, cells, out escaped, out escapedBreak)) { anchor = -1; return false; }
                    if (at < cell.Start) {
                        result.Add(line.Offset + at, 0, escaped);
                        insertCaret = line.Offset + at + escaped.Length;
                    } else {
                        insertCaret = AppendCellEdit(document, result, line.Offset, rowText, cell.Start, cell.End, at, to, escaped, escapedBreak);
                        if (insertCaret < 0) { anchor = -1; return false; }
                    }
                    insertedInCell = true;
                    continue;
                }
                if (b <= a) continue;
                string cellInsert = string.Empty;
                bool cellInsertBreak = false;
                if (hasInsert && !insertedInCell && anchor >= line.Offset + cell.Start && anchor <= line.Offset + cell.End) {
                    if (!TryCellInsertText(document, a, b - a, insert, cells, out cellInsert, out cellInsertBreak)) { anchor = -1; return false; }
                    insertedInCell = true;
                }
                int cellCaret = AppendCellEdit(document, result, line.Offset, rowText, cell.Start, cell.End,
                    a - line.Offset, b - line.Offset, cellInsert, cellInsertBreak);
                if (cellCaret < 0) { anchor = -1; return false; }
                if (firstEditedCellStart < 0) {
                    firstEditedCellStart = line.Offset + cell.Start;
                    firstCaret = cellCaret;
                }
            }
            if (boundaryTarget.HasValue && firstEdit < result.Edits.Count &&
                !PreservesTableRow(document, line, rowText, rawCellCount, number == firstLine, result.Edits, firstEdit)) return false;
        }
        if (insertCaret >= 0) anchor = insertCaret;
        else if (firstCaret >= 0 && anchor >= 0 && firstEditedCellStart <= anchor) anchor = firstCaret;
        return anchor >= 0;
    }

    static bool PreservesTableRow(TextDocument document, DocumentLine line, string row, int count, bool header, List<SourceEdit> edits, int firstEdit) {
        var updated = new StringBuilder(row.Length);
        int kept = 0;
        for (int i = firstEdit; i < edits.Count; i++) {
            SourceEdit edit = edits[i];
            int at = edit.Offset - line.Offset;
            if (at < kept || at + edit.Length > row.Length) return false;
            updated.Append(row, kept, at - kept).Append(edit.Text);
            kept = at + edit.Length;
        }
        string text = updated.Append(row, kept, row.Length - kept).ToString();
        return MarkdownLivePreview.TableRowColumnCount(text) == count &&
            (!header || MarkdownLivePreview.IsTableHeaderPair(text, LineText(document, line.NextLine)));
    }

    static int AppendCellEdit(TextDocument document, CommandResult result, int rowOffset, string row, int left, int right, int from, int to, string insert, bool hasCellBreak = false) {
        if (from < left) left = from;
        if (to > right) right = to;
        string cellText = row.Substring(left, right - left);
        int start = from - left, end = to - left;
        var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, cellText, true), cellText);
        int caret;
        string updated;
        if (spans.Count > 0) {
            WidenToSpanMarkers(spans, ref start, ref end);
            updated = MarkdownInlineSpans.Rebalance(spans, cellText, start, end, insert, out caret,
                table: true, breakOutsideCode: hasCellBreak);
        } else {
            updated = cellText.Substring(0, start) + insert + cellText.Substring(end);
            caret = start + insert.Length;
        }
        return AddCellDiff(result, rowOffset, row, left, right, cellText, updated, caret);
    }

    static int AddCellDiff(CommandResult result, int rowOffset, string row, int left, int right, string cellText, string updated, int caret) {
        updated = NormalizeCellResultCore(row, left, right, updated, ref caret, null);
        if (updated == null) return -1;
        AddMinimalDiff(result, rowOffset + left, cellText, updated);
        return rowOffset + left + caret;
    }

    internal static string NormalizeCellResult(string row, int left, int right, string updated, ref int caret, Action<int> shiftFrom = null) {
        string normalized = NormalizeCellResultCore(row, left, right, updated, ref caret, shiftFrom);
        if (normalized != null) return normalized;
        caret = Math.Max(0, Math.Min(caret, right - left));
        return row.Substring(left, right - left);
    }

    static string NormalizeCellResultCore(string row, int left, int right, string updated, ref int caret, Action<int> shiftFrom) {
        updated = EnforceCellPipeParity(updated, right < row.Length && row[right] == '|', ref caret, shiftFrom);
        if (updated == null) return null;
        if (!IsBlankText(updated)) return updated;
        if (IsBlankRange(row, 0, left)) {
            int insert = Math.Min(LeadingIndentLength(row) - left, caret);
            updated = updated.Insert(insert, "|");
            if (shiftFrom != null) shiftFrom(insert);
            caret++;
        }
        if (IsBlankRange(row, right, row.Length)) {
            updated += "|";
            if (shiftFrom != null) shiftFrom(updated.Length);
        }
        return updated;
    }

    internal static CommandResult EmptyCellDelete(int lineOffset, string row, List<MarkdownLivePreview.Cell> cells, int from, int to) {
        int index = MarkdownLivePreview.OwningCellAt(cells, from);
        if (index < 0 || index != MarkdownLivePreview.OwningCellAt(cells, to)) return null;
        MarkdownLivePreview.Cell cell = cells[index];
        if (cell.Start == cell.End || from > cell.Start || to < cell.End) return null;
        int caret = 0;
        string normalized = NormalizeCellResult(row, from, to, string.Empty, ref caret);
        if (normalized.Length == 0) return null;
        var result = new CommandResult { SelectionStart = lineOffset + from + caret };
        result.Add(lineOffset + from, to - from, normalized);
        return result;
    }

    static string EnforceCellPipeParity(string cellText, bool closedByPipe, ref int caret, Action<int> shiftFrom = null) {
        if (cellText == null) return cellText;
        int bs = 0;
        bool needed = false;
        for (int i = 0; i < cellText.Length; i++) {
            char c = cellText[i];
            if (c == '|' && (bs & 1) == 0) { needed = true; break; }
            bs = c == '\\' ? bs + 1 : 0;
        }
        if (!needed && (!closedByPipe || (bs & 1) == 0)) return cellText;
        if (needed && cellText.IndexOf('`') >= 0) {
            foreach (var token in MarkdownLivePreview.InlineTokens(cellText)) {
                if (token.Kind != MarkdownLivePreview.InlineTokenKind.Code) continue;
                int slashes = 0;
                for (int p = token.BodyStart; p < token.BodyEnd; p++) {
                    char ch = cellText[p];
                    if (ch == '|' && slashes > 0 && (slashes & 1) == 0) return null;
                    slashes = ch == '\\' ? slashes + 1 : 0;
                }
            }
        }
        int origCaret = caret;
        var built = new StringBuilder(cellText.Length + 4);
        bs = 0;
        for (int i = 0; i < cellText.Length; i++) {
            char c = cellText[i];
            if (c == '|') {
                if ((bs & 1) == 0) {
                    built.Append('\\');
                    if (shiftFrom != null) shiftFrom(built.Length);
                    if (i < origCaret) caret++;
                }
                bs = 0;
            } else bs = c == '\\' ? bs + 1 : 0;
            built.Append(c);
        }
        if (closedByPipe && (bs & 1) != 0) {
            if (shiftFrom != null) shiftFrom(built.Length);
            built.Append('\\');
            if (origCaret >= cellText.Length) caret = built.Length;
        }
        return built.ToString();
    }

    static CommandResult ReplaceInCell(int lineOffset, string row, List<MarkdownLivePreview.Cell> cells, int from, int to, string insert) {
        int cell = MarkdownLivePreview.OwningCellAt(cells, from);
        int innerStart = 0, innerEnd = -1;
        if (cell >= 0) MarkdownLivePreview.CellBounds(cells, cell, out innerStart, out innerEnd);
        CommandResult result = new CommandResult();
        result.SelectionLength = 0;
        if (cell < 0 || from < innerStart || to > innerEnd || innerEnd > row.Length) {
            if (to > from || insert.Length > 0) result.Add(lineOffset + from, to - from, insert);
            result.SelectionStart = lineOffset + from + insert.Length;
            return result;
        }
        string cellText = row.Substring(innerStart, innerEnd - innerStart);
        int caret = from - innerStart + insert.Length;
        string updated = cellText.Substring(0, from - innerStart) + insert + cellText.Substring(to - innerStart);
        result.SelectionStart = AddCellDiff(result, lineOffset, row, innerStart, innerEnd, cellText, updated, caret);
        return result.SelectionStart < 0 ? CaretOnly(lineOffset + from) : result;
    }

    static void AddRebalancedLineReplacement(TextDocument document, CommandResult result, DocumentLine line, string text, int relStart, int relEnd, string insert, out int caret, string tableGap = null) {
        relStart = Math.Max(0, Math.Min(relStart, text.Length));
        relEnd = Math.Max(relStart, Math.Min(relEnd, text.Length));
        var spans = relStart == relEnd ? null : MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, text, false), text);
        int localCaret;
        string rebalanced;
        if (spans == null || spans.Count == 0) {
            rebalanced = text.Substring(0, relStart) + insert + text.Substring(relEnd);
            localCaret = relStart + insert.Length;
        } else if (insert.IndexOfAny(new[] { '\r', '\n' }) >= 0) {
            string balancedSource = text;
            int from = relStart, to = relEnd;
            MarkdownInlineSpans.ProjectPasteSelection(ref spans, ref balancedSource, ref from, ref to);
            var enclosing = MarkdownInlineSpans.PasteSplitSpans(spans, from, to);
            if (enclosing.Count > 0) {
                int br = insert.IndexOfAny(new[] { '\r', '\n' });
                string newline = insert[br] == '\r' && br + 1 < insert.Length && insert[br + 1] == '\n' ? "\r\n" : insert.Substring(br, 1);
                string[] lines = MarkdownInlineSpans.PasteLines(insert);
                bool inCode = enclosing.Exists(delegate(MarkdownInlineSpans.Span s) {
                    return s.Kind == MarkdownInlineSpans.SpanKind.Code && from >= s.OpenStart + s.OpenLen && to <= s.CloseStart;
                });
                bool[] blocks = inCode ? null : MarkdownInlineSpans.PastedBlockLines(lines);
                int editStart, editEnd, trailingSuffixLen;
                string before, after;
                bool trailingEmptyLine;
                string balanced = MarkdownInlineSpans.BalancePastedLines(spans, enclosing, balancedSource, from, to, lines, blocks, newline, inCode,
                    out editStart, out editEnd, out before, out after, out trailingEmptyLine, out trailingSuffixLen);
                rebalanced = balancedSource.Substring(0, editStart) + before + balanced + after + balancedSource.Substring(editEnd);
                localCaret = editStart + before.Length + balanced.Length - trailingSuffixLen;
            } else {
                rebalanced = balancedSource.Substring(0, from) + insert + balancedSource.Substring(to);
                localCaret = from + insert.Length;
            }
        } else {
            WidenToSpanMarkers(spans, ref relStart, ref relEnd);
            rebalanced = MarkdownInlineSpans.Rebalance(spans, text, relStart, relEnd, insert, out localCaret);
        }
        if (tableGap != null && HasTablePipe(rebalanced)) {
            rebalanced = tableGap + rebalanced;
            localCaret += tableGap.Length;
        }
        AddMinimalDiff(result, line.Offset, text, rebalanced);
        caret = line.Offset + localCaret;
    }

    static void WidenToSpanMarkers(List<MarkdownInlineSpans.Span> spans, ref int relStart, ref int relEnd) {
        if (spans == null) return;
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.Kind == MarkdownInlineSpans.SpanKind.Atomic || span.CloseLen <= 0) continue;
            int openEnd = span.OpenStart + span.OpenLen;
            int closeEnd = span.CloseStart + span.CloseLen;
            if (relStart > span.OpenStart && relStart < openEnd) relStart = span.OpenStart;
            if (relStart > span.CloseStart && relStart < closeEnd) relStart = span.CloseStart;
            if (relEnd > span.OpenStart && relEnd < openEnd) relEnd = openEnd;
            if (relEnd > span.CloseStart && relEnd < closeEnd) relEnd = closeEnd;
        }
    }

    static void AddMinimalDiff(CommandResult result, int baseOffset, string before, string after) {
        if (string.Equals(before, after, StringComparison.Ordinal)) return;
        int head = 0;
        int headMax = Math.Min(before.Length, after.Length);
        while (head < headMax && before[head] == after[head]) head++;
        int tail = 0;
        int tailMax = headMax - head;
        while (tail < tailMax && before[before.Length - 1 - tail] == after[after.Length - 1 - tail]) tail++;
        int length = before.Length - head - tail;
        string replacement = after.Substring(head, after.Length - head - tail);
        if (length > 0 || replacement.Length > 0) result.Add(baseOffset + head, length, replacement);
    }

    static int EdgeAcrossMarkers(TextDocument document, string text, List<MarkdownLivePreview.Cell> cells, int at, bool before, bool markersHidden) {
        int owner = MarkdownLivePreview.OwningCellAt(cells, at);
        if (owner < 0) return at;
        MarkdownLivePreview.Cell cell = cells[owner];
        if (at < cell.Start || at > cell.End || cell.End > text.Length ||
            text.IndexOf("<br", cell.Start, cell.End - cell.Start, StringComparison.OrdinalIgnoreCase) < 0) return at;
        string cellText = text.Substring(cell.Start, cell.End - cell.Start);
        var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, cellText, true), cellText);
        int edge = at - cell.Start;
        for (bool moved = true; moved; ) {
            moved = false;
            foreach (MarkdownInlineSpans.Span span in spans) {
                if (span.Kind == MarkdownInlineSpans.SpanKind.Atomic || span.OpenLen <= 0 || span.CloseLen <= 0) continue;
                bool code = span.Kind == MarkdownInlineSpans.SpanKind.Code;
                if (!markersHidden && !code && span.Kind != MarkdownInlineSpans.SpanKind.Emphasis) continue;
                int inner = span.OpenStart + span.OpenLen, outer = span.CloseStart + span.CloseLen;
                int pad = markersHidden && code ? MarkdownInlineSpans.CodePadding(cellText, inner, span.CloseStart) : 0;
                int next = edge;
                if (before) {
                    if (edge == outer || (pad > 0 && edge == span.CloseStart)) next = span.CloseStart - pad;
                    else if (edge == inner || edge == inner + pad) next = span.OpenStart;
                } else {
                    if (edge == span.OpenStart || (pad > 0 && edge == inner)) next = inner + pad;
                    else if (edge == span.CloseStart || edge == span.CloseStart - pad) next = outer;
                }
                if (next == edge) continue;
                edge = next;
                moved = true;
                break;
            }
        }
        return cell.Start + edge;
    }

    static CommandResult DeleteCellBreak(TextDocument document, int lineOffset, string row, List<MarkdownLivePreview.Cell> cells, int from, int to, int caretOffset) {
        int cell = MarkdownLivePreview.OwningCellAt(cells, from);
        int left = 0, right = -1;
        if (cell >= 0) MarkdownLivePreview.CellBounds(cells, cell, out left, out right);
        if (cell < 0 || from < left || to > right || right > row.Length) return ReplaceInCell(lineOffset, row, cells, from, to, string.Empty);
        var result = new CommandResult();
        result.SelectionStart = AppendCellEdit(document, result, lineOffset, row, left, right, from, to, string.Empty);
        return result.SelectionStart < 0 ? CaretOnly(caretOffset) : result;
    }

    internal static CommandResult BackspaceInCell(TextDocument document, int caretOffset, List<MarkdownLivePreview.Cell> cells, bool markersHidden = false) {
        if (document == null || cells == null || cells.Count == 0) return null;
        if (caretOffset < 0 || caretOffset > document.TextLength) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        string text = LineText(document, line);
        int relative = caretOffset - line.Offset;
        if (relative < 0 || relative > text.Length) return null;
        int breakStart = CellBreakBoundary(text, relative, true), edge = relative;
        if (breakStart < 0) {
            edge = EdgeAcrossMarkers(document, text, cells, relative, true, markersHidden);
            if (edge != relative) breakStart = CellBreakBoundary(text, edge, true);
        }
        if (breakStart >= 0) return DeleteCellBreak(document, line.Offset, text, cells, breakStart, edge, caretOffset);
        int cell = MarkdownLivePreview.OwningCellAt(cells, relative);
        if (cell < 0) {
            if (relative > cells[cells.Count - 1].End) return CaretOnly(line.Offset + MarkdownLivePreview.CellEdge(cells[cells.Count - 1], false));
            if (relative == 0) return CaretOnly(caretOffset);
            if (relative <= LeadingIndentLength(text)) return null;
            return CaretOnly(line.Offset + MarkdownLivePreview.CellCaretStart(cells[0]));
        }
        if (cells[cell].Start == cells[cell].End) {
            if (cell > 0) return CaretOnly(line.Offset + MarkdownLivePreview.CellEdge(cells[cell - 1], false));
            return CaretOnly(caretOffset);
        }
        int innerStart, innerEnd;
        MarkdownLivePreview.CellBounds(cells, cell, out innerStart, out innerEnd);
        if (relative > cells[cell].End && IsBlankRange(text, cells[cell].End, relative)) {
            if (MarkdownLivePreview.IsOnlySpaceBeforePipeAfterOddBackslash(text, cells[cell].End, relative, innerEnd)) return CaretOnly(caretOffset);
            return null;
        }
        if (relative <= cells[cell].Start) {
            if (relative > innerStart + 1 && IsBlankRange(text, innerStart, relative)) return DeleteRange(caretOffset - 1, 1);
            if (cell > 0) return CaretOnly(line.Offset + MarkdownLivePreview.CellEdge(cells[cell - 1], false));
            if (relative == 0) return CaretOnly(caretOffset);
            if (relative <= LeadingIndentLength(text)) return null;
            return CaretOnly(caretOffset);
        }
        return EmptyCellDelete(line.Offset, text, cells, relative - 1, relative);
    }

    internal static CommandResult DeleteInCell(TextDocument document, int caretOffset, List<MarkdownLivePreview.Cell> cells, bool markersHidden = false) {
        if (document == null || cells == null || cells.Count == 0) return null;
        if (caretOffset < 0 || caretOffset > document.TextLength) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        string text = LineText(document, line);
        int relative = caretOffset - line.Offset;
        if (relative < 0 || relative > text.Length) return null;
        int breakEnd = CellBreakBoundary(text, relative, false), edge = relative;
        if (breakEnd < 0) {
            edge = EdgeAcrossMarkers(document, text, cells, relative, false, markersHidden);
            if (edge != relative) breakEnd = CellBreakBoundary(text, edge, false);
        }
        if (breakEnd > 0) return DeleteCellBreak(document, line.Offset, text, cells, edge, breakEnd, caretOffset);
        if (relative >= text.Length) return CaretOnly(caretOffset);
        if (text[relative] == '|' && IsSeparatorPipe(text, relative)) return CaretOnly(caretOffset);
        int cell = PaddingCellAt(cells, relative);
        if (cell < 0) {
            if (relative <= LeadingIndentLength(text)) return null;
            if (relative < cells[0].Start) return CaretOnly(line.Offset + MarkdownLivePreview.CellCaretStart(cells[0]));
            return CaretOnly(caretOffset);
        }
        if (cells[cell].Start == cells[cell].End) return CaretOnly(caretOffset);
        if (relative < cells[cell].Start) return CaretOnly(caretOffset);
        if (relative >= cells[cell].End) return CaretOnly(caretOffset);
        return EmptyCellDelete(line.Offset, text, cells, relative, relative + 1);
    }

    static int PaddingCellAt(List<MarkdownLivePreview.Cell> cells, int relative) {
        return MarkdownLivePreview.OwningCellAt(cells, relative);
    }
    #endregion

    #region TableGapKeys
    internal static CommandResult BackspaceBeforeTable(TextDocument document, int caretOffset) {
        if (document == null || caretOffset <= 0 || caretOffset > document.TextLength) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        if (caretOffset != line.Offset) return null;
        if (IsTableRow(LineText(document, line))) {
            int ownFirst, ownLast;
            if (FindTable(document, line.Offset, out ownFirst, out ownLast)) return null;
        }
        DocumentLine row = line.PreviousLine;
        if (row == null) return null;
        if (IsBlankText(LineText(document, row))) {
            row = row.PreviousLine;
            if (row == null || IsBlankText(LineText(document, row))) return null;
        }
        int firstLine, lastLine;
        if (!FindTable(document, row.Offset, out firstLine, out lastLine)) return null;
        if (row.LineNumber != lastLine) return null;
        if (lastLine == firstLine + 1) row = document.GetLineByNumber(firstLine);
        string text = LineText(document, row);
        List<MarkdownLivePreview.Cell> cells = MarkdownLivePreview.SplitCells(text);
        if (cells == null || cells.Count == 0) return null;
        return CaretOnly(row.Offset + MarkdownLivePreview.CellEdge(cells[cells.Count - 1], false));
    }

    internal static CommandResult DeleteBeforeTable(TextDocument document, int caretOffset) {
        if (document == null || caretOffset < 0 || caretOffset > document.TextLength) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        if (caretOffset != line.Offset + line.Length) return null;
        int ownFirst, ownLast;
        bool ownUnknown;
        if (FindTable(document, line.Offset, out ownFirst, out ownLast, out ownUnknown) || ownUnknown) return null;
        DocumentLine row = line.NextLine;
        if (row == null) return null;
        if (IsBlankText(LineText(document, row))) {
            row = row.NextLine;
            if (row == null || IsBlankText(LineText(document, row))) return null;
        }
        int firstLine, lastLine;
        if (!FindTable(document, row.Offset, out firstLine, out lastLine)) return null;
        if (row.LineNumber != firstLine) return null;
        string text = LineText(document, row);
        List<MarkdownLivePreview.Cell> spans = MarkdownLivePreview.SplitCells(text);
        if (spans.Count == 0) return null;
        return CaretOnly(row.Offset + MarkdownLivePreview.CellEdge(spans[0], true));
    }

    static int TrimEnd(string text, int start, int end) {
        while (end > start && (text[end - 1] == ' ' || text[end - 1] == '\t')) end--;
        while (start < end && (text[start] == ' ' || text[start] == '\t')) start++;
        return end;
    }

    static bool IsBlankRange(string text, int from, int to) {
        if (from < 0) from = 0;
        if (to > text.Length) to = text.Length;
        for (int i = from; i < to; i++) if (text[i] != ' ' && text[i] != '\t') return false;
        return true;
    }
    #endregion

    #region AlignColumn
    internal static CommandResult AlignColumn(TextDocument document, int caretOffset, int alignment) {
        int firstLine, lastLine;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine)) return null;
        if (alignment < 0 || alignment > 3) return null;
        int column;
        if (!DeclaredColumnAt(document, firstLine, caretOffset, out column)) return null;
        DocumentLine line = document.GetLineByNumber(firstLine + 1);
        string text = LineText(document, line);
        RowCells cells = SplitRow(text);
        if (cells.Count < 1) return null;
        int coreStart = cells.Starts[column];
        int coreEnd = cells.Ends[column];
        while (coreStart < coreEnd && char.IsWhiteSpace(text[coreStart])) coreStart++;
        while (coreEnd > coreStart && char.IsWhiteSpace(text[coreEnd - 1])) coreEnd--;
        int dashStart = coreStart;
        int dashEnd = coreEnd;
        if (dashStart < dashEnd && text[dashStart] == ':') dashStart++;
        if (dashEnd > dashStart && text[dashEnd - 1] == ':') dashEnd--;
        int dashes = 0;
        if (dashEnd > dashStart) {
            bool valid = true;
            for (int i = dashStart; i < dashEnd; i++) if (text[i] != '-') { valid = false; break; }
            if (valid) dashes = dashEnd - dashStart;
        }
        if (dashes < 3) dashes = 3;
        string core;
        if (alignment == 0) core = ":" + new string('-', dashes);
        else if (alignment == 1) core = ":" + new string('-', dashes) + ":";
        else if (alignment == 2) core = new string('-', dashes) + ":";
        else core = new string('-', dashes);
        CommandResult result = new CommandResult();
        result.Add(line.Offset + coreStart, coreEnd - coreStart, core);
        result.SelectionStart = MapTablePosition(result.Edits, caretOffset, true);
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region MoveAxis
    internal static bool CanMoveTableAxis(TextDocument document, int offset, out bool canMoveColumnLeft, out bool canMoveColumnRight, out bool canMoveRowUp, out bool canMoveRowDown) {
        canMoveColumnLeft = false;
        canMoveColumnRight = false;
        canMoveRowUp = false;
        canMoveRowDown = false;
        if (document == null || offset < 0 || offset > document.TextLength) return false;
        int firstLine, lastLine;
        bool truncated;
        if (!FindTable(document, offset, out firstLine, out lastLine, out truncated) || truncated) return false;
        int columns = ColumnCount(document, firstLine);
        int column = CellIndexAt(document, offset);
        int lineNumber = document.GetLineByOffset(offset).LineNumber;
        canMoveColumnLeft = columns >= 2 && column > 0 && column < columns;
        canMoveColumnRight = columns >= 2 && column >= 0 && column + 1 < columns;
        canMoveRowUp = lineNumber >= firstLine + 3 && lineNumber <= lastLine;
        canMoveRowDown = lineNumber >= firstLine + 2 && lineNumber < lastLine;
        return true;
    }

    internal static CommandResult MoveColumnLeft(TextDocument document, int caretOffset) {
        return MoveColumn(document, caretOffset, -1);
    }

    internal static CommandResult MoveColumnRight(TextDocument document, int caretOffset) {
        return MoveColumn(document, caretOffset, 1);
    }

    internal static CommandResult MoveRowUp(TextDocument document, int caretOffset) {
        return MoveRow(document, caretOffset, -1);
    }

    internal static CommandResult MoveRowDown(TextDocument document, int caretOffset) {
        return MoveRow(document, caretOffset, 1);
    }

    static CommandResult MoveRow(TextDocument document, int caretOffset, int direction) {
        if (document == null || caretOffset < 0 || caretOffset > document.TextLength) return null;
        if (direction != -1 && direction != 1) return null;
        int firstLine, lastLine;
        bool truncated;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine, out truncated) || truncated) return null;
        DocumentLine caretLine = document.GetLineByOffset(caretOffset);
        int lineNumber = caretLine.LineNumber;
        if (lineNumber < firstLine + 2 || lineNumber > lastLine) return null;
        int targetLineNumber = lineNumber + direction;
        if (targetLineNumber < firstLine + 2 || targetLineNumber > lastLine) return null;
        DocumentLine upper = direction < 0 ? document.GetLineByNumber(targetLineNumber) : caretLine;
        DocumentLine lower = direction < 0 ? caretLine : document.GetLineByNumber(targetLineNumber);
        MarkdownLivePreview.LineBlockInfo upperBlock = MarkdownLivePreview.BlockAt(document, upper, false, MaxExpandLines);
        MarkdownLivePreview.LineBlockInfo lowerBlock = MarkdownLivePreview.BlockAt(document, lower, false, MaxExpandLines);
        if (!upperBlock.StateKnown || !upperBlock.InTable || !lowerBlock.StateKnown || !lowerBlock.InTable) return null;
        string upperText = LineText(document, upper);
        string lowerText = LineText(document, lower);
        string[] swapped = new string[] { lowerText, upperText };
        bool opened0, opened1;
        MarkdownLivePreview.BlockState state1 = MarkdownLivePreview.StepPastedBlock(swapped, 0, null, 2, upperBlock.Before, out opened0, document, lower.NextLine, upper.LineNumber);
        if (!state1.Table || state1.TableHeader || opened0) return null;
        MarkdownLivePreview.BlockState state2 = MarkdownLivePreview.StepPastedBlock(swapped, 1, null, 2, state1, out opened1, document, lower.NextLine, upper.LineNumber);
        if (!state2.Table || state2.TableHeader || opened1) return null;
        if (state2.HtmlDepth != lowerBlock.After.HtmlDepth || state2.Fence != '\0' || state2.Math != 0 || state2.HtmlTable != 0) return null;
        int relative = caretOffset - caretLine.Offset;
        int newCaret = direction < 0
            ? upper.Offset + relative
            : upper.Offset + lowerText.Length + upper.DelimiterLength + relative;
        if (upperText == lowerText) return CaretOnly(newCaret);
        CommandResult result = new CommandResult();
        result.Add(upper.Offset, upper.Length, lowerText);
        result.Add(lower.Offset, lower.Length, upperText);
        result.SelectionStart = newCaret;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static CommandResult MoveColumn(TextDocument document, int caretOffset, int direction) {
        if (document == null || caretOffset < 0 || caretOffset > document.TextLength) return null;
        if (direction != -1 && direction != 1) return null;
        int firstLine, lastLine;
        bool truncated;
        if (!FindTable(document, caretOffset, out firstLine, out lastLine, out truncated) || truncated) return null;
        int columns = ColumnCount(document, firstLine);
        if (columns < 2) return null;
        int column = CellIndexAt(document, caretOffset);
        int targetColumn = column + direction;
        if (column < 0 || column >= columns || targetColumn < 0 || targetColumn >= columns) return null;
        int leftCol = Math.Min(column, targetColumn);
        int rightCol = leftCol + 1;
        int rowCount = lastLine - firstLine + 1;
        if (rowCount < 2) return null;

        DocumentLine headerLine = document.GetLineByNumber(firstLine);
        DocumentLine lastDocLine = document.GetLineByNumber(lastLine);
        MarkdownLivePreview.LineBlockInfo firstBlock = MarkdownLivePreview.BlockAt(document, headerLine, false, MaxExpandLines);
        MarkdownLivePreview.LineBlockInfo lastBlock = MarkdownLivePreview.BlockAt(document, lastDocLine, false, MaxExpandLines);
        if (!firstBlock.StateKnown || !firstBlock.InTable || !lastBlock.StateKnown || !lastBlock.InTable) return null;
        MarkdownLivePreview.BlockState beforeTable = firstBlock.Before;

        string[] origRows = new string[rowCount];
        string[] rebuiltRows = new string[rowCount];
        for (int i = 0; i < rowCount; i++) origRows[i] = LineText(document, document.GetLineByNumber(firstLine + i));
        string headerText = origRows[0];

        string newDelim = null;
        for (int mode = 0; mode < 3; mode++) {
            string candidate;
            if (!RebuildSwappedRow(origRows[1], leftCol, rightCol, true, headerText, mode >= 1, mode >= 2, out candidate)) continue;
            if (MarkdownLivePreview.IsTableDelimiter(candidate) && MarkdownLivePreview.SplitCells(candidate).Count == columns) {
                newDelim = candidate;
                break;
            }
        }
        if (newDelim == null) return null;

        string newHeader = null;
        MarkdownLivePreview.BlockState state = new MarkdownLivePreview.BlockState();
        for (int mode = 0; mode < 3; mode++) {
            string candidate;
            if (!RebuildSwappedRow(origRows[0], leftCol, rightCol, false, headerText, mode >= 1, mode >= 2, out candidate)) continue;
            if (MarkdownLivePreview.SplitCells(candidate).Count != columns) continue;
            string[] pair = new string[] { candidate, newDelim };
            bool opened0, opened1;
            MarkdownLivePreview.BlockState headerAfter = MarkdownLivePreview.StepPastedBlock(pair, 0, null, 2, beforeTable, out opened0);
            if (!headerAfter.Table || !headerAfter.TableHeader || opened0) continue;
            MarkdownLivePreview.BlockState delimAfter = MarkdownLivePreview.StepPastedBlock(pair, 1, null, 2, headerAfter, out opened1);
            if (!delimAfter.Table || delimAfter.TableHeader || opened1) continue;
            newHeader = candidate;
            state = delimAfter;
            break;
        }
        if (newHeader == null) return null;
        rebuiltRows[0] = newHeader;
        rebuiltRows[1] = newDelim;

        string[] single = new string[1];
        for (int i = 2; i < rowCount; i++) {
            string orig = origRows[i];
            int origCount = MarkdownLivePreview.SplitCells(orig).Count;
            if (origCount <= leftCol) {
                single[0] = orig;
                bool opened;
                MarkdownLivePreview.BlockState after = MarkdownLivePreview.StepPastedBlock(single, 0, null, 1, state, out opened);
                if (!after.Table || after.TableHeader || opened) return null;
                rebuiltRows[i] = orig;
                state = after;
                continue;
            }
            int expectedCount = Math.Max(origCount, rightCol + 1);
            string accepted = null;
            MarkdownLivePreview.BlockState acceptedState = state;
            for (int mode = 0; mode < 3; mode++) {
                string candidate;
                if (!RebuildSwappedRow(orig, leftCol, rightCol, false, headerText, mode >= 1, mode >= 2, out candidate)) continue;
                if (MarkdownLivePreview.SplitCells(candidate).Count != expectedCount) continue;
                single[0] = candidate;
                bool opened;
                MarkdownLivePreview.BlockState after = MarkdownLivePreview.StepPastedBlock(single, 0, null, 1, state, out opened);
                if (!after.Table || after.TableHeader || opened) continue;
                accepted = candidate;
                acceptedState = after;
                break;
            }
            if (accepted == null) return null;
            rebuiltRows[i] = accepted;
            state = acceptedState;
        }
        MarkdownLivePreview.BlockState verified = beforeTable;
        for (int i = 0; i < rowCount; i++) {
            bool openedRow;
            verified = MarkdownLivePreview.StepPastedBlock(rebuiltRows, i, null, rowCount, verified, out openedRow, document, lastDocLine.NextLine, firstLine);
            if (!verified.Table || openedRow || verified.TableHeader != (i == 0)) return null;
        }
        if (verified.HtmlDepth != lastBlock.After.HtmlDepth || verified.Fence != '\0' || verified.Math != 0 || verified.HtmlTable != 0) return null;

        DocumentLine caretLine = document.GetLineByOffset(caretOffset);
        int caretLineNum = caretLine.LineNumber;
        int cellDelta = -1;
        List<MarkdownLivePreview.Cell> origCaretCells = MarkdownLivePreview.SplitCells(origRows[caretLineNum - firstLine]);
        if (column < origCaretCells.Count) {
            MarkdownLivePreview.Cell origCell = origCaretCells[column];
            if (origCell.Start < origCell.End) {
                int rel = caretOffset - caretLine.Offset;
                cellDelta = Math.Max(0, Math.Min(rel - origCell.Start, origCell.End - origCell.Start));
            }
        }

        CommandResult result = new CommandResult();
        int shift = 0;
        int newCaret = caretOffset;
        for (int i = 0; i < rowCount; i++) {
            int n = firstLine + i;
            DocumentLine line = document.GetLineByNumber(n);
            string oldText = origRows[i];
            string newText = rebuiltRows[i];
            if (newText != oldText) result.Add(line.Offset, line.Length, newText);
            if (n < caretLineNum) {
                shift += newText.Length - oldText.Length;
            } else if (n == caretLineNum) {
                List<MarkdownLivePreview.Cell> afterCells = MarkdownLivePreview.SplitCells(newText);
                if (targetColumn < afterCells.Count) {
                    MarkdownLivePreview.Cell targetCell = afterCells[targetColumn];
                    if (targetCell.Start < targetCell.End && cellDelta >= 0) {
                        newCaret = line.Offset + shift + Math.Min(targetCell.Start + cellDelta, targetCell.End);
                    } else {
                        newCaret = line.Offset + shift + MarkdownLivePreview.CellCaretStart(targetCell);
                    }
                } else {
                    newCaret = line.Offset + shift + CellCaretInRow(newText, SplitRow(newText), targetColumn);
                }
            }
        }
        if (result.Edits.Count == 0) return CaretOnly(newCaret);
        result.SelectionStart = newCaret;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static bool RebuildSwappedRow(string text, int leftCol, int rightCol, bool isDelimiter, string headerText, bool forceLead, bool forceTrail, out string rebuilt) {
        rebuilt = text;
        if (text == null) return false;
        int indentLen = LeadingIndentLength(text);
        string indent = text.Substring(0, indentLen);
        List<int> pipes = new List<int>();
        List<MarkdownLivePreview.Cell> spans = MarkdownLivePreview.SplitCells(text, pipes, null);
        if (pipes.Count == 0 || spans.Count == 0) return false;
        bool hasLead = pipes[0] == indentLen;
        bool hasTrail = IsBlankRange(text, pipes[pipes.Count - 1] + 1, text.Length);
        string trailingSuffix = hasTrail ? text.Substring(pipes[pipes.Count - 1] + 1) : string.Empty;
        List<string> cells = new List<string>(Math.Max(spans.Count, rightCol + 1));
        for (int i = 0; i < spans.Count; i++) {
            int cs = spans[i].InnerStart;
            int ce = spans[i].InnerEnd;
            if (i == 0 && !hasLead && cs < indentLen) cs = indentLen;
            cells.Add(text.Substring(cs, ce - cs));
        }
        if (cells.Count <= leftCol) return true;
        string padCell = isDelimiter ? NewDelimiterCell : EmptyCellText(headerText);
        while (cells.Count <= rightCol) cells.Add(padCell);

        bool origFirstEndedSpace = cells[0].Length > 0 && IsAsciiSpace(cells[0][cells[0].Length - 1]);
        bool origSecondStartedSpace = cells.Count > 1 && cells[1].Length > 0 && IsAsciiSpace(cells[1][0]);
        bool origLastEndedSpace = cells[cells.Count - 1].Length > 0 && IsAsciiSpace(cells[cells.Count - 1][cells[cells.Count - 1].Length - 1]);
        bool origPrevLastEndedSpace = cells.Count >= 2 && cells[cells.Count - 2].Length > 0 && IsAsciiSpace(cells[cells.Count - 2][cells[cells.Count - 2].Length - 1]);

        string tmp = cells[leftCol];
        cells[leftCol] = cells[rightCol];
        cells[rightCol] = tmp;

        bool emitLead = hasLead || forceLead || IsBlankText(cells[0]);
        bool emitTrail = hasTrail || forceTrail || IsBlankText(cells[cells.Count - 1]);

        if (!emitLead && leftCol == 0) {
            int leadTrim = 0;
            while (leadTrim < cells[0].Length && IsAsciiSpace(cells[0][leadTrim])) leadTrim++;
            if (leadTrim > 0) cells[0] = cells[0].Substring(leadTrim);
            if (!hasLead) {
                if (origFirstEndedSpace && cells[0].Length > 0 && !IsAsciiSpace(cells[0][cells[0].Length - 1])) cells[0] = cells[0] + " ";
                if (origSecondStartedSpace && cells[1].Length > 0 && !IsAsciiSpace(cells[1][0])) cells[1] = " " + cells[1];
            }
        }
        if (!emitTrail && rightCol == cells.Count - 1) {
            if (!origLastEndedSpace && !IsBlankText(cells[rightCol])) {
                int end = cells[rightCol].Length;
                while (end > 0 && IsAsciiSpace(cells[rightCol][end - 1])) end--;
                if (end < cells[rightCol].Length) cells[rightCol] = cells[rightCol].Substring(0, end);
            }
            if (origPrevLastEndedSpace && cells[leftCol].Length > 0 && !IsAsciiSpace(cells[leftCol][cells[leftCol].Length - 1])) cells[leftCol] = cells[leftCol] + " ";
        }
        if (emitLead && !hasLead) {
            if (cells[0].Length > 0 && !IsAsciiSpace(cells[0][0]) && origSecondStartedSpace) cells[0] = " " + cells[0];
            if (leftCol == 0 && origSecondStartedSpace && cells[1].Length > 0 && !IsAsciiSpace(cells[1][0])) cells[1] = " " + cells[1];
        }

        for (int i = 0; i < cells.Count; i++) {
            bool followedByPipe = (i < cells.Count - 1) || emitTrail;
            if (followedByPipe && MarkdownInlineSpans.EndsWithOpenEscape(cells[i])) cells[i] = cells[i] + " ";
        }

        StringBuilder sb = new StringBuilder(text.Length + 8);
        sb.Append(indent);
        if (emitLead) sb.Append('|');
        for (int i = 0; i < cells.Count; i++) {
            if (i > 0) sb.Append('|');
            sb.Append(cells[i]);
        }
        if (emitTrail) sb.Append('|').Append(trailingSuffix);
        rebuilt = sb.ToString();
        return true;
    }
    #endregion
}
}
