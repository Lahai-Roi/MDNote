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

        private sealed class Lines
        {
            private const int Block = 32;
            internal readonly string[] Strings;
            internal readonly ITextSource Source;
            internal int Count, Total;
            private readonly List<int> offsets;
            private readonly List<byte> lengths;

            internal Lines(string[] strings, int count, int total)
            {
                Strings = strings;
                Count = count;
                Total = total;
            }

            private Lines(ITextSource source)
            {
                Source = source;
                offsets = new List<int>();
                lengths = new List<byte>();
            }

            private void Append(int start, int end, bool pair, bool cap)
            {
                Total++;
                if (cap && (Total > MaxLines || end > MaxChars)) return;
                if (Count++ % Block == 0) {
                    offsets.Add(start);
                    offsets.Add(lengths.Count);
                }
                // Each block starts with absolute offsets; the low length bit denotes CRLF.
                uint code = ((uint)(end - start) << 1) | (pair ? 1u : 0u);
                while (code >= 128) {
                    lengths.Add((byte)((code & 127) | 128));
                    code >>= 7;
                }
                lengths.Add((byte)code);
            }

            internal static Lines Read(ITextSource source, ITextSource compare, bool cap,
                CancellationToken token, out bool same)
            {
                token.ThrowIfCancellationRequested();
                var lines = new Lines(source);
                same = compare != null && source.TextLength == compare.TextLength;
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
                        for (int i = 0; i < n; i++, offset++) {
                            char c = buffer[i];
                            if (cr) {
                                lines.Append(begin, offset - 1, c == '\n', cap);
                                cr = false;
                                begin = offset;
                                if (c == '\n') { begin++; continue; }
                            }
                            if (c == '\r') cr = true;
                            else if (c == '\n' || c == '\u2028' || c == '\u2029') {
                                lines.Append(begin, offset, false, cap);
                                begin = offset + 1;
                            }
                        }
                    }
                }
                if (cr) {
                    lines.Append(begin, offset - 1, false, cap);
                    begin = offset;
                }
                lines.Append(begin, offset, false, cap);
                return lines;
            }

            internal void Range(int line, out int start, out int length)
            {
                int block = (line / Block) * 2;
                start = offsets[block];
                int p = offsets[block + 1];
                for (int left = line % Block; ; left--) {
                    uint code = lengths[p++];
                    if (code >= 128) {
                        code &= 127;
                        for (int shift = 7; ; shift += 7) {
                            byte b = lengths[p++];
                            code |= (uint)(b & 127) << shift;
                            if (b < 128) break;
                        }
                    }
                    length = (int)(code >> 1);
                    if (left == 0) return;
                    start += length + 1 + (int)(code & 1);
                }
            }

            internal string Text(int line)
            {
                if (Strings != null) return Strings[line];
                int start, length;
                Range(line, out start, out length);
                return length == 0 ? "" : Source.GetText(start, length);
            }
        }

        private sealed class Window
        {
            internal readonly Lines Lines;
            private readonly char[] buffer;
            private int start = -BufferSize;

            internal Window(Lines lines)
            {
                Lines = lines;
                if (lines.Source != null) buffer = new char[BufferSize];
            }

            internal char At(int offset)
            {
                if (offset < start || offset - start >= BufferSize) {
                    start = offset - offset % BufferSize;
                    int length = Math.Min(BufferSize, Lines.Source.TextLength - start);
                    using (var reader = Lines.Source.CreateReader(start, length)) {
                        if (reader.ReadBlock(buffer, 0, length) != length) throw new System.IO.EndOfStreamException();
                    }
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
                if (source.Lines.Strings != null) {
                    text = source.Lines.Strings[line];
                    start = 0;
                    end = text.Length;
                } else {
                    text = null;
                    int length;
                    source.Lines.Range(line, out start, out length);
                    end = start + length;
                }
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
                int c;
                while ((c = Next()) != -1) h = unchecked((h ^ (uint)c) * 1099511628211UL);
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
            left = left.CreateSnapshot();
            right = right.CreateSnapshot();
            bool same;
            Lines a = Lines.Read(left, right, true, token, out same);
            Lines b = same ? a : Lines.Read(right, null, true, token, out same);
            return Compare(a, b, options, token, expandedFoldIds);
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
            return Compare(new Lines(a, n, totalA), new Lines(b, m, totalB), options, token, expanded);
        }

        private static DiffResult Compare(Lines a, Lines b, DiffOptions options, CancellationToken token, HashSet<int> expanded)
        {
            token.ThrowIfCancellationRequested();
            var result = new DiffResult { LeftTotalLines = a.Total, RightTotalLines = b.Total,
                Truncated = a.Count != a.Total || b.Count != b.Total };
            result.IsApproximate = result.Truncated;
            if (a != b) new LineAlignment(a, b, result, options, token).Run();
            result.AllSideBySideRows = new Rows(a, b, result, options);
            BuildViews(result, options, expanded, token);
            return result;
        }

        private abstract class Alignment
        {
            protected readonly CancellationToken Token;
            private readonly int distance;
            private int[] forward, reverse;

            protected Alignment(int distance, CancellationToken token)
            {
                this.distance = distance;
                Token = token;
            }

            protected abstract bool Same(int x, int y);
            protected abstract void Matches(int x, int y, int count);
            protected virtual void Unresolved(int x, int y, int endX, int endY) { }

            protected void Walk(int x, int y, int endX, int endY, bool probe)
            {
                int start = x;
                while (x < endX && y < endY && Same(x, y)) { x++; y++; }
                if (x != start) Matches(start, y - (x - start), x - start);
                int end = endX;
                while (x < endX && y < endY && Same(endX - 1, endY - 1)) { endX--; endY--; }
                if (x < endX && y < endY) {
                    int size = endX - x + endY - y;
                    // Stop the unindexed probe when its diagonal work would exceed a linear scan.
                    int limit = Math.Min(distance, probe ? (int)Math.Sqrt(size) : size);
                    int sx, sy;
                    if (Bisect(x, y, endX, endY, limit, out sx, out sy)) {
                        Walk(x, y, sx, sy, false);
                        Walk(sx, sy, endX, endY, false);
                    } else Unresolved(x, y, endX, endY);
                }
                if (endX != end) Matches(endX, endY, end - endX);
            }

            private bool Bisect(int x0, int y0, int endX, int endY, int limit, out int sx, out int sy)
            {
                sx = sy = 0;
                int n = endX - x0, m = endY - y0, delta = n - m;
                if (Math.Abs(delta) > limit) return false;
                int radius = (limit + 1) / 2, mid = radius + 1;
                if (forward == null || forward.Length < mid * 2 + 1) {
                    forward = new int[mid * 2 + 1];
                    reverse = new int[mid * 2 + 1];
                }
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
                            while (x < n && y < m && (back ? Same(endX - 1 - x, endY - 1 - y) : Same(x0 + x, y0 + y))) {
                                x++; y++;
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
            private int[] mapX, mapY;
            private int prevX, prevY, comparisons, matchedLines;
            private bool anchoring;

            internal LineAlignment(Lines a, Lines b, DiffResult result, DiffOptions options, CancellationToken token)
                : base(LineDistance, token)
            {
                left = new Window(a);
                right = new Window(b);
                this.result = result;
                this.options = options;
            }

            internal void Run()
            {
                Walk(0, 0, left.Lines.Count, right.Lines.Count, true);
                Gap(left.Lines.Count, right.Lines.Count);
                Compact();
            }

            protected override bool Same(int x, int y)
            {
                if ((++comparisons & 1023) == 0) Token.ThrowIfCancellationRequested();
                if (mapX != null) { x = mapX[x]; y = mapY[y]; }
                if (left.Lines.Strings != null) {
                    string a = left.Lines.Strings[x], b = right.Lines.Strings[y];
                    if (object.ReferenceEquals(a, b)) return true;
                    if (!options.IgnoreWhitespace && a.Length != b.Length) return false;
                    if (a.Length < BufferSize) {
                        if (a == b) return true;
                        if (!options.IgnoreWhitespace && !options.IgnoreCase) return false;
                    }
                }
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

            private static int[] Table(int count)
            {
                int size = 1;
                while (size < 2 * count) size <<= 1;
                return new int[size];
            }

            private int Locate(int[] table, Window side, int line, bool insert)
            {
                Token.ThrowIfCancellationRequested();
                int key = new Cursor(side, line, options, Token).Fingerprint();
                int mask = table.Length - 1;
                int i = key & mask;
                while (table[i] != 0 && (table[i] & int.MaxValue) != key) i = (i + 1) & mask;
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
                mapX = new int[n];
                mapY = new int[m];
                int[] table = Table(n);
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
                int[] table = Table(endY - y);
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
                for (int j = y; j < endY; j++) rightCounts[Locate(table, right, mapY[j], false)]++;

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
                for (int i = 1; i <= gap; i++) if (!Same(x - i, y - i)) return false;
                return true;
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
                if (n <= 0 || m <= 0 || (n == 1 && m == 1) || n > 64 || m > 64 || n * m > 1024) {
                    h.ModifiedCount = Math.Min(n, m);
                    return;
                }
                var leftKeys = new Dictionary<int, int>[n];
                var leftLens = new int[n];
                for (int i = 0; i < n; i++) leftKeys[i] = BuildNgrams(left.Lines.Text(h.LeftStartLine - 1 + i), options.IgnoreCase, out leftLens[i]);
                var rightKeys = new Dictionary<int, int>[m];
                var rightLens = new int[m];
                for (int j = 0; j < m; j++) rightKeys[j] = BuildNgrams(right.Lines.Text(h.RightStartLine - 1 + j), options.IgnoreCase, out rightLens[j]);

                var sim = new double[n, m];
                for (int i = 0; i < n; i++) {
                    for (int j = 0; j < m; j++) {
                        sim[i, j] = LineSimilarity(leftKeys[i], leftLens[i], rightKeys[j], rightLens[j]);
                    }
                }
                var dp = new double[n + 1, m + 1];
                var step = new byte[n + 1, m + 1];
                for (int i = 0; i <= n; i++) {
                    for (int j = 0; j <= m; j++) {
                        if (i == 0 && j == 0) continue;
                        double best = -1;
                        byte dir = 0;
                        if (j > 0 && dp[i, j - 1] > best) { best = dp[i, j - 1]; dir = 2; }
                        if (i > 0 && dp[i - 1, j] > best) { best = dp[i - 1, j]; dir = 1; }
                        if (i > 0 && j > 0 && sim[i - 1, j - 1] >= 0.30) {
                            double paired = dp[i - 1, j - 1] + sim[i - 1, j - 1];
                            if (paired > best) { best = paired; dir = 3; }
                        }
                        dp[i, j] = best;
                        step[i, j] = dir;
                    }
                }
                var revL = new List<int>(n + m);
                var revR = new List<int>(n + m);
                int ci = n, cj = m;
                while (ci > 0 || cj > 0) {
                    byte dir = step[ci, cj];
                    if (dir == 3) { revL.Add(--ci); revR.Add(--cj); }
                    else if (dir == 2) { revL.Add(-1); revR.Add(--cj); }
                    else { revL.Add(--ci); revR.Add(-1); }
                }
                int count = revL.Count;
                var rowL = new int[count];
                var rowR = new int[count];
                var l2s = new int[n];
                var r2s = new int[m];
                int mod = 0;
                for (int k = 0; k < count; k++) {
                    int li = revL[count - 1 - k];
                    int ri = revR[count - 1 - k];
                    rowL[k] = li;
                    rowR[k] = ri;
                    if (li >= 0) l2s[li] = k;
                    if (ri >= 0) r2s[ri] = k;
                    if (li >= 0 && ri >= 0) mod++;
                }
                h.RowLeft = rowL;
                h.RowRight = rowR;
                h.LeftToSideRow = l2s;
                h.RightToSideRow = r2s;
                h.ModifiedCount = mod;
            }

            private static Dictionary<int, int> BuildNgrams(string text, bool ignoreCase, out int count)
            {
                count = 0;
                var map = new Dictionary<int, int>();
                if (string.IsNullOrEmpty(text)) return map;
                int limit = Math.Min(text.Length, 512);
                int prev = -1;
                for (int i = 0; i < limit; i++) {
                    char c = text[i];
                    if (Space(c)) continue;
                    if (ignoreCase) c = Fold(c);
                    if (prev >= 0) {
                        int key = (prev << 16) | c;
                        int v;
                        map.TryGetValue(key, out v);
                        map[key] = v + 1;
                        count++;
                    }
                    prev = c;
                }
                if (count == 0 && prev >= 0) {
                    map[prev] = 1;
                    count = 1;
                }
                return map;
            }

            private static double LineSimilarity(Dictionary<int, int> a, int lenA, Dictionary<int, int> b, int lenB)
            {
                if (lenA == 0 || lenB == 0) return 0;
                Dictionary<int, int> small = a.Count <= b.Count ? a : b;
                Dictionary<int, int> large = a.Count <= b.Count ? b : a;
                int overlap = 0;
                foreach (var kv in small) {
                    int other;
                    if (large.TryGetValue(kv.Key, out other)) overlap += Math.Min(kv.Value, other);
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
            var layout = new Position[result.Hunks.Count + 1];
            for (int i = 0; i < layout.Length; i++) {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                DiffHunk h = i == result.Hunks.Count ? null : result.Hunks[i];
                int end = h == null ? all.Count : h.AllRowIndex;
                int folded = 0;
                if (options.DiffOnly && (expanded == null || !expanded.Contains(begin))) {
                    folded = end - begin;
                    if (begin != 0) folded -= Math.Min(folded, context);
                    if (h != null) folded -= Math.Min(folded, context);
                    if (folded > 0) removed += folded - 1;
                }
                layout[i] = new Position { Side = end - removed, Unified = end - removed + pairs, Folded = folded };
                if (h == null) break;
                h.FirstRowIndex = layout[i].Side;
                h.FirstUnifiedRowIndex = layout[i].Unified;
                begin = end + h.SideRowCount;
                pairs += h.ModifiedCount;
            }
            result.SideBySideRows = options.DiffOnly ? new Rows(all, layout, context, null) : all;
            result.UnifiedRows = new Rows(all, layout, context, result.SideBySideRows);
        }

        private sealed class Rows : IList<DiffRow>, IList
        {
            private readonly Lines left, right;
            private readonly List<DiffHunk> hunks;
            private readonly DiffOptions options;
            private readonly Position[] layout;
            private readonly int count, context;
            private readonly IList<DiffRow> paired;
            private readonly object key = new object();
            private DiffRow recent;

            internal Rows(Lines left, Lines right, DiffResult result, DiffOptions options)
            {
                this.left = left;
                this.right = right;
                this.options = options;
                hunks = result.Hunks;
                count = left.Count + result.AddedLines;
            }

            internal Rows(Rows all, Position[] layout, int context, IList<DiffRow> paired)
            {
                left = all.left;
                right = all.right;
                options = all.options;
                hunks = all.hunks;
                this.layout = layout;
                this.context = context;
                this.paired = paired;
                count = Start(hunks.Count);
            }

            private int Start(int i)
            {
                if (layout == null) return hunks[i].AllRowIndex;
                return paired == null ? layout[i].Side : layout[i].Unified;
            }

            private DiffRow Change(DiffHunk h, int j)
            {
                if (paired != null) {
                    bool isLeft = j < h.LeftLineCount;
                    int offset = isLeft ? j : j - h.LeftLineCount;
                    int sideOffset = isLeft
                        ? (h.LeftToSideRow != null ? h.LeftToSideRow[offset] : offset)
                        : (h.RightToSideRow != null ? h.RightToSideRow[offset] : offset);
                    return UnifiedRow(paired[layout[h.Index].Side + sideOffset], isLeft, j == 0);
                }
                int li = h.RowLeft != null ? h.RowLeft[j] : (j < h.LeftLineCount ? j : -1);
                int ri = h.RowRight != null ? h.RowRight[j] : (j < h.RightLineCount ? j : -1);
                var row = new DiffRow { HunkIndex = h.Index, IsHunkFirstRow = j == 0 };
                if (li >= 0) {
                    row.LeftLineNumber = h.LeftStartLine + li;
                    row.LeftText = left.Text(row.LeftLineNumber - 1);
                }
                if (ri >= 0) {
                    row.RightLineNumber = h.RightStartLine + ri;
                    row.RightText = right.Text(row.RightLineNumber - 1);
                }
                if (li < 0) row.Kind = DiffRowKind.Added;
                else if (ri < 0) row.Kind = DiffRowKind.Deleted;
                else row.Kind = DiffRowKind.Modified;
                return row;
            }

            private DiffRow At(int index)
            {
                int lo = 0, hi = hunks.Count;
                while (lo < hi) {
                    int mid = (lo + hi) / 2;
                    if (Start(mid) <= index) lo = mid + 1;
                    else hi = mid;
                }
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
                    if (offset == keep) return new DiffRow { Kind = DiffRowKind.FoldedContext,
                        FoldId = begin, FoldedCount = folded };
                    if (offset > keep) offset += folded - 1;
                }
                x += offset;
                y += offset;
                string text = left.Text(x);
                return new DiffRow { Kind = DiffRowKind.Equal, LeftLineNumber = x + 1, RightLineNumber = y + 1,
                    LeftText = text, RightText = left == right ? text : right.Text(y) };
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
            internal int Start, End, Hash;
        }

        private static int Scalar(string s, int i)
        {
            return char.IsSurrogatePair(s, i) ? char.ConvertToUtf32(s, i) : s[i];
        }

        private static int TokenClass(string s, int i)
        {
            int c = Scalar(s, i);
            if (Space(s[i])) return 1;
            if ((c >= 0x1100 && c <= 0x11ff) || (c >= 0x2e80 && c <= 0x312f) ||
                (c >= 0x3130 && c <= 0x318f) || (c >= 0x31a0 && c <= 0x31ff) ||
                (c >= 0x3400 && c <= 0x9fff) || (c >= 0xa960 && c <= 0xa97f) ||
                (c >= 0xac00 && c <= 0xd7ff) || (c >= 0xf900 && c <= 0xfaff) ||
                (c >= 0xff66 && c <= 0xff9f) || (c >= 0x20000 && c <= 0x323af)) return 0;
            if (char.IsLetterOrDigit(s, i) || s[i] == '_') return 2;
            return 0;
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
                int start = i, kind = TokenClass(s, i);
                i = ElementEnd(s, i);
                if (kind == 1 && i > start + 1) kind = 0;
                while (kind != 0 && i < s.Length && TokenClass(s, i) == kind) {
                    int next = ElementEnd(s, i);
                    if (kind == 1 && next > i + 1) break;
                    i = next;
                }
                int hash = 0;
                if (kind == 1 && options.IgnoreWhitespace) {
                    if (start == 0 || i == s.Length) continue;
                } else {
                    for (int j = start; j < i; j++)
                        hash = unchecked((hash * 31) + (options.IgnoreCase ? Fold(s[j]) : s[j]));
                    if (hash == 0) hash = 1;
                }
                slices[count++] = new Slice { Start = start, End = i, Hash = hash };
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

            internal WordAlignment() : base(TokenDistance, CancellationToken.None) { }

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

            private static DiffSpan[] Copy(DiffSpan[] spans, int count)
            {
                if (count == 0) return EmptySpans;
                var result = new DiffSpan[count];
                Array.Copy(spans, result, count);
                return result;
            }

            internal void Run(string l, string r, DiffOptions options, out DiffSpan[] leftSpans, out DiffSpan[] rightSpans)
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
                        leftSpans = Copy(ls, countX);
                        rightSpans = Copy(rs, countY);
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
            if (left == right) return;
            if (left.Length > MaxSpanChars || right.Length > MaxSpanChars) {
                if (left.Length > 0) leftSpans = new[] { new DiffSpan { Length = left.Length } };
                if (right.Length > 0) rightSpans = new[] { new DiffSpan { Length = right.Length } };
                return;
            }
            if (words == null) words = new WordAlignment();
            words.Run(left, right, options, out leftSpans, out rightSpans);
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
                replaceOffset--; replaceLength++;
                replaceText = (replaceOffset > 0 && targetDoc.GetCharAt(replaceOffset - 1) == '\r' ? "\r\n" : "\n") + replaceText;
            }
            if (right == '\n' && replaceText.EndsWith("\r", StringComparison.Ordinal)) replaceText += "\n";
            return true;
        }
    }
}
