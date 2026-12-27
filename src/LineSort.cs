using System;
using System.Collections.Generic;
using System.Globalization;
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

    [ThreadStatic] static WeakReference<Buffers> available;
    sealed class Buffers {
        internal bool Busy;
        internal char[] Input, Output;
        internal int InputLength, OutputLength;
        internal int[] Starts, Next, Buckets, Ends;
        internal string[] Breaks;
        internal NaturalKey[] Keys;
        internal readonly List<int> Slots = new List<int>();
        internal static T[] Fit<T>(ref T[] buffer, int count) {
            if (buffer == null || buffer.Length < count) buffer = new T[count];
            return buffer;
        }
    }
    sealed class Block {
        internal readonly int Start, Count;
        internal readonly Buffers Work;
        internal readonly char[] Data;
        internal readonly int[] At;
        internal readonly string[] Breaks, Lines;
        string text;
        internal string Collation { get { return text ?? (text = new string(Data, 0, At[Count])); } }
        internal Block(TextDocument document, int first, int last, bool markdown, Buffers work) {
            Work = work;
            DocumentLine line = document.GetLineByNumber(first), end = document.GetLineByNumber(last);
            Start = line.Offset;
            int size = end.EndOffset + end.DelimiterLength - Start;
            Data = Buffers.Fit(ref work.Input, size);
            work.InputLength = size;
            var tree = document.CreateSnapshot() as RopeTextSource;
            if (tree != null) tree.GetRope().CopyTo(Start, Data, 0, size);
            else using (var reader = document.CreateReader(Start, size)) {
                if (reader.ReadBlock(Data, 0, size) != size) throw new System.IO.EndOfStreamException();
            }
            Count = last - first + 1;
            At = Buffers.Fit(ref work.Starts, Count + 1);
            Breaks = Buffers.Fit(ref work.Breaks, Count);
            if (markdown) Lines = new string[Count];
            for (int i = 0; i < Count; i++, line = line.NextLine) {
                int stop = At[i] + line.Length, length = line.DelimiterLength;
                At[i + 1] = stop + length;
                Breaks[i] = length == 0 ? "" : length == 2 ? "\r\n" : Data[stop] == '\n' ? "\n" :
                    Data[stop] == '\r' ? "\r" : Data[stop] == '\u2028' ? "\u2028" : Data[stop] == '\u2029' ? "\u2029" : new string(Data[stop], 1);
                if (markdown) Lines[i] = new string(Data, At[i], line.Length);
            }
        }
        internal int End(int i) { return At[i + 1] - Breaks[i].Length; }
        internal bool Same(int old, int source, string row) {
            if (Lines != null) return Lines[old] == row;
            if (old == source) return true;
            int length = End(old) - At[old];
            return length == End(source) - At[source] && Equal(Data, At[old], At[source], length);
        }
    }

    internal static LinePlan Prepare(TextDocument document, int first, int last, LineSortMode mode, bool markdown) {
        Buffers work;
        if (available == null || !available.TryGetTarget(out work) || work.Busy) {
            work = new Buffers();
            available = new WeakReference<Buffers>(work);
        }
        work.Busy = true;
        try { return PrepareBlock(document, first, last, mode, markdown, work); }
        finally {
            if (work.InputLength != 0) Array.Clear(work.Input, 0, work.InputLength);
            if (work.OutputLength != 0) Array.Clear(work.Output, 0, work.OutputLength);
            work.InputLength = work.OutputLength = 0;
            if (markdown && mode != LineSortMode.Unique && work.Keys != null)
                Array.Clear(work.Keys, 0, Math.Min(work.Keys.Length, last - first + 1));
            work.Slots.Clear();
            work.Busy = false;
        }
    }
    static LinePlan PrepareBlock(TextDocument document, int first, int last, LineSortMode mode, bool markdown, Buffers work) {
        var plan = new LinePlan { First = first, Last = last };
        int count = last - first + 1;
        bool unique = mode == LineSortMode.Unique;
        var block = new Block(document, first, last, markdown, work);
        var texts = block.Lines;
        var numberEnds = markdown ? new int[count] : null;
        var numbers = markdown ? new int[count] : null;
        var bodies = markdown ? new int[count] : null;
        var slots = markdown || !unique ? work.Slots : null;
        if (slots != null && slots.Capacity < count) slots.Capacity = count;
        if (markdown) {
            for (int i = 0; i < count; i++) {
                string text = texts[i];
                ReadBody(text, out numberEnds[i], out numbers[i], out bodies[i]);
                if (numberEnds[i] > 0 || HasText(text, bodies[i], text.Length) || bodies[i] > 0 && IsListBody(text, bodies[i])) slots.Add(i);
            }
        } else if (!unique) {
            for (int i = 0; i < count; i++) {
                int end = block.End(i), start = block.At[i];
                while (start < end && char.IsWhiteSpace(block.Data[start])) start++;
                if (start != end) slots.Add(i);
            }
        }
        int[] sources = plan.Sources = unique ? Unique(block, slots, numberEnds) :
            Order(markdown ? document : null, block, bodies, slots, mode == LineSortMode.Descending);
        plan.Removed = count - sources.Length;
        string[] rowBreaks = block.Breaks;
        if (plan.Removed > 0) {
            rowBreaks = new string[sources.Length];
            for (int i = 0; i < sources.Length - 1; i++) rowBreaks[i] = block.Breaks[sources[i]];
            rowBreaks[sources.Length - 1] = block.Breaks[count - 1];
            for (int i = 0; i < sources.Length - 1; i++)
                if (rowBreaks[i] == "\r" && block.At[sources[i + 1]] == block.End(sources[i + 1]) && rowBreaks[i + 1] == "\n") rowBreaks[i] = "\r\n";
        }

        if (!markdown) {
            if (!unique || plan.Removed > 0) plan.Command = BuildCommand(block, sources, null, rowBreaks);
            return plan;
        }

        var rows = new string[sources.Length];
        for (int i = 0; i < rows.Length; i++) {
            int source = sources[i];
            rows[i] = !unique && source != i && (numberEnds[i] > 0 || numberEnds[source] > 0)
                ? texts[i].Substring(0, numberEnds[i]) + texts[source].Substring(numberEnds[source]) : texts[source];
        }
        plan.Refusal = MarkdownLivePreview.CheckLineOrder(document, first, last, rows, sources, texts);
        if (plan.Refusal != MarkdownLivePreview.LineOrderRefusal.None) return plan;
        plan.Command = BuildCommand(block, sources, rows, rowBreaks);
        if (!unique || plan.Command == null || numberEnds[slots[0]] == 0) return plan;
        var numbered = (string[])rows.Clone();
        int next = 0, passed = 0;
        bool broken = false;
        for (int i = 0; i < sources.Length; i++) {
            int source = sources[i];
            while (passed < slots.Count && slots[passed] <= source) {
                broken |= NumberBreaks(numberEnds, numbers, slots, passed);
                if (slots[passed++] != source) continue;
                if (broken) next = passed - 1;
                broken = false;
                int slot = slots[next++];
                if (slot != source && (numberEnds[slot] > 0 || numberEnds[source] > 0))
                    numbered[i] = texts[slot].Substring(0, numberEnds[slot]) + texts[source].Substring(numberEnds[source]);
            }
        }
        for (; passed < slots.Count; passed++) broken |= NumberBreaks(numberEnds, numbers, slots, passed);
        CommandResult continued = BuildCommand(block, sources, numbered, rowBreaks);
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

    static bool HasText(string text, int from, int end) {
        for (int i = from; i < end; i++) if (!Char.IsWhiteSpace(text[i])) return true;
        return false;
    }

    static bool Equal(char[] data, int left, int right, int length) {
        for (int i = 0; i < length; i++) if (data[left + i] != data[right + i]) return false;
        return true;
    }
    struct Slice : IEquatable<Slice> {
        internal Block Block;
        internal string Text;
        internal int Start, End;
        internal char this[int index] { get { return Text == null ? Block.Data[index] : Text[index]; } }
        internal string Collation { get { return Text ?? Block.Collation; } }
        public bool Equals(Slice other) {
            int length = End - Start;
            if (length != other.End - other.Start) return false;
            if (length == 0) return true;
            if (Text == null && other.Text == null && Block == other.Block) return Equal(Block.Data, Start, other.Start, length);
            return string.CompareOrdinal(Collation, Start, other.Collation, other.Start, length) == 0;
        }
        public override bool Equals(object other) { return other is Slice && Equals((Slice)other); }
        public override int GetHashCode() {
            int hash = End - Start;
            for (int i = Start; i < End; i++) hash = unchecked(hash * 31 + this[i]);
            return hash;
        }
    }

    static int[] Unique(Block block, List<int> slots, int[] numberEnds) {
        int count = block.Count, kept = 0, slot = 0;
        var sources = new int[count];
        int[] buckets = Buffers.Fit(ref block.Work.Buckets, count), next = Buffers.Fit(ref block.Work.Next, count);
        int[] ends = Buffers.Fit(ref block.Work.Ends, count);
        Array.Clear(buckets, 0, count);
        char[] text = block.Data;
        for (int i = 0; i < count; i++) {
            if (slots == null || slot < slots.Count && slots[slot] == i) {
                int start = block.At[i], end = block.End(i);
                if (slots != null) { start += numberEnds[i]; slot++; }
                while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
                if (slots != null || end > start) {
                    uint hash = (uint)(end - start);
                    for (int at = start; at < end; at++) hash = unchecked(hash * 31 + text[at]);
                    int bucket = (int)(hash % (uint)count);
                    int previous = buckets[bucket] - 1;
                    while (previous >= 0) {
                        int other = block.At[previous] + (numberEnds == null ? 0 : numberEnds[previous]);
                        if (end - start == ends[previous] - other && Equal(text, start, other, end - start)) break;
                        previous = next[previous];
                    }
                    if (previous >= 0) continue;
                    ends[i] = end;
                    next[i] = buckets[bucket] - 1;
                    buckets[bucket] = i + 1;
                }
            }
            sources[kept++] = i;
        }
        if (kept < count) Array.Resize(ref sources, kept);
        return sources;
    }

    static CommandResult BuildCommand(Block block, int[] sources, string[] rows, string[] rowBreaks) {
        string[] breaks = block.Breaks;
        int from = 0, oldEnd = block.Count, newEnd = sources.Length;
        while (from < oldEnd && from < newEnd && breaks[from] == rowBreaks[from] &&
            block.Same(from, sources[from], rows == null ? null : rows[from])) from++;
        if (from == oldEnd && from == newEnd) return null;
        while (oldEnd > from && newEnd > from && breaks[oldEnd - 1] == rowBreaks[newEnd - 1] &&
            block.Same(oldEnd - 1, sources[newEnd - 1], rows == null ? null : rows[newEnd - 1])) { oldEnd--; newEnd--; }
        // Ending the edit inside the block keeps the DocumentLine (fold anchor) of the line after it.
        if (newEnd == from && from > 0) from--;
        bool keepBreak = newEnd > from && breaks[oldEnd - 1] == rowBreaks[newEnd - 1];
        int offset = block.At[from], length = (keepBreak ? block.End(oldEnd - 1) : block.At[oldEnd]) - offset;
        int size = length;
        if (sources.Length != block.Count) {
            size = 0;
            for (int i = from; i < newEnd; i++) {
                size += rows == null ? block.End(sources[i]) - block.At[sources[i]] : rows[i].Length;
                if (i < newEnd - 1 || !keepBreak) size += rowBreaks[i].Length;
            }
        }
        char[] text = Buffers.Fit(ref block.Work.Output, size);
        block.Work.OutputLength = Math.Max(size, block.Work.OutputLength);
        int position = 0;
        for (int i = from; i < newEnd; i++) {
            string ending = i < newEnd - 1 || !keepBreak ? rowBreaks[i] : "";
            if (rows == null) {
                int source = sources[i];
                int start = block.At[source], end = block.End(source);
                if (ending == breaks[source]) { end += ending.Length; ending = ""; }
                Array.Copy(block.Data, start, text, position, end - start);
                position += end - start;
            } else {
                rows[i].CopyTo(0, text, position, rows[i].Length);
                position += rows[i].Length;
            }
            if (ending.Length != 0) {
                text[position++] = ending[0];
                if (ending.Length == 2) text[position++] = ending[1];
            }
        }
        var result = new CommandResult { SelectionStart = block.Start, SelectionLength = block.End(block.Count - 1) - length + position };
        result.Add(block.Start + offset, length, new string(text, 0, position));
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

    struct NaturalKey {
        internal ulong Head;
        internal string Text;
        internal int Tail, End;
    }
    const uint NineDigits = 1000000000;

    static uint ReadNumber(Slice text, ref int at) {
        int end = text.End;
        if (at == end) return 0;
        while (at < end && DigitOf(text[at]) == 0) at++;
        int first = at;
        uint number = 0;
        while (at < end) {
            int digit = DigitOf(text[at]);
            if (digit < 0) break;
            number = unchecked(number * 10 + (uint)digit);
            at++;
        }
        int length = at - first;
        return length <= 9 ? number + 1 : NineDigits + (uint)length;
    }
    static Slice ReadWord(Slice text, ref int at) {
        text.Start = at;
        while (at < text.End && !IsDigit(text[at])) at++;
        text.End = at;
        return text;
    }
    static readonly byte[] EmptyWordKey = new byte[] { 1, 1, 1, 1, 0 };
    static bool SimpleWord(Slice s) {
        if (s.Start >= s.End) return false;
        for (int i = s.Start; i < s.End; i++) {
            char c = s[i];
            if (!((c >= 0x20 && c <= 0x7E) || (c >= 0xAC00 && c <= 0xD7A3))) return false;
        }
        return true;
    }
    static byte[] WordSortKey(CompareInfo culture, Slice s) {
        int len = s.End - s.Start;
        if (len == 0) return EmptyWordKey;
        return culture.GetSortKey(s.Collation.Substring(s.Start, len), KeyOptions).KeyData;
    }
    static int CompareWords(CompareInfo culture, Slice a, Slice b) {
        int left = a.End - a.Start, right = b.End - b.Start;
        if (left == 0 && right == 0) return 0;
        bool simpleA = left != 0 && SimpleWord(a), simpleB = right != 0 && SimpleWord(b);
        if (simpleA && simpleB)
            return culture.Compare(a.Collation, a.Start, left, b.Collation, b.Start, right, KeyOptions);
        if (left == 0 && simpleB) return -1;
        if (right == 0 && simpleA) return 1;
        return Compare(WordSortKey(culture, a), WordSortKey(culture, b));
    }
    static int CompareTails(CompareInfo culture, Block block, NaturalKey a, NaturalKey b) {
        uint number = (uint)a.Head;
        int left = a.Tail, right = b.Tail;
        Slice first = new Slice { Block = block, Text = a.Text, End = a.End };
        Slice second = new Slice { Block = block, Text = b.Text, End = b.End };
        for (;;) {
            if (number > NineDigits) {
                int length = (int)(number - NineDigits);
                for (int i = length; i > 0; i--) {
                    int compared = DigitOf(first[left - i]) - DigitOf(second[right - i]);
                    if (compared != 0) return compared;
                }
            }
            if (left == a.End && right == b.End) return 0;
            Slice x = ReadWord(first, ref left), y = ReadWord(second, ref right);
            if (!x.Equals(y)) {
                int compared = CompareWords(culture, x, y);
                if (compared != 0) return compared;
            }
            number = ReadNumber(first, ref left);
            uint other = ReadNumber(second, ref right);
            if (number != other) return number < other ? -1 : 1;
        }
    }
    static int[] WordRanks(List<Slice> words, CompareInfo culture) {
        int count = words.Count;
        var order = new int[count];
        bool allSimple = true;
        for (int i = 0; i < count; i++) {
            order[i] = i;
            if (allSimple && !SimpleWord(words[i])) allSimple = false;
        }
        var ranks = new int[count];
        int rank = 0;
        if (allSimple) {
            Array.Sort(order, delegate(int a, int b) {
                Slice x = words[a], y = words[b];
                return culture.Compare(x.Collation, x.Start, x.End - x.Start, y.Collation, y.Start, y.End - y.Start, KeyOptions);
            });
            for (int i = 1; i < count; i++) {
                Slice x = words[order[i - 1]], y = words[order[i]];
                if (culture.Compare(x.Collation, x.Start, x.End - x.Start, y.Collation, y.Start, y.End - y.Start, KeyOptions) != 0) rank++;
                ranks[order[i]] = rank;
            }
            return ranks;
        }
        var keys = new byte[count][];
        for (int i = 0; i < count; i++) keys[i] = WordSortKey(culture, words[i]);
        Array.Sort(order, delegate(int a, int b) { return Compare(keys[a], keys[b]); });
        for (int i = 1; i < count; i++) {
            if (Compare(keys[order[i - 1]], keys[order[i]]) != 0) rank++;
            ranks[order[i]] = rank;
        }
        return ranks;
    }
    static int[] Radix(int[] order, NaturalKey[] keys, ulong varied, bool descending, Buffers work) {
        if (varied == 0) return order;
        int[] retained = order;
        int countRows = order.Length;
        var next = Buffers.Fit(ref work.Next, countRows);
        var counts = new int[256];
        int mask = descending ? 255 : 0;
        for (int shift = 0; varied != 0; shift += 8, varied >>= 8) {
            if ((varied & 255) == 0) continue;
            Array.Clear(counts, 0, counts.Length);
            for (int i = 0; i < countRows; i++) counts[(int)((keys[order[i]].Head >> shift) & 255) ^ mask]++;
            int offset = 0;
            for (int i = 0; i < counts.Length; i++) {
                int count = counts[i];
                counts[i] = offset;
                offset += count;
            }
            for (int i = 0; i < countRows; i++) {
                int slot = order[i], bucket = (int)((keys[slot].Head >> shift) & 255) ^ mask;
                next[counts[bucket]++] = slot;
            }
            int[] swap = order;
            order = next;
            next = swap;
        }
        if (order != retained) Array.Copy(order, retained, countRows);
        return retained;
    }

    static int[] Order(TextDocument markdown, Block block, int[] bodies, List<int> slots, bool descending) {
        CompareInfo culture = CultureInfo.CurrentCulture.CompareInfo;
        ReferenceTable references = markdown == null ? null : References(markdown, block.Lines, slots);
        int count = block.Count;
        var keys = Buffers.Fit(ref block.Work.Keys, count);
        var words = new List<Slice>();
        Dictionary<Slice, int> indices = null;
        bool tails = false;
        foreach (int slot in slots) {
            string text = null;
            int at = block.At[slot], end = block.End(slot);
            if (markdown != null) {
                text = MarkdownPlainText.ConvertInline(block.Lines[slot].Substring(bodies[slot]), "", references);
                at = 0;
                end = text.Length;
            }
            Slice line = new Slice { Text = text, Block = block, End = end };
            Slice word = ReadWord(line, ref at);
            int index = 0;
            if (words.Count == 0) words.Add(word);
            else if (!word.Equals(words[0])) {
                if (indices == null) indices = new Dictionary<Slice, int>();
                if (!indices.TryGetValue(word, out index)) {
                    index = words.Count;
                    indices.Add(word, index);
                    words.Add(word);
                }
            }
            uint number = ReadNumber(line, ref at);
            keys[slot] = new NaturalKey { Text = text, Head = ((ulong)index << 32) | number, Tail = at, End = end };
            if (number > NineDigits || at < end) tails = true;
        }

        int[] order = slots.ToArray();
        if (order.Length > 1) {
            int[] ranks = words.Count == 1 ? null : WordRanks(words, culture);
            ulong varied = 0;
            foreach (int slot in order) {
                ulong key = keys[slot].Head;
                if (ranks != null) keys[slot].Head = ((ulong)ranks[(int)(key >> 32)] << 32) | (uint)key;
                varied |= keys[slot].Head ^ keys[order[0]].Head;
            }
            order = Radix(order, keys, varied, descending, block.Work);
            if (tails) {
                var tie = Comparer<int>.Create(delegate(int a, int b) {
                    int compared = CompareTails(culture, block, keys[a], keys[b]);
                    if (compared == 0) return a.CompareTo(b);
                    return descending ? -compared : compared;
                });
                for (int start = 0; start < order.Length; ) {
                    int end = start + 1;
                    while (end < order.Length && keys[order[start]].Head == keys[order[end]].Head) end++;
                    if (end > start + 1) Array.Sort(order, start, end - start, tie);
                    start = end;
                }
            }
        }
        if (order.Length == count) return order;
        var sources = new int[count];
        for (int i = 0; i < count; i++) sources[i] = i;
        for (int i = 0; i < order.Length; i++) sources[slots[i]] = order[i];
        return sources;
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
