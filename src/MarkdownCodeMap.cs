using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Utils;

namespace MDNote {
// Single rule set for what MarkdownLivePreview treats as code (YAML front matter, fenced code blocks,
// multiline and single-line <pre> blocks, per-line inline code spans with GFM table cell and link-label
// boundaries, and inline HTML code tags). Shared by BlockCache.Scan, ParseInline, IsInCodeSpan, the
// save-time picture scanner (PasteSupport) and 원문-view paste checks (LiveMarkdownCommands).
internal static partial class MarkdownLivePreview {
    internal const int CodeLineLimit = ParseLimit;
    const int TableLookbackLimit = 4096;

    internal enum LineBlockKind { None, NonInline, Code }

    internal const int KeystrokeBlockScanLimit = 2000;
    internal const int CommandBlockScanLimit = 100000;
    internal static long DiagDetachedBlockScans;

    internal struct InlineImageSpan {
        internal int Offset;
        internal int Length;
        internal bool Angle;
        internal string Source;
    }

    internal enum FenceStatus { None, Closed, Unclosed, Unknown }
    internal enum TableExtentStatus { None, Found, Unknown }

    // Snapshot of MarkdownLivePreview's block state at one line plus (when requested) its fence pairing
    // and pipe-table extent. StateKnown is false when a detached walk hits maxScanLines before reaching
    // the line (Fence == FenceStatus.Unknown, Table == TableExtentStatus.Unknown) or when document/line is null.
    internal struct LineBlockInfo {
        internal bool StateKnown;
        internal bool InFrontMatter;
        internal bool InTable;
        internal TableExtentStatus Table;
        internal int TableFirstLine;
        internal int TableLastLine;
        internal bool InMath;
        internal bool InHtmlTable;
        internal bool InHtmlPre;
        internal bool InFence;
        internal bool IsFenceLine;
        internal bool IsFenceOpener;
        internal bool IsFenceCloser;
        internal char FenceChar;
        internal int FenceLength;
        internal DocumentLine FenceOpener;
        internal DocumentLine FenceCloser;
        internal FenceStatus Fence;
        internal LineBlockKind Kind;
        internal BlockState Before;
        internal BlockState After;

        // Matches basic-view fence hiding: a fence line is hidden only once its closing fence is confirmed.
        internal bool IsHiddenFence {
            get { return IsFenceLine && Fence == FenceStatus.Closed; }
        }

        // The one "literal source, not Markdown" answer for commands and structural keys: YAML front
        // matter, a fenced block, an HTML <pre> block, display math and an HTML <table> block, each
        // with its delimiter lines. The <pre> / </pre> tag lines classify as NonInline (InHtmlPre is
        // false there), so the open <pre> state on either side of the line counts as well. A one-line
        // <pre>..</pre>, $$..$$ and <table>..</table> are covered by InHtmlPre / InMath / InHtmlTable.
        // Callers treat StateKnown == false as verbatim too (decline instead of guessing).
        internal bool IsVerbatim {
            get { return InFrontMatter || InFence || InHtmlPre || IsHtmlPre(Before) || IsHtmlPre(After) || InMath || InHtmlTable; }
        }
    }

    // Parses one line using ReadFence's exact CommonMark rule (0..3 leading spaces, >=3 backticks or tildes,
    // no backticks in backtick info strings, tailBlank true iff remaining text is spaces/tabs). Cost: O(line length).
    internal static bool TryReadFence(string text, out char fence, out int length, out bool tailBlank) {
        fence = '\0';
        length = 0;
        tailBlank = false;
        if (String.IsNullOrEmpty(text)) return false;
        return TryReadFenceCore(text, text.Length, out fence, out length, out tailBlank);
    }

    // Parses one char[] line head using ReadFence's exact CommonMark rule. Cost: O(length).
    internal static bool TryReadFence(char[] head, int length, out char fence, out int fenceLength, out bool tailBlank) {
        fence = '\0';
        fenceLength = 0;
        tailBlank = false;
        if (head == null || length <= 0) return false;
        int capped = Math.Min(length, head.Length);
        return TryReadFenceCore(head, capped, out fence, out fenceLength, out tailBlank);
    }

    static bool TryReadFenceCore(string text, int length, out char fence, out int fenceLength, out bool tailBlank) {
        fence = '\0';
        fenceLength = 0;
        tailBlank = false;
        int p = 0;
        while (p < length && p < 4 && text[p] == ' ') p++;
        if (p > 3 || p >= length) return false;
        char c = text[p];
        if (c != '`' && c != '~') return false;
        int start = p;
        while (p < length && text[p] == c) p++;
        if (p - start < 3) return false;
        bool blankTail = true;
        int q = p;
        while (q < length) {
            char t = text[q++];
            if (t != ' ' && t != '\t') {
                blankTail = false;
                if (c != '`') break;
            }
            if (c == '`' && t == '`') return false;
        }
        fence = c;
        fenceLength = p - start;
        tailBlank = blankTail;
        return true;
    }

    static bool TryReadFenceCore(char[] head, int length, out char fence, out int fenceLength, out bool tailBlank) {
        fence = '\0';
        fenceLength = 0;
        tailBlank = false;
        int p = 0;
        while (p < length && p < 4 && head[p] == ' ') p++;
        if (p > 3 || p >= length) return false;
        char c = head[p];
        if (c != '`' && c != '~') return false;
        int start = p;
        while (p < length && head[p] == c) p++;
        if (p - start < 3) return false;
        bool blankTail = true;
        int q = p;
        while (q < length) {
            char t = head[q++];
            if (t != ' ' && t != '\t') {
                blankTail = false;
                if (c != '`') break;
            }
            if (c == '`' && t == '`') return false;
        }
        fence = c;
        fenceLength = p - start;
        tailBlank = blankTail;
        return true;
    }

    // Abstracted line source with bounded forward lookahead so attached TextDocument, string[], and
    // streaming ITextSource walkers share one zero-duplication StepBlock implementation.
    interface IBlockLineSource {
        bool HasLine(int lookahead);
        int LineNumber(int lookahead);
        int LineLength(int lookahead);
        int CharScanLimit(int lookahead);
        char CharAt(int lookahead, int column);
        string ShortText(int lookahead);
        string Text(int lookahead, int maxChars);
        DocumentLine DocumentLineAt(int lookahead);
        TextDocument DocumentAt();
    }

    struct DocumentLineSource : IBlockLineSource {
        readonly TextDocument document;
        readonly DocumentLine line;
        internal DocumentLineSource(TextDocument document, DocumentLine line) {
            this.document = document;
            this.line = line;
        }
        DocumentLine Resolve(int lookahead) {
            DocumentLine cur = line;
            for (int i = 0; i < lookahead && cur != null; i++) cur = cur.NextLine;
            return cur;
        }
        public bool HasLine(int lookahead) { return Resolve(lookahead) != null; }
        public int LineNumber(int lookahead) {
            DocumentLine target = Resolve(lookahead);
            return target != null ? target.LineNumber : 0;
        }
        public int LineLength(int lookahead) {
            DocumentLine target = Resolve(lookahead);
            return target != null ? target.Length : 0;
        }
        public int CharScanLimit(int lookahead) { return LineLength(lookahead); }
        public char CharAt(int lookahead, int column) {
            DocumentLine target = Resolve(lookahead);
            if (target == null || column < 0) return '\0';
            int offset = target.Offset + column;
            return offset < document.TextLength ? document.GetCharAt(offset) : '\0';
        }
        public string ShortText(int lookahead) {
            DocumentLine target = Resolve(lookahead);
            return target != null ? MarkdownLivePreview.ShortText(document, target) : string.Empty;
        }
        public string Text(int lookahead, int maxChars) {
            DocumentLine target = Resolve(lookahead);
            if (target == null) return null;
            if (target.Length <= ParseLimit) return MarkdownLivePreview.ShortText(document, target);
            return target.Length <= maxChars ? document.GetText(target) : null;
        }
        public DocumentLine DocumentLineAt(int lookahead) { return Resolve(lookahead); }
        public TextDocument DocumentAt() { return document; }
    }

    struct LinesBlockSource : IBlockLineSource {
        readonly string[] lines;
        readonly int index;
        internal LinesBlockSource(string[] lines, int index) {
            this.lines = lines;
            this.index = index;
        }
        public bool HasLine(int lookahead) {
            int at = index + lookahead;
            return lines != null && at >= 0 && at < lines.Length;
        }
        public int LineNumber(int lookahead) { return index + lookahead + 1; }
        public int LineLength(int lookahead) {
            int at = index + lookahead;
            if (lines == null || at < 0 || at >= lines.Length || lines[at] == null) return 0;
            return lines[at].Length;
        }
        public int CharScanLimit(int lookahead) { return LineLength(lookahead); }
        public char CharAt(int lookahead, int column) {
            int at = index + lookahead;
            string s = lines != null && at >= 0 && at < lines.Length ? lines[at] : null;
            return s != null && column >= 0 && column < s.Length ? s[column] : '\0';
        }
        public string ShortText(int lookahead) {
            int at = index + lookahead;
            if (lines == null || at < 0 || at >= lines.Length || lines[at] == null) return string.Empty;
            string s = lines[at];
            return s.Length <= ParseLimit ? s : s.Substring(0, ParseLimit);
        }
        public string Text(int lookahead, int maxChars) {
            int at = index + lookahead;
            if (lines == null || at < 0 || at >= lines.Length || lines[at] == null) return null;
            string s = lines[at];
            if (s.Length <= ParseLimit) return s;
            return s.Length <= maxChars ? s : null;
        }
        public DocumentLine DocumentLineAt(int lookahead) { return null; }
        public TextDocument DocumentAt() { return null; }
    }

    struct RingLineEntry {
        internal int Number;
        internal int Offset;
        internal int Length;
        internal string Text;
        internal bool NonWhitePastCap;
        internal bool BacktickPastCap;
    }

    // Bounded lookahead ring over ITextSource.CreateReader() for O(1) memory background scans.
    sealed class StreamRingBuffer : IDisposable {
        const int RingCapacity = HtmlTableModel.BlockLines + 1;
        const int MaxLineChars = HtmlTableModel.SourceLimit;
        readonly TextReader reader;
        readonly CancellationToken cancellation;
        readonly RingLineEntry[] ring = new RingLineEntry[RingCapacity];
        readonly char[] chunk = new char[8192];
        readonly StringBuilder lineBuf = new StringBuilder(256);
        int head, count, chunkPos, chunkLen, nextNumber = 1, curOffset, pos, lineLen;
        bool eof, previousCR, nonWhitePastCap, backtickPastCap;

        internal StreamRingBuffer(ITextSource source, CancellationToken cancellation) {
            reader = source.CreateReader();
            this.cancellation = cancellation;
        }

        void PushLine() {
            int tail = (head + count) % RingCapacity;
            ring[tail] = new RingLineEntry {
                Number = nextNumber++,
                Offset = curOffset,
                Length = lineLen,
                Text = lineLen == 0 ? string.Empty : lineBuf.ToString(),
                NonWhitePastCap = nonWhitePastCap,
                BacktickPastCap = backtickPastCap
            };
            count++;
            lineLen = 0;
            lineBuf.Clear();
            nonWhitePastCap = false;
            backtickPastCap = false;
        }

        internal bool Ensure(int lookahead) {
            if (lookahead < 0 || lookahead >= RingCapacity) return false;
            while (count <= lookahead && !eof) {
                if (chunkPos >= chunkLen) {
                    cancellation.ThrowIfCancellationRequested();
                    chunkLen = reader.Read(chunk, 0, chunk.Length);
                    chunkPos = 0;
                    if (chunkLen == 0) {
                        PushLine();
                        eof = true;
                        break;
                    }
                }
                while (chunkPos < chunkLen) {
                    char c = chunk[chunkPos++];
                    int charPos = pos++;
                    if (previousCR) {
                        previousCR = false;
                        if (c == '\n') { curOffset = charPos + 1; continue; }
                    }
                    if (c == '\r' || c == '\n') {
                        PushLine();
                        curOffset = charPos + 1;
                        previousCR = c == '\r';
                        break;
                    }
                    lineLen++;
                    if (lineBuf.Length < MaxLineChars) lineBuf.Append(c);
                    else {
                        if (c != ' ' && c != '\t') nonWhitePastCap = true;
                        if (c == '`') backtickPastCap = true;
                    }
                }
            }
            return lookahead < count;
        }

        internal RingLineEntry At(int lookahead) { return ring[(head + lookahead) % RingCapacity]; }
        internal int Offset0() { return ring[head].Offset; }
        internal void Pop() {
            if (count <= 0) return;
            ring[head].Text = null;
            head = (head + 1) % RingCapacity;
            count--;
        }
        public void Dispose() { reader.Dispose(); }
    }

    struct StreamBlockSource : IBlockLineSource {
        readonly StreamRingBuffer ring;
        internal StreamBlockSource(StreamRingBuffer ring) { this.ring = ring; }
        public bool HasLine(int lookahead) { return ring.Ensure(lookahead); }
        public int LineNumber(int lookahead) { return ring.Ensure(lookahead) ? ring.At(lookahead).Number : 0; }
        public int LineLength(int lookahead) { return ring.Ensure(lookahead) ? ring.At(lookahead).Length : 0; }
        public int CharScanLimit(int lookahead) {
            if (!ring.Ensure(lookahead)) return 0;
            RingLineEntry e = ring.At(lookahead);
            return e.Length <= e.Text.Length ? e.Length : e.Text.Length + 1;
        }
        public char CharAt(int lookahead, int column) {
            if (!ring.Ensure(lookahead) || column < 0) return '\0';
            RingLineEntry e = ring.At(lookahead);
            if (column < e.Text.Length) return e.Text[column];
            if (e.BacktickPastCap) return '`';
            return e.NonWhitePastCap ? 'x' : ' ';
        }
        public string ShortText(int lookahead) {
            if (!ring.Ensure(lookahead)) return string.Empty;
            string s = ring.At(lookahead).Text;
            return s.Length <= ParseLimit ? s : s.Substring(0, ParseLimit);
        }
        public string Text(int lookahead, int maxChars) {
            if (!ring.Ensure(lookahead)) return null;
            RingLineEntry e = ring.At(lookahead);
            return e.Length <= maxChars ? e.Text : null;
        }
        public DocumentLine DocumentLineAt(int lookahead) { return null; }
        public TextDocument DocumentAt() { return null; }
    }

    static void ReadFenceAt<TSource>(TSource source, int lookahead, out char fence, out int length, out bool tailBlank)
        where TSource : struct, IBlockLineSource {
        fence = '\0';
        length = 0;
        tailBlank = false;
        int scanLimit = source.CharScanLimit(lookahead);
        int p = 0;
        while (p < scanLimit && p < 4 && source.CharAt(lookahead, p) == ' ') p++;
        if (p > 3 || p >= scanLimit) return;
        char c = source.CharAt(lookahead, p);
        if (c != '`' && c != '~') return;
        int start = p;
        while (p < scanLimit && source.CharAt(lookahead, p) == c) p++;
        if (p - start < 3) return;
        bool blankTail = true;
        int q = p;
        while (q < scanLimit) {
            char t = source.CharAt(lookahead, q++);
            if (t != ' ' && t != '\t') {
                blankTail = false;
                if (c != '`') break;
            }
            if (c == '`' && t == '`') return;
        }
        fence = c;
        length = p - start;
        tailBlank = blankTail;
    }

    static bool StepFenceAt<TSource>(TSource source, int lookahead, ref char openFence, ref int openLength, out bool isFenceLine)
        where TSource : struct, IBlockLineSource {
        char fence;
        int length;
        bool tailBlank;
        ReadFenceAt(source, lookahead, out fence, out length, out tailBlank);
        if (openFence != '\0') {
            isFenceLine = fence == openFence && length >= openLength && tailBlank;
            if (isFenceLine) { openFence = '\0'; openLength = 0; }
            return true;
        }
        isFenceLine = length >= 3;
        if (isFenceLine) { openFence = fence; openLength = length; }
        return isFenceLine;
    }

    static bool NextIsDelimiterAt<TSource>(TSource source)
        where TSource : struct, IBlockLineSource {
        if (!source.HasLine(1) || source.LineLength(1) > ParseLimit) return false;
        string delimiter = source.ShortText(1);
        if (!IsDelimiter(delimiter)) return false;
        return SplitCells(source.ShortText(0)).Count == SplitCells(delimiter).Count;
    }

    static bool IsTableRowStateAt<TSource>(TSource source, string text, bool beforeTable)
        where TSource : struct, IBlockLineSource {
        if (String.IsNullOrEmpty(text)) return false;
        return HasTablePipe(text) && (beforeTable || NextIsDelimiterAt(source));
    }

    static bool BlockSuppressesOpeners(BlockState before) {
        return before.Fence != '\0' || before.Math > 0 || before.HtmlTable > 0 || HtmlHas(before, HtmlPre);
    }

    static bool TryOneLineMath(BlockState before, int lineLength, string text, out string mathOne) {
        mathOne = null;
        if (before.Fence != '\0' || before.Quote != 0 || before.HtmlTable != 0 || HtmlHas(before, HtmlPre)) return false;
        return lineLength > 4 && lineLength <= ParseLimit && MathRender.OneLineDisplay(text, out mathOne);
    }

    static int MathOpenAt<TSource>(TSource source, BlockState before)
        where TSource : struct, IBlockLineSource {
        if (BlockSuppressesOpeners(before) || before.Quote > 0) return 0;
        int lineLength = source.LineLength(0);
        if (lineLength < 2 || lineLength > 64) return 0;
        int p = 0;
        while (p < lineLength && p < 4 && source.CharAt(0, p) == ' ') p++;
        if (p > 3 || p >= lineLength) return 0;
        char first = source.CharAt(0, p);
        if (first != '$' && first != '`' && first != '~') return 0;
        string text = source.ShortText(0);
        char marker = '\0';
        int markerLength = 0;
        bool dollar = MathRender.IsDollarLine(text);
        if (!dollar && !MathRender.IsMathFence(text, out marker, out markerLength)) return 0;
        MathRender.Seen = true;
        for (int count = 1; count <= MathRender.BlockLines && source.HasLine(count); count++) {
            if (source.LineLength(count) > ParseLimit) return 0;
            string value = source.ShortText(count);
            if (BlankLine(value)) return 0;
            if (dollar) {
                if (MathRender.IsDollarLine(value)) return count;
            } else {
                char other;
                int otherLength;
                bool otherBlank;
                ReadFenceAt(source, count, out other, out otherLength, out otherBlank);
                if (other == marker && otherLength >= markerLength && otherBlank) return count;
            }
        }
        return 0;
    }

    // Returns -1 when not an HTML table block, 0 for a one-line <table>...</table> block,
    // or the remaining line count (>= 1) up to the closing line for a multi-line block.
    static int HtmlTableOpenAt<TSource>(TSource source, BlockState before, out bool sawOpener)
        where TSource : struct, IBlockLineSource {
        sawOpener = false;
        if (before.Fence != '\0' || before.Math > 0 || before.HtmlTable > 0 || before.Quote > 0 || HtmlHas(before, HtmlPre)) return -1;
        int lineLength = source.LineLength(0);
        if (lineLength < 6 || lineLength > ParseLimit) return -1;
        int p = 0;
        while (p < lineLength && p < 4 && source.CharAt(0, p) == ' ') p++;
        if (p > 3 || p + 6 > lineLength || source.CharAt(0, p) != '<') return -1;
        char c1 = source.CharAt(0, p + 1);
        if (c1 != 't' && c1 != 'T') return -1;
        string text = source.ShortText(0);
        if (!HtmlTableRender.IsTableOpener(text)) return -1;
        sawOpener = true;
        var scanner = new HtmlTableModel.TableCloseScanner(true);
        int firstScan = scanner.ScanLine(text);
        if (firstScan < 0) return -1;
        if (firstScan > 0) return 0;
        int totalChars = lineLength + 1;
        for (int count = 1; count < HtmlTableModel.BlockLines && source.HasLine(count); count++) {
            totalChars += source.LineLength(count) + 1;
            if (totalChars > HtmlTableModel.SourceLimit + 2) return -1;
            string nextText = source.Text(count, HtmlTableModel.SourceLimit);
            if (nextText != null) {
                int scanState = scanner.ScanLine(nextText);
                if (scanState < 0) return -1;
                if (scanState > 0) return count;
            }
        }
        return -1;
    }

    static bool LazyQuoteLineAt<TSource>(string text, BlockState before, TSource source)
        where TSource : struct, IBlockLineSource {
        if (before.Quote <= 0 || !before.QuoteParagraph) return false;
        int bodyStart;
        if (QuoteMarkers(text, out bodyStart) > 0) return false;
        return !StartsBlockAt(text, source);
    }

    static bool StartsBlockAt<TSource>(string text, TSource source)
        where TSource : struct, IBlockLineSource {
        int p = 0, columns = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { columns += text[p] == '\t' ? 4 : 1; p++; }
        if (p >= text.Length) return true;
        if (columns <= 3 && FenceStart(text, p)) return true;
        if (AtxStart(text, p)) return true;
        if (IsRule(text, p, columns)) return true;
        if (SetextUnderlineLevel(text) > 0) return true;
        ListPrefix prefix;
        if (ReadList(text, out prefix)) return true;
        if (columns <= 3 && HasTablePipe(text) && NextIsDelimiterAt(source)) return true;
        bool note; int idStart, idEnd, colon, bodyStart;
        if (columns <= 3 && DefinitionLine(text, p, out note, out idStart, out idEnd, out colon, out bodyStart)) return true;
        return false;
    }

    internal struct StreamBlockLine {
        internal int LineNumber;
        internal int Offset;
        internal int Length;
        internal string Text;
        internal LineBlockInfo Block;
    }

    internal struct ArrayBlockLine {
        internal int Index;
        internal int LineNumber;
        internal BlockState Before;
        internal BlockState After;
        internal LineBlockInfo Block;
    }

    // True when `state` is currently inside a multiline HTML <pre> container.
    internal static bool IsHtmlPre(BlockState state) { return HtmlHas(state, HtmlPre); }

    // True when `text` matches MarkdownLivePreview's GFM table delimiter row rule.
    internal static bool IsTableDelimiter(string text) { return !String.IsNullOrEmpty(text) && IsDelimiter(text); }

    // Streams an ITextSource on any thread (no attachedSessions access) in O(1) memory via a bounded
    // lookahead ring buffer, stepping every line through StepBlockCore and emitting LineBlockInfo.
    internal static void WalkBlocks(ITextSource source, CancellationToken cancellation, Action<StreamBlockLine> visitor) {
        if (source == null || visitor == null) return;
        int frontMatter = FrontMatterEnd(source);
        using (var ring = new StreamRingBuffer(source, cancellation)) {
            var blockSource = new StreamBlockSource(ring);
            BlockState state = new BlockState();
            while (ring.Ensure(0)) {
                cancellation.ThrowIfCancellationRequested();
                BlockState before = state;
                bool sawHtmlTable;
                string lineText;
                state = StepBlockCore(blockSource, before, frontMatter, false, out sawHtmlTable, out lineText);
                LineBlockInfo info = BuildLineBlockInfo(blockSource, ref lineText, frontMatter, before, state);
                RingLineEntry headEntry = ring.At(0);
                string emittedText = lineText != null ? lineText : blockSource.ShortText(0);
                visitor(new StreamBlockLine {
                    LineNumber = headEntry.Number,
                    Offset = headEntry.Offset,
                    Length = headEntry.Length,
                    Text = emittedText,
                    Block = info
                });
                ring.Pop();
            }
        }
    }

    // Walks `lines` sequentially via StepBlockCore without touching attachedSessions or UI state.
    // Stops early if `visitor` returns false.
    internal static void WalkBlocks(string[] lines, int frontMatter, Func<ArrayBlockLine, bool> visitor) {
        if (lines == null || visitor == null) return;
        BlockState state = new BlockState();
        for (int i = 0; i < lines.Length; i++) {
            var src = new LinesBlockSource(lines, i);
            BlockState before = state;
            bool sawHtmlTable;
            string lineText;
            state = StepBlockCore(src, before, frontMatter, false, out sawHtmlTable, out lineText);
            LineBlockInfo info = BuildLineBlockInfo(src, ref lineText, frontMatter, before, state);
            if (!visitor(new ArrayBlockLine {
                Index = i,
                LineNumber = i + 1,
                Before = before,
                After = state,
                Block = info
            })) break;
        }
    }

    // Steps a single array line `lines[index]` through shared StepBlockCore (safe off the UI thread).
    internal static BlockState StepBlock(string[] lines, int index, int frontMatter, BlockState before, out LineBlockInfo info) {
        info = new LineBlockInfo();
        if (lines == null || index < 0 || index >= lines.Length) return before;
        var src = new LinesBlockSource(lines, index);
        bool sawHtmlTable;
        string lineText;
        BlockState after = StepBlockCore(src, before, frontMatter, false, out sawHtmlTable, out lineText);
        info = BuildLineBlockInfo(src, ref lineText, frontMatter, before, after);
        return after;
    }

    // Advances `before` across lines[fromIndex..toIndexInclusive] using StepBlockCore.
    internal static BlockState AdvanceBlocks(string[] lines, int fromIndex, int toIndexInclusive, int frontMatter, BlockState before) {
        if (lines == null) return before;
        int start = Math.Max(0, fromIndex);
        int end = Math.Min(lines.Length - 1, toIndexInclusive);
        BlockState state = before;
        for (int i = start; i <= end; i++) {
            bool sawHtmlTable;
            string unusedText;
            state = StepBlockCore(new LinesBlockSource(lines, i), state, frontMatter, false, out sawHtmlTable, out unusedText);
        }
        return state;
    }

    // Transitions (openFence, openLength) across `line` using ReadFenceAt. Returns true when `line` is part
    // of a fenced block (opening line, body line, or closing line) and reports via isFenceLine whether
    // `line` itself is an opening or closing fence delimiter.
    internal static bool StepFence(TextDocument document, DocumentLine line, ref char openFence, ref int openLength, out bool isFenceLine) {
        if (document == null || line == null) { isFenceLine = false; return openFence != '\0'; }
        return StepFenceAt(new DocumentLineSource(document, line), 0, ref openFence, ref openLength, out isFenceLine);
    }

    // The renderer's GFM table-row rule (BlockCache.Scan): an unescaped pipe continuing an open table
    // or starting one directly above a delimiter row with matching column count.
    internal static bool IsTableRowState(TextDocument document, DocumentLine line, string text, bool beforeTable) {
        if (document == null || line == null || String.IsNullOrEmpty(text)) return false;
        return IsTableRowStateAt(new DocumentLineSource(document, line), text, beforeTable);
    }

    // Matches a backtick code span opening at text[start] against the renderer's FindCodeEnd rule,
    // rejecting closes that fall at or past `limit` (a table cell's pipe or a link label's ']').
    internal static bool MatchCodeSpan(string text, int start, int limit, ref int budget, out int run, out int close) {
        run = 1;
        while (start + run < text.Length && text[start + run] == '`') run++;
        close = FindCodeEnd(text, start + run, run, ref budget);
        if (close < 0) return false;
        return close < limit;
    }

    static Session AttachedSession(TextDocument document) {
        if (document == null) return null;
        for (int i = 0; i < attachedSessions.Count; i++) {
            Session session = attachedSessions[i];
            if (session.IsDisposed || !Object.ReferenceEquals(session.Document, document)) continue;
            if (session.Editor == null || !Object.ReferenceEquals(session.Editor.Document, document)) continue;
            return session;
        }
        return null;
    }

    // True when `document` is currently bound to an active Basic-view live session (HideMarkers = true).
    // Detached documents (raw/원문 view) and Live-view sessions (HideMarkers = false) return false.
    internal static bool IsBasicView(TextDocument document) {
        Session session = AttachedSession(document);
        return session != null && session.Options != null && session.Options.HideMarkers;
    }

    static BlockCache AttachedBlocks(TextDocument document, out int frontMatterEnd) {
        frontMatterEnd = -1;
        Session session = AttachedSession(document);
        if (session == null) return null;
        BlockCache cache = session.BlocksCache;
        if (cache != null && cache.IsCurrentFor(document)) {
            frontMatterEnd = cache.FrontMatter.EndLine;
            return cache;
        }
        return null;
    }

    static readonly ConditionalWeakTable<TextDocument, DetachedBlockCache> detachedCaches = new ConditionalWeakTable<TextDocument, DetachedBlockCache>();

    // Incremental block index for a detached TextDocument (CompressingTreeList<BlockState> +
    // WeakLineTracker invalidation from the changed line via StepBlock). Lifetime tracks `document`.
    internal sealed class DetachedBlockCache : ILineTracker, IDisposable {
        readonly TextDocument document;
        readonly CompressingTreeList<BlockState> states = new CompressingTreeList<BlockState>(delegate(BlockState a, BlockState b) { return a.Equals(b); });
        readonly CompressingTreeList<bool> valid = new CompressingTreeList<bool>(delegate(bool a, bool b) { return a == b; });
        readonly WeakLineTracker tracker;
        int firstInvalid;
        int frontMatterEnd;
        bool frontMatterValid;
        bool sawHtmlTableOpener;
        bool pendingEditActive;
        bool pendingHtmlTableKnown;
        int pendingFirstLine;
        DocumentLine pendingHtmlTableOpener;
        ITextSourceVersion tableExtentVersion;
        DocumentLine tableExtentStart;
        int tableExtentLast;
        int tableExtentLimit;
        bool tableExtentUnknown;

        internal DetachedBlockCache(TextDocument document) {
            this.document = document;
            Reset();
            tracker = WeakLineTracker.Register(document, this);
        }

        internal int FrontMatterEnd { get { return EnsureFrontMatter(); } }

        internal int EnsureFrontMatter() {
            if (valid.Count != document.LineCount + 1) Reset();
            if (!frontMatterValid) {
                int nextFm = Math.Min(MarkdownLivePreview.FrontMatterEnd(document), document.LineCount);
                if (nextFm != frontMatterEnd) {
                    frontMatterEnd = nextFm;
                    tableExtentVersion = null;
                    tableExtentStart = null;
                    if (valid.Count > 1) {
                        valid.Clear();
                        valid.Add(true);
                        valid.InsertRange(1, document.LineCount, false);
                        firstInvalid = 1;
                    }
                }
                frontMatterValid = true;
            }
            return frontMatterEnd;
        }

        void Reset() {
            tableExtentVersion = null;
            tableExtentStart = null;
            tableExtentLast = 0;
            tableExtentLimit = 0;
            tableExtentUnknown = false;
            sawHtmlTableOpener = false;
            pendingEditActive = false;
            pendingHtmlTableKnown = false;
            pendingFirstLine = 0;
            pendingHtmlTableOpener = null;
            frontMatterEnd = Math.Min(MarkdownLivePreview.FrontMatterEnd(document), document.LineCount);
            frontMatterValid = true;
            states.Clear();
            states.InsertRange(0, document.LineCount + 1, new BlockState());
            valid.Clear();
            valid.Add(true);
            valid.InsertRange(1, document.LineCount, false);
            firstInvalid = 1;
        }

        internal void Invalidate(int number) {
            number = Math.Max(1, number);
            if (number >= valid.Count) return;
            valid[number] = false;
            firstInvalid = Math.Min(firstInvalid, number);
        }

        internal bool IsKnown(int number) {
            return number > 0 && number < valid.Count && valid[number];
        }

        internal BlockState Before(int number) {
            return number > 0 && number - 1 < states.Count ? states[number - 1] : new BlockState();
        }

        internal BlockState After(int number) {
            return number > 0 && number < states.Count ? states[number] : new BlockState();
        }

        void CapturePendingEdit(int firstTouchedLine) {
            if (!pendingEditActive || firstTouchedLine < pendingFirstLine) {
                pendingEditActive = true;
                pendingFirstLine = firstTouchedLine;
                pendingHtmlTableKnown = false;
                pendingHtmlTableOpener = null;
                int prev = firstTouchedLine - 1;
                if (prev >= 1 && prev < valid.Count && valid[prev]) {
                    pendingHtmlTableKnown = true;
                    BlockState state = states[prev];
                    if (state.HtmlTable > 0 && state.HtmlTableStart != null && !state.HtmlTableStart.IsDeleted)
                        pendingHtmlTableOpener = state.HtmlTableStart;
                }
            }
        }

        internal bool TryEnsure(int targetLine, int maxSteps, out BlockState before, out BlockState after) {
            before = new BlockState();
            after = new BlockState();
            if (document == null || targetLine <= 0) return false;
            EnsureFrontMatter();
            if (targetLine >= valid.Count) return false;
            if (targetLine <= frontMatterEnd) return true;
            int budget = maxSteps > 0 ? maxSteps : int.MaxValue;
            int steps = 0;
            while (firstInvalid <= targetLine) {
                int number = firstInvalid;
                if (number <= frontMatterEnd) {
                    states[number] = new BlockState();
                    valid[number] = true;
                    int nextFmInv = valid.IndexOf(false);
                    firstInvalid = nextFmInv < 0 ? int.MaxValue : nextFmInv;
                    continue;
                }
                if (steps >= budget) return false;
                DocumentLine line = document.GetLineByNumber(number);
                BlockState old = states[number];
                bool sawHtmlTable;
                string unusedText;
                BlockState next = StepBlock(document, line, states[number - 1], frontMatterEnd, out sawHtmlTable, out unusedText);
                if (sawHtmlTable) sawHtmlTableOpener = true;
                steps++;
                DiagDetachedBlockScans++;
                states[number] = next;
                valid[number] = true;
                if (!old.Equals(next) && number + 1 < valid.Count) valid[number + 1] = false;
                int invalid = valid.IndexOf(false);
                firstInvalid = invalid < 0 ? int.MaxValue : invalid;
            }
            before = states[targetLine - 1];
            after = states[targetLine];
            return true;
        }

        internal bool TryGetTableEnd(DocumentLine tableStart, int maxScanLines, out int lastLine, out bool unknown) {
            lastLine = 0;
            unknown = true;
            if (document == null || tableStart == null) return false;
            int limit = maxScanLines > 0 ? maxScanLines : CommandBlockScanLimit;
            ITextSourceVersion currentVersion = document.Version;
            if (Object.ReferenceEquals(tableExtentVersion, currentVersion) &&
                Object.ReferenceEquals(tableExtentStart, tableStart) &&
                (!tableExtentUnknown || limit <= tableExtentLimit)) {
                lastLine = tableExtentLast;
                unknown = tableExtentUnknown;
                return true;
            }
            DocumentLine last = tableStart;
            DocumentLine next = tableStart.NextLine;
            int steps = 0;
            bool truncated = false;
            while (next != null && steps < limit) {
                BlockState unusedBefore, nextAfter;
                if (!TryEnsure(next.LineNumber, Math.Max(1, limit - steps), out unusedBefore, out nextAfter)) {
                    truncated = true;
                    break;
                }
                if (!nextAfter.Table) break;
                last = next;
                steps++;
                next = next.NextLine;
            }
            if (!truncated && next != null && steps >= limit) {
                BlockState unusedBefore, probeAfter;
                if (!TryEnsure(next.LineNumber, 1, out unusedBefore, out probeAfter) || probeAfter.Table) truncated = true;
            }
            tableExtentVersion = currentVersion;
            tableExtentStart = tableStart;
            tableExtentLast = last.LineNumber;
            tableExtentLimit = limit;
            tableExtentUnknown = truncated;
            lastLine = tableExtentLast;
            unknown = tableExtentUnknown;
            return true;
        }

        public void BeforeRemoveLine(DocumentLine line) {
            int number = line.LineNumber;
            CapturePendingEdit(number);
            if (number > 0 && number < valid.Count) {
                states.RemoveAt(number);
                valid.RemoveAt(number);
            }
            firstInvalid = Math.Min(firstInvalid, number);
            Invalidate(number - 1);
            Invalidate(number);
            if (number <= Math.Max(frontMatterEnd, 200)) frontMatterValid = false;
        }

        public void SetLineLength(DocumentLine line, int newTotalLength) {
            int number = line.LineNumber;
            CapturePendingEdit(number);
            Invalidate(number - 1);
            Invalidate(number);
            if (number <= 200) frontMatterValid = false;
        }

        public void LineInserted(DocumentLine insertionPos, DocumentLine newLine) {
            int number = newLine.LineNumber;
            CapturePendingEdit(number);
            if (number > 0 && number <= valid.Count) {
                states.Insert(number, new BlockState());
                valid.Insert(number, false);
            }
            Invalidate(number - 1);
            Invalidate(number);
            Invalidate(number + 1);
            if (number <= 200) frontMatterValid = false;
        }

        public void RebuildDocument() { Reset(); }

        public void ChangeComplete(DocumentChangeEventArgs e) {
            tableExtentVersion = null;
            tableExtentStart = null;
            DocumentLine opener = pendingHtmlTableOpener;
            bool known = pendingHtmlTableKnown;
            int firstTouched = pendingFirstLine;
            pendingEditActive = false;
            pendingHtmlTableKnown = false;
            pendingFirstLine = 0;
            pendingHtmlTableOpener = null;
            if (document == null || document.LineCount == 0 || e == null) return;
            int number = document.GetLineByOffset(Math.Min(Math.Max(0, e.Offset), document.TextLength)).LineNumber;
            int lastNumber = document.GetLineByOffset(Math.Min(Math.Max(0, e.Offset + e.InsertionLength), document.TextLength)).LineNumber;
            if (firstTouched <= 0 || number < firstTouched) {
                if (!known && number - 1 >= 1 && number - 1 < valid.Count && valid[number - 1]) {
                    known = true;
                    BlockState prevState = states[number - 1];
                    if (prevState.HtmlTable > 0 && prevState.HtmlTableStart != null && !prevState.HtmlTableStart.IsDeleted)
                        opener = prevState.HtmlTableStart;
                }
                Invalidate(number - 1);
            }
            for (int n = number; n <= lastNumber && n <= document.LineCount; n++) Invalidate(n);
            if (number <= Math.Max(frontMatterEnd, 200)) frontMatterValid = false;
            DocumentLine edited = document.GetLineByNumber(number);
            List<DocumentLine> unusedPath = null;
            InvalidateMathLookback(document, edited, null, this, ref unusedPath);
            if (sawHtmlTableOpener) {
                if (opener != null && (opener.IsDeleted || opener.LineNumber > document.LineCount || !Object.ReferenceEquals(document.GetLineByNumber(opener.LineNumber), opener)))
                    opener = null;
                if (opener == null) {
                    bool tag = IsHtmlTableTagRange(document, number, lastNumber, 32);
                    if (!tag && !known) tag = true;
                    // A comment delimiter typed or removed can hide or reveal the </table> an
                    // opener above is waiting for (same rule as the live HtmlTableInvalidate).
                    if (!tag && CommentDelimitersChanged(document, e)) tag = true;
                    if (tag) opener = FindHtmlTableOpenerAbove(document, edited, lastNumber, null, this);
                }
                if (opener != null) Invalidate(opener.LineNumber);
            }
        }

        public void Dispose() { tracker.Deregister(); }
    }

    // Invalidates display-math openers within MathRender.BlockLines non-blank lines above `edited`
    // (same rule as MathOpenAt) for both live BlockCache (MathInvalidate) and DetachedBlockCache.
    internal static int InvalidateMathLookback(TextDocument document, DocumentLine edited, BlockCache liveBlocks, DetachedBlockCache detachedBlocks, ref List<DocumentLine> dirtyPath) {
        if (!MathRender.Seen || document == null || edited == null) return 0;
        int farthest = 0;
        int walkedPath = 0;
        DocumentLine at = edited.PreviousLine;
        for (int walked = 0; at != null && walked <= MathRender.BlockLines; walked++, at = at.PreviousLine) {
            if (at.Length == 0) break;
            if (dirtyPath != null) dirtyPath.Add(at);
            walkedPath++;
            if (at.Length > 64) continue;
            int p = 0;
            while (p < at.Length && p < 4 && document.GetCharAt(at.Offset + p) == ' ') p++;
            if (p >= at.Length) break;
            char first = document.GetCharAt(at.Offset + p);
            if (first != '$' && first != '`' && first != '~') continue;
            string text = ShortText(document, at);
            char marker; int markerLength;
            if (!MathRender.IsDollarLine(text) && !MathRender.IsMathFence(text, out marker, out markerLength)) continue;
            if (liveBlocks != null) liveBlocks.Invalidate(at.LineNumber);
            if (detachedBlocks != null) detachedBlocks.Invalidate(at.LineNumber);
            farthest = walkedPath;
        }
        return farthest;
    }

    internal static bool IsHtmlTableTagRange(TextDocument document, int firstLine, int lastNumber, int boundaryLineThreshold) {
        if (document == null) return false;
        if (lastNumber - firstLine > boundaryLineThreshold) return true;
        int last = Math.Min(lastNumber, document.LineCount);
        for (int n = Math.Max(1, firstLine); n <= last; n++) {
            DocumentLine line = document.GetLineByNumber(n);
            if (line == null || line.Length < 6 || line.Length > HtmlTableModel.SourceLimit) continue;
            string text = line.Length <= ParseLimit ? ShortText(document, line) : document.GetText(line);
            if (HtmlTableModel.IsTableOpener(text) || HtmlTableModel.ContainsTableClose(text)) return true;
        }
        return false;
    }

    // Whether edit `e` changed the HTML comment delimiters around it (DetachedBlockCache has no pre-edit
    // line text). A delimiter is at most 4 characters, so only one within 3 characters of the edit can
    // appear or vanish: the new text [Offset-3, Offset+inserted+3) is compared with the same 3-character
    // edges around the removed text. O(edit); a removal larger than one HTML table source answers true.
    static bool CommentDelimitersChanged(TextDocument document, DocumentChangeEventArgs e) {
        if (document == null || e == null) return false;
        if (e.RemovalLength > HtmlTableModel.SourceLimit || e.InsertionLength > HtmlTableModel.SourceLimit) return true;
        int offset = Math.Max(0, Math.Min(e.Offset, document.TextLength));
        int insertEnd = Math.Min(document.TextLength, offset + Math.Max(0, e.InsertionLength));
        int left = Math.Max(0, offset - 3);
        int right = Math.Min(document.TextLength, insertEnd + 3);
        string prefix = document.GetText(left, offset - left);
        string inserted = document.GetText(offset, insertEnd - offset);
        string suffix = document.GetText(insertEnd, right - insertEnd);
        string removed = e.RemovalLength > 0 && e.RemovedText != null ? e.RemovedText.Text : string.Empty;
        // Every delimiter holds a '-': with none in the window before or after the edit, nothing changed.
        if (prefix.IndexOf('-') < 0 && inserted.IndexOf('-') < 0 && suffix.IndexOf('-') < 0 && removed.IndexOf('-') < 0) return false;
        return HtmlTableModel.CommentDelimiters(prefix + removed + suffix) != HtmlTableModel.CommentDelimiters(prefix + inserted + suffix);
    }

    // HtmlTableModel.CommentDelimiters summed over lines [firstLine, lastNumber] (both the live
    // HtmlTableInvalidate and DetachedBlockCache compare it with the same lines before the edit).
    internal static int HtmlCommentDelimiters(TextDocument document, int firstLine, int lastNumber) {
        if (document == null) return 0;
        int sum = 0;
        int last = Math.Min(lastNumber, document.LineCount);
        for (int n = Math.Max(1, firstLine); n <= last; n++) {
            DocumentLine line = document.GetLineByNumber(n);
            if (line == null || line.Length < 3 || line.Length > HtmlTableModel.SourceLimit) continue;
            sum += HtmlTableModel.CommentDelimiters(line.Length <= ParseLimit ? ShortText(document, line) : document.GetText(line));
        }
        return sum;
    }

    internal static DocumentLine FindHtmlTableOpenerAbove(TextDocument document, DocumentLine edited, BlockCache liveBlocks, DetachedBlockCache detachedBlocks) {
        return FindHtmlTableOpenerAbove(document, edited, edited != null ? edited.LineNumber : 0, liveBlocks, detachedBlocks);
    }

    // Walks up to HtmlTableModel.BlockLines lines backward above `edited` using the same comment,
    // closer, and open-fence rules for both BlockCache (HtmlTableInvalidate) and DetachedBlockCache.
    // The comment state starts from the edited lines [edited, lastNumber] themselves: a "-->" typed
    // there puts the lines above inside a comment, so a one-line <table>..</table> among them is
    // comment text, not the block boundary the walk stops at (it used to stop there, and the
    // "<table><!--" opener above that the "-->" now completes was never re-read).
    internal static DocumentLine FindHtmlTableOpenerAbove(TextDocument document, DocumentLine edited, int lastNumber, BlockCache liveBlocks, DetachedBlockCache detachedBlocks) {
        if (document == null || edited == null) return null;
        DocumentLine at = edited.PreviousLine;
        bool inComment = false;
        int seedLast = Math.Min(Math.Min(lastNumber, document.LineCount), edited.LineNumber + HtmlTableModel.BlockLines);
        for (int n = seedLast; n >= edited.LineNumber; n--) {
            DocumentLine seedLine = document.GetLineByNumber(n);
            if (seedLine.Length < 3 || seedLine.Length > HtmlTableModel.SourceLimit) continue;
            inComment = HtmlTableModel.BackwardCommentState(seedLine.Length <= ParseLimit ? ShortText(document, seedLine) : document.GetText(seedLine), inComment);
        }
        for (int walked = 0; at != null && walked <= HtmlTableModel.BlockLines; walked++, at = at.PreviousLine) {
            HtmlTableRender.DiagInvalidateWalks++;
            if (at.Length < 3 || at.Length > HtmlTableModel.SourceLimit) continue;
            string text = at.Length <= ParseLimit ? ShortText(document, at) : document.GetText(at);
            bool startInComment = HtmlTableModel.BackwardCommentState(text, inComment);
            inComment = startInComment;
            bool lineKnown = liveBlocks != null ? liveBlocks.IsKnown(at.LineNumber) : (detachedBlocks != null && detachedBlocks.IsKnown(at.LineNumber));
            if (lineKnown) {
                BlockState afterAt = liveBlocks != null ? liveBlocks.After(at.LineNumber) : detachedBlocks.After(at.LineNumber);
                if (afterAt.HtmlTable > 0) {
                    BlockState beforeAt = liveBlocks != null ? liveBlocks.Before(at.LineNumber) : detachedBlocks.Before(at.LineNumber);
                    DocumentLine start = beforeAt.HtmlTableStart;
                    if (start != null && !start.IsDeleted && start.LineNumber <= document.LineCount && Object.ReferenceEquals(document.GetLineByNumber(start.LineNumber), start))
                        return start;
                }
                // A one-line table ends the walk unless the line starts inside a comment that an
                // edited line below closes: then its tags are comment text for any opener above.
                if (afterAt.HtmlTableOne && !startInComment) break;
            }
            if (HtmlTableModel.ContainsTableClose(text, startInComment)) {
                if (!lineKnown) break;
                BlockState beforeAt = liveBlocks != null ? liveBlocks.Before(at.LineNumber) : detachedBlocks.Before(at.LineNumber);
                BlockState afterAt = liveBlocks != null ? liveBlocks.After(at.LineNumber) : detachedBlocks.After(at.LineNumber);
                if (afterAt.HtmlTableOne || (beforeAt.HtmlTable > 0 && afterAt.HtmlTable == 0)) break;
            }
            if (!startInComment) {
                bool inFence = lineKnown && (liveBlocks != null ? liveBlocks.Before(at.LineNumber).Fence != 0 : detachedBlocks.Before(at.LineNumber).Fence != 0);
                if (!inFence && HtmlTableModel.IsTableOpener(text)) return at;
            }
        }
        return null;
    }

    static DetachedBlockCache DetachedBlocks(TextDocument document) {
        if (document == null) return null;
        return detachedCaches.GetValue(document, delegate(TextDocument doc) { return new DetachedBlockCache(doc); });
    }

    static int EffectiveFrontMatterEnd(TextDocument document) {
        if (document == null) return 0;
        int cached;
        if (AttachedBlocks(document, out cached) != null && cached >= 0) return cached;
        DetachedBlockCache detached = DetachedBlocks(document);
        if (detached != null) return detached.EnsureFrontMatter();
        return Math.Min(FrontMatterEnd(document), document.LineCount);
    }

    // One block-state transition shared by BlockCache.Scan and every offline block/paste walk.
    internal static BlockState Step(TextDocument document, DocumentLine line, BlockState before) {
        if (document == null || line == null) return before;
        int frontMatter = EffectiveFrontMatterEnd(document);
        bool sawHtmlTable;
        string lineText;
        return StepBlock(document, line, before, frontMatter, out sawHtmlTable, out lineText);
    }

    static BlockState StepBlock(TextDocument document, DocumentLine line, BlockState before, int frontMatter, out bool sawHtmlTable, out string lineText) {
        if (document == null || line == null) { sawHtmlTable = false; lineText = null; return before; }
        return StepBlockCore(new DocumentLineSource(document, line), before, frontMatter, false, out sawHtmlTable, out lineText);
    }

    // One container-only transition (FrontMatter, Math, Fence, HtmlTable, HtmlDepth/HtmlPre) sharing StepBlockCore
    // with containersOnly = true so non-container lines allocate zero strings.
    internal static BlockState StepContainer(TextDocument document, DocumentLine line, BlockState before) {
        if (document == null || line == null) return before;
        int frontMatter = EffectiveFrontMatterEnd(document);
        bool sawHtmlTable;
        string unusedText;
        return StepBlockCore(new DocumentLineSource(document, line), before, frontMatter, true, out sawHtmlTable, out unusedText);
    }

    static BlockState StepBlockCore<TSource>(TSource source, BlockState before, int frontMatter, bool containersOnly, out bool sawHtmlTable, out string lineText)
        where TSource : struct, IBlockLineSource {
        sawHtmlTable = false;
        lineText = null;
        int lineNumber = source.LineNumber(0);
        // Front matter is not Markdown: no fence, list, quote, setext or table state may leak
        // out of it into the body below (a "```" in a YAML value would otherwise turn the rest
        // of the document into code).
        if (frontMatter > 0 && lineNumber <= frontMatter) return new BlockState();
        // Inside a display-math block every line is formula source up to the closer.
        if (before.Math > 0) return HtmlCarry(before, before.Math == 1 ? new BlockState() : new BlockState { Math = before.Math - 1, MathStart = before.MathStart });
        // Inside a multiline <table>...</table> block, suppress fences/pipes/setext/<pre> leakage.
        if (before.HtmlTable > 0) return HtmlCarry(before, before.HtmlTable == 1 ? new BlockState() : new BlockState { HtmlTable = before.HtmlTable - 1, HtmlTableStart = before.HtmlTableStart });
        char openFence = before.Fence;
        int openLength = before.FenceLength;
        bool isFenceLine;
        if (openFence != '\0') {
            StepFenceAt(source, 0, ref openFence, ref openLength, out isFenceLine);
            return isFenceLine ? HtmlCarry(before, new BlockState()) : before;
        }
        DocumentLine docLine = source.DocumentLineAt(0);
        bool inHtmlPre = HtmlHas(before, HtmlPre);
        int lineLength = source.LineLength(0);
        if (containersOnly) {
            // Fast char-only gate so container walks allocate zero strings on ordinary/table/prose lines.
            int spaces = 0;
            int scanCap = Math.Min(lineLength, ParseLimit);
            int lead = 0;
            while (lead < scanCap) {
                char ch = source.CharAt(0, lead);
                if (ch == ' ') { spaces++; lead++; }
                else if (ch == '\t') { spaces = 4; lead++; }
                else break;
            }
            char firstChar = lead < scanCap ? source.CharAt(0, lead) : '\0';
            bool maybeMathOrFence = !inHtmlPre && spaces <= 3 && (firstChar == '$' || firstChar == '`' || firstChar == '~');
            bool maybeHtml = firstChar == '<' && lineLength <= ParseLimit;
            if (!maybeMathOrFence && !maybeHtml) {
                if (before.HtmlDepth > 0 && before.HtmlSince > 0 && lineNumber - before.HtmlSince > HtmlLineLimit)
                    return new BlockState();
                return HtmlCarry(before, new BlockState());
            }
        }
        int math = MathOpenAt(source, before);
        if (math > 0 && (!containersOnly || !PreviousLineEndsInQuote(source.DocumentAt(), docLine, frontMatter)))
            return HtmlCarry(before, new BlockState { Math = math, MathStart = docLine });
        if (!inHtmlPre && StepFenceAt(source, 0, ref openFence, ref openLength, out isFenceLine))
            return HtmlCarry(before, new BlockState { Fence = openFence, FenceLength = openLength, FenceStart = docLine });
        int htmlTable = HtmlTableOpenAt(source, before, out sawHtmlTable);
        if (htmlTable >= 0 && (!containersOnly || !PreviousLineEndsInQuote(source.DocumentAt(), docLine, frontMatter))) {
            return HtmlCarry(before, htmlTable == 0
                ? new BlockState { HtmlTableOne = true }
                : new BlockState { HtmlTable = htmlTable, HtmlTableStart = docLine });
        }
        string text = source.ShortText(0);
        lineText = text;
        // Block HTML state: carried through code and math lines above, read from the text here.
        int htmlDepth = before.HtmlDepth, htmlSince = before.HtmlSince;
        long htmlKinds = before.HtmlKinds, htmlNumbers = before.HtmlNumbers;
        HtmlScanLine(text, lineNumber, ref htmlDepth, ref htmlKinds, ref htmlNumbers, ref htmlSince);
        // Inside an unclosed <pre> block or containersOnly mode, only HTML container state advances here.
        if (inHtmlPre || containersOnly)
            return new BlockState { HtmlDepth = htmlDepth, HtmlKinds = htmlKinds, HtmlNumbers = htmlNumbers, HtmlSince = htmlSince };
        bool table = IsTableRowStateAt(source, text, before.Table);
        int quoteBody;
        int quote = QuoteMarkers(text, out quoteBody);
        bool blank = (before.Quote <= 0 && BlankLine(text)) ||
            (quote > 0 && quote == before.Quote && BlankLine(text, quoteBody));
        int tableColumns = 0;
        if (table) {
            if (before.Table) tableColumns = before.TableColumns;
            else for (int p = 0; p < text.Length && (text[p] == ' ' || text[p] == '\t'); p++) tableColumns += text[p] == '\t' ? 4 : 1;
        }
        ListState list = table ? before.ListGap ? null : before.List
            : blank ? before.List : NextList(text, ListScanStart(text), docLine, before.List);
        if (list == null && !table && !blank && before.List != null && (before.Quote <= 0 || quote > 0))
            list = ContinuationList(text, ListScanStart(text), before.List, before.Setext && quote == 0 && SetextUnderlineLevel(text) > 0);
        int itemQuote = 0, itemAlertLevel = 0;
        AlertKind itemAlert = AlertKind.None;
        if (list == null && !table && !blank && quote > 0 && before.Quote <= 0) {
            list = QuoteContinuationList(text, before.List);
            if (list != null) {
                bool join = Object.ReferenceEquals(list, before.List);
                int above = join ? before.ItemQuote : 0;
                itemQuote = quote;
                int itemEnd, itemTitle; string itemWord;
                if (quote > above) itemAlert = MarkdownPlainText.AlertMarker(text, quoteBody, out itemEnd, out itemTitle, out itemWord);
                if (itemAlert != AlertKind.None) itemAlertLevel = quote;
                else if (join && before.ItemAlert != AlertKind.None && quote >= before.ItemAlertLevel) { itemAlert = before.ItemAlert; itemAlertLevel = before.ItemAlertLevel; }
                quote = 0;
            }
        }
        if (itemQuote == 0 && quote == 0 && !table && !blank && list != null) {
            ListPrefix itemPrefix;
            if (ReadList(text, 0, out itemPrefix)) {
                int at = itemPrefix.Body, levels = 0;
                while (at < text.Length && text[at] == '>' && levels < 6) {
                    at++; levels++;
                    if (at < text.Length && (text[at] == ' ' || text[at] == '\t')) at++;
                }
                if (levels > 0) {
                    itemQuote = levels;
                    int itemEnd, itemTitle; string itemWord;
                    itemAlert = MarkdownPlainText.AlertMarker(text, at, out itemEnd, out itemTitle, out itemWord);
                    if (itemAlert != AlertKind.None) itemAlertLevel = levels;
                }
            }
        }
        bool listGap = blank && list != null;
        bool quoteParagraph = false, lazy = false;
        if (quote > 0) quoteParagraph = QuoteBodyParagraph(text, quoteBody);
        else if (!table && LazyQuoteLineAt(text, before, source)) {
            quote = before.Quote;
            quoteParagraph = true;
            lazy = true;
        }
        AlertKind alert = AlertKind.None;
        int alertLevel = 0;
        if (quote > 0) {
            int alertEnd, alertTitle; string alertWord;
            if (!lazy && !table && quote > before.Quote) alert = MarkdownPlainText.AlertMarker(text, quoteBody, out alertEnd, out alertTitle, out alertWord);
            if (alert != AlertKind.None) alertLevel = quote;
            else if (before.Alert != AlertKind.None && quote >= before.AlertLevel) { alert = before.Alert; alertLevel = before.AlertLevel; }
        }
        return new BlockState {
            Table = table,
            TableStart = table ? before.Table ? before.TableStart : docLine : null,
            TableColumns = tableColumns,
            List = list,
            ListGap = listGap,
            Setext = !table && lineLength <= ParseLimit && SetextText(text, before.Setext),
            Quote = quote,
            QuoteParagraph = quoteParagraph,
            Alert = alert,
            AlertLevel = alertLevel,
            ItemQuote = itemQuote,
            ItemAlert = itemAlert,
            ItemAlertLevel = itemAlertLevel,
            HtmlDepth = htmlDepth,
            HtmlKinds = htmlKinds,
            HtmlNumbers = htmlNumbers,
            HtmlSince = htmlSince
        };
    }

    static bool TrySingleLineCodeBlock(string text, out InlineHtml.Tag open) {
        if (InlineHtml.SingleLineBlock(text, out open) && open.Name == "pre") return true;
        open = null;
        return false;
    }

    // Classifies one line under the renderer's block rules (ParseLine 13190..13570) using the
    // surrounding (before, after) states from StepBlock / BlockCache.
    internal static LineBlockKind ClassifyLineBlock(TextDocument document, DocumentLine line, ref string text, int frontMatter, BlockState before, BlockState after) {
        if (document == null || line == null) return LineBlockKind.None;
        bool oneLineMath;
        return ClassifyLineBlockCore(new DocumentLineSource(document, line), ref text, frontMatter, before, after, out oneLineMath);
    }

    static LineBlockKind ClassifyLineBlockCore<TSource>(TSource source, ref string text, int frontMatter, BlockState before, BlockState after, out bool oneLineMath)
        where TSource : struct, IBlockLineSource {
        oneLineMath = false;
        int lineNumber = source.LineNumber(0);
        int lineLength = source.LineLength(0);
        if (frontMatter > 0 && lineNumber <= frontMatter) return LineBlockKind.Code;
        if (before.Math > 0 || after.Math > 0) return LineBlockKind.NonInline;
        if (before.Fence != '\0' || after.Fence != '\0') return LineBlockKind.Code;
        if (lineLength > ParseLimit) return LineBlockKind.NonInline;
        if (text == null) text = source.ShortText(0);
        string mathOne;
        if (TryOneLineMath(before, lineLength, text, out mathOne)) {
            oneLineMath = true;
            return LineBlockKind.NonInline;
        }
        if (before.HtmlTable > 0 || after.HtmlTable > 0 || after.HtmlTableOne) return LineBlockKind.NonInline;
        int blockTagStart;
        InlineHtml.Tag blockTag = InlineHtml.BlockTagLine(text, out blockTagStart);
        bool htmlPreClose = blockTag != null && blockTag.Name == "pre" && blockTag.Closing;
        if (HtmlHas(before, HtmlPre) && !htmlPreClose) return LineBlockKind.Code;
        if (blockTag != null) return LineBlockKind.NonInline;
        InlineHtml.Tag singlePre;
        if (TrySingleLineCodeBlock(text, out singlePre)) return LineBlockKind.Code;
        return LineBlockKind.None;
    }

    static LineBlockInfo BuildLineBlockInfo<TSource>(TSource source, ref string lineText, int frontMatter, BlockState before, BlockState after)
        where TSource : struct, IBlockLineSource {
        LineBlockInfo info = new LineBlockInfo();
        int lineNumber = source.LineNumber(0);
        info.StateKnown = true;
        info.Before = before;
        info.After = after;
        info.InFrontMatter = frontMatter > 0 && lineNumber <= frontMatter;
        info.InTable = after.Table;
        if (info.InTable) {
            info.Table = TableExtentStatus.Unknown;
            info.TableFirstLine = after.TableStart != null ? after.TableStart.LineNumber : 0;
        } else {
            info.Table = TableExtentStatus.None;
        }
        bool oneLineMath;
        info.Kind = ClassifyLineBlockCore(source, ref lineText, frontMatter, before, after, out oneLineMath);
        info.InMath = before.Math > 0 || after.Math > 0 || oneLineMath;
        info.InHtmlTable = before.HtmlTable > 0 || after.HtmlTable > 0 || after.HtmlTableOne;
        bool openBefore = before.Fence != '\0';
        bool openAfter = after.Fence != '\0';
        info.InFence = openBefore || openAfter;
        info.IsFenceOpener = !openBefore && openAfter;
        info.IsFenceCloser = openBefore && !openAfter;
        info.IsFenceLine = info.IsFenceOpener || info.IsFenceCloser;
        info.InHtmlPre = info.Kind == LineBlockKind.Code && !info.InFrontMatter && !info.InFence;
        if (!info.InFence) {
            info.Fence = FenceStatus.None;
            return info;
        }
        info.FenceChar = openBefore ? before.Fence : after.Fence;
        info.FenceLength = openBefore ? before.FenceLength : after.FenceLength;
        info.FenceOpener = openBefore ? before.FenceStart : after.FenceStart;
        if (info.IsFenceCloser) {
            info.FenceCloser = source.DocumentLineAt(0);
            info.Fence = FenceStatus.Closed;
        } else {
            info.Fence = FenceStatus.Unknown;
        }
        return info;
    }

    // Single inline tokenizer shared by ParseInline (info != null), CollectLineCodeSpans (codeRanges != null),
    // ImageSpans (images != null), and IsInCodeSpan (queryIndex >= 0). Typing-path callers pass
    // codeRanges = null and images = null so no extra collections are allocated on keystrokes.
    // Returns true only when queryIndex >= 0 lands inside a backtick span.
    static bool ParseInlineCore(LineInfo info, string text, int start, bool table, Session session, List<int> codeRanges, int lineOffset, bool includeMarkers, bool includeHtmlCode, int queryIndex) {
        return ParseInlineCore(info, text, start, table, session, codeRanges, lineOffset, includeMarkers, includeHtmlCode, queryIndex, null);
    }

    static bool ParseInlineCore(LineInfo info, string text, int start, bool table, Session session, List<int> codeRanges, int lineOffset, bool includeMarkers, bool includeHtmlCode, int queryIndex, List<InlineImageSpan> images) {
        if (string.IsNullOrEmpty(text)) return false;
        int budget = text.Length * 4;
        Dictionary<int, InlineHtml.Tag> html = (info != null || text.IndexOf('<') >= 0) ? InlineHtml.Parse(text) : null;
        int[] nextPipe = null;
        if (table) {
            nextPipe = new int[text.Length + 1];
            nextPipe[text.Length] = text.Length;
            bool[] isPipe = new bool[text.Length];
            for (int p = 0; p < text.Length; p++) {
                if (text[p] == '\\') { p++; continue; }
                if (text[p] == '|') isPipe[p] = true;
            }
            for (int p = text.Length - 1; p >= 0; p--)
                nextPipe[p] = isPipe[p] ? p : nextPipe[p + 1];
        }
        int[] opens = info != null ? new int[] { -1, -1, -1, -1, -1, -1 } : null;
        string[] tokens = info != null ? new string[] { "**", "__", "*", "_", "~~", "==" } : null;
        Style[] styles = info != null ? new Style[] { Style.Bold, Style.Bold, Style.Italic, Style.Italic, Style.Strike, Style.Highlight } : null;
        int linkResume = -1, linkSkip = -1;
        int[] linkOpens = null;
        for (int i = start; i < text.Length && (info == null || info.Styles.Count < MaxSpans) && budget > 0; ) {
            if (linkResume >= 0 && i >= linkResume) {
                if (linkOpens != null && opens != null) { Array.Copy(linkOpens, opens, opens.Length); linkOpens = null; }
                i = linkSkip; linkResume = -1; linkSkip = -1;
                continue;
            }
            if (queryIndex >= 0 && linkResume < 0 && i > queryIndex) return false;
            budget--;
            char c = text[i];
            if (c == '\\') {
                if (info != null) {
                    if (i + 1 >= text.Length) info.Hide(i, 1);
                    else if (text[i + 1] < 128 && char.IsPunctuation(text[i + 1]) || "$+<=>^`|~".IndexOf(text[i + 1]) >= 0) info.Hide(i, 1);
                }
                i += Math.Min(2, text.Length - i);
                continue;
            }
            if (info != null && c == '&') {
                int semicolon = text.IndexOf(';', i + 1, Math.Min(10, text.Length - i - 1));
                string decoded = semicolon > i + 1 ? DecodeEntity(text.Substring(i, semicolon + 1 - i)) : null;
                if (decoded != null) {
                    info.Replacements.Add(new Replacement { Start = i, Length = semicolon + 1 - i, Kind = ReplacementKind.Glyph, Label = decoded });
                    i = semicolon + 1;
                    continue;
                }
            }
            if (c == '`') {
                int limit = linkResume >= 0 ? linkResume : text.Length;
                if (table) limit = Math.Min(limit, nextPipe[i]);
                int run, close;
                if (MatchCodeSpan(text, i, limit, ref budget, out run, out close)) {
                    if (queryIndex >= 0 && i + run <= queryIndex && queryIndex < close) return true;
                    if (codeRanges != null) {
                        codeRanges.Add(lineOffset + (includeMarkers ? i : i + run));
                        codeRanges.Add(lineOffset + (includeMarkers ? close + run : close));
                    }
                    if (info != null) {
                        info.Hide(i, run);
                        info.Hide(close, run);
                        if (close - i - run >= 2 && text[i + run] == ' ' && text[close - 1] == ' ' && !OnlySpaces(text, i + run, close)) {
                            info.Hide(i + run, 1);
                            info.Hide(close - 1, 1);
                        }
                        if (info.Table) {
                            int contentStart = i + run;
                            for (int p = contentStart; p < close; p++) {
                                if (text[p] == '|' && p > contentStart && text[p - 1] == '\\') {
                                    int bs = 0;
                                    for (int q = p - 1; q >= contentStart && text[q] == '\\'; q--) bs++;
                                    if ((bs & 1) == 1) info.Hide(p - 1, 1);
                                }
                            }
                        }
                        info.AddStyle(i + run, close - i - run, Style.Code, null);
                    }
                    i = close + run;
                    continue;
                }
                i += run;
                continue;
            }
            if (c == '$') {
                if (i + 1 < text.Length && text[i + 1] == '$') { i += 2; continue; }
                int mathClose = MathRender.InlineEnd(text, i, ref budget);
                if (mathClose > i + 1 && table && nextPipe[i + 1] < mathClose) mathClose = -1;
                if (mathClose > i + 1 && !(linkResume >= 0 && mathClose >= linkResume)) {
                    if (info != null) {
                        string mathSource = text.Substring(i + 1, mathClose - i - 1);
                        if (info.Table && mathSource.IndexOf("\\|", StringComparison.Ordinal) >= 0) mathSource = mathSource.Replace("\\|", "|");
                        info.Replacements.Add(new Replacement { Start = i, Length = mathClose + 1 - i, Kind = ReplacementKind.Math, Source = mathSource });
                        info.MathInline = true;
                        MathRender.Seen = true;
                    }
                    i = mathClose + 1;
                    continue;
                }
                i++;
                continue;
            }
            if (c == '!' && Matches(text, i, "![")) {
                int labelEnd = Find(text, "]", i + 2, ref budget);
                int middle = labelEnd >= 0 && Matches(text, labelEnd, "](") ? labelEnd : -1;
                int close = middle < 0 ? -1 : ImageEnd(text, middle + 2, ref budget);
                if (close >= 0 && !(table && nextPipe[i + 2] < close)) {
                    if (images != null) {
                        int destOffset, destLength;
                        bool angle;
                        ImageDestinationSpan(text, middle + 2, close, out destOffset, out destLength, out angle);
                        if (destLength > 0) {
                            string src = ImageSource(text.Substring(middle + 2, close - middle - 2));
                            if (table) src = UnescapeTablePipes(src);
                            images.Add(new InlineImageSpan {
                                Offset = lineOffset + destOffset,
                                Length = destLength,
                                Angle = angle,
                                Source = src
                            });
                        }
                    }
                    if (info != null) {
                        string alt = text.Substring(i + 2, middle - i - 2);
                        string src = ImageSource(text.Substring(middle + 2, close - middle - 2));
                        if (info.Table) { alt = UnescapeTablePipes(alt); src = UnescapeTablePipes(src); }
                        info.Replacements.Add(new Replacement {
                            Start = i, Length = close + 1 - i, Kind = ReplacementKind.Image,
                            Label = alt, Source = src
                        });
                    }
                    i = close + 1;
                    continue;
                }
            }
            if (c == '[' && i + 2 < text.Length && text[i + 1] == '^' && linkResume < 0) {
                int note = Find(text, "]", i + 2, ref budget);
                if (note > i + 2 && (note + 1 >= text.Length || text[note + 1] != ':') && !(table && nextPipe[i + 2] < note)) {
                    if (info != null) {
                        info.Hide(i, 2);
                        info.Hide(note, 1);
                        info.AddStyle(i + 2, note - i - 2, Style.Link | Style.Superscript | Style.HtmlSup, null);
                        if (info.Links == null) info.Links = new List<LinkPart>();
                        info.Links.Add(new LinkPart { Start = i, Length = note + 1 - i, Url = "#^" + text.Substring(i + 2, note - i - 2) });
                    }
                    i = note + 1;
                    continue;
                }
            }
            if (c == '[' && (i == 0 || text[i - 1] != '!') && linkResume < 0) {
                int labelEnd = LinkLabelEnd(text, i, ref budget);
                if (labelEnd > i + 1 && labelEnd + 1 < text.Length && text[labelEnd + 1] == '[') {
                    int idEnd = Find(text, "]", labelEnd + 2, ref budget);
                    if (idEnd >= 0 && !(table && nextPipe[i + 1] < idEnd)) {
                        if (info != null) {
                            info.Hide(i, 1);
                            info.Hide(labelEnd, idEnd + 1 - labelEnd);
                            info.AddStyle(i + 1, labelEnd - i - 1, Style.Link, null);
                            string id = text.Substring(labelEnd + 2, idEnd - labelEnd - 2).Trim();
                            if (id.Length == 0) id = text.Substring(i + 1, labelEnd - i - 1);
                            if (info.Table) id = UnescapeTablePipes(id);
                            if (info.Links == null) info.Links = new List<LinkPart>();
                            info.Links.Add(new LinkPart { Start = i, Length = idEnd + 1 - i, Url = "ref:" + id });
                            linkOpens = (int[])opens.Clone();
                        }
                        linkResume = labelEnd; linkSkip = idEnd + 1;
                        i++;
                        continue;
                    }
                }
                int middle = labelEnd > i + 1 && Matches(text, labelEnd, "](") ? labelEnd : -1;
                int close = middle < 0 ? -1 : ImageEnd(text, middle + 2, ref budget);
                if (close >= 0 && !(table && nextPipe[i + 1] < close)) {
                    if (info != null) {
                        info.Hide(i, 1);
                        info.Hide(middle, close + 1 - middle);
                        info.AddStyle(i + 1, middle - i - 1, Style.Link, null);
                        if (info.Links == null) info.Links = new List<LinkPart>();
                        string url = ImageSource(text.Substring(middle + 2, close - middle - 2));
                        if (info.Table) url = UnescapeTablePipes(url);
                        info.Links.Add(new LinkPart { Start = i, Length = close + 1 - i, Url = url });
                        linkOpens = (int[])opens.Clone();
                    }
                    linkResume = middle; linkSkip = close + 1;
                    i++;
                    continue;
                }
                if (labelEnd > i + 1 &&
                    (labelEnd + 1 >= text.Length || text[labelEnd + 1] != '(' && text[labelEnd + 1] != '[')) {
                    if (session != null && !(table && nextPipe[i + 1] < labelEnd)) {
                        string shortcut = ReferenceLabel(text.Substring(i + 1, labelEnd - i - 1));
                        if (table) shortcut = UnescapeTablePipes(shortcut);
                        if (shortcut.Length > 0 && session.ReferenceLabelDefined(shortcut)) {
                            if (info != null) {
                                info.Hide(i, 1);
                                info.Hide(labelEnd, 1);
                                info.AddStyle(i + 1, labelEnd - i - 1, Style.Link, null);
                                if (info.Links == null) info.Links = new List<LinkPart>();
                                info.Links.Add(new LinkPart { Start = i, Length = labelEnd + 1 - i, Url = "ref:" + shortcut });
                                linkOpens = (int[])opens.Clone();
                            }
                            linkResume = labelEnd; linkSkip = labelEnd + 1;
                            i++;
                            continue;
                        }
                    }
                }
            }
            if (c == '<') {
                InlineHtml.Tag tag;
                if (html != null && html.TryGetValue(i, out tag) && (linkResume < 0 || tag.CloseEnd <= linkResume) && !(table && nextPipe[i] < tag.CloseEnd)) {
                    if (tag.Name == "span" || tag.Name == "font") {
                        if (info != null) {
                            string rawTag = text.Substring(i, tag.End - i);
                            Brush color = SpanColor(rawTag); double em;
                            double size = SpanSize(rawTag, out em);
                            if (tag.Name == "font" || color != null || size > 0 || em > 0) {
                                info.Hide(i, tag.End - i); info.Hide(tag.CloseStart, tag.CloseEnd - tag.CloseStart);
                                info.AddStyle(tag.End, tag.CloseStart - tag.End, Style.None, color, size, em);
                                i = tag.End; continue;
                            }
                        } else {
                            i = tag.End; continue;
                        }
                    } else if (tag.Name == "img" || tag.Name == "picture") {
                        InlineHtml.Tag image = tag.Name == "img" ? tag : InlineHtml.PictureImage(html, tag);
                        if (image != null) {
                            if (info != null) {
                                string src = InlineHtml.Attribute(text, image, "src");
                                string alt = InlineHtml.Attribute(text, image, "alt");
                                if (info.Table) { src = UnescapeTablePipes(src); alt = UnescapeTablePipes(alt); }
                                info.Replacements.Add(new Replacement {
                                    Start = i, Length = tag.CloseEnd - i, Kind = ReplacementKind.Image,
                                    Source = src, Label = alt,
                                    ImageWidth = InlineHtml.Dimension(text, image, "width"), ImageHeight = InlineHtml.Dimension(text, image, "height")
                                });
                            }
                            i = tag.CloseEnd; continue;
                        }
                    } else if (tag.Name == "br" || tag.Name == "wbr") {
                        if (info != null) {
                            info.Replacements.Add(new Replacement {
                                Start = i, Length = tag.End - i,
                                Kind = tag.Name == "br" ? ReplacementKind.LineBreak : ReplacementKind.Glyph, Label = "​"
                            });
                        }
                        i = tag.End; continue;
                    } else {
                        if (info != null) {
                            if (tag.Name == "q") {
                                info.Replacements.Add(new Replacement { Start = i, Length = tag.End - i, Kind = ReplacementKind.Glyph, Label = "“" });
                                info.Replacements.Add(new Replacement { Start = tag.CloseStart, Length = tag.CloseEnd - tag.CloseStart, Kind = ReplacementKind.Glyph, Label = "”" });
                            } else if (tag.Name == "kbd") {
                                info.HidePad(i, tag.End - i, KeyboardPadEm);
                                info.HidePad(tag.CloseStart, tag.CloseEnd - tag.CloseStart, KeyboardPadEm);
                            } else {
                                info.Hide(i, tag.End - i); info.Hide(tag.CloseStart, tag.CloseEnd - tag.CloseStart);
                            }
                            Style style = HtmlStyle(tag.Name);
                            info.AddStyle(tag.End, tag.CloseStart - tag.End, style, null);
                            if (tag.Name == "a") {
                                string href = InlineHtml.Attribute(text, tag, "href");
                                if (info.Table) href = UnescapeTablePipes(href);
                                if (!string.IsNullOrEmpty(href)) {
                                    if (info.Links == null) info.Links = new List<LinkPart>();
                                    info.Links.Add(new LinkPart { Start = i, Length = tag.CloseEnd - i, Url = href });
                                }
                            }
                            if (tag.Name == "abbr" || tag.Name == "dfn" || tag.Name == "time") {
                                string hint = InlineHtml.Attribute(text, tag, tag.Name == "time" ? "datetime" : "title");
                                if (info.Table) hint = UnescapeTablePipes(hint);
                                if (!string.IsNullOrEmpty(hint)) {
                                    if (info.Hints == null) info.Hints = new List<HintPart>();
                                    info.Hints.Add(new HintPart { Start = tag.End, Length = tag.CloseStart - tag.End, Text = hint });
                                }
                            }
                        }
                        if (InlineHtml.Code(tag.Name)) {
                            if (codeRanges != null && includeHtmlCode) {
                                codeRanges.Add(lineOffset + (includeMarkers ? i : tag.End));
                                codeRanges.Add(lineOffset + (includeMarkers ? tag.CloseEnd : tag.CloseStart));
                            }
                            if (info != null && info.Table) {
                                int contentStart = tag.End;
                                for (int p = contentStart; p < tag.CloseStart; p++) {
                                    if (text[p] == '|' && p > contentStart && text[p - 1] == '\\') {
                                        int bs = 0;
                                        for (int q = p - 1; q >= contentStart && text[q] == '\\'; q--) bs++;
                                        if ((bs & 1) == 1) info.Hide(p - 1, 1);
                                    }
                                }
                            }
                            i = tag.CloseEnd;
                        } else {
                            i = tag.End;
                        }
                        continue;
                    }
                }
                InlineHtml.Tag literal = InlineHtml.Read(text, i);
                if (literal != null && !(table && nextPipe[i] < literal.End)) { i = literal.End; continue; }
                int lineBreak = LineBreakEnd(text, i);
                if (lineBreak > i) {
                    if (info != null) info.Replacements.Add(new Replacement { Start = i, Length = lineBreak - i, Kind = ReplacementKind.LineBreak });
                    i = lineBreak;
                    continue;
                }
                if (Matches(text, i, "<!--")) {
                    int comment = Find(text, "-->", i + 4, ref budget);
                    if (comment >= 0 && !(table && nextPipe[i + 4] < comment)) {
                        if (info != null) info.Hide(i, comment + 3 - i);
                        i = comment + 3;
                        continue;
                    }
                }
                int autolink = AutolinkEnd(text, i);
                if (autolink > i && !(table && nextPipe[i + 1] < autolink - 1)) {
                    if (info != null) {
                        string address = text.Substring(i + 1, autolink - i - 2);
                        if (info.Table) address = UnescapeTablePipes(address);
                        if (address.IndexOf(':') < 0) address = "mailto:" + address;
                        info.Hide(i, 1);
                        info.Hide(autolink - 1, 1);
                        info.AddStyle(i + 1, autolink - i - 2, Style.Link, null);
                        if (info.Links == null) info.Links = new List<LinkPart>();
                        info.Links.Add(new LinkPart { Start = i, Length = autolink - i, Url = address });
                    }
                    i = autolink;
                    continue;
                }
            }
            if (info == null) {
                i++;
                continue;
            }
            if (c == ':') {
                int emojiEnd;
                if (MarkdownPlainText.EmojiAt(text, i, out emojiEnd)) {
                    info.Replacements.Add(new Replacement {
                        Start = i, Length = emojiEnd - i, Kind = ReplacementKind.Glyph,
                        Label = EmojiShortcodes.Lookup(text.Substring(i + 1, emojiEnd - i - 2)), Emoji = true
                    });
                    i = emojiEnd;
                    continue;
                }
            }
            if (info.Table && c == '|') {
                for (int t = 0; t < opens.Length; t++) opens[t] = -1;
                i++;
                continue;
            }
            int kind = -1;
            for (int t = 0; t < tokens.Length; t++) if (Matches(text, i, tokens[t])) { kind = t; break; }
            if (kind < 0) { i++; continue; }
            int length = tokens[kind].Length;
            if (c == '_' && i > 0 && i + length < text.Length && char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i + length])) { i += length; continue; }
            if (opens[kind] < 0) {
                if (i + length < text.Length && !char.IsWhiteSpace(text[i + length])) opens[kind] = i;
            } else if (i > opens[kind] + length && !char.IsWhiteSpace(text[i - 1])) {
                int open = opens[kind];
                info.Hide(open, length);
                info.Hide(i, length);
                info.AddStyle(open + length, i - open - length, styles[kind], null);
                opens[kind] = -1;
            }
            i += length;
        }
        return false;
    }

    // Extracts [offset, offset + length) and whether wrapped in '<...>' of an inline image
    // destination span inside '(' .. ')' (`regionStart .. regionEnd`), matching ImageSource's rules.
    static void ImageDestinationSpan(string text, int regionStart, int regionEnd, out int offset, out int length, out bool angle) {
        offset = regionStart;
        length = 0;
        angle = false;
        int left = regionStart;
        while (left < regionEnd && char.IsWhiteSpace(text[left])) left++;
        int right = regionEnd;
        while (right > left && char.IsWhiteSpace(text[right - 1])) right--;
        if (left >= right) return;
        if (text[left] == '<') {
            int gt = text.IndexOf('>', left + 1, right - left - 1);
            if (gt > left) {
                offset = left;
                length = gt - left + 1;
                angle = true;
                return;
            }
        }
        int title = -1;
        for (int p = left; p + 1 < right; p++) {
            if (text[p] == ' ' && text[p + 1] == '"') { title = p; break; }
        }
        if (title < 0) {
            for (int p = left; p + 1 < right; p++) {
                if (text[p] == ' ' && text[p + 1] == '\'') { title = p; break; }
            }
        }
        if (title < 0 && right - left > 1 && text[right - 1] == ')') {
            int depth = 0;
            for (int p = right - 1; p >= left; p--) {
                if (text[p] == ')') depth++;
                else if (text[p] == '(') {
                    depth--;
                    if (depth == 0) {
                        if (p > left && (text[p - 1] == ' ' || text[p - 1] == '\t')) title = p;
                        break;
                    }
                }
            }
        }
        if (title >= 0) {
            right = title;
            while (right > left && char.IsWhiteSpace(text[right - 1])) right--;
        }
        offset = left;
        length = Math.Max(0, right - left);
    }

    // All inline image links ![alt](target) outside front matter, code fences, multiline math/HTML
    // tables, <pre> blocks, backtick code spans, and inline HTML <code>/<pre> tags, tokenized by
    // ParseInlineCore on the shared block walk. Cost: O(document) first call, O(lines) reusing cache.
    internal static List<InlineImageSpan> ImageSpans(TextDocument document) {
        var images = new List<InlineImageSpan>();
        if (document == null || document.TextLength == 0) return images;
        Session session = AttachedSession(document);
        int cachedFm;
        BlockCache attached = AttachedBlocks(document, out cachedFm);
        DetachedBlockCache detached = attached == null ? DetachedBlocks(document) : null;
        int frontMatter = attached != null && cachedFm >= 0 ? cachedFm : (detached != null ? detached.EnsureFrontMatter() : EffectiveFrontMatterEnd(document));
        int lineCount = document.LineCount;
        for (int n = frontMatter + 1; n <= lineCount; n++) {
            DocumentLine line = document.GetLineByNumber(n);
            if (line.Length > ParseLimit) continue;
            BlockState before, after;
            if (attached != null) {
                before = attached.Before(n);
                after = attached.After(n);
            } else if (detached != null) {
                if (!detached.TryEnsure(n, int.MaxValue, out before, out after)) break;
            } else {
                break;
            }
            string text = ShortText(document, line);
            if (ClassifyLineBlock(document, line, ref text, frontMatter, before, after) != LineBlockKind.None) continue;
            if (text.IndexOf("![", StringComparison.Ordinal) < 0) continue;
            ParseInlineCore(null, text, 0, after.Table, session, null, line.Offset, false, false, -1, images);
        }
        return images;
    }

    // Emits sorted, non-overlapping code-span / inline-HTML-code offsets relative to `lineOffset` on one line.
    // includeMarkers=true emits [openStart, closeEnd); includeMarkers=false emits content [openEnd, closeStart).
    static void CollectLineCodeSpans(string text, int lineOffset, bool table, bool includeMarkers, bool includeHtmlCode, Session session, List<int> ranges) {
        if (String.IsNullOrEmpty(text)) return;
        if (text.IndexOf('`') < 0 && (!includeHtmlCode || text.IndexOf('<') < 0)) return;
        ParseInlineCore(null, text, 0, table, session, ranges, lineOffset, includeMarkers, includeHtmlCode, -1);
    }

    static void AddMergedRange(List<int> ranges, int start, int end) {
        if (end <= start) return;
        if (ranges.Count >= 2 && ranges[ranges.Count - 1] >= start) {
            if (end > ranges[ranges.Count - 1]) ranges[ranges.Count - 1] = end;
            return;
        }
        ranges.Add(start);
        ranges.Add(end);
    }

    // Sorted, non-overlapping [start, end) pairs of Markdown regions where the renderer skips inline
    // links/images: YAML front matter, fenced code blocks, multiline math/HTML tables, multiline and
    // single-line <pre> blocks, inline code spans and inline HTML code tags (respecting link labels
    // and table cell pipes).
    internal static List<int> CodeRanges(TextDocument document) {
        var ranges = new List<int>();
        if (document == null || document.TextLength == 0) return ranges;
        int lineCount = document.LineCount;
        int cachedFm;
        BlockCache attached = AttachedBlocks(document, out cachedFm);
        DetachedBlockCache detached = attached == null ? DetachedBlocks(document) : null;
        int frontMatter = attached != null && cachedFm >= 0 ? cachedFm : (detached != null ? detached.EnsureFrontMatter() : EffectiveFrontMatterEnd(document));
        int startLine = 1;
        if (frontMatter > 0) {
            DocumentLine fmEnd = document.GetLineByNumber(frontMatter);
            AddMergedRange(ranges, 0, fmEnd.EndOffset);
            startLine = frontMatter + 1;
        }
        for (int n = startLine; n <= lineCount; n++) {
            DocumentLine line = document.GetLineByNumber(n);
            BlockState before, state;
            if (attached != null) {
                before = attached.Before(n);
                state = attached.After(n);
            } else if (detached == null || !detached.TryEnsure(n, int.MaxValue, out before, out state)) {
                break;
            }
            string text = null;
            LineBlockKind blockKind = ClassifyLineBlock(document, line, ref text, frontMatter, before, state);
            if (blockKind != LineBlockKind.None) {
                if (line.Length <= ParseLimit || before.Math > 0 || state.Math > 0 || before.HtmlTable > 0 || state.HtmlTable > 0 || state.HtmlTableOne || before.Fence != '\0' || state.Fence != '\0')
                    AddMergedRange(ranges, line.Offset, line.EndOffset);
                continue;
            }
            if (line.Length > ParseLimit) continue;
            if (text == null) text = ShortText(document, line);
            CollectLineCodeSpans(text, line.Offset, state.Table, true, true, null, ranges);
        }
        return ranges;
    }

    // Returns block state at `line` without resolving fence closers.
    // Cost: O(1) amortized when an attached live session's BlockCache covers `line` (or incremental from the
    // dirty line after an edit); on a detached document, bounded O(min(line, KeystrokeBlockScanLimit)) via StepBlock.
    // If the bound is hit, StateKnown is false and Fence is FenceStatus.Unknown.
    internal static LineBlockInfo BlockAt(TextDocument document, DocumentLine line) {
        return BlockAtCore(document, line, -1, false, false, KeystrokeBlockScanLimit);
    }

    // Returns block state at `line`, optionally resolving fence pairs and table extents up to `maxScanLines` lines.
    // Cost: upward state uses attached BlockCache when available or walks at most `limit` detached lines via StepBlock;
    // when includePair is true, downward closer/table-end scan walks at most `limit` lines (O(1) cached per version on
    // attached BlockCache for tables; zero string allocations on fences). Non-positive maxScanLines clamps to
    // KeystrokeBlockScanLimit. On bound exhaustion, Fence/Table report Unknown explicitly.
    internal static LineBlockInfo BlockAt(TextDocument document, DocumentLine line, bool includePair, int maxScanLines) {
        return BlockAtCore(document, line, -1, includePair, false, maxScanLines);
    }

    // Convenience wrapper resolving the fenced block enclosing or delimited by `line`.
    // Cost: same bounded BlockAt(document, line, true, maxScanLines).
    internal static FenceStatus TryFencePair(TextDocument document, DocumentLine line, int maxScanLines, out DocumentLine opener, out char fenceChar, out int fenceLength, out DocumentLine closer) {
        LineBlockInfo info = BlockAtCore(document, line, -1, true, true, maxScanLines);
        opener = info.FenceOpener;
        fenceChar = info.FenceChar;
        fenceLength = info.FenceLength;
        closer = info.FenceCloser;
        return info.Fence;
    }

    // Resolves container/fence state (FrontMatter, Math, Fence, HtmlTable, HtmlPre) at `line` using StepBlockCore
    // with containersOnly = true (zero per-line string allocations on non-container lines when detached, or O(1) via
    // attached BlockCache). Bound exhaustion returns StateKnown = false and Fence/Table = Unknown.
    internal static LineBlockInfo ContainerBlockAt(TextDocument document, DocumentLine line, int maxScanLines) {
        return BlockAtCore(document, line, -1, false, true, maxScanLines);
    }

    // Called only when MathOpenAt or HtmlTableOpenAt matched; resolves whether the preceding paragraph run ended in a quote.
    static bool PreviousLineEndsInQuote(TextDocument document, DocumentLine openerLine, int frontMatter) {
        if (document == null || openerLine == null || openerLine.PreviousLine == null) return false;
        DocumentLine cur = openerLine.PreviousLine;
        DocumentLine runStart = null;
        int steps = 0;
        while (cur != null && cur.LineNumber > frontMatter && steps < 200) {
            if (cur.Length == 0) break;
            int offset = cur.Offset;
            int end = cur.EndOffset;
            int p = offset;
            while (p < end && (document.GetCharAt(p) == ' ' || document.GetCharAt(p) == '\t')) p++;
            if (p >= end) break;
            if (document.GetCharAt(p) == '>') runStart = cur;
            cur = cur.PreviousLine;
            steps++;
        }
        if (runStart == null) return false;
        BlockState state = new BlockState();
        for (int n = runStart.LineNumber; n < openerLine.LineNumber; n++) {
            bool sawHtml;
            string unusedText;
            state = StepBlock(document, document.GetLineByNumber(n), state, frontMatter, out sawHtml, out unusedText);
        }
        return state.Quote > 0;
    }

    // Resolves block state and full fence-aware GFM pipe-table extent [TableFirstLine, TableLastLine] at `line`.
    // Cost: when an attached BlockCache is current, TableFirstLine is O(1) from TableStart and TableLastLine is
    // cached per (Document.Version, TableStart) after one bounded forward walk (subsequent calls on the same
    // version are O(1) with no call-site invalidation). When detached, bounded O(min(line + rows, 2 * limit))
    // via StepBlockCore. Explicitly sets Table = TableExtentStatus.Unknown when a bound is hit.
    internal static LineBlockInfo TableExtentAt(TextDocument document, DocumentLine line, int maxScanLines) {
        return BlockAtCore(document, line, -1, true, false, maxScanLines);
    }

    // Resolves the GFM pipe-table extent [firstLine, lastLine] owning `line` under the shared renderer rules.
    // On TableExtentStatus.Unknown: firstLine/lastLine are 0 if upward detached scan hit the bound before reaching
    // `line`, or firstLine > 0 and lastLine = last row scanned before downward bound exhaustion. Cost matches TableExtentAt.
    internal static TableExtentStatus TryTableExtent(TextDocument document, DocumentLine line, int maxScanLines, out int firstLine, out int lastLine) {
        LineBlockInfo info = BlockAtCore(document, line, -1, true, false, maxScanLines);
        firstLine = info.TableFirstLine;
        lastLine = info.TableLastLine;
        return info.Table;
    }

    static LineBlockInfo BlockAtCore(TextDocument document, DocumentLine line, int frontMatterOverride, bool includePair, bool containersOnly, int maxScanLines) {
        LineBlockInfo info = new LineBlockInfo();
        if (document == null || line == null) return info;
        int limit = maxScanLines > 0 ? maxScanLines : KeystrokeBlockScanLimit;
        int cachedFm;
        BlockCache blocks = AttachedBlocks(document, out cachedFm);
        DetachedBlockCache detached = blocks == null ? DetachedBlocks(document) : null;
        int detachedFm = detached != null ? detached.EnsureFrontMatter() : 0;
        int floor = frontMatterOverride >= 0
            ? Math.Min(frontMatterOverride, document.LineCount)
            : (blocks != null && cachedFm >= 0 ? cachedFm : (detached != null ? detachedFm : EffectiveFrontMatterEnd(document)));
        BlockState before = new BlockState();
        BlockState after = new BlockState();
        string lineText = null;
        if (line.LineNumber <= floor) {
            return BuildLineBlockInfo(new DocumentLineSource(document, line), ref lineText, floor, before, after);
        }
        bool usedAttached = blocks != null && (frontMatterOverride < 0 || floor == cachedFm);
        bool usedDetached = !usedAttached && detached != null && (frontMatterOverride < 0 || floor == detachedFm);
        if (usedAttached) {
            before = blocks.Before(line.LineNumber);
            after = blocks.After(line.LineNumber);
        } else if (usedDetached) {
            if (!detached.TryEnsure(line.LineNumber, limit, out before, out after)) {
                info.StateKnown = false;
                info.Fence = FenceStatus.Unknown;
                info.Table = TableExtentStatus.Unknown;
                return info;
            }
        } else {
            if (line.LineNumber - floor > limit) {
                info.StateKnown = false;
                info.Fence = FenceStatus.Unknown;
                info.Table = TableExtentStatus.Unknown;
                return info;
            }
            BlockState state = new BlockState();
            for (int n = floor + 1; n <= line.LineNumber; n++) {
                DocumentLine cur = document.GetLineByNumber(n);
                before = state;
                bool sawHtmlTable;
                string text;
                state = StepBlockCore(new DocumentLineSource(document, cur), before, floor, containersOnly, out sawHtmlTable, out text);
                if (n == line.LineNumber) lineText = text;
            }
            after = state;
        }

        info = BuildLineBlockInfo(new DocumentLineSource(document, line), ref lineText, floor, before, after);
        if (!includePair) return info;

        if (!containersOnly && info.InTable) {
            DocumentLine tableStart = after.TableStart ?? line;
            info.TableFirstLine = tableStart.LineNumber;
            int lastLine;
            bool truncated;
            if (usedAttached && blocks.TryGetTableEnd(tableStart, limit, out lastLine, out truncated)) {
                info.TableLastLine = lastLine;
                info.Table = truncated ? TableExtentStatus.Unknown : TableExtentStatus.Found;
                return info;
            }
            if (usedDetached && detached.TryGetTableEnd(tableStart, limit, out lastLine, out truncated)) {
                info.TableLastLine = lastLine;
                info.Table = truncated ? TableExtentStatus.Unknown : TableExtentStatus.Found;
                return info;
            }
            DocumentLine last = line;
            BlockState curState = after;
            int steps = 0;
            DocumentLine next = line.NextLine;
            while (next != null && steps < limit) {
                bool unusedSaw;
                string unusedText;
                BlockState nextState = StepBlockCore(new DocumentLineSource(document, next), curState, floor, false, out unusedSaw, out unusedText);
                if (!nextState.Table) break;
                curState = nextState;
                last = next;
                steps++;
                next = next.NextLine;
            }
            truncated = false;
            if (next != null && steps >= limit) {
                bool unusedSaw;
                string unusedText;
                if (StepBlockCore(new DocumentLineSource(document, next), curState, floor, false, out unusedSaw, out unusedText).Table)
                    truncated = true;
            }
            info.TableLastLine = last.LineNumber;
            info.Table = truncated ? TableExtentStatus.Unknown : TableExtentStatus.Found;
            return info;
        }

        if (!info.InFence || info.IsFenceCloser) return info;

        // Inside an active fence, StepBlock transitions solely via StepFence until EOF or closing fence.
        char curFence = info.FenceChar;
        int curLength = info.FenceLength;
        int fenceSteps = 0;
        DocumentLine nextFence = line.NextLine;
        while (nextFence != null && fenceSteps < limit) {
            bool isCloser;
            StepFence(document, nextFence, ref curFence, ref curLength, out isCloser);
            if (isCloser) {
                info.FenceCloser = nextFence;
                info.Fence = FenceStatus.Closed;
                return info;
            }
            fenceSteps++;
            nextFence = nextFence.NextLine;
        }
        info.Fence = nextFence == null ? FenceStatus.Unclosed : FenceStatus.Unknown;
        return info;
    }

    // Uses BlockCache when an attached session exists for `document`, otherwise bounded StepBlockCore container walk.
    internal static bool IsInsideFence(TextDocument document, DocumentLine line, int frontMatter) {
        return BlockAtCore(document, line, frontMatter, false, true, CommandBlockScanLimit).InFence;
    }

    // LineBlockInfo.IsVerbatim at `line` through the container walk (attached BlockCache O(1); detached,
    // the bounded zero-alloc container walk). A state the bound could not reach counts as verbatim.
    internal static bool IsVerbatimLine(TextDocument document, DocumentLine line) {
        if (document == null || line == null) return false;
        LineBlockInfo info = ContainerBlockAt(document, line, CommandBlockScanLimit);
        return !info.StateKnown || info.IsVerbatim;
    }

    // True when any of `lines` (consecutive, top-down) is verbatim, or the first line's state is unknown.
    internal static bool TouchesVerbatim(TextDocument document, List<DocumentLine> lines) {
        return VerbatimScan(document, lines, null);
    }

    // The lines of `lines` (consecutive, top-down) that are not verbatim; empty when the first line's
    // state is unknown. One container lookup for the first line, then one container step per line.
    internal static List<DocumentLine> NonVerbatimLines(TextDocument document, List<DocumentLine> lines) {
        List<DocumentLine> kept = new List<DocumentLine>();
        VerbatimScan(document, lines, kept);
        return kept;
    }

    // kept == null stops at the first verbatim line. Returns whether a verbatim (or unknown) line was seen.
    static bool VerbatimScan(TextDocument document, List<DocumentLine> lines, List<DocumentLine> kept) {
        if (document == null || lines == null || lines.Count == 0) return false;
        LineBlockInfo info = ContainerBlockAt(document, lines[0], CommandBlockScanLimit);
        if (!info.StateKnown) return true;
        bool seen = info.IsVerbatim;
        if (!seen && kept != null) kept.Add(lines[0]);
        if (seen && kept == null) return true;
        int frontMatter = EffectiveFrontMatterEnd(document);
        BlockState cur = info.After;
        for (int i = 1; i < lines.Count; i++) {
            BlockState before = cur;
            var source = new DocumentLineSource(document, lines[i]);
            bool sawHtmlTable;
            string text;
            cur = StepBlockCore(source, before, frontMatter, true, out sawHtmlTable, out text);
            LineBlockInfo next = BuildLineBlockInfo(source, ref text, frontMatter, before, cur);
            if (next.IsVerbatim) {
                seen = true;
                if (kept == null) return true;
            } else if (kept != null) {
                kept.Add(lines[i]);
            }
        }
        return seen;
    }

    // The content of the fenced block `line` belongs to (its opening or closing fence line counts), as
    // [start, end): from the line after the opening fence to the end of the line before the closing fence
    // (or the document end for an unclosed fence). Uses BlockCache when attached, otherwise bounded StepBlockCore.
    internal static bool FencedBlockContent(TextDocument document, DocumentLine line, out int start, out int end) {
        start = end = -1;
        LineBlockInfo info = BlockAtCore(document, line, -1, true, true, CommandBlockScanLimit);
        if (!info.InFence || info.FenceOpener == null || info.FenceOpener.NextLine == null) return false;
        if (info.Fence != FenceStatus.Closed && info.Fence != FenceStatus.Unclosed) return false;
        DocumentLine closer = info.FenceCloser;
        DocumentLine first = info.FenceOpener.NextLine;
        if (closer != null && first.LineNumber >= closer.LineNumber) return false;
        start = first.Offset;
        end = closer != null ? closer.PreviousLine.EndOffset : document.TextLength;
        return end >= start;
    }

    // Pre-edit table-row classifier for Search Replace All and batch callers. Uses attached BlockCache
    // when available, otherwise DetachedBlockCache, advancing at most once per line across all queries
    // against the same pre-edit document version with no 100k line-number truncation.
    internal sealed class TableRowSnapshot {
        readonly TextDocument document;
        readonly BlockCache attached;
        readonly DetachedBlockCache detached;
        readonly int floor;
        readonly int lineCount;

        internal TableRowSnapshot(TextDocument document) {
            this.document = document;
            if (document == null) return;
            lineCount = document.LineCount;
            int cachedFm;
            attached = AttachedBlocks(document, out cachedFm);
            if (attached != null) {
                floor = cachedFm >= 0 ? cachedFm : 0;
            } else {
                detached = DetachedBlocks(document);
                floor = detached != null ? detached.EnsureFrontMatter() : 0;
            }
        }

        internal bool IsTableRowLine(int lineNumber) {
            if (document == null || lineNumber <= floor || lineNumber < 1 || lineNumber > lineCount) return false;
            DocumentLine line = document.GetLineByNumber(lineNumber);
            if (line.Length > ParseLimit) return false;
            if (attached != null && attached.IsCurrentFor(document)) return attached.After(lineNumber).Table;
            if (detached == null) return false;
            BlockState before, after;
            if (!detached.TryEnsure(lineNumber, int.MaxValue, out before, out after)) return false;
            return after.Table;
        }

        internal bool IsTableRow(int offset) {
            if (document == null || offset < 0 || offset > document.TextLength || document.LineCount == 0) return false;
            return IsTableRowLine(document.GetLineByOffset(offset).LineNumber);
        }
    }

    internal static TableRowSnapshot SnapshotTableRows(TextDocument document) {
        return new TableRowSnapshot(document);
    }

    internal static bool[] ClassifyTableRows(TextDocument document, IList<int> offsets) {
        if (offsets == null) return new bool[0];
        bool[] result = new bool[offsets.Count];
        if (document == null || offsets.Count == 0) return result;
        TableRowSnapshot snapshot = new TableRowSnapshot(document);
        for (int i = 0; i < offsets.Count; i++) result[i] = snapshot.IsTableRow(offsets[i]);
        return result;
    }

    // True when `line` (outside front matter, math, HTML tables, and fences) is a recognized GFM table row.
    internal static bool IsTableLine(TextDocument document, DocumentLine line, int frontMatter) {
        if (document == null || line == null || line.LineNumber <= frontMatter || line.Length > ParseLimit) return false;
        int cachedFm;
        BlockCache blocks = AttachedBlocks(document, out cachedFm);
        if (blocks != null) return blocks.After(line.LineNumber).Table;
        DetachedBlockCache detached = DetachedBlocks(document);
        if (detached != null && frontMatter == detached.EnsureFrontMatter()) {
            BlockState before, after;
            if (detached.TryEnsure(line.LineNumber, int.MaxValue, out before, out after)) return after.Table;
        }
        string lineText = ShortText(document, line);
        if (!HasTablePipe(lineText)) return false;
        DocumentLine top = line;
        int steps = 0;
        while (top.PreviousLine != null && top.PreviousLine.LineNumber > frontMatter && steps < TableLookbackLimit) {
            DocumentLine prev = top.PreviousLine;
            if (prev.Length > ParseLimit || !HasTablePipe(ShortText(document, prev))) break;
            top = prev;
            steps++;
        }
        bool table = false;
        for (DocumentLine cur = top; cur != null; cur = cur.NextLine) {
            string text = cur.LineNumber == line.LineNumber ? lineText : ShortText(document, cur);
            table = IsTableRowState(document, cur, text, table);
            if (cur.LineNumber == line.LineNumber) return table;
        }
        return false;
    }

    // Bounds [from, to) of the table cell containing `column` using the renderer's TablePipes escape rule.
    internal static void TableCellRange(string text, int column, out int from, out int to) {
        from = 0;
        to = text == null ? 0 : text.Length;
        if (String.IsNullOrEmpty(text)) return;
        var pipes = new List<int>();
        TablePipes(text, pipes);
        for (int i = 0; i < pipes.Count; i++) {
            int pipe = pipes[i];
            if (pipe < column) from = pipe + 1;
            else { to = pipe; break; }
        }
    }

    static bool EvaluateLineCodeAt(TextDocument document, DocumentLine line, int column, string text, int frontMatter, BlockState before, BlockState after) {
        LineBlockKind kind = ClassifyLineBlock(document, line, ref text, frontMatter, before, after);
        if (kind == LineBlockKind.Code) return true;
        if (kind == LineBlockKind.NonInline || line.Length > ParseLimit) return false;
        if (text == null) text = ShortText(document, line);
        var spans = new List<int>();
        CollectLineCodeSpans(text, 0, after.Table, false, true, null, spans);
        for (int i = 0; i < spans.Count; i += 2) {
            int start = spans[i], end = spans[i + 1];
            if ((column >= start && column < end) || (column > 0 && column - 1 >= start && column - 1 < end)) return true;
        }
        return false;
    }

    // Classifies both offsets (caret or selection endpoints) in ONE walk using BlockCache if attached
    // for the current document version, otherwise one single-pass StepBlock walk from frontMatter + 1.
    internal static void ClassifyCodeEndpoints(TextDocument document, int offsetA, int offsetB, out bool codeA, out bool codeB) {
        codeA = false;
        codeB = false;
        if (document == null) return;
        offsetA = Math.Max(0, Math.Min(offsetA, document.TextLength));
        offsetB = Math.Max(0, Math.Min(offsetB, document.TextLength));
        DocumentLine lineA = document.GetLineByOffset(offsetA);
        DocumentLine lineB = document.GetLineByOffset(offsetB);
        int colA = offsetA - lineA.Offset;
        int colB = offsetB - lineB.Offset;
        int cachedFm;
        BlockCache blocks = AttachedBlocks(document, out cachedFm);
        DetachedBlockCache detached = blocks == null ? DetachedBlocks(document) : null;
        int frontMatter = blocks != null && cachedFm >= 0 ? cachedFm : (detached != null ? detached.EnsureFrontMatter() : Math.Min(FrontMatterEnd(document), document.LineCount));
        bool fmA = frontMatter > 0 && lineA.LineNumber <= frontMatter;
        bool fmB = frontMatter > 0 && lineB.LineNumber <= frontMatter;
        if (fmA && fmB) { codeA = true; codeB = true; return; }
        int targetMax = Math.Max(fmA ? 0 : lineA.LineNumber, fmB ? 0 : lineB.LineNumber);
        if (blocks != null) {
            if (fmA) codeA = true;
            else codeA = EvaluateLineCodeAt(document, lineA, colA, null, frontMatter, blocks.Before(lineA.LineNumber), blocks.After(lineA.LineNumber));
            if (fmB) codeB = true;
            else if (lineB.LineNumber == lineA.LineNumber && colB == colA) codeB = codeA;
            else codeB = EvaluateLineCodeAt(document, lineB, colB, null, frontMatter, blocks.Before(lineB.LineNumber), blocks.After(lineB.LineNumber));
            return;
        }
        BlockState beforeA = new BlockState(), afterA = new BlockState();
        BlockState beforeB = new BlockState(), afterB = new BlockState();
        string textA = null, textB = null;
        if (detached != null) {
            BlockState dummyBefore, dummyAfter;
            if (detached.TryEnsure(targetMax, int.MaxValue, out dummyBefore, out dummyAfter)) {
                if (!fmA) detached.TryEnsure(lineA.LineNumber, int.MaxValue, out beforeA, out afterA);
                if (!fmB) detached.TryEnsure(lineB.LineNumber, int.MaxValue, out beforeB, out afterB);
                codeA = fmA || EvaluateLineCodeAt(document, lineA, colA, null, frontMatter, beforeA, afterA);
                if (fmB) codeB = true;
                else if (lineB.LineNumber == lineA.LineNumber && colB == colA) codeB = codeA;
                else codeB = EvaluateLineCodeAt(document, lineB, colB, null, frontMatter, beforeB, afterB);
                return;
            }
        }
        BlockState state = new BlockState();
        for (int n = frontMatter + 1; n <= targetMax; n++) {
            DocumentLine cur = document.GetLineByNumber(n);
            BlockState before = state;
            bool sawHtmlTable;
            string lineText;
            state = StepBlock(document, cur, before, frontMatter, out sawHtmlTable, out lineText);
            if (!fmA && n == lineA.LineNumber) { beforeA = before; afterA = state; textA = lineText; }
            if (!fmB && n == lineB.LineNumber) { beforeB = before; afterB = state; textB = lineText; }
        }
        codeA = fmA || EvaluateLineCodeAt(document, lineA, colA, textA, frontMatter, beforeA, afterA);
        if (fmB) codeB = true;
        else if (lineB.LineNumber == lineA.LineNumber && colB == colA) codeB = codeA;
        else codeB = EvaluateLineCodeAt(document, lineB, colB, textB, frontMatter, beforeB, afterB);
    }

    // Insertion-point check for raw-view paste: front matter, fenced code blocks, multiline and
    // single-line <pre> blocks, inline code spans, and inline HTML code tags.
    internal static bool IsCodeAt(TextDocument document, int offset) {
        bool codeA, codeB;
        ClassifyCodeEndpoints(document, offset, offset, out codeA, out codeB);
        return codeA;
    }
}
}
