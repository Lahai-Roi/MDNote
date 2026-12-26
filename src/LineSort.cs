using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal enum LineSortMode { Ascending, Descending, Unique }

internal static class LineSortCommands {
    const CompareOptions KeyOptions = CompareOptions.IgnoreCase | CompareOptions.StringSort;

    internal sealed class LinePlan {
        internal CommandResult Command;
        internal MarkdownLivePreview.LineOrderRefusal Refusal;
        internal int First, Last, Removed;
        internal int[] Sources;
        internal DocumentHistory.ChapterMoveDescriptor Remap() {
            var move = DocumentHistory.ChapterMoveDescriptor.Insert(Last - Removed + 1, -Removed);
            LineMarks.KeepOrder(move, First, Last - First + 1, Sources);
            return move;
        }
    }

    internal static LinePlan Prepare(TextDocument document, int first, int last, LineSortMode mode, bool markdown) {
        var plan = new LinePlan { First = first, Last = last };
        int count = last - first + 1;
        var texts = new string[count];
        var breaks = new string[count];
        var numberEnds = new int[count];
        var numbers = new int[count];
        var bodies = new int[count];
        var slots = new List<int>(count);
        DocumentLine line = document.GetLineByNumber(first), end = document.GetLineByNumber(last);
        int start = line.Offset;
        string block = document.GetText(start, end.EndOffset + end.DelimiterLength - start);
        for (int i = 0, at = 0; i < count; i++, at += line.TotalLength, line = line.NextLine) {
            string text = texts[i] = block.Substring(at, line.Length);
            breaks[i] = line.DelimiterLength == 0 ? "" : line.DelimiterLength == 2 ? "\r\n" : block[at + line.Length] == '\n' ? "\n" : block.Substring(at + line.Length, 1);
            if (markdown) ReadBody(text, out numberEnds[i], out numbers[i], out bodies[i]);
            if (numberEnds[i] > 0 || HasText(text, bodies[i]) || bodies[i] > 0 && IsListBody(text, bodies[i])) slots.Add(i);
        }

        var origin = new List<int>(count);
        if (mode == LineSortMode.Unique) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0, slot = 0; i < count; i++) {
                bool filled = slot < slots.Count && slots[slot] == i;
                if (filled) slot++;
                if (!filled || seen.Add(texts[i].Substring(numberEnds[i]).TrimEnd())) origin.Add(i);
            }
        } else {
            for (int i = 0; i < count; i++) origin.Add(i);
            int[] order = Order(markdown ? document : null, texts, bodies, slots, mode == LineSortMode.Descending);
            for (int i = 0; i < order.Length; i++) origin[slots[i]] = order[i];
        }
        plan.Removed = count - origin.Count;

        var rows = new string[origin.Count];
        var numbered = new string[origin.Count];
        var rowBreaks = new string[origin.Count];
        var filledAt = new bool[count];
        foreach (int slot in slots) filledAt[slot] = true;
        int next = 0, passed = 0;
        bool broken = false;
        for (int i = 0; i < rows.Length; i++) {
            int source = origin[i];
            rows[i] = numbered[i] = texts[source];
            if (filledAt[source]) {
                if (mode == LineSortMode.Unique) {
                    do broken |= NumberBreaks(numberEnds, numbers, slots, passed); while (slots[passed++] != source);
                    if (broken) next = passed - 1;
                    broken = false;
                }
                int slot = slots[next++];
                if (numberEnds[slot] > 0 || numberEnds[source] > 0)
                    numbered[i] = texts[slot].Substring(0, numberEnds[slot]) + texts[source].Substring(numberEnds[source]);
            }
            rowBreaks[i] = breaks[mode == LineSortMode.Unique ? source : i];
        }
        rowBreaks[rows.Length - 1] = breaks[count - 1];
        for (int i = 0; i < rows.Length - 1 && plan.Removed > 0; i++)
            if (rowBreaks[i] == "\r" && rows[i + 1].Length == 0 && rowBreaks[i + 1] == "\n") rowBreaks[i] = "\r\n";

        if (mode != LineSortMode.Unique) rows = numbered;
        int[] sources = plan.Sources = origin.ToArray();
        if (markdown) {
            plan.Refusal = MarkdownLivePreview.CheckLineOrder(document, first, last, rows, sources, texts);
            if (plan.Refusal != MarkdownLivePreview.LineOrderRefusal.None) return plan;
        }
        plan.Command = BuildCommand(document, first, start, texts, breaks, rows, rowBreaks);
        if (mode != LineSortMode.Unique || plan.Command == null || numberEnds[slots[0]] == 0) return plan;
        for (; passed < slots.Count; passed++) broken |= NumberBreaks(numberEnds, numbers, slots, passed);
        CommandResult continued = BuildCommand(document, first, start, texts, breaks, numbered, rowBreaks);
        if ((broken || next == slots.Count || MarkdownStructuralInput.RenumberAfterRemoval(document, continued, document.GetLineByNumber(first + slots[slots.Count - 1]), numbers[slots[next - 1]] + 1))
            && MarkdownLivePreview.CheckLineOrder(document, first, last, numbered, sources, texts) == MarkdownLivePreview.LineOrderRefusal.None
            && MarkdownLivePreview.KeepsListOwnership(document, plan.Command.Edits, continued.Edits)) plan.Command = continued;
        return plan;
    }

    static bool NumberBreaks(int[] numberEnds, int[] numbers, List<int> slots, int at) {
        return at > 0 && numberEnds[slots[at]] > 0 && numbers[slots[at]] != numbers[slots[at - 1]] + 1;
    }

    static void ReadBody(string text, out int numberEnd, out int number, out int body) {
        numberEnd = number = 0;
        MarkdownLivePreview.QuotePrefix quote = MarkdownLivePreview.QuoteMarkers(text);
        body = quote.Depth > 0 ? quote.BodyStart : 0;
        MarkdownLivePreview.ListPrefix list;
        if (!MarkdownLivePreview.ReadList(text, body, out list)) return;
        if (list.Ordered) {
            numberEnd = list.End;
            number = Int32.Parse(list.RawNumber, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        body = list.Body;
    }

    static bool IsListBody(string text, int body) {
        MarkdownLivePreview.QuotePrefix quote = MarkdownLivePreview.QuoteMarkers(text);
        return body > (quote.Depth > 0 ? quote.BodyStart : 0);
    }

    static bool HasText(string text, int from) {
        for (int i = from; i < text.Length; i++) if (!Char.IsWhiteSpace(text[i])) return true;
        return false;
    }

    static CommandResult BuildCommand(TextDocument document, int first, int start, string[] texts, string[] breaks, string[] rows, string[] rowBreaks) {
        int from = 0, oldEnd = texts.Length, newEnd = rows.Length;
        while (from < oldEnd && from < newEnd && texts[from] == rows[from] && breaks[from] == rowBreaks[from]) from++;
        if (from == oldEnd && from == newEnd) return null;
        while (oldEnd > from && newEnd > from && texts[oldEnd - 1] == rows[newEnd - 1] && breaks[oldEnd - 1] == rowBreaks[newEnd - 1]) { oldEnd--; newEnd--; }
        // Ending the edit inside the block keeps the DocumentLine (fold anchor) of the line after it.
        if (newEnd == from && from > 0) from--;
        bool keepBreak = newEnd > from && breaks[oldEnd - 1] == rowBreaks[newEnd - 1];
        var text = new StringBuilder();
        for (int i = from; i < newEnd; i++) {
            text.Append(rows[i]);
            if (i < newEnd - 1 || !keepBreak) text.Append(rowBreaks[i]);
        }
        DocumentLine tail = document.GetLineByNumber(first + oldEnd - 1);
        int offset = document.GetLineByNumber(first + from).Offset;
        int length = tail.EndOffset + (keepBreak ? 0 : tail.DelimiterLength) - offset;
        var result = new CommandResult { SelectionStart = start };
        result.Add(offset, length, text.ToString());
        for (int i = 0; i < rows.Length; i++) result.SelectionLength += rows[i].Length + (i < rows.Length - 1 ? rowBreaks[i].Length : 0);
        return result;
    }

    static ReferenceTable References(TextDocument document, string[] texts, List<int> slots) {
        if (!slots.Exists(delegate(int slot) { return texts[slot].IndexOf('[') >= 0; })) return null;
        var links = MarkdownLivePreview.DocumentReferenceDestinations(document, false);
        if (links == null || links.Count == 0) return null;
        var table = new ReferenceTable();
        foreach (var link in links) table.AddLink(link.Key, MarkdownPlainText.SerializeReferenceAddress(link.Value, true));
        return table;
    }

    static int[] Order(TextDocument markdown, string[] texts, int[] bodies, List<int> slots, bool descending) {
        CompareInfo culture = CultureInfo.CurrentCulture.CompareInfo;
        var keys = new byte[texts.Length][];
        var buffer = new List<byte>();
        var parts = new List<SortPart>();
        ReferenceTable references = markdown == null ? null : References(markdown, texts, slots);
        foreach (int slot in slots) keys[slot] = markdown == null ? SortKeyOf(texts[slot], bodies[slot], culture, buffer, parts)
            : SortKeyOf(MarkdownPlainText.ConvertInline(texts[slot].Substring(bodies[slot]), "", references), 0, culture, buffer, parts);
        int[] order = slots.ToArray();
        int prefix = order.Length == 0 ? 0 : keys[order[0]].Length;
        for (int i = 1; i < order.Length && prefix > 0; i++) {
            byte[] key = keys[order[i]], first = keys[order[0]];
            int limit = Math.Min(prefix, key.Length);
            for (prefix = 0; prefix < limit && first[prefix] == key[prefix]; prefix++) { }
        }
        Array.Sort(order, delegate(int a, int b) {
            int compared = Compare(keys[a], keys[b], prefix);
            if (compared == 0) return a.CompareTo(b);
            return descending ? -compared : compared;
        });
        return order;
    }

    internal struct SortPart { internal string Text; internal byte[] Key; }

    internal static byte[] SortKeyOf(string text, int from, CompareInfo culture, List<byte> buffer, List<SortPart> parts = null) {
        buffer.Clear();
        if (parts == null) parts = new List<SortPart>();
        for (int at = from, index = 0; ; index++) {
            int digits = at;
            while (digits < text.Length && !IsDigit(text[digits])) digits++;
            if (index == parts.Count) parts.Add(new SortPart());
            var part = parts[index];
            if (part.Text == null || part.Text.Length != digits - at || String.CompareOrdinal(part.Text, 0, text, at, digits - at) != 0) {
                part.Text = text.Substring(at, digits - at);
                part.Key = culture.GetSortKey(part.Text, KeyOptions).KeyData;
                parts[index] = part;
            }
            foreach (byte value in part.Key) {
                buffer.Add(value);
                if (value == 0) buffer.Add(255);
            }
            buffer.Add(0);
            buffer.Add(1);
            if (digits == text.Length) return buffer.ToArray();
            at = digits;
            while (at < text.Length && IsDigit(text[at])) at++;
            while (digits < at && DigitOf(text[digits]) == 0) digits++;
            int length = at - digits;
            for (int shift = 24; shift >= 0; shift -= 8) buffer.Add((byte)(length >> shift));
            for (; digits < at; digits++) buffer.Add((byte)('0' + DigitOf(text[digits])));
        }
    }

    static bool IsDigit(char value) { return DigitOf(value) >= 0; }

    static int DigitOf(char value) {
        return value >= '0' && value <= '9' ? value - '0' : value >= '\uff10' && value <= '\uff19' ? value - '\uff10' : -1;
    }

    internal static int Compare(byte[] a, byte[] b, int start = 0) {
        int shared = Math.Min(a.Length, b.Length);
        for (int i = start; i < shared; i++) if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
        return a.Length.CompareTo(b.Length);
    }
}

public partial class MainWindow {
    internal void SortSelectedLines(bool descending) { RunLineSort(descending ? LineSortMode.Descending : LineSortMode.Ascending); }

    internal void RemoveDuplicateLines() { RunLineSort(LineSortMode.Unique); }

    void AddLineCommands(System.Windows.Controls.MenuItem menu) {
        menu.Items.Add(new System.Windows.Controls.Separator());
        int from = menu.Items.Count;
        Item(menu, "줄 오름차순 정렬", "edit.sortLinesAscending", delegate { SortSelectedLines(false); });
        Item(menu, "줄 내림차순 정렬", "edit.sortLinesDescending", delegate { SortSelectedLines(true); });
        Item(menu, "중복된 줄 지우기", "edit.removeDuplicateLines", RemoveDuplicateLines);
        var items = new List<System.Windows.Controls.MenuItem>();
        for (int i = from; i < menu.Items.Count; i++) items.Add((System.Windows.Controls.MenuItem)menu.Items[i]);
        menu.SubmenuOpened += delegate {
            bool usable = CanEditSelectedLines();
            foreach (var item in items) item.IsEnabled = usable;
        };
    }

    internal bool CanEditSelectedLines() {
        int first, last;
        return LineEditAllowed() && !source.IsReadOnly && !DocumentActionBlocked && SelectedLineRange(out first, out last);
    }

    bool SelectedLineRange(out int first, out int last) {
        first = last = 0;
        TextDocument document = source.Document;
        if (document == null) return false;
        var rectangle = source.TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if (rectangle != null && MultiRowRectangle()) {
            first = Math.Min(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            last = Math.Max(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            return last > first;
        }
        int start = source.SelectionStart, length = source.SelectionLength;
        if (length == 0) return false;
        first = document.GetLineByOffset(start).LineNumber;
        last = document.GetLineByOffset(start + length - 1).LineNumber;
        return last > first;
    }

    void RunLineSort(LineSortMode mode) {
        if (!LineEditAllowed() || source.IsReadOnly || DocumentActionBlocked) return;
        RunAfterEditorComposition("line sort", delegate { ApplyLineSort(mode); });
    }

    void ApplyLineSort(LineSortMode mode) {
        if (!LineEditAllowed() || source.IsReadOnly || DocumentActionBlocked) return;
        try {
            FlushDocumentChanges();
            int first, last;
            if (!SelectedLineRange(out first, out last)) { ShowStatusNotice(T("두 줄 이상 선택하세요.")); return; }
            TextDocument document = source.Document;
            int start = source.SelectionStart, length = source.SelectionLength;
            if (MultiRowRectangle()) {
                start = document.GetLineByNumber(first).Offset;
                length = document.GetLineByNumber(last).EndOffset - start;
            }
            bool markdown = LiveFormat;
            var plan = LineSortCommands.Prepare(document, first, last, mode, markdown);
            if (plan.Refusal != MarkdownLivePreview.LineOrderRefusal.None) { ShowStatusNotice(LineOrderNotice(plan.Refusal)); return; }
            if (plan.Command == null) {
                ShowStatusNotice(mode == LineSortMode.Unique ? T("중복된 줄이 없습니다.") : T("이미 정렬되어 있습니다."));
                return;
            }
            var kept = plan.Remap();
            if (!ApplyLineRemap(document, kept, delegate { return ApplyCommandResultCore(plan.Command, start, length, chapterMove: kept); })) return;
            source.Focus();
            ShowStatusNotice(mode == LineSortMode.Unique ? String.Format(T("중복된 줄 {0:N0}개를 지웠습니다."), plan.Removed) : T("줄을 정렬했습니다."));
        } catch (Exception ex) { ReportCommandFailure(ex); }
    }

    string LineOrderNotice(MarkdownLivePreview.LineOrderRefusal refusal) {
        switch (refusal) {
            case MarkdownLivePreview.LineOrderRefusal.Structure: return T("표·코드·수식·HTML·제목·구분선·정의가 있어 줄을 바꾸지 않았습니다.");
            case MarkdownLivePreview.LineOrderRefusal.Mixed: return T("종류나 단계가 다른 줄이 섞여 있어 바꾸지 않았습니다.");
            case MarkdownLivePreview.LineOrderRefusal.Dependent: return T("바로 다음 내용이 선택한 줄에 딸려 있어 바꾸지 않았습니다.");
            case MarkdownLivePreview.LineOrderRefusal.Spanning: return T("여러 줄에 걸친 서식이 있어 줄을 바꾸지 않았습니다.");
            default: return T("자리를 바꾸면 문서 구조가 달라져 바꾸지 않았습니다.");
        }
    }
}
}
