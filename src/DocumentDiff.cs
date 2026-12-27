using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote
{
    internal enum DiffRowKind { Equal, Added, Deleted, Modified, FoldedContext }

    internal struct DiffOptions
    {
        internal bool IgnoreWhitespace, IgnoreCase, DiffOnly;
        internal int ContextLines;
    }

    internal struct DiffSpan
    {
        internal int Start, Length;
    }

    internal sealed class DiffHunk
    {
        internal int Index, FirstRowIndex, FirstUnifiedRowIndex;
        internal int LeftStartLine, LeftLineCount, RightStartLine, RightLineCount;
        internal int AllRowIndex;
        internal bool IsApproximate;
        internal int[] RowLeft, RowRight, LeftToSideRow, RightToSideRow;
        internal int ModifiedCount;
        internal int SideRowCount { get { return RowLeft != null ? RowLeft.Length : Math.Max(LeftLineCount, RightLineCount); } }
    }

    internal sealed class DiffRow
    {
        internal DiffRowKind Kind;
        internal int LeftLineNumber, RightLineNumber;
        internal string LeftText = "", RightText = "";
        internal int HunkIndex = -1, FoldedCount, FoldId;
        internal bool IsHunkFirstRow;
        internal DiffSpan[] LeftSpans, RightSpans;
        internal bool IntraComputed;
        internal DiffRow SourceRow;
        internal object ViewKey;
        internal int ViewIndex;

        public override bool Equals(object obj)
        {
            if (ReferenceEquals(this, obj)) return true;
            var row = obj as DiffRow;
            return ViewKey != null && row != null && row.ViewKey == ViewKey && row.ViewIndex == ViewIndex;
        }

        public override int GetHashCode()
        {
            return ViewKey == null ? base.GetHashCode() : ViewKey.GetHashCode() ^ ViewIndex;
        }
    }

    internal sealed class DiffResult
    {
        internal IList<DiffRow> AllSideBySideRows, SideBySideRows, UnifiedRows;
        internal List<DiffHunk> Hunks = new List<DiffHunk>();
        internal int AddedLines, DeletedLines, ModifiedLines, LeftTotalLines, RightTotalLines;
        internal bool IsApproximate, Truncated;

        internal string[] SliceLines(bool left, int startLine, int count)
        {
            return DocumentDiff.ExtractLines(this, left, startLine, count);
        }
    }

    internal static class DocumentDiff
    {
        private const int MaxLines = 250000, MaxChars = 32 * 1024 * 1024;
        private const int MaxSpanChars = 4000, LineDistance = 2048, TokenDistance = 128;
        internal const int BufferSize = 8192;
        private static readonly DiffSpan[] EmptySpans = new DiffSpan[0];

        internal static string[] SplitLines(string text)
        {
            return SplitLines(new StringTextSource(text), CancellationToken.None);
        }

        internal static string[] SplitLines(ITextSource source, CancellationToken token)
        {
            int total;
            return Split(source, false, token, out total);
        }

        internal static string[] SplitLines(ITextSource source, CancellationToken token, out int total)
        {
            return Split(source, true, token, out total);
        }

        private static string[] Split(ITextSource source, bool cap, CancellationToken token, out int total)
        {
            bool same;
            Lines lines = Lines.Read(source, null, cap, token, out same);
            total = lines.Total;
            var strings = new string[lines.Count];
            for (int i = 0; i < strings.Length; i++) {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                strings[i] = lines.Text(i);
            }
            return strings;
        }

        internal static IList<DiffRow> PreviewRows(ITextSource source, bool isLeft, CancellationToken token, out bool truncated)
        {
            token.ThrowIfCancellationRequested();
            source = source.CreateSnapshot();
            Workspace work = Workspace.Rent();
            try {
                bool same;
                Lines lines = Lines.Read(source, null, true, token, out same, Workspace.Bounds(ref work.BoundsA, source.TextLength));
                lines.Freeze(token);
                truncated = lines.Count != lines.Total;
                return new Rows(lines, isLeft);
            } finally {
                work.Return();
            }
        }

        private struct MatchRun
        {
            internal int First, End, Delta;
        }

        private sealed class Frontiers
        {
            internal readonly int[] Forward, Reverse;

            internal Frontiers(int distance)
            {
                int size = 2 * ((distance + 1) / 2) + 3;
                Forward = new int[size];
                Reverse = new int[size];
            }
        }

        private sealed class Workspace
        {
            private static Workspace spare;
            internal int[] BoundsA, BoundsB, MapX, MapY, KeysX, KeysY, Table;
            private MatchRun[] runs;
            internal readonly Frontiers Vectors = new Frontiers(LineDistance);
            internal Pairing Pairs;

            internal static Workspace Rent()
            {
                return Interlocked.Exchange(ref spare, null) ?? new Workspace();
            }

            internal void Return()
            {
                if (Table != null && Table.Length > MaxLines * 2) Table = null;
                if (Pairs != null) Pairs.ClearGrams();
                Interlocked.CompareExchange(ref spare, this, null);
            }

            internal static int[] Reserve(ref int[] buffer, int size, bool clear = false)
            {
                if (buffer == null || buffer.Length < size) buffer = new int[size];
                else if (clear) Array.Clear(buffer, 0, size);
                return buffer;
            }

            internal static int[] Bounds(ref int[] buffer, int length)
            {
                return Reserve(ref buffer, Math.Min(MaxLines - 1, length) + 2);
            }

            internal MatchRun[] ResetRuns(int count)
            {
                int size = (count + Lines.Block - 1) / Lines.Block;
                if (runs == null || runs.Length < size) runs = new MatchRun[size];
                else Array.Clear(runs, 0, size);
                return runs;
            }
        }

        private sealed class Lines
        {
            internal const int Block = 32;
            private const int Required = '\r' & '\n' & '\u2028' & '\u2029';
            private const int FixedBits = ~('\r' | '\n' | '\u2028' | '\u2029') | Required;
            internal readonly string[] Strings;
            internal readonly ITextSource Source;
            internal readonly string Raw;
            internal int Count, Total;
            internal int[] Bounds;
            private int[] offsets;
            private byte[] lengths;
            private int used;

            internal Lines(string[] strings, int count, int total)
            {
                Strings = strings;
                Count = count;
                Total = total;
            }

            private Lines(ITextSource source, int[] bounds)
            {
                Source = source;
                if (source.GetType() == typeof(StringTextSource)) Raw = source.Text;
                Bounds = bounds;
                if (bounds == null) Allocate(Block);
                else bounds[0] = 0;
            }

            private void Allocate(int count)
            {
                offsets = new int[2 * ((count + Block - 1) / Block)];
                lengths = new byte[count];
            }

            private void Append(int start, int end, bool pair, bool cap)
            {
                Total++;
                if (cap && (Total > MaxLines || end > MaxChars)) return;
                if (Bounds != null) {
                    Bounds[++Count] = ((end + 1) << 1) + (pair ? 3 : 0);
                    return;
                }
                if (Count % Block == 0) {
                    int i = (Count / Block) * 2;
                    if (i == offsets.Length) Array.Resize(ref offsets, i * 2);
                    offsets[i] = start;
                    offsets[i + 1] = used;
                }
                Count++;
                WriteLength(((uint)(end - start) << 1) | (pair ? 1u : 0u));
            }

            private void WriteLength(uint code)
            {
                while (code >= 128) {
                    if (used == lengths.Length) Array.Resize(ref lengths, used * 2);
                    lengths[used++] = (byte)((code & 127) | 128);
                    code >>= 7;
                }
                if (used == lengths.Length) Array.Resize(ref lengths, used * 2);
                lengths[used++] = (byte)code;
            }

            internal void Freeze(CancellationToken token)
            {
                Allocate(Count);
                int start = 0, block = 0;
                for (int i = 0; i < Count;) {
                    token.ThrowIfCancellationRequested();
                    offsets[block++] = start;
                    offsets[block++] = used;
                    int stop = Math.Min(Count, i + Block);
                    while (i < stop) {
                        int next = Bounds[++i], pair = next & 1;
                        int length = (next >> 1) - start - 1 - pair;
                        uint code = (uint)((length << 1) | pair);
                        if (code < 128 && used < lengths.Length) lengths[used++] = (byte)code;
                        else WriteLength(code);
                        start = next >> 1;
                    }
                }
                Bounds = null;
            }

            private void IndexRaw(string compare, CancellationToken token, ref bool same)
            {
                string text = Raw;
                int[] bounds = Bounds;
                int count = 0, total = 1;
                for (int p = 0; p < text.Length;) {
                    token.ThrowIfCancellationRequested();
                    int start = p, stop = p + Math.Min(BufferSize, text.Length - p);
                    while (p < stop) {
                        char c = text[p++];
                        if ((c & FixedBits) != Required) continue;
                        if (c != '\n' && c != '\r' && (c & ~1) != '\u2028') continue;
                        int end = p - 1;
                        bool pair = c == '\r' && p < text.Length && text[p] == '\n';
                        if (pair) p++;
                        if (total <= MaxLines && end <= MaxChars)
                            bounds[++count] = (p << 1) | (pair ? 1 : 0);
                        total++;
                    }
                    if (same && !ReferenceEquals(text, compare))
                        same = string.CompareOrdinal(text, start, compare, start, p - start) == 0;
                }
                if (total <= MaxLines && text.Length <= MaxChars) bounds[++count] = (text.Length + 1) << 1;
                Count = count;
                Total = total;
            }

            internal static Lines Read(ITextSource source, ITextSource compare, bool cap,
                CancellationToken token, out bool same, int[] bounds = null)
            {
                token.ThrowIfCancellationRequested();
                var lines = new Lines(source, bounds);
                same = compare != null && source.TextLength == compare.TextLength;
                if (bounds != null && lines.Raw != null && (!same || compare.GetType() == typeof(StringTextSource))) {
                    lines.IndexRaw(same ? compare.Text : null, token, ref same);
                    return lines;
                }
                var buffer = new char[BufferSize];
                var other = same && compare != source ? new char[BufferSize] : null;
                int begin = 0, offset = 0;
                bool cr = false;
                using (var reader = source.CreateReader())
                using (var check = other == null ? null : compare.CreateReader()) {
                    int n;
                    while ((n = reader.Read(buffer, 0, buffer.Length)) != 0) {
                        token.ThrowIfCancellationRequested();
                        if (same && other != null) {
                            same = check.ReadBlock(other, 0, n) == n;
                            for (int j = 0; same && j < n; j++) same = buffer[j] == other[j];
                        }
                        int i = 0;
                        if (cr) {
                            bool pair = buffer[0] == '\n';
                            lines.Append(begin, offset - 1, pair, cap);
                            cr = false;
                            if (pair) i++;
                            begin = offset + i;
                        }
                        for (; i < n; i++) {
                            char c = buffer[i];
                            if ((c & FixedBits) != Required) continue;
                            if (c == '\r') {
                                if (i + 1 == n) { cr = true; break; }
                                bool pair = buffer[i + 1] == '\n';
                                lines.Append(begin, offset + i, pair, cap);
                                if (pair) i++;
                            } else {
                                if (c != '\n' && c != '\u2028' && c != '\u2029') continue;
                                lines.Append(begin, offset + i, false, cap);
                            }
                            begin = offset + i + 1;
                        }
                        offset += n;
                    }
                }
                if (cr) {
                    lines.Append(begin, offset - 1, false, cap);
                    begin = offset;
                }
                lines.Append(begin, offset, false, cap);
                return lines;
            }

            private uint ReadLong(uint code, ref int p)
            {
                code &= 127;
                for (int shift = 7; ; shift += 7) {
                    byte b = lengths[p++];
                    code |= (uint)(b & 127) << shift;
                    if (b < 128) return code;
                }
            }

            internal void Range(int line, out int start, out int length)
            {
                if (Bounds != null) {
                    start = Bounds[line] >> 1;
                    int next = Bounds[line + 1];
                    length = (next >> 1) - start - 1 - (next & 1);
                    return;
                }
                int block = (line / Block) * 2;
                start = offsets[block];
                int p = offsets[block + 1];
                for (int left = line % Block; ; left--) {
                    uint code = lengths[p++];
                    if (code >= 128) code = ReadLong(code, ref p);
                    length = (int)(code >> 1);
                    if (left == 0) return;
                    start += length + 1 + (int)(code & 1);
                }
            }

            internal string Text(int line, string share = null)
            {
                if (Strings != null) return Strings[line];
                int start, length;
                Range(line, out start, out length);
                if (length == 0) return "";
                if (Raw == null) return Source.GetText(start, length);
                if (share != null && share.Length == length && string.CompareOrdinal(Raw, start, share, 0, length) == 0)
                    return share;
                return Raw.Substring(start, length);
            }

            internal int Length(int line)
            {
                if (Strings != null) return Strings[line].Length;
                int start, length;
                Range(line, out start, out length);
                return length;
            }
        }

        private sealed class Window
        {
            internal readonly Lines Lines;
            private readonly int[] index;
            private readonly string text;
            private readonly ICSharpCode.AvalonEdit.Utils.Rope<char> rope;
            private char[] buffer, previous;
            private int start = -BufferSize, prior = -BufferSize;

            internal Window(Lines lines)
            {
                Lines = lines;
                index = lines.Bounds;
                text = lines.Raw;
                if (lines.Source != null && lines.Source.GetType() == typeof(RopeTextSource))
                    rope = ((RopeTextSource)lines.Source).GetRope();
            }

            internal string Range(int line, out int offset, out int length)
            {
                if (index == null) {
                    string s = Lines.Strings[line];
                    offset = 0;
                    length = s.Length;
                    return s;
                }
                offset = index[line] >> 1;
                int next = index[line + 1];
                length = (next >> 1) - offset - 1 - (next & 1);
                return text;
            }

            internal char At(int offset)
            {
                if (offset < start || offset - start >= BufferSize) {
                    int page = offset - offset % BufferSize;
                    if (page != prior) {
                        if (previous == null) previous = new char[BufferSize];
                        int length = Math.Min(BufferSize, Lines.Source.TextLength - page);
                        if (rope != null) rope.CopyTo(page, previous, 0, length);
                        else using (var reader = Lines.Source.CreateReader(page, length)) {
                            if (reader.ReadBlock(previous, 0, length) != length) throw new System.IO.EndOfStreamException();
                        }
                    }
                    char[] swap = previous;
                    previous = buffer;
                    buffer = swap;
                    prior = start;
                    start = page;
                }
                return buffer[offset - start];
            }
        }

        private static bool Space(char c) { return c == ' ' || c == '\t'; }

        private static char Fold(char c)
        {
            if (c < 128) return c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
            return char.ToLower(c, CultureInfo.InvariantCulture);
        }

        private struct Cursor
        {
            private readonly string text;
            private readonly Window window;
            private readonly int start, end;
            private readonly DiffOptions options;
            private readonly CancellationToken token;
            private int pos;

            internal Cursor(Window source, int line, DiffOptions options, CancellationToken token)
            {
                this.options = options;
                this.token = token;
                window = source;
                int length;
                text = source.Range(line, out start, out length);
                end = start + length;
                pos = start;
            }

            private char Read(int i)
            {
                if (i % BufferSize == 0) token.ThrowIfCancellationRequested();
                return text == null ? window.At(i) : text[i];
            }

            internal int Next()
            {
                if (pos == end) return -1;
                int first = pos;
                char c = Read(pos++);
                if (options.IgnoreWhitespace && Space(c)) {
                    while (pos != end && Space(Read(pos))) pos++;
                    if (pos == end) return -1;
                    if (first != start) return ' ';
                    c = Read(pos++);
                }
                return options.IgnoreCase ? Fold(c) : c;
            }

            internal int Fingerprint()
            {
                ulong h = 14695981039346656037UL;
                const ulong prime = 1099511628211UL;
                if (text == null) {
                    int c;
                    while ((c = Next()) != -1) h = unchecked((h ^ (uint)c) * prime);
                } else if (!options.IgnoreCase && !options.IgnoreWhitespace) {
                    for (int i = start; i < end;) {
                        int stop = i + Math.Min(BufferSize, end - i);
                        while (i < stop) h = unchecked((h ^ text[i++]) * prime);
                        if (i != end) token.ThrowIfCancellationRequested();
                    }
                } else {
                    for (int i = start; i < end; i++) {
                        if (i % BufferSize == 0) token.ThrowIfCancellationRequested();
                        char c = text[i];
                        if (options.IgnoreWhitespace && Space(c)) {
                            int first = i;
                            while (i + 1 < end && Space(text[i + 1])) {
                                if (++i % BufferSize == 0) token.ThrowIfCancellationRequested();
                            }
                            if (first == start || i + 1 == end) continue;
                            c = ' ';
                        } else if (options.IgnoreCase) c = Fold(c);
                        h = unchecked((h ^ c) * prime);
                    }
                }
                int key = unchecked((int)(h ^ (h >> 32))) & int.MaxValue;
                return key == 0 ? 1 : key;
            }
        }

        private static int CountWithinBudget(string[] lines, CancellationToken token)
        {
            long chars = 0;
            int i = 0;
            for (; i < lines.Length && i < MaxLines; i++) {
                if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                if ((chars += lines[i].Length) > MaxChars) break;
            }
            return i;
        }

        internal static DiffResult Compute(ITextSource left, ITextSource right, DiffOptions options,
            CancellationToken token, HashSet<int> expandedFoldIds = null)
        {
            token.ThrowIfCancellationRequested();
            bool shared = ReferenceEquals(left, right);
            left = left.CreateSnapshot();
            right = shared ? left : right.CreateSnapshot();
            Workspace work = Workspace.Rent();
            try {
                bool same;
                Lines a = Lines.Read(left, right, true, token, out same, Workspace.Bounds(ref work.BoundsA, left.TextLength));
                Lines b = same ? a : Lines.Read(right, null, true, token, out same, Workspace.Bounds(ref work.BoundsB, right.TextLength));
                return Compare(a, b, options, token, expandedFoldIds, work);
            } finally {
                work.Return();
            }
        }

        internal static DiffResult Compute(string[] leftLines, string[] rightLines, DiffOptions options,
            CancellationToken token, HashSet<int> expandedFoldIds = null)
        {
            return ComputeCore(leftLines, rightLines, CountWithinBudget(leftLines, token),
                CountWithinBudget(rightLines, token), leftLines.Length, rightLines.Length, options, token, expandedFoldIds);
        }

        internal static DiffResult ComputeCore(string[] a, string[] b, int n, int m, int totalA, int totalB,
            DiffOptions options, CancellationToken token, HashSet<int> expanded)
        {
            token.ThrowIfCancellationRequested();
            bool bounded = n <= MaxLines && m <= MaxLines;
            Workspace work = bounded ? Workspace.Rent() : new Workspace();
            try {
                return Compare(new Lines(a, n, totalA), new Lines(b, m, totalB), options, token, expanded, work);
            } finally {
                if (bounded) work.Return();
            }
        }

        private static DiffResult Compare(Lines a, Lines b, DiffOptions options, CancellationToken token,
            HashSet<int> expanded, Workspace work)
        {
            token.ThrowIfCancellationRequested();
            var result = new DiffResult { LeftTotalLines = a.Total, RightTotalLines = b.Total,
                Truncated = a.Count != a.Total || b.Count != b.Total };
            result.IsApproximate = result.Truncated;
            if (a != b) new LineAlignment(a, b, result, options, token, work).Run();
            if (a.Bounds != null) a.Freeze(token);
            if (b.Bounds != null) b.Freeze(token);
            result.AllSideBySideRows = new Rows(a, b, result, options);
            BuildViews(result, options, expanded, token);
            return result;
        }

        private abstract class Alignment
        {
            protected readonly CancellationToken Token;
            private readonly int distance;
            private readonly int[] forward, reverse;

            protected Alignment(int distance, CancellationToken token, Frontiers vectors)
            {
                this.distance = distance;
                Token = token;
                forward = vectors.Forward;
                reverse = vectors.Reverse;
            }

            protected abstract bool Same(int x, int y);
            protected abstract void Matches(int x, int y, int count);
            protected virtual void Unresolved(int x, int y, int endX, int endY) { }

            protected virtual int Snake(int x, int y, int limit, int step)
            {
                int count = 0;
                while (count < limit && Same(x, y)) {
                    x += step;
                    y += step;
                    count++;
                }
                return count;
            }

            protected void Walk(int x, int y, int endX, int endY, bool probe)
            {
                int prefix = Snake(x, y, Math.Min(endX - x, endY - y), 1);
                if (prefix != 0) Matches(x, y, prefix);
                x += prefix;
                y += prefix;
                int suffix = Snake(endX - 1, endY - 1, Math.Min(endX - x, endY - y), -1);
                endX -= suffix;
                endY -= suffix;
                if (x < endX && y < endY && (x + 1 < endX || y + 1 < endY)) {
                    int size = endX - x + endY - y;
                    // Stop the unindexed probe when its diagonal work would exceed a linear scan.
                    int limit = Math.Min(distance, probe ? (int)Math.Sqrt(size) : size);
                    int sx, sy;
                    if (Bisect(x, y, endX, endY, limit, out sx, out sy)) {
                        Walk(x, y, sx, sy, false);
                        Walk(sx, sy, endX, endY, false);
                    } else Unresolved(x, y, endX, endY);
                }
                if (suffix != 0) Matches(endX, endY, suffix);
            }

            private bool Bisect(int x0, int y0, int endX, int endY, int limit, out int sx, out int sy)
            {
                sx = sy = 0;
                int n = endX - x0, m = endY - y0, delta = n - m;
                if (Math.Abs(delta) > limit) return false;
                int radius = (limit + 1) / 2, mid = radius + 1;
                forward[mid + 1] = reverse[mid + 1] = 0;
                for (int d = 0; d <= radius; d++) {
                    Token.ThrowIfCancellationRequested();
                    for (int pass = 0; pass < 2; pass++) {
                        bool back = pass != 0;
                        if (back && 2 * d > limit) break;
                        int[] front = back ? reverse : forward;
                        int[] other = back ? forward : reverse;
                        int otherD = back ? d : d - 1;
                        bool cross = (delta & 1) == (back ? 0 : 1);
                        for (int k = -d; k <= d; k += 2) {
                            int slot = mid + k;
                            int x = k == -d || (k != d && front[slot - 1] < front[slot + 1])
                                ? front[slot + 1] : front[slot - 1] + 1;
                            int y = x - k;
                            if (x < n && y < m) {
                                int room = Math.Min(n - x, m - y);
                                int run = back ? Snake(endX - 1 - x, endY - 1 - y, room, -1)
                                    : Snake(x0 + x, y0 + y, room, 1);
                                x += run;
                                y += run;
                            }
                            front[slot] = x;
                            int diagonal = delta - k;
                            if (!cross || Math.Abs(diagonal) > otherD || x > n || y > m ||
                                other[mid + diagonal] + x < n) continue;
                            sx = back ? endX - x : x0 + x;
                            sy = back ? endY - y : y0 + y;
                            return true;
                        }
                    }
                }
                return false;
            }
        }

        private sealed class LineAlignment : Alignment
        {
            private readonly Window left, right;
            private readonly DiffResult result;
            private readonly DiffOptions options;
            private readonly Workspace work;
            private readonly MatchRun[] runs;
            private readonly bool ordinalBlocks;
            private int[] mapX, mapY, keysX, keysY;
            private int prevX, prevY, comparisons, matchedLines;
            private bool anchoring;

            internal LineAlignment(Lines a, Lines b, DiffResult result, DiffOptions options, CancellationToken token, Workspace work)
                : base(LineDistance, token, work.Vectors)
            {
                left = new Window(a);
                right = new Window(b);
                this.work = work;
                runs = work.ResetRuns(a.Count);
                ordinalBlocks = !options.IgnoreCase && a.Raw != null && b.Raw != null;
                this.result = result;
                this.options = options;
            }

            internal void Run()
            {
                Walk(0, 0, left.Lines.Count, right.Lines.Count, true);
                Gap(left.Lines.Count, right.Lines.Count);
                Compact();
            }

            private bool SameBlock(int x, int y, int count)
            {
                Lines a = left.Lines, b = right.Lines;
                int startA = a.Bounds[x] >> 1, startB = b.Bounds[y] >> 1;
                int endA = a.Bounds[x + count], endB = b.Bounds[y + count];
                int length = (endA >> 1) - (endA & 1) - 1 - startA;
                return length <= BufferSize && length == (endB >> 1) - (endB & 1) - 1 - startB &&
                    string.CompareOrdinal(a.Raw, startA, b.Raw, startB, length) == 0;
            }

            protected override int Snake(int x, int y, int limit, int step)
            {
                if (limit <= 0) return 0;
                if (mapX != null) return base.Snake(x, y, limit, step);
                int delta = y - x, count = 0;
                MatchRun run = runs[x / Lines.Block];
                if (run.Delta == delta && run.First <= x && x < run.End) {
                    count = Math.Min(limit, step > 0 ? run.End - x : x - run.First + 1);
                    if (count == limit) return count;
                }
                if (!Same(x + step * count, y + step * count)) return count;
                count++;
                while (count < limit) {
                    Token.ThrowIfCancellationRequested();
                    int size = Math.Min(limit - count, Lines.Block);
                    int a = x + step * count, first = step > 0 ? a : a - size + 1;
                    if (ordinalBlocks && size > 1 && SameBlock(first, first + delta, size)) count += size;
                    else {
                        int part = base.Snake(a, a + delta, size, step);
                        count += part;
                        if (part != size) break;
                    }
                }
                if (count >= Lines.Block) {
                    int first = step > 0 ? x : x - count + 1;
                    run = new MatchRun { First = first, End = first + count, Delta = delta };
                    for (int i = first / Lines.Block; i <= (run.End - 1) / Lines.Block; i++) runs[i] = run;
                }
                return count;
            }

            protected override bool Same(int x, int y)
            {
                if ((++comparisons & 1023) == 0) Token.ThrowIfCancellationRequested();
                if (mapX != null) {
                    x = mapX[x];
                    y = mapY[y];
                    MatchRun run = runs[x / Lines.Block];
                    if (run.Delta == y - x && run.First <= x && x < run.End) return true;
                }
                if (keysX != null && keysX[x] != 0 && keysY[y] != 0 && keysX[x] != keysY[y]) return false;
                if (left.Lines.Strings != null && ReferenceEquals(left.Lines.Strings[x], right.Lines.Strings[y])) return true;
                int p, q, n, m;
                string a = left.Range(x, out p, out n), b = right.Range(y, out q, out m);
                if (!options.IgnoreWhitespace && n != m) return false;
                if (a != null && b != null) {
                    if (n == m && p == q && ReferenceEquals(a, b)) return true;
                    if (options.IgnoreCase) {
                        int limit = Math.Min(n, m);
                        for (int i = 0; i < limit;) {
                            int stop = i + Math.Min(BufferSize, limit - i);
                            while (i < stop) {
                                char l = a[p + i], r = b[q + i];
                                i++;
                                if (l == r || ((l ^ r) == 32 && (l | 32) >= 'a' && (l | 32) <= 'z')) continue;
                                if ((l | r) >= 128 && Fold(l) == Fold(r)) continue;
                                if (!options.IgnoreWhitespace || (!Space(l) && !Space(r))) return false;
                                return SameNormalized(x, y);
                            }
                            if (i != limit) Token.ThrowIfCancellationRequested();
                        }
                        if (n == m) return true;
                    } else if (n == m) {
                        int i = 0;
                        while (i < n) {
                            int chunk = Math.Min(n - i, BufferSize);
                            if (string.CompareOrdinal(a, p + i, b, q + i, chunk) != 0) break;
                            i += chunk;
                            if (i != n) Token.ThrowIfCancellationRequested();
                        }
                        if (i == n) return true;
                        if (!options.IgnoreWhitespace) return false;
                    }
                } else if (!options.IgnoreCase && !options.IgnoreWhitespace) {
                    for (int i = 0; i < n; i++) {
                        if (i != 0 && i % BufferSize == 0) Token.ThrowIfCancellationRequested();
                        char l = a == null ? left.At(p + i) : a[p + i];
                        char r = b == null ? right.At(q + i) : b[q + i];
                        if (l != r) return false;
                    }
                    return true;
                }
                return SameNormalized(x, y);
            }

            private bool SameNormalized(int x, int y)
            {
                var ca = new Cursor(left, x, options, Token);
                var cb = new Cursor(right, y, options, Token);
                int c;
                do {
                    c = ca.Next();
                    if (c != cb.Next()) return false;
                } while (c != -1);
                return true;
            }

            protected override void Matches(int x, int y, int count)
            {
                matchedLines += count;
                if (mapX == null) {
                    Gap(x, y);
                    prevX = x + count;
                    prevY = y + count;
                } else {
                    for (int i = 0; i < count; i++) {
                        if ((i & 1023) == 0) Token.ThrowIfCancellationRequested();
                        int a = mapX[x + i], b = mapY[y + i];
                        Gap(a, b);
                        prevX = a + 1;
                        prevY = b + 1;
                    }
                }
            }

            private void Gap(int x, int y)
            {
                if (x == prevX && y == prevY) return;
                result.Hunks.Add(new DiffHunk { LeftStartLine = prevX + 1, RightStartLine = prevY + 1,
                    LeftLineCount = x - prevX, RightLineCount = y - prevY });
            }

            private static int TableSize(int count)
            {
                int size = 1;
                while (size < 2 * count) size <<= 1;
                return size;
            }

            private int Locate(int[] table, Window side, int line, bool insert)
            {
                Token.ThrowIfCancellationRequested();
                int[] keys = side == left ? keysX : keysY;
                int key = keys[line];
                if (key == 0) {
                    key = keys[line] = new Cursor(side, line, options, Token).Fingerprint();
                    if (side == left) {
                        MatchRun run = runs[line / Lines.Block];
                        if (run.First <= line && line < run.End) keysY[line + run.Delta] = key;
                    }
                }
                int mask = table.Length - 1;
                int i = key & mask;
                while (table[i] != 0 && (table[i] & int.MaxValue) != key) {
                    if ((i & 1023) == 0) Token.ThrowIfCancellationRequested();
                    i = (i + 1) & mask;
                }
                if (insert) table[i] = key;
                return i;
            }

            protected override void Unresolved(int x, int y, int endX, int endY)
            {
                if (mapX != null) {
                    if (!anchoring) Patience(x, y, endX, endY);
                    else result.IsApproximate = true;
                    return;
                }
                int n = endX - x, m = endY - y;
                if (keysX == null) {
                    keysX = Workspace.Reserve(ref work.KeysX, left.Lines.Count, true);
                    keysY = Workspace.Reserve(ref work.KeysY, right.Lines.Count, true);
                }
                mapX = Workspace.Reserve(ref work.MapX, n);
                mapY = Workspace.Reserve(ref work.MapY, m);
                int[] table = Workspace.Reserve(ref work.Table, TableSize(n));
                Array.Clear(table, 0, table.Length);
                // Discard only impossible matches; hash collisions still pass through Same.
                for (int i = 0; i < n; i++) {
                    int slot = Locate(table, left, x + i, true);
                    mapX[i] = slot;
                }
                int nx = 0, ny = 0;
                for (int j = y; j < endY; j++) {
                    int slot = Locate(table, right, j, false);
                    if (table[slot] == 0) continue;
                    table[slot] |= int.MinValue;
                    mapY[ny++] = j;
                }
                for (int i = 0; i < n; i++) {
                    if ((i & 1023) == 0) Token.ThrowIfCancellationRequested();
                    if (table[mapX[i]] < 0) mapX[nx++] = x + i;
                }
                Walk(0, 0, nx, ny, false);
                mapX = mapY = null;
            }

            private void Patience(int x, int y, int endX, int endY)
            {
                int before = matchedLines;
                anchoring = true;
                int size = TableSize(endY - y);
                int[] table = work.Table;
                if (table == null || table.Length != size) table = new int[size];
                else Array.Clear(table, 0, size);
                int[] occurrences = new int[table.Length];
                for (int i = y; i < endY; i++) {
                    int slot = Locate(table, right, mapY[i], true);
                    occurrences[slot] = occurrences[slot] == 0 ? i + 1 : -1;
                }
                int count = 0;
                int[] tails = new int[Math.Min(endX - x, endY - y)];
                int[] candidate = new int[endX - x], previous = new int[endX - x];
                for (int i = x; i < endX; i++) {
                    int j = occurrences[Locate(table, left, mapX[i], false)] - 1;
                    if (j < 0 || !Same(i, j)) continue;
                    int lo = 0, hi = count;
                    while (lo < hi) {
                        int mid = (lo + hi) / 2;
                        if (candidate[tails[mid]] < j) lo = mid + 1;
                        else hi = mid;
                    }
                    candidate[i - x] = j;
                    previous[i - x] = lo == 0 ? -1 : tails[lo - 1];
                    tails[lo] = i - x;
                    if (lo == count) count++;
                }
                if (count == 0) {
                    result.IsApproximate = true;
                    anchoring = false;
                    return;
                }
                for (int i = count - 1; i > 0; i--) tails[i - 1] = previous[tails[i]];
                int a = x, b = y;
                for (int i = 0; i < count; i++) {
                    int u = x + tails[i], v = candidate[tails[i]];
                    Walk(a, b, u, v, false);
                    Matches(u, v, 1);
                    a = u + 1; b = v + 1;
                }
                Walk(a, b, endX, endY, false);
                anchoring = false;
                if (!result.IsApproximate && HasBetterRepeatedLine(x, y, endX, endY, matchedLines - before, table, occurrences))
                    result.IsApproximate = true;
            }

            private bool HasBetterRepeatedLine(int x, int y, int endX, int endY, int matched, int[] table, int[] rightCounts)
            {
                if (matched >= Math.Min(endX - x, endY - y)) return false;
                Array.Clear(rightCounts, 0, rightCounts.Length);
                bool repeated = false;
                for (int j = y; j < endY; j++) {
                    if (++rightCounts[Locate(table, right, mapY[j], false)] > matched) repeated = true;
                }
                if (!repeated) return false;

                int[] leftCounts = new int[table.Length];
                bool candidate = false;
                for (int i = x; i < endX; i++) {
                    int slot = Locate(table, left, mapX[i], false);
                    if (rightCounts[slot] > matched && ++leftCounts[slot] > matched) candidate = true;
                }
                if (!candidate) return false;

                var leftExact = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = x; i < endX; i++) {
                    if (leftCounts[Locate(table, left, mapX[i], false)] <= matched) continue;
                    string line = WitnessLine(left, mapX[i]);
                    int count;
                    leftExact.TryGetValue(line, out count);
                    leftExact[line] = count + 1;
                }
                var rightExact = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int j = y; j < endY; j++) {
                    if (leftCounts[Locate(table, right, mapY[j], false)] <= matched) continue;
                    string line = WitnessLine(right, mapY[j]);
                    int count;
                    if (!leftExact.TryGetValue(line, out count) || count <= matched) continue;
                    rightExact.TryGetValue(line, out count);
                    if (++count > matched) return true;
                    rightExact[line] = count;
                }
                return false;
            }

            private string WitnessLine(Window side, int line)
            {
                if (!options.IgnoreWhitespace && !options.IgnoreCase) return side.Lines.Text(line);
                var cursor = new Cursor(side, line, options, Token);
                var text = new System.Text.StringBuilder();
                int c;
                while ((c = cursor.Next()) != -1) text.Append((char)c);
                return text.ToString();
            }

            private bool CanJoin(DiffHunk a, DiffHunk b)
            {
                int balance = Math.Sign(a.LeftLineCount - a.RightLineCount);
                if (balance == 0 || balance != Math.Sign(b.RightLineCount - b.LeftLineCount)) return false;
                int gap = b.LeftStartLine - a.LeftStartLine - a.LeftLineCount;
                int x = b.LeftStartLine - 1 + b.LeftLineCount;
                int y = b.RightStartLine - 1 + b.RightLineCount;
                return Snake(x - 1, y - 1, gap, -1) == gap;
            }

            private void Compact()
            {
                var hunks = result.Hunks;
                int first = hunks.Count;
                for (int i = first - 1; i >= 0; i--) {
                    if ((i & 255) == 0) Token.ThrowIfCancellationRequested();
                    DiffHunk h = hunks[i];
                    if (first < hunks.Count && CanJoin(h, hunks[first])) {
                        h.LeftLineCount += hunks[first].LeftLineCount;
                        h.RightLineCount += hunks[first].RightLineCount;
                        first++;
                    }
                    hunks[--first] = h;
                    if (h.LeftLineCount > 0 && h.RightLineCount > 0 && h.LeftLineCount + h.RightLineCount > LineDistance)
                        result.IsApproximate = true;
                }
                if (first > 0) hunks.RemoveRange(0, first);
                for (int i = 0; i < hunks.Count; i++) {
                    if ((i & 255) == 0) Token.ThrowIfCancellationRequested();
                    DiffHunk h = hunks[i];
                    h.Index = i;
                    h.IsApproximate = result.IsApproximate;
                    h.AllRowIndex = h.LeftStartLine - 1 + result.AddedLines;
                    AlignHunk(h);
                    result.ModifiedLines += h.ModifiedCount;
                    result.AddedLines += h.RightLineCount - h.ModifiedCount;
                    result.DeletedLines += h.LeftLineCount - h.ModifiedCount;
                }
            }

            private void AlignHunk(DiffHunk h)
            {
                int n = h.LeftLineCount, m = h.RightLineCount;
                if (n <= 0 || m <= 0 || (n == 1 && m == 1) || n > Pairing.MaxSide || m > Pairing.MaxSide ||
                    n * m > Pairing.MaxCells) {
                    h.ModifiedCount = Math.Min(n, m);
                    return;
                }
                if (work.Pairs == null) work.Pairs = new Pairing();
                work.Pairs.Align(left, right, options.IgnoreCase, h, Token);
            }
        }

        private sealed class Pairing
        {
            internal const int MaxSide = 64, MaxCells = 1024;
            private const int GramChars = 512, Mask = 2 * GramChars - 1;
            private struct Gram
            {
                internal int Key, Stamp, Count, Column, Used;
            }
            private readonly Gram[] table = new Gram[Mask + 1];
            private int stamp;
            private int[] grams;
            private readonly int[] lengths = new int[MaxSide + 1];
            private readonly double[] scores = new double[MaxSide + 1];
            private readonly byte[] steps = new byte[MaxCells], path = new byte[MaxSide * 2];

            internal void ClearGrams()
            {
                if (stamp == 0) return;
                Array.Clear(table, 0, table.Length);
                Array.Clear(grams, 0, grams.Length);
                stamp = 0;
            }

            internal void Align(Window left, Window right, bool ignoreCase, DiffHunk h, CancellationToken token)
            {
                int n = h.LeftLineCount, m = h.RightLineCount;
                Workspace.Reserve(ref grams, (m + 1) * GramChars);
                stamp++;
                for (int j = 1; j <= m; j++) {
                    token.ThrowIfCancellationRequested();
                    lengths[j] = BuildNgrams(right, h.RightStartLine + j - 2, j * GramChars, ignoreCase);
                    scores[j] = 0;
                }
                int cell = 0;
                for (int i = 0; i < n; i++) {
                    token.ThrowIfCancellationRequested();
                    int size = BuildNgrams(left, h.LeftStartLine - 1 + i, 0, ignoreCase);
                    if (i != 0) stamp++;
                    for (int k = 0; k < size; k++) {
                        int key = grams[k], slot = Slot(key);
                        if (table[slot].Stamp != stamp) table[slot] = new Gram { Key = key, Stamp = stamp };
                        table[slot].Count++;
                    }
                    double diagonal = 0;
                    for (int j = 1; j <= m; j++) {
                        double up = scores[j], best = scores[j - 1];
                        byte dir = 2;
                        if (up > best) { best = up; dir = 1; }
                        double sim = LineSimilarity(size, j, lengths[j]);
                        if (sim >= 0.30) {
                            double paired = diagonal + sim;
                            if (paired > best) { best = paired; dir = 3; }
                        }
                        diagonal = up;
                        scores[j] = best;
                        steps[cell++] = dir;
                    }
                }
                int ci = n, cj = m, count = 0;
                while (ci > 0 || cj > 0) {
                    byte dir = ci == 0 ? (byte)2 : cj == 0 ? (byte)1 : steps[(ci - 1) * m + cj - 1];
                    path[count++] = dir;
                    if (dir != 2) ci--;
                    if (dir != 1) cj--;
                }
                var rowL = new int[count];
                var rowR = new int[count];
                var l2s = new int[n];
                var r2s = new int[m];
                ci = n;
                cj = m;
                for (int k = count - 1; k >= 0; k--) {
                    int dir = path[count - 1 - k];
                    rowL[k] = dir == 2 ? -1 : --ci;
                    rowR[k] = dir == 1 ? -1 : --cj;
                    if (dir != 2) l2s[ci] = k;
                    if (dir != 1) r2s[cj] = k;
                }
                h.RowLeft = rowL;
                h.RowRight = rowR;
                h.LeftToSideRow = l2s;
                h.RightToSideRow = r2s;
                h.ModifiedCount = n + m - count;
            }

            private int BuildNgrams(Window side, int line, int offset, bool ignoreCase)
            {
                int start, length;
                string text = side.Range(line, out start, out length);
                int limit = start + Math.Min(length, GramChars);
                int prev = -1, count = 0;
                for (int i = start; i < limit; i++) {
                    char c = text == null ? side.At(i) : text[i];
                    if (Space(c)) continue;
                    if (ignoreCase) c = Fold(c);
                    if (prev >= 0) grams[offset + count++] = (prev << 16) | c;
                    prev = c;
                }
                if (count == 0 && prev >= 0) grams[offset + count++] = prev;
                return count;
            }

            private int Slot(int key)
            {
                int slot = ((key >> 16) * 31 + (key & 65535)) & Mask;
                while (table[slot].Stamp == stamp && table[slot].Key != key) slot = (slot + 1) & Mask;
                return slot;
            }

            private double LineSimilarity(int lenA, int column, int lenB)
            {
                if (lenA == 0 || lenB == 0) return 0;
                int start = column * GramChars, overlap = 0;
                for (int j = 0; j < lenB; j++) {
                    int slot = Slot(grams[start + j]);
                    if (table[slot].Stamp != stamp) continue;
                    if (table[slot].Column != column) {
                        table[slot].Column = column;
                        table[slot].Used = 0;
                    }
                    if (++table[slot].Used <= table[slot].Count) overlap++;
                }
                int minLen = Math.Min(lenA, lenB);
                if (overlap == 0 || (minLen >= 4 && overlap < 2)) return 0;
                double dice = 2.0 * overlap / (lenA + lenB);
                double contain = overlap / (double)minLen;
                return 0.55 * dice + 0.45 * contain;
            }
        }

        internal static string[] ExtractLines(DiffResult result, bool left, int startLine, int count)
        {
            if (result == null || count <= 0) return new string[0];
            var all = result.AllSideBySideRows as Rows;
            return all == null ? new string[0] : all.SliceLines(left, startLine, count);
        }

        internal static string LongestText(IList<DiffRow> rows, int limit)
        {
            return ((Rows)rows).LongestText(Math.Min(rows.Count, limit));
        }

        internal static void RebuildDisplayRows(DiffResult result, DiffOptions options, HashSet<int> expandedFoldIds)
        {
            BuildViews(result, options, expandedFoldIds, CancellationToken.None);
        }

        private struct Position
        {
            internal int Side, Unified, Folded;
        }

        private static void BuildViews(DiffResult result, DiffOptions options, HashSet<int> expanded, CancellationToken token)
        {
            var all = (Rows)result.AllSideBySideRows;
            int context = options.ContextLines > 0 ? options.ContextLines : 3;
            int begin = 0, removed = 0, pairs = 0;
            int count = result.Hunks.Count;
            var layout = options.DiffOnly ? new Position[count + 1] : null;
            var unfolded = !options.DiffOnly && result.ModifiedLines != 0 ? new int[count + 1] : null;
            for (int i = 0; i <= count; i++) {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                DiffHunk h = i == count ? null : result.Hunks[i];
                int end = h == null ? all.Count : h.AllRowIndex;
                int folded = 0;
                if (options.DiffOnly && (expanded == null || !expanded.Contains(begin))) {
                    folded = end - begin;
                    if (begin != 0) folded -= Math.Min(folded, context);
                    if (h != null) folded -= Math.Min(folded, context);
                    if (folded > 0) removed += folded - 1;
                }
                int side = end - removed;
                if (layout != null) layout[i] = new Position { Side = side, Unified = side + pairs, Folded = folded };
                if (unfolded != null) unfolded[i] = side + pairs;
                if (h == null) break;
                h.FirstRowIndex = side;
                h.FirstUnifiedRowIndex = side + pairs;
                begin = end + h.SideRowCount;
                pairs += h.ModifiedCount;
            }
            result.SideBySideRows = options.DiffOnly ? new Rows(all, layout, context, null) : all;
            result.UnifiedRows = new Rows(all, layout, context, result.SideBySideRows, unfolded);
        }

        private sealed class Rows : IList<DiffRow>, IList
        {
            private readonly Lines left, right;
            private readonly List<DiffHunk> hunks;
            private readonly bool identical;
            private readonly Position[] layout;
            private readonly int[] unfolded;
            private readonly int count, context;
            private readonly IList<DiffRow> paired;
            private readonly object key = new object();
            private volatile DiffRow recent;
            private volatile int nearby;

            internal Rows(Lines lines, bool isLeft)
            {
                if (isLeft) left = lines;
                else right = lines;
                count = lines.Count;
            }

            internal Rows(Lines left, Lines right, DiffResult result, DiffOptions options)
            {
                this.left = left;
                this.right = right;
                identical = left == right || (left.Source != null && !options.IgnoreWhitespace && !options.IgnoreCase);
                hunks = result.Hunks;
                count = left.Count + result.AddedLines;
            }

            internal Rows(Rows all, Position[] layout, int context, IList<DiffRow> paired, int[] unfolded = null)
            {
                left = all.left;
                right = all.right;
                identical = all.identical;
                hunks = all.hunks;
                this.layout = layout;
                this.unfolded = unfolded;
                this.context = context;
                this.paired = paired;
                count = layout == null && unfolded == null ? all.Count : Start(hunks.Count);
            }

            private int Start(int i)
            {
                if (layout == null) return unfolded == null ? hunks[i].AllRowIndex : unfolded[i];
                return paired == null ? layout[i].Side : layout[i].Unified;
            }

            private struct Address
            {
                internal int Left, Right, Offset, Folded;
                internal DiffHunk Hunk;
            }

            private Address Change(DiffHunk h, int j)
            {
                int li, ri;
                if (paired != null) {
                    li = j < h.LeftLineCount ? j : -1;
                    ri = j - h.LeftLineCount;
                } else {
                    li = h.RowLeft != null ? h.RowLeft[j] : (j < h.LeftLineCount ? j : -1);
                    ri = h.RowRight != null ? h.RowRight[j] : (j < h.RightLineCount ? j : -1);
                }
                return new Address { Hunk = h, Offset = j,
                    Left = li < 0 ? -1 : h.LeftStartLine - 1 + li,
                    Right = ri < 0 ? -1 : h.RightStartLine - 1 + ri };
            }

            private Address Locate(int index)
            {
                if (hunks == null) return new Address { Left = left == null ? -1 : index, Right = right == null ? -1 : index };
                int lo = nearby, hi = hunks.Count;
                if (lo > 0 && Start(lo - 1) > index) {
                    hi = lo - 1;
                    lo = 0;
                } else if (lo < hi && Start(lo) <= index) {
                    lo++;
                    if (lo < hi && Start(lo) > index) hi = lo;
                } else hi = lo;
                while (lo < hi) {
                    int mid = (lo + hi) / 2;
                    if (Start(mid) <= index) lo = mid + 1;
                    else hi = mid;
                }
                nearby = lo;
                int x = 0, y = 0, begin = 0, offset = index;
                if (lo > 0) {
                    DiffHunk h = hunks[lo - 1];
                    int width = h.SideRowCount;
                    int shown = paired == null ? width : h.LeftLineCount + h.RightLineCount;
                    offset -= Start(lo - 1);
                    if (offset < shown) return Change(h, offset);
                    offset -= shown;
                    begin = h.AllRowIndex + width;
                    x = h.LeftStartLine - 1 + h.LeftLineCount;
                    y = h.RightStartLine - 1 + h.RightLineCount;
                }
                if (layout != null && layout[lo].Folded != 0) {
                    int keep = begin == 0 ? 0 : context;
                    int folded = layout[lo].Folded;
                    if (offset == keep) return new Address { Offset = begin, Folded = folded };
                    if (offset > keep) offset += folded - 1;
                }
                return new Address { Left = x + offset, Right = y + offset };
            }

            private DiffRow At(int index)
            {
                Address at = Locate(index);
                if (at.Folded != 0) return new DiffRow { Kind = DiffRowKind.FoldedContext, FoldId = at.Offset, FoldedCount = at.Folded };
                DiffHunk h = at.Hunk;
                if (h != null && paired != null) {
                    bool isLeft = at.Left >= 0;
                    int offset = isLeft ? at.Offset : at.Offset - h.LeftLineCount;
                    int[] map = isLeft ? h.LeftToSideRow : h.RightToSideRow;
                    int start = layout == null ? h.AllRowIndex : layout[h.Index].Side;
                    return UnifiedRow(paired[start + (map == null ? offset : map[offset])], isLeft, at.Offset == 0);
                }
                var row = new DiffRow { Kind = DiffRowKind.Equal, LeftLineNumber = at.Left + 1, RightLineNumber = at.Right + 1 };
                if (at.Left >= 0) row.LeftText = left.Text(at.Left);
                if (at.Right >= 0) row.RightText = h == null && identical ? row.LeftText : right.Text(at.Right, h == null ? row.LeftText : null);
                if (h != null) {
                    row.HunkIndex = h.Index;
                    row.IsHunkFirstRow = at.Offset == 0;
                    row.Kind = at.Left < 0 ? DiffRowKind.Added : at.Right < 0 ? DiffRowKind.Deleted : DiffRowKind.Modified;
                }
                return row;
            }

            internal string LongestText(int limit)
            {
                int longest = 0, line = 0;
                Lines source = null;
                for (int i = 0; i < limit; i++) {
                    Address at = Locate(i);
                    if (at.Folded != 0) continue;
                    if (at.Left >= 0) {
                        int length = left.Length(at.Left);
                        if (length > longest) { longest = length; line = at.Left; source = left; }
                    }
                    if (at.Right >= 0 && (at.Hunk != null || !identical)) {
                        int length = right.Length(at.Right);
                        if (length > longest) { longest = length; line = at.Right; source = right; }
                    }
                }
                return source == null ? "" : source.Text(line);
            }

            internal string[] SliceLines(bool fromLeft, int startLine, int sliceCount)
            {
                Lines source = fromLeft ? left : right;
                if (source == null || sliceCount <= 0 || startLine < 1 || startLine - 1 + sliceCount > source.Count) return new string[0];
                var slice = new string[sliceCount];
                for (int i = 0; i < sliceCount; i++) slice[i] = source.Text(startLine - 1 + i);
                return slice;
            }

            public DiffRow this[int index]
            {
                get {
                    if (index < 0 || index >= count) throw new ArgumentOutOfRangeException("index");
                    DiffRow row = recent;
                    if (row != null && row.ViewIndex == index) return row;
                    row = At(index);
                    row.ViewKey = key;
                    row.ViewIndex = index;
                    recent = row;
                    return row;
                }
                set { throw new NotSupportedException(); }
            }
            public int Count { get { return count; } }
            public bool IsReadOnly { get { return true; } }
            public int IndexOf(DiffRow value) { return value != null && value.ViewKey == key ? value.ViewIndex : -1; }
            public bool Contains(DiffRow value) { return IndexOf(value) >= 0; }
            public IEnumerator<DiffRow> GetEnumerator()
            {
                for (int i = 0; i < count; i++) yield return this[i];
            }
            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
            public void CopyTo(DiffRow[] array, int index) { ((ICollection)this).CopyTo(array, index); }
            void ICollection.CopyTo(Array array, int index)
            {
                if (array == null) throw new ArgumentNullException("array");
                if (index < 0) throw new ArgumentOutOfRangeException("index");
                if (array.Rank != 1 || array.GetLowerBound(0) != 0 || array.Length - index < count)
                    throw new ArgumentException("array");
                for (int i = 0; i < count; i++) array.SetValue(this[i], index + i);
            }
            bool ICollection.IsSynchronized { get { return false; } }
            object ICollection.SyncRoot { get { return key; } }
            bool IList.IsFixedSize { get { return true; } }
            object IList.this[int i] { get { return this[i]; } set { throw new NotSupportedException(); } }
            int IList.IndexOf(object value) { return IndexOf(value as DiffRow); }
            bool IList.Contains(object value) { return Contains(value as DiffRow); }
            int IList.Add(object value) { throw new NotSupportedException(); }
            void IList.Insert(int i, object value) { throw new NotSupportedException(); }
            void IList.Remove(object value) { throw new NotSupportedException(); }
            public void Add(DiffRow item) { throw new NotSupportedException(); }
            public void Clear() { throw new NotSupportedException(); }
            public void Insert(int i, DiffRow item) { throw new NotSupportedException(); }
            public bool Remove(DiffRow item) { throw new NotSupportedException(); }
            public void RemoveAt(int i) { throw new NotSupportedException(); }
        }

        private static DiffRow UnifiedRow(DiffRow row, bool left, bool first)
        {
            var single = new DiffRow { HunkIndex = row.HunkIndex, IsHunkFirstRow = first, SourceRow = row.Kind == DiffRowKind.Modified ? row : null };
            if (left) {
                single.Kind = DiffRowKind.Deleted; single.LeftLineNumber = row.LeftLineNumber;
                single.LeftText = row.LeftText; single.LeftSpans = row.LeftSpans;
            } else {
                single.Kind = DiffRowKind.Added; single.RightLineNumber = row.RightLineNumber;
                single.RightText = row.RightText; single.RightSpans = row.RightSpans;
            }
            return single;
        }

        private struct Slice
        {
            internal ushort Start, End;
            internal int Hash;
        }

        private static int Scalar(string s, int i)
        {
            char c = s[i];
            if (!char.IsHighSurrogate(c) || i + 1 == s.Length || !char.IsLowSurrogate(s[i + 1])) return c;
            return char.ConvertToUtf32(c, s[i + 1]);
        }

        private static int TokenClass(string s, int i)
        {
            char ch = s[i];
            if (Space(ch)) return 1;
            if (ch < 128) {
                int lower = ch | 32;
                return (lower >= 'a' && lower <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' ? 2 : 0;
            }
            int c = Scalar(s, i);
            if ((c >= 0x1100 && c <= 0x11ff) || (c >= 0x2e80 && c <= 0x312f) ||
                (c >= 0x3130 && c <= 0x318f) || (c >= 0x31a0 && c <= 0x31ff) ||
                (c >= 0x3400 && c <= 0x9fff) || (c >= 0xa960 && c <= 0xa97f) ||
                (c >= 0xac00 && c <= 0xd7ff) || (c >= 0xf900 && c <= 0xfaff) ||
                (c >= 0xff66 && c <= 0xff9f) || (c >= 0x20000 && c <= 0x323af)) return 0;
            return char.IsLetterOrDigit(s, i) ? 2 : 0;
        }

        private static bool Regional(int c) { return c >= 0x1f1e6 && c <= 0x1f1ff; }

        private static int ElementEnd(string s, int start)
        {
            int first = Scalar(s, start);
            int i = start + (first > 0xffff ? 2 : 1);
            if (i < s.Length && first == '\r' && s[i] == '\n') return i + 1;
            if (i < s.Length && Regional(first) && Regional(Scalar(s, i))) i += 2;
            while (i < s.Length && s[i] >= '\u0300') {
                int c = Scalar(s, i);
                if (c == 0x200d) {
                    i++;
                    if (i < s.Length) i += char.IsSurrogatePair(s, i) ? 2 : 1;
                    continue;
                }
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(s, i);
                if (category != UnicodeCategory.NonSpacingMark && category != UnicodeCategory.SpacingCombiningMark &&
                    category != UnicodeCategory.EnclosingMark && c != 0x200c &&
                    !(c >= 0x1f3fb && c <= 0x1f3ff) && !(c >= 0xe0020 && c <= 0xe007f)) break;
                i += c > 0xffff ? 2 : 1;
            }
            return i;
        }

        private static int Tokenize(string s, DiffOptions options, ref Slice[] slices)
        {
            if (slices == null || slices.Length < s.Length)
                slices = new Slice[Math.Max(s.Length, slices == null ? 0 : Math.Min(MaxSpanChars, slices.Length * 2))];
            int count = 0;
            for (int i = 0; i < s.Length;) {
                int start = i, kind = TokenClass(s, i), hash = 0;
                do {
                    int next = s[i] != '\r' && !char.IsHighSurrogate(s[i]) &&
                        (i + 1 == s.Length || s[i + 1] < '\u0300') ? i + 1 : ElementEnd(s, i);
                    if (kind == 1 && next > i + 1) {
                        if (i != start) break;
                        kind = 0;
                    }
                    if (kind == 1 && options.IgnoreWhitespace) i = next;
                    else {
                        for (; i < next; i++)
                            hash = unchecked((hash * 31) + (options.IgnoreCase ? Fold(s[i]) : s[i]));
                    }
                } while (kind != 0 && i < s.Length && TokenClass(s, i) == kind);
                if (kind == 1 && options.IgnoreWhitespace) {
                    if (start == 0 || i == s.Length) continue;
                } else if (hash == 0) hash = 1;
                slices[count++] = new Slice { Start = (ushort)start, End = (ushort)i, Hash = hash };
            }
            return count;
        }

        private sealed class WordAlignment : Alignment
        {
            private string left, right;
            private Slice[] a, b;
            private bool ignoreCase;
            private int prevX, prevY, countX, countY;
            private DiffSpan[] ls = new DiffSpan[TokenDistance + 2], rs = new DiffSpan[TokenDistance + 2];

            internal WordAlignment() : base(TokenDistance, CancellationToken.None, new Frontiers(TokenDistance)) { }

            protected override bool Same(int x, int y)
            {
                Slice l = a[x], r = b[y];
                if (l.Hash != r.Hash) return false;
                if (l.Hash == 0) return true;
                int length = l.End - l.Start;
                if (length != r.End - r.Start) return false;
                for (int i = 0; i < length; i++) {
                    char c = left[l.Start + i], d = right[r.Start + i];
                    if (c != d && (!ignoreCase || Fold(c) != Fold(d))) return false;
                }
                return true;
            }

            private static DiffSpan Span(Slice[] slices, int start, int end)
            {
                int first = slices[start].Start;
                return new DiffSpan { Start = first, Length = slices[end - 1].End - first };
            }

            private static void Push(ref DiffSpan[] buf, ref int count, DiffSpan span)
            {
                if (count == buf.Length) Array.Resize(ref buf, buf.Length * 2);
                buf[count++] = span;
            }

            protected override void Matches(int x, int y, int count)
            {
                if (x > prevX) Push(ref ls, ref countX, Span(a, prevX, x));
                if (y > prevY) Push(ref rs, ref countY, Span(b, prevY, y));
                prevX = x + count;
                prevY = y + count;
            }

            private static DiffSpan[] Copy(DiffSpan[] spans, int count, DiffSpan[] target)
            {
                if (count == 0) return EmptySpans;
                if (target == null || target.Length != count) target = new DiffSpan[count];
                if (count == 1) target[0] = spans[0];
                else Array.Copy(spans, target, count);
                return target;
            }

            internal void Run(string l, string r, DiffOptions options, ref DiffSpan[] leftSpans, ref DiffSpan[] rightSpans)
            {
                prevX = prevY = countX = countY = 0;
                ignoreCase = options.IgnoreCase;
                int n = Tokenize(l, options, ref a), m = Tokenize(r, options, ref b);
                left = l; right = r;
                try {
                    Walk(0, 0, n, m, false);
                    Matches(n, m, 0);
                    if (l.Length >= 12) MergeSmallGaps(ls, ref countX);
                    if (r.Length >= 12) MergeSmallGaps(rs, ref countY);
                    if (!HasSufficientMatch(l, r, ls, countX, rs, countY)) {
                        leftSpans = EmptySpans;
                        rightSpans = EmptySpans;
                    } else {
                        leftSpans = Copy(ls, countX, leftSpans);
                        rightSpans = Copy(rs, countY, rightSpans);
                    }
                } finally {
                    left = right = null;
                }
            }

            private static void MergeSmallGaps(DiffSpan[] spans, ref int count)
            {
                if (count < 2) return;
                int w = 0;
                for (int i = 1; i < count; i++) {
                    int end = spans[w].Start + spans[w].Length;
                    if (spans[i].Start - end <= 2) {
                        spans[w].Length = spans[i].Start + spans[i].Length - spans[w].Start;
                    } else {
                        spans[++w] = spans[i];
                    }
                }
                count = w + 1;
            }

            private static bool HasSufficientMatch(string l, string r, DiffSpan[] ls, int cx, DiffSpan[] rs, int cy)
            {
                int lTotal, lMatched, lRun;
                MeasureMatch(l, ls, cx, out lTotal, out lMatched, out lRun);
                int rTotal, rMatched, rRun;
                MeasureMatch(r, rs, cy, out rTotal, out rMatched, out rRun);
                int minTotal = Math.Min(lTotal, rTotal);
                if (minTotal < 6) return true;
                int matched = Math.Min(lMatched, rMatched);
                int maxRun = Math.Min(lRun, rRun);
                if (maxRun < 3) return false;
                double dice = 2.0 * matched / (lTotal + rTotal);
                double contain = matched / (double)minTotal;
                return dice >= 0.35 || contain >= 0.50;
            }

            private static void MeasureMatch(string s, DiffSpan[] spans, int count, out int total, out int matched, out int maxRun)
            {
                total = matched = maxRun = 0;
                int pos = 0, run = 0;
                for (int i = 0; i < count; i++) {
                    int start = Math.Max(pos, Math.Min(s.Length, spans[i].Start));
                    int end = Math.Min(s.Length, spans[i].Start + spans[i].Length);
                    for (int k = pos; k < start; k++) {
                        if (!Space(s[k])) { total++; matched++; run++; if (run > maxRun) maxRun = run; }
                    }
                    run = 0;
                    for (int k = start; k < end; k++) {
                        if (!Space(s[k])) total++;
                    }
                    pos = Math.Max(pos, end);
                }
                for (int k = pos; k < s.Length; k++) {
                    if (!Space(s[k])) { total++; matched++; run++; if (run > maxRun) maxRun = run; }
                }
            }
        }

        [ThreadStatic] private static WordAlignment words;

        internal static void ComputeIntraLine(string left, string right, DiffOptions options, out DiffSpan[] leftSpans, out DiffSpan[] rightSpans)
        {
            leftSpans = rightSpans = EmptySpans;
            FillIntraLine(left, right, options, ref leftSpans, ref rightSpans);
        }

        internal static void FillIntraLine(string left, string right, DiffOptions options, ref DiffSpan[] leftSpans, ref DiffSpan[] rightSpans)
        {
            if (left == right) {
                leftSpans = rightSpans = EmptySpans;
                return;
            }
            if (left.Length > MaxSpanChars || right.Length > MaxSpanChars) {
                leftSpans = WholeLine(left.Length, leftSpans);
                rightSpans = WholeLine(right.Length, rightSpans);
                return;
            }
            if (words == null) words = new WordAlignment();
            words.Run(left, right, options, ref leftSpans, ref rightSpans);
        }

        private static DiffSpan[] WholeLine(int length, DiffSpan[] target)
        {
            if (length == 0) return EmptySpans;
            if (target == null || target.Length != 1) target = new DiffSpan[1];
            target[0] = new DiffSpan { Length = length };
            return target;
        }

        internal static bool TryBuildHunkEdit(TextDocument targetDoc, DiffHunk hunk, bool targetIsLeft,
            string[] sourceLines, string targetNewline, out int replaceOffset, out int replaceLength, out string replaceText)
        {
            if (hunk == null || hunk.IsApproximate) {
                replaceOffset = replaceLength = 0; replaceText = ""; return false;
            }
            return TryBuildHunkEdit(targetDoc, targetIsLeft ? hunk.LeftStartLine : hunk.RightStartLine,
                targetIsLeft ? hunk.LeftLineCount : hunk.RightLineCount, sourceLines,
                targetIsLeft ? hunk.RightStartLine : hunk.LeftStartLine, targetIsLeft ? hunk.RightLineCount : hunk.LeftLineCount,
                targetNewline, out replaceOffset, out replaceLength, out replaceText);
        }

        private static bool ValidRange(int start, int count, int total)
        {
            return start >= 1 && count >= 0 && start - 1 <= total && count <= total - (start - 1);
        }

        internal static bool TryBuildHunkEdit(TextDocument targetDoc, int targetStartLine, int targetLineCount,
            string[] sourceLines, int sourceStartLine, int sourceLineCount, string targetNewline,
            out int replaceOffset, out int replaceLength, out string replaceText)
        {
            return TryBuildHunkEdit(targetDoc, 1, targetDoc == null ? 0 : targetDoc.LineCount, targetStartLine, targetLineCount,
                sourceLines, sourceStartLine, sourceLineCount, targetNewline, out replaceOffset, out replaceLength, out replaceText);
        }

        internal static bool TryBuildHunkEdit(TextDocument targetDoc, int firstLine, int lastLine, int targetStartLine, int targetLineCount,
            string[] sourceLines, int sourceStartLine, int sourceLineCount, string targetNewline,
            out int replaceOffset, out int replaceLength, out string replaceText)
        {
            replaceOffset = replaceLength = 0; replaceText = "";
            if (targetDoc == null || sourceLines == null ||
                (targetNewline != "\r\n" && targetNewline != "\n" && targetNewline != "\r") ||
                firstLine < 1 || lastLine < firstLine || lastLine > targetDoc.LineCount ||
                targetStartLine < firstLine || !ValidRange(targetStartLine, targetLineCount, lastLine) ||
                !ValidRange(sourceStartLine, sourceLineCount, sourceLines.Length) ||
                (targetLineCount == 0 && sourceLineCount == 0)) return false;
            string joined = string.Join(targetNewline, sourceLines, sourceStartLine - 1, sourceLineCount);
            if (targetLineCount == 0) {
                if (targetStartLine <= lastLine) {
                    replaceOffset = targetDoc.GetLineByNumber(targetStartLine).Offset;
                    replaceText = joined + targetNewline;
                } else {
                    replaceOffset = targetDoc.GetLineByNumber(lastLine).EndOffset;
                    replaceText = targetNewline + joined;
                }
            } else {
                DocumentLine first = targetDoc.GetLineByNumber(targetStartLine);
                DocumentLine last = targetDoc.GetLineByNumber(targetStartLine - 1 + targetLineCount);
                replaceOffset = first.Offset;
                if (sourceLineCount == 0) {
                    bool atEnd = last.LineNumber == lastLine;
                    if (atEnd && targetStartLine > firstLine) replaceOffset = first.PreviousLine.EndOffset;
                    replaceLength = last.EndOffset + (atEnd ? 0 : last.DelimiterLength) - replaceOffset;
                } else {
                    replaceLength = last.EndOffset - replaceOffset;
                    replaceText = joined;
                }
            }
            int end = replaceOffset + replaceLength;
            char right = end < targetDoc.TextLength ? targetDoc.GetCharAt(end) : '\0';
            if (replaceOffset > 0 && targetDoc.GetCharAt(replaceOffset - 1) == '\r' &&
                (replaceText.Length > 0 ? replaceText[0] : right) == '\n') {
                if (replaceOffset == targetDoc.GetLineByNumber(firstLine).Offset) return false;
                replaceOffset--; replaceLength++;
                replaceText = (replaceOffset > 0 && targetDoc.GetCharAt(replaceOffset - 1) == '\r' ? "\r\n" : "\n") + replaceText;
            }
            if (right == '\n' && replaceText.EndsWith("\r", StringComparison.Ordinal)) replaceText += "\n";
            return true;
        }
    }
}
