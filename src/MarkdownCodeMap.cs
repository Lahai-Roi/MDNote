using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Utils;

namespace MDNote {
internal static partial class MarkdownLivePreview {
    internal const int CodeLineLimit = ParseLimit;
    const int TableLookbackLimit = 4096;

    internal enum LineBlockKind { None, NonInline, Code }

    internal const int KeystrokeBlockScanLimit = 2000;
    internal const int CommandBlockScanLimit = 100000;
#if PROBES
    internal static long DiagDetachedBlockScans;
#endif

    internal struct InlineImageSpan {
        internal int Offset;
        internal int Length;
        internal bool Angle;
        internal string Source;
    }

    internal enum FenceStatus { None, Closed, Unclosed, Unknown }
    internal enum BlockClosure { None, Closed, Unclosed, Unknown }
    internal enum TableExtentStatus { None, Found, Unknown }

    internal struct LineBlockInfo {
        internal bool StateKnown;
        internal bool InFrontMatter;
        internal bool InTable;
        internal bool IsToc;
        internal bool IsThematicBreak;
        internal string OneLineMath;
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
        internal BlockClosure Closure;
        internal int CloserLine;
        internal LineBlockKind Kind;
        internal BlockState Before;
        internal BlockState After;

        internal bool IsHiddenFence {
            get { return IsFenceLine && Fence == FenceStatus.Closed; }
        }

        internal bool IsVerbatim {
            get { return InFrontMatter || InFence || InHtmlPre || IsHtmlPre(Before) || IsHtmlPre(After) || InMath || InHtmlTable; }
        }

        internal bool OpensVerbatim {
            get {
                return IsVerbatim && !InFrontMatter && Before.Fence == '\0' && Before.Math == 0 && Before.HtmlTable == 0 && !IsHtmlPre(Before);
            }
        }

        internal bool InsideVerbatim { get { return IsVerbatim && !OpensVerbatim; } }

        internal bool BlocksStructuralEditing { get { return !StateKnown || IsVerbatim; } }
    }

    internal static int QuoteDepthAt(LineBlockInfo block) {
        return !block.StateKnown || block.IsVerbatim ? 0 : Math.Max(block.After.Quote, block.After.ItemQuote);
    }

    internal static int DocumentQuoteDepthAt(LineBlockInfo block) {
        return !block.StateKnown || block.IsVerbatim ? 0 : block.After.Quote;
    }

    internal static ListState ItemQuoteOwnerAt(LineBlockInfo block) {
        return !block.StateKnown || block.IsVerbatim || block.After.Quote > 0 || block.After.ItemQuote == 0 ? null : block.After.List;
    }

    internal static bool ContinuesQuoteRun(ListState itemOwner, LineBlockInfo block, bool allowExplicitDocumentQuote = false) {
        ListState nextOwner = ItemQuoteOwnerAt(block);
        if (itemOwner != null) return Object.ReferenceEquals(itemOwner, nextOwner);
        return nextOwner == null && (allowExplicitDocumentQuote || DocumentQuoteDepthAt(block) > 0);
    }

    internal static string CollectQuoteRun(string[] lines, int frontMatter, int depth, ListState itemOwner,
        string firstBody, bool explicitOnly, ref int index, ref BlockState state, Action checkpoint = null) {
        bool closedLi;
        return CollectQuoteRun(lines, frontMatter, depth, itemOwner, firstBody, explicitOnly, ref index, ref state, false, out closedLi, checkpoint);
    }

    internal static string CollectQuoteRun(string[] lines, int frontMatter, int depth, ListState itemOwner,
        string firstBody, bool explicitOnly, ref int index, ref BlockState state, bool stopAtLiClose, out bool closedLi, Action checkpoint = null) {
        closedLi = false;
        var body = new StringBuilder(firstBody);
        BlockState innerState = new BlockState();
        if (stopAtLiClose) {
            LineBlockInfo firstInner;
            innerState = StepOutputBlock(new[] { firstBody }, 0, 0, innerState, out firstInner);
        }
        while ((!explicitOnly || itemOwner != null) && index + 1 < lines.Length) {
            if (checkpoint != null) checkpoint();
            string line = lines[index + 1];
            QuotePrefix quote = QuoteMarkers(line, depth);
            bool explicitQuote = quote.Depth > 0;
            if (explicitOnly && !explicitQuote) break;
            LineBlockInfo nextBlock;
            BlockState next = StepOutputBlock(lines, index + 1, frontMatter, state, out nextBlock);
            if (!ContinuesQuoteRun(itemOwner, nextBlock, explicitQuote && !explicitOnly)) break;
            string inner = explicitQuote ? line.Substring(quote.FirstBodyStart) : line.TrimStart(' ', '\t');
            if (stopAtLiClose) {
                LineBlockInfo innerBlock;
                BlockState nextInner = StepOutputBlock(new[] { inner }, 0, 0, innerState, out innerBlock);
                if (!innerBlock.IsVerbatim && innerBlock.Before.Fence == '\0' && innerBlock.Before.Math == 0 &&
                    innerBlock.Before.HtmlTable == 0 && !IsHtmlPre(innerBlock.Before) &&
                    nextBlock.Before.Fence == '\0' && nextBlock.Before.Math == 0 &&
                    nextBlock.Before.HtmlTable == 0 && !IsHtmlPre(nextBlock.Before)) {
                    int htmlTagStart;
                    if (InlineHtml.BlockTagLine(line, out htmlTagStart) == null &&
                        MarkdownPlainText.HtmlLiItems(line) == null &&
                        MarkdownPlainText.HtmlLiItems(inner) == null) {
                        int liClose = MarkdownPlainText.TrailingLiClose(line);
                        if (liClose >= 0) {
                            line = line.Substring(0, liClose);
                            if (MarkdownPlainText.BlankLine(line)) break;
                            quote = QuoteMarkers(line, depth);
                            explicitQuote = quote.Depth > 0;
                            if (explicitOnly && !explicitQuote) break;
                            index++;
                            state = next;
                            body.Append('\n').Append(explicitQuote ? line.Substring(quote.FirstBodyStart) : line.TrimStart(' ', '\t'));
                            closedLi = true;
                            break;
                        }
                    }
                }
                innerState = nextInner;
            }
            index++;
            state = next;
            body.Append('\n').Append(inner);
        }
        return body.ToString();
    }

    internal static bool IsTocAt(LineBlockInfo block) { return block.StateKnown && block.IsToc; }

    internal static bool IsTableRowStateAt(LineBlockInfo block) {
        return block.StateKnown && block.InTable && !block.IsVerbatim && block.Before.Table && !block.Before.TableHeader;
    }

    internal static bool TryOneLineMath(LineBlockInfo block, out string math) {
        math = block.StateKnown ? block.OneLineMath : null;
        return math != null;
    }

    internal static string DocumentBaseFolder(string documentPath) {
        if (String.IsNullOrWhiteSpace(documentPath)) return null;
        try { return Path.GetDirectoryName(Path.GetFullPath(documentPath)); }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (PathTooLongException) { return null; }
    }

    internal static bool TryReadFence(string text, out char fence, out int length, out bool tailBlank) {
        fence = '\0';
        length = 0;
        tailBlank = false;
        if (String.IsNullOrEmpty(text)) return false;
        return TryReadFenceCore(text, text.Length, out fence, out length, out tailBlank);
    }

    internal static bool IsVerbatimOpen(BlockState state) {
        return state.Math > 0 || state.HtmlTable > 0 || state.Fence != '\0' || HtmlHas(state, HtmlPre);
    }

    internal static bool HasListAtIndent(ListState list, int indent) {
        for (ListState cur = list; cur != null; cur = cur.Parent)
            if (cur.Indent == indent) return true;
        return false;
    }

    internal static BlockState StepPastedBlock(string[] lines, int index, string firstOverride, int lineCount,
        BlockState before, out bool openedVerbatim,
        TextDocument document = null, DocumentLine afterLines = null, int baseLineNumber = 1) {
        bool wasOpen = IsVerbatimOpen(before);
        var source = new LinesBlockSource(lines, index, firstOverride, lineCount, document, afterLines, baseLineNumber);
        bool sawHtmlTable;
        string lineText;
        int countedOlLevel;
        BlockState after = StepBlockCore(source, before, 0, false, true, out sawHtmlTable, out lineText, out countedOlLevel, false);
        openedVerbatim = !wasOpen && (IsVerbatimOpen(after) || after.HtmlTableOne);
        return after;
    }

    internal static bool IsVerbatimCloserLine(string[] lines, int index, string text, BlockState openState, char mathMarker, int mathMarkerLength) {
        if (text == null || openState.HtmlTable > 0) return false;
        if (openState.Math > 0) {
            if (mathMarker == '\0') return MathRender.IsDollarLine(text);
            var source = new LinesBlockSource(new string[] { text }, 0);
            char other;
            int otherLength;
            bool otherBlank;
            ReadFenceAt(source, 0, out other, out otherLength, out otherBlank);
            return other == mathMarker && otherLength >= mathMarkerLength && otherBlank;
        }
        if (openState.Fence != '\0' || HtmlHas(openState, HtmlPre)) {
            bool unused;
            return !IsVerbatimOpen(StepPastedBlock(lines, index, text, -1, openState, out unused));
        }
        return false;
    }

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
        DocumentLine cursor;
        int ahead;
        internal DocumentLineSource(TextDocument document, DocumentLine line) {
            this.document = document;
            this.line = line;
            cursor = line;
            ahead = 0;
        }
        DocumentLine Resolve(int lookahead) {
            if (lookahead <= 0) return line;
            if (lookahead < ahead) { cursor = line; ahead = 0; }
            while (ahead < lookahead && cursor != null) { cursor = cursor.NextLine; ahead++; }
            return cursor;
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
        readonly int count;
        readonly int baseLineNumber;
        readonly string firstOverride;
        readonly TextDocument document;
        readonly DocumentLine afterLines;
        internal LinesBlockSource(string[] lines, int index, string firstOverride = null,
            int count = -1, TextDocument document = null, DocumentLine afterLines = null, int baseLineNumber = 1) {
            this.lines = lines;
            this.index = index;
            this.count = lines == null ? 0 : (count >= 0 && count < lines.Length ? count : lines.Length);
            this.baseLineNumber = baseLineNumber > 0 ? baseLineNumber : 1;
            this.firstOverride = firstOverride;
            this.document = document;
            this.afterLines = afterLines;
        }
        bool TryArrayText(int lookahead, out string text) {
            if (lookahead == 0 && firstOverride != null) { text = firstOverride; return true; }
            int at = index + lookahead;
            if (lines != null && at >= 0 && at < count) { text = lines[at] ?? string.Empty; return true; }
            text = null;
            return false;
        }
        DocumentLine TrailingLine(int lookahead) {
            if (afterLines == null || document == null) return null;
            int extra = index + lookahead - count;
            if (extra < 0) return null;
            DocumentLine line = afterLines;
            while (extra-- > 0 && line != null) line = line.NextLine;
            return line;
        }
        public bool HasLine(int lookahead) {
            string text;
            return TryArrayText(lookahead, out text) || TrailingLine(lookahead) != null;
        }
        public int LineNumber(int lookahead) { return baseLineNumber + index + lookahead; }
        public int LineLength(int lookahead) {
            string text;
            if (TryArrayText(lookahead, out text)) return text.Length;
            DocumentLine line = TrailingLine(lookahead);
            return line != null ? line.Length : 0;
        }
        public int CharScanLimit(int lookahead) { return LineLength(lookahead); }
        public char CharAt(int lookahead, int column) {
            string text;
            if (TryArrayText(lookahead, out text)) return column >= 0 && column < text.Length ? text[column] : '\0';
            DocumentLine line = TrailingLine(lookahead);
            return line != null && column >= 0 && column < line.Length ? document.GetCharAt(line.Offset + column) : '\0';
        }
        public string ShortText(int lookahead) {
            string text;
            if (TryArrayText(lookahead, out text)) return text.Length <= ParseLimit ? text : text.Substring(0, ParseLimit);
            DocumentLine line = TrailingLine(lookahead);
            return line != null ? document.GetText(line.Offset, Math.Min(line.Length, ParseLimit)) : string.Empty;
        }
        public string Text(int lookahead, int maxChars) {
            string text;
            if (TryArrayText(lookahead, out text)) return text.Length <= ParseLimit ? text : (text.Length <= maxChars ? text : null);
            DocumentLine line = TrailingLine(lookahead);
            if (line == null) return null;
            if (line.Length <= ParseLimit) return document.GetText(line.Offset, line.Length);
            return line.Length <= maxChars ? document.GetText(line.Offset, line.Length) : null;
        }
        public DocumentLine DocumentLineAt(int lookahead) { return TrailingLine(lookahead); }
        public TextDocument DocumentAt() { return document; }
    }

    struct PlannedBlockSource : IBlockLineSource {
        readonly TextDocument document;
        readonly DocumentLine first, last;
        readonly string[] rows;
        readonly int firstNumber, shift;
        int number;
        readonly bool keepsLast;

        internal PlannedBlockSource(TextDocument document, DocumentLine first, DocumentLine last, string[] rows, int number, bool keepsLast) {
            this.document = document; this.first = first; this.last = last; this.rows = rows;
            this.number = number; this.keepsLast = keepsLast;
            firstNumber = first.LineNumber;
            shift = rows.Length - (last.LineNumber - firstNumber + 1);
        }
        internal void Advance() { number++; }
        int Index(int ahead) { return number + ahead - firstNumber; }
        string Planned(int ahead) {
            int index = Index(ahead);
            return index >= 0 && index < rows.Length ? rows[index] : null;
        }
        DocumentLine Original(int ahead) {
            int line = number + ahead;
            if (Index(ahead) >= rows.Length) line -= shift;
            return line >= 1 && line <= document.LineCount ? document.GetLineByNumber(line) : null;
        }
        public bool HasLine(int ahead) { return Planned(ahead) != null || Original(ahead) != null; }
        public int LineNumber(int ahead) { return number + ahead; }
        public int LineLength(int ahead) {
            string text = Planned(ahead);
            if (text != null) return text.Length;
            DocumentLine line = Original(ahead);
            return line == null ? 0 : line.Length;
        }
        public int CharScanLimit(int ahead) { return LineLength(ahead); }
        public char CharAt(int ahead, int column) {
            string text = Planned(ahead);
            if (text != null) return column >= 0 && column < text.Length ? text[column] : '\0';
            DocumentLine line = Original(ahead);
            return line != null && column >= 0 && column < line.Length ? document.GetCharAt(line.Offset + column) : '\0';
        }
        public string ShortText(int ahead) {
            string text = Planned(ahead);
            if (text != null) return text.Length <= ParseLimit ? text : text.Substring(0, ParseLimit);
            DocumentLine line = Original(ahead);
            return line == null ? string.Empty : MarkdownLivePreview.ShortText(document, line);
        }
        public string Text(int ahead, int maxChars) {
            string text = Planned(ahead);
            if (text != null) return text.Length <= Math.Max(ParseLimit, maxChars) ? text : null;
            DocumentLine line = Original(ahead);
            return line == null ? null : new DocumentLineSource(document, line).Text(0, maxChars);
        }
        public DocumentLine DocumentLineAt(int ahead) {
            if (Planned(ahead) == null) return Original(ahead);
            int index = Index(ahead);
            if (keepsLast && index == rows.Length - 1) return last;
            return index == 0 ? first : null;
        }
        public TextDocument DocumentAt() { return document; }
    }

    struct GuardPlannedBlockSource : IBlockLineSource {
        readonly TextDocument document;
        readonly DocumentLine first;
        readonly List<string> finalized;
        readonly List<string> pending;
        readonly int finalizedCount, pendingStart, totalCount, number, shift;

        internal GuardPlannedBlockSource(TextDocument document, DocumentLine first, DocumentLine last,
            List<string> finalized, List<string> pending, int pendingStart, int number) {
            this.document = document; this.first = first;
            this.finalized = finalized; this.pending = pending;
            this.finalizedCount = finalized.Count;
            this.pendingStart = pendingStart;
            this.totalCount = this.finalizedCount + (pending.Count - pendingStart);
            this.number = number;
            this.shift = this.totalCount - (last.LineNumber - first.LineNumber + 1);
        }
        int Index(int ahead) { return number + ahead - first.LineNumber; }
        string Planned(int ahead) {
            int idx = Index(ahead);
            if (idx < 0 || idx >= totalCount) return null;
            return idx < finalizedCount ? finalized[idx] : pending[pendingStart + (idx - finalizedCount)];
        }
        DocumentLine Original(int ahead) {
            int line = number + ahead;
            if (Index(ahead) >= totalCount) line -= shift;
            return line >= 1 && line <= document.LineCount ? document.GetLineByNumber(line) : null;
        }
        public bool HasLine(int ahead) { return Planned(ahead) != null || Original(ahead) != null; }
        public int LineNumber(int ahead) { return number + ahead; }
        public int LineLength(int ahead) {
            string text = Planned(ahead);
            if (text != null) return text.Length;
            DocumentLine line = Original(ahead);
            return line == null ? 0 : line.Length;
        }
        public int CharScanLimit(int ahead) { return LineLength(ahead); }
        public char CharAt(int ahead, int column) {
            string text = Planned(ahead);
            if (text != null) return column >= 0 && column < text.Length ? text[column] : '\0';
            DocumentLine line = Original(ahead);
            return line != null && column >= 0 && column < line.Length ? document.GetCharAt(line.Offset + column) : '\0';
        }
        public string ShortText(int ahead) {
            string text = Planned(ahead);
            if (text != null) return text.Length <= ParseLimit ? text : text.Substring(0, ParseLimit);
            DocumentLine line = Original(ahead);
            return line == null ? string.Empty : MarkdownLivePreview.ShortText(document, line);
        }
        public string Text(int ahead, int maxChars) {
            string text = Planned(ahead);
            if (text != null) return text.Length <= Math.Max(ParseLimit, maxChars) ? text : null;
            DocumentLine line = Original(ahead);
            return line == null ? null : new DocumentLineSource(document, line).Text(0, maxChars);
        }
        public DocumentLine DocumentLineAt(int ahead) {
            if (Planned(ahead) == null) return Original(ahead);
            return Index(ahead) == 0 ? first : null;
        }
        public TextDocument DocumentAt() { return document; }
    }

    static bool FrontMatterCandidate<TSource>(TSource source, int front) where TSource : struct, IBlockLineSource {
        return front == 0 && source.LineNumber(0) == 1 && source.LineLength(0) == 3 && source.ShortText(0) == "---";
    }

    static int PlannedFrontMatterEnd<TSource>(TSource source) where TSource : struct, IBlockLineSource {
        if (!FrontMatterCandidate(source, 0)) return 0;
        var lines = new string[200];
        for (int i = 0; i < lines.Length && source.HasLine(i); i++) {
            if (source.LineLength(i) == 3) lines[i] = source.ShortText(i);
        }
        return FrontMatterEnd(lines);
    }

    static DocumentLine PlannedLookback(TextDocument document, DocumentLine first) {
        DocumentLine begin = first.PreviousLine ?? first;
        DocumentLine line = first.PreviousLine;
        for (int distance = 1; line != null && distance < HtmlTableModel.BlockLines; distance++, line = line.PreviousLine) {
            if (line.Length < 2 || line.Length > ParseLimit) continue;
            int lead = 0;
            while (lead < line.Length && lead < 4 && document.GetCharAt(line.Offset + lead) == ' ') lead++;
            if (lead >= line.Length || lead >= 4) continue;
            char marker = document.GetCharAt(line.Offset + lead);
            if (marker == '<' && line.Length - lead >= 6) {
                char next = document.GetCharAt(line.Offset + lead + 1);
                if ((next == 't' || next == 'T') && HtmlTableRender.IsTableOpener(ShortText(document, line))) begin = line;
            } else if (distance <= MathRender.BlockLines && (marker == '$' || marker == '`' || marker == '~')) {
                char fence; int length;
                string text = ShortText(document, line);
                if (MathRender.IsDollarLine(text) || MathRender.IsMathFence(text, out fence, out length)) begin = line;
            }
        }
        return begin;
    }

    static bool SamePlannedRow(LineBlockInfo before, LineBlockInfo after) {
        return before.Kind == after.Kind && before.InFrontMatter == after.InFrontMatter &&
            before.InTable == after.InTable && before.After.TableHeader == after.After.TableHeader &&
            (!before.InTable || before.Before.TableHeader == after.Before.TableHeader) &&
            before.IsFenceOpener == after.IsFenceOpener && before.IsFenceCloser == after.IsFenceCloser &&
            before.Before.HtmlDepth - before.After.HtmlDepth == after.Before.HtmlDepth - after.After.HtmlDepth &&
            before.InMath == after.InMath && before.InHtmlTable == after.InHtmlTable && before.InHtmlPre == after.InHtmlPre &&
            before.IsToc == after.IsToc && before.IsThematicBreak == after.IsThematicBreak;
    }

    static bool SameGateRow(DocumentLineSource source, LineBlockInfo before, LineBlockInfo after) {
        if (before.IsThematicBreak != after.IsThematicBreak && !before.IsVerbatim && !after.IsVerbatim &&
            (before.Before.Setext || after.Before.Setext) && ReadSetextUnderlineLevel(source.ShortText(0)) > 0) {
            before.IsThematicBreak = after.IsThematicBreak = false;
        }
        return SamePlannedRow(before, after);
    }

    static bool SamePlannedHtmlSince(int beforeSince, int afterSince, int firstLine, int oldNumber, int newNumber) {
        if (beforeSince == 0 || afterSince == 0) return beforeSince == afterSince;
        if (beforeSince < firstLine) return afterSince == beforeSince;
        if (beforeSince == oldNumber) return afterSince == newNumber;
        return afterSince >= firstLine && afterSince < newNumber;
    }

    static bool HtmlCloserExceedsLimit(TextDocument document, DocumentLine next, int front, LineBlockInfo before, LineBlockInfo after, int newNumber, int closureLimit) {
        int afterBeforeSince = after.Before.HtmlOriginLine();
        if (before.Before.HtmlDepth > 0 && afterBeforeSince > 0 && newNumber - afterBeforeSince > HtmlLineLimit) return true;
        int afterSince = after.After.HtmlOriginLine();
        if (before.After.HtmlDepth <= 0 || afterSince <= 0) return false;
        if (newNumber - afterSince <= next.LineNumber - before.After.HtmlOriginLine()) return false;
        if (newNumber - afterSince > HtmlLineLimit) return true;
        var resolved = ResolveBlockClosure(document, next, front, before, Math.Min(closureLimit, HtmlLineLimit + 1), true);
        if (resolved.Closure != BlockClosure.Closed) return false;
        return resolved.CloserLine + (newNumber - next.LineNumber) - afterSince > HtmlLineLimit;
    }

    static bool SameGuardList(ListState a, ListState b) {
        while (a != b) {
            if (a == null || b == null || a.Indent != b.Indent || a.Content != b.Content || a.Depth != b.Depth || a.QuoteDepth != b.QuoteDepth ||
                !SameListKind(a.Ordered, a.Task, a.Delimiter, b.Ordered, b.Task, b.Delimiter)) return false;
            a = a.Parent; b = b.Parent;
        }
        return true;
    }

    internal static bool SameGuardState(BlockState before, BlockState after) {
        if (!SameGuardList(before.List, after.List)) return false;
        before.List = after.List = null;
        before.FenceStart = after.FenceStart = before.TableStart = after.TableStart = null;
        before.MathStart = after.MathStart = before.HtmlTableStart = after.HtmlTableStart = null;
        before.HtmlSince = after.HtmlSince = 0;
        before.HtmlStart = after.HtmlStart = null;
        before.HtmlOl = after.HtmlOl = null;
        before.HtmlPendingLi = after.HtmlPendingLi = new HtmlItemMarker();
        long oldHtmlMask = (1L << (before.HtmlDepth * 4)) - 1, newHtmlMask = (1L << (after.HtmlDepth * 4)) - 1;
        before.HtmlKinds &= oldHtmlMask; after.HtmlKinds &= newHtmlMask;
        return before.Equals(after);
    }

    static bool SamePlannedContinuation(BlockState before, int firstLine, int oldNumber, BlockState after, int newNumber) {
        if (!SamePlannedHtmlSince(before.HtmlOriginLine(), after.HtmlOriginLine(), firstLine, oldNumber, newNumber)) return false;
        before.List = after.List = null;
        before.ListGap = after.ListGap = before.QuoteParagraph = after.QuoteParagraph = before.Setext = after.Setext = false;
        before.Quote = after.Quote = before.ItemQuote = after.ItemQuote = before.AlertLevel = after.AlertLevel = before.ItemAlertLevel = after.ItemAlertLevel = 0;
        before.Alert = after.Alert = before.ItemAlert = after.ItemAlert = AlertKind.None;
        before.FenceStart = after.FenceStart = before.TableStart = after.TableStart = null;
        before.MathStart = after.MathStart = before.HtmlTableStart = after.HtmlTableStart = null;
        before.HtmlSince = after.HtmlSince = 0;
        before.HtmlStart = after.HtmlStart = null;
        long oldHtmlMask = (1L << (before.HtmlDepth * 4)) - 1, newHtmlMask = (1L << (after.HtmlDepth * 4)) - 1;
        before.HtmlKinds &= oldHtmlMask; after.HtmlKinds &= newHtmlMask;
        before.HtmlOl = after.HtmlOl = null;
        before.HtmlPendingLi = after.HtmlPendingLi = new HtmlItemMarker();
        return before.Equals(after);
    }

    static int StartAbove(DocumentLine start, int firstLine) {
        return start != null && start.LineNumber < firstLine ? start.LineNumber : 0;
    }
    static bool JoinsBlockAbove(LineBlockInfo placed, LineBlockInfo original, int firstLine) {
        return Joins(placed.InTable, placed.Before.TableStart ?? placed.After.TableStart, original.InTable, original.Before.TableStart ?? original.After.TableStart, firstLine) ||
            Joins(placed.InFence, placed.Before.FenceStart ?? placed.After.FenceStart, original.InFence, original.Before.FenceStart ?? original.After.FenceStart, firstLine) ||
            Joins(placed.InMath, placed.Before.MathStart ?? placed.After.MathStart, original.InMath, original.Before.MathStart ?? original.After.MathStart, firstLine) ||
            Joins(placed.InHtmlTable, placed.Before.HtmlTableStart ?? placed.After.HtmlTableStart, original.InHtmlTable, original.Before.HtmlTableStart ?? original.After.HtmlTableStart, firstLine);
    }
    static bool Joins(bool placedIn, DocumentLine placedStart, bool originalIn, DocumentLine originalStart, int firstLine) {
        int above = placedIn ? StartAbove(placedStart, firstLine) : 0;
        return above != 0 && !(originalIn && StartAbove(originalStart, firstLine) == above);
    }
    static bool PlannedBlockStructureChanges(TextDocument document, BlockCache cache, DocumentLine first, DocumentLine last, string[] rows, bool keepsLast,
        int touchedLast, int closureLimit, out int brokenCloser) {
        brokenCloser = 0;
        int front = cache.FrontMatter.EndLine;
        int nextFront = first.LineNumber > 200 ? front : PlannedFrontMatterEnd(new PlannedBlockSource(document, first, last, rows, 1, keepsLast));
        DocumentLine begin = PlannedLookback(document, first);
        if (front != nextFront && (first.LineNumber <= front || first.LineNumber <= nextFront)) begin = document.GetLineByNumber(1);
        BlockState state = cache.Before(begin.LineNumber);
        for (DocumentLine line = begin; line != null && line != first; line = line.NextLine) {
            int number = line.LineNumber;
            var oldSource = new DocumentLineSource(document, line);
            var newSource = new PlannedBlockSource(document, first, last, rows, number, keepsLast);
            var oldBlock = GateBlock(oldSource, front, cache.Before(number), cache.After(number));
            var newBlock = GateBlock(newSource, nextFront, state);
            if (!SameGateRow(oldSource, oldBlock, newBlock)) return true;
            state = newBlock.After;
        }
        int index = 0;
        DocumentLine next = keepsLast ? last : last.NextLine;
        var firstBefore = GateBlock(new DocumentLineSource(document, first), front, cache.Before(first.LineNumber), cache.After(first.LineNumber));
        bool staysInTableAbove = firstBefore.InTable && StartAbove(firstBefore.Before.TableStart ?? firstBefore.After.TableStart, first.LineNumber) != 0;
        int placedCount = rows.Length - (keepsLast ? 1 : 0);
        for (; index < placedCount; index++) {
            var source = new PlannedBlockSource(document, first, last, rows, first.LineNumber + index, keepsLast);
            var placed = GateBlock(source, nextFront, state);
            if (JoinsBlockAbove(placed, firstBefore, first.LineNumber)) return true;
            if (index == 0 && staysInTableAbove && !placed.InTable && (rows[0].Length > 0 || placedCount > 1)) return true;
            if (next == null && index == 0 && LeavesLookaheadOpener(firstBefore, placed, source)) return true;
            state = placed.After;
        }
        var oldTail = cache.Before(last.LineNumber);
        var oldEnd = cache.After(last.LineNumber);
        bool fenceBroken = state.Fence != '\0' && state.FenceStart != null &&
            (state.FenceStart == oldTail.FenceStart || state.FenceStart == firstBefore.FenceOpener);
        if (next == null) {
            var newHead = new PlannedBlockSource(document, first, last, rows, 1, keepsLast);
            return (oldEnd.Fence == '\0' && fenceBroken) ||
                OriginalHtmlClosed(document, front, first, last, firstBefore, oldTail, oldEnd, state, closureLimit) ||
                (front > 0 && FrontMatterCandidate(newHead, nextFront));
        }
        var oldNext = new DocumentLineSource(document, next);
        var before = GateBlock(oldNext, front, cache.Before(next.LineNumber), cache.After(next.LineNumber));
        int newNumber = first.LineNumber + index;
        var after = GateBlock(new PlannedBlockSource(document, first, last, rows, newNumber, keepsLast), nextFront, state);
        if (SameGateRow(oldNext, before, after) &&
            SamePlannedContinuation(before.After, first.LineNumber, next.LineNumber, after.After, newNumber) &&
            !HtmlCloserExceedsLimit(document, next, front, before, after, newNumber, closureLimit)) return false;
        if (before.InTable) return true;
        int opener = BlockOpeningBefore(before);
        bool openerTouched = opener >= first.LineNumber && opener <= touchedLast && opener < next.LineNumber;
        bool outerHtml = openerTouched && before.Before.HtmlDepth > 0 &&
            !before.InFrontMatter && !before.InMath && !before.InHtmlTable && !before.InFence;
        var resolved = ResolveBlockClosure(document, next, front, before, closureLimit, outerHtml);
        if (resolved.Closure == BlockClosure.Closed && resolved.CloserLine > last.LineNumber &&
            openerTouched) brokenCloser = resolved.CloserLine;
        if (resolved.Closure != BlockClosure.Unclosed) return true;
        return (fenceBroken && before.Before.FenceStart != state.FenceStart) ||
            OriginalHtmlClosed(document, front, first, last, firstBefore, oldTail, oldEnd, state, closureLimit);
    }

    static bool OriginalHtmlClosed(TextDocument document, int front, DocumentLine first, DocumentLine last,
        LineBlockInfo firstBefore, BlockState oldTail, BlockState oldEnd, BlockState state, int closureLimit) {
        BlockState originalHtml = oldTail.HtmlDepth > oldEnd.HtmlDepth ? oldTail :
            firstBefore.Before.HtmlDepth > firstBefore.After.HtmlDepth ? firstBefore.Before : firstBefore.After;
        int origin = originalHtml.HtmlOriginLine();
        if (originalHtml.HtmlDepth == 0 || state.HtmlDepth == 0 || origin != state.HtmlOriginLine()) return false;
        if (originalHtml.HtmlDepth <= oldEnd.HtmlDepth && origin == oldEnd.HtmlOriginLine()) return false;
        if (oldTail.HtmlDepth > oldEnd.HtmlDepth && last.LineNumber - origin <= HtmlLineLimit) return true;
        int limit = Math.Max(closureLimit, HtmlLineLimit + 1);
        return ResolveBlockClosure(document, first, front, firstBefore, limit, false).Closure == BlockClosure.Closed ||
            (state.HtmlDepth < originalHtml.HtmlDepth && ResolveBlockClosure(document, first, front, firstBefore, limit, true).Closure == BlockClosure.Closed);
    }

    static int BlockOpeningBefore(LineBlockInfo block) {
        if (block.InFrontMatter) return 1;
        DocumentLine opener = block.InMath ? block.Before.MathStart : block.InHtmlTable ? block.Before.HtmlTableStart :
            block.InFence ? block.Before.FenceStart : null;
        if (block.InMath || block.InHtmlTable || block.InFence) return opener != null ? opener.LineNumber : 0;
        int afterOrigin = block.After.HtmlOriginLine(), beforeOrigin = block.Before.HtmlOriginLine();
        return afterOrigin != 0 && afterOrigin != beforeOrigin ? 0 : beforeOrigin;
    }

    static bool LeavesLookaheadOpener(LineBlockInfo before, LineBlockInfo after, PlannedBlockSource source) {
        if (before.Before.Math == 0 && before.After.Math > 0 && !after.InMath) {
            BlockClosure closure;
            MathOpenAt(source, after.Before, Math.Min(KeystrokeBlockScanLimit, MathRender.BlockLines), out closure);
            return closure == BlockClosure.Unclosed || closure == BlockClosure.Unknown;
        }
        if (before.Before.HtmlTable == 0 && before.After.HtmlTable > 0 && !after.InHtmlTable) {
            BlockClosure closure;
            HtmlTableOpenAt(source, after.Before, Math.Min(KeystrokeBlockScanLimit, HtmlTableModel.BlockLines - 1), out closure);
            return closure == BlockClosure.Unclosed || closure == BlockClosure.Unknown;
        }
        return false;
    }

    struct PlacementRow {
        internal LineBlockInfo Block;
        internal int Heading, Setext, List, Quote;
        internal string Html;
        internal bool Standalone { get { return Block.IsVerbatim || Block.InTable || Block.IsThematicBreak || Block.IsToc ||
            Heading != 0 || Setext != 0 || List != 0 || Quote != 0 || Html != null; } }
    }
    static PlacementRow PlacementShape<TSource>(TSource source, int front, BlockState before)
        where TSource : struct, IBlockLineSource {
        return PlacementShape(source, GateBlock(source, front, before), null);
    }
    static PlacementRow PlacementShape<TSource>(TSource source, LineBlockInfo block, string text)
        where TSource : struct, IBlockLineSource {
        var row = new PlacementRow { Block = block };
        if (row.Block.IsVerbatim || row.Block.InTable || source.LineLength(0) > ParseLimit) return row;
        if (text == null) text = source.ShortText(0);
        var quote = QuoteMarkers(text);
        ListPrefix list;
        row.Quote = quote.Depth;
        bool listed = ReadList(text, quote.BodyStart, out list);
        if (listed) row.List = list.Delimiter;
        HeadingRange heading;
        if (TryAtxHeadingAt(text, SkipHeadingSpace(text, listed ? list.Body : quote.BodyStart), out heading)) row.Heading = heading.Level;
        if (row.Block.After.Setext) row.Setext = ReadSetextUnderlineLevel(source.ShortText(1));
        if (block.Before.Setext && row.Setext == 0) row.Setext = ReadSetextUnderlineLevel(text);
        int tagStart;
        InlineHtml.Tag tag = InlineHtml.BlockTagLine(text, out tagStart), sumTag;
        if (tag != null || MarkdownPlainText.SingleLineHtmlBlock(text, out tag) || InlineHtml.DetailsSummaryLine(text, out tag, out sumTag)) row.Html = tag.Name;
        return row;
    }
    static bool SamePlacementShape(PlacementRow expected, PlacementRow actual) {
        return SamePlannedRow(expected.Block, actual.Block) && expected.Heading == actual.Heading && expected.Setext == actual.Setext &&
            expected.List == actual.List && expected.Quote == actual.Quote && expected.Html == actual.Html;
    }
    static int BlockGapSide(TextDocument document, BlockCache cache, DocumentLine line) {
        if (line.Length != 0) return 0;
        int number = line.LineNumber;
        var block = GateBlock(new DocumentLineSource(document, line), cache.FrontMatter.EndLine, cache.Before(number), cache.After(number));
        if (block.IsVerbatim) return 0;
        return (line.NextLine != null && cache.After(number + 1).TableHeader ? 2 : 0) | (block.Before.Table ? 1 : 0);
    }
    static bool PlacementCutsSpan(Session session, DocumentLine line, int offset) {
        if (offset <= line.Offset || offset >= line.EndOffset) return false;
        LineInfo info = session.Info(line);
        if (info.Code || info.Delimiter || info.SetextUnderline > 0 || info.FenceLine || info.Text == null || info.Text.Length != line.Length) return false;
        int at = offset - line.Offset;
        return MarkdownInlineSpans.Build(info, info.Text).Exists(s => s.OpenStart < at &&
            at < (s.Kind == MarkdownInlineSpans.SpanKind.Atomic ? s.OpenStart + s.OpenLen : s.CloseStart + s.CloseLen));
    }
    static CommandResult PlanBlockPlacement(TextDocument document, BlockCache cache, int start, int length, string payload, string newline,
        bool keepOpenTableGap, bool literal, bool linewise, bool atBlockEdge, Session session) {
        if (String.IsNullOrEmpty(payload) || start < 0 || length < 0 || start > document.TextLength - length) return null;
        int end = start + length;
        DocumentLine first = document.GetLineByOffset(start), last = document.GetLineByOffset(end);
        int front = cache.FrontMatter.EndLine;
        var original = GateBlock(new DocumentLineSource(document, first), front, cache.Before(first.LineNumber), cache.After(first.LineNumber));
        bool aboveOpener = linewise && length == 0 && start == first.Offset && original.OpensVerbatim;
        if (original.BlocksStructuralEditing && !aboveOpener || (original.InTable && !((linewise && start == first.Offset && original.After.TableHeader) ||
            (atBlockEdge && length == 0 && start == first.EndOffset)))) return null;
        string prefix = document.GetText(first.Offset, start - first.Offset), suffix = document.GetText(end, last.EndOffset - end);
        string[] lines = MarkdownInlineSpans.PasteLines(payload);
        var shape = new PlacementRow[lines.Length];
        BlockState state = new BlockState();
        int tail = lines.Length - 1;
        bool terminalBreak = tail > 0 && lines[tail].Length == 0;
        if (terminalBreak) tail--;
        if (!literal) for (int i = 0; i < lines.Length; i++) {
            shape[i] = PlacementShape(new LinesBlockSource(lines, i), 0, state);
            state = shape[i].Block.After;
        }
        bool left = shape[0].Standalone, right = shape[tail].Standalone;
        int beforeMin = left && prefix.Length > 0 ? 1 : 0;
        int afterMin = right && suffix.Length > 0 && !terminalBreak ? 1 : 0;
        if (shape[0].Block.InTable && !linewise && prefix.Length > 0) beforeMin++;
        if (shape[tail].Block.InTable && !linewise && (suffix.Length > 0 || last.NextLine != null && last.NextLine.Length > 0))
            afterMin += terminalBreak && suffix.Length == 0 ? 0 : 1;
        if (keepOpenTableGap && first == last) {
            int side = BlockGapSide(document, cache, first);
            if ((side & 2) != 0) afterMin = Math.Max(afterMin, 1);
            if ((side & 1) != 0) beforeMin = Math.Max(beforeMin, 1);
        }
        if (!linewise && !left && !right && beforeMin == 0 && afterMin == 0 && first == last &&
            !original.Before.Table && (last.NextLine == null || !cache.After(last.NextLine.LineNumber).TableHeader)) return null;
        for (int breaks = beforeMin + afterMin; breaks <= 4; breaks++) for (int before = beforeMin; before <= Math.Min(2, breaks - afterMin); before++) {
            int after = breaks - before;
            if (after > 2 || before > beforeMin && prefix.Length > 0 && !left || after > afterMin && suffix.Length > 0 && !right) continue;
            string lead = before == 2 ? newline + newline : before == 1 ? newline : string.Empty;
            string trail = after == 2 ? newline + newline : after == 1 ? newline : string.Empty;
            string insert = lead + payload + trail;
            var edits = new[] { new SourceEdit(start, length, insert) };
            string placed = prefix + insert + suffix;
            string[] rows = null;
            int selection = start + lead.Length + payload.Length + (linewise ? trail.Length : 0);
            bool balance = session != null && !literal && !linewise && !original.InTable;
            if (balance && first != last && breaks > 0) {
                int at, removed, caret;
                string replacement;
                bool planned = session.PlanSelectionReplace(start, end, insert, out at, out removed, out replacement, out caret);
                if (!planned && session.Options.HideMarkers) {
                    if (suffix.Length > 0 && PlacementCutsSpan(session, last, end)) continue;
                    if (PlacementCutsSpan(session, first, start)) {
                        if (suffix.Length > 0 || !session.PlanSelectionReplace(start, first.EndOffset, insert, out at, out removed, out replacement, out caret)) continue;
                        int kept = first.EndOffset - (at + removed);
                        if (kept < 0 || at < first.Offset || at > first.EndOffset) continue;
                        replacement += document.GetText(at + removed, kept);
                        if (at == start && replacement == insert) continue;
                        removed = end - at;
                        planned = true;
                    }
                }
                if (planned && (at != start || removed != length || replacement != insert)) {
                    int stop = at + removed;
                    if (at < first.Offset || at > first.EndOffset || stop < last.Offset || stop > last.EndOffset) continue;
                    string updated = document.GetText(first.Offset, at - first.Offset) + replacement + document.GetText(stop, last.EndOffset - stop);
                    if (updated != placed) {
                        rows = MarkdownInlineSpans.PasteLines(updated);
                        if (rows.Length != MarkdownInlineSpans.PasteLines(placed).Length) continue;
                        edits[0] = new SourceEdit(at, removed, replacement);
                        selection = caret;
                    }
                }
            }
            if (PlacementStructureGate(document, cache, edits)) continue;
            if (rows == null) rows = MarkdownInlineSpans.PasteLines(placed);
            if (!PlacementKeepsShape(document, cache, first, last, rows, shape, tail, before, after, suffix, literal, linewise)) continue;
            if (!linewise && before == 0 && after == 0) return null;
            if (balance && first == last) {
                LineInfo info = session.Info(first);
                if (info.Text != null && info.Text.Length == first.Length && insert.IndexOfAny(new[] { '\r', '\n' }) >= 0) {
                    var balanced = MainWindow.PlanSpanBalancedPaste(info, first.Offset, start - first.Offset, length, insert, newline, false, false, null);
                    if (balanced != null && !PlacementStructureGate(document, cache, balanced.Edits) &&
                        BalancedKeepsShape(document, cache, first, balanced.Edits, rows.Length, shape, tail, before, after, suffix)) return balanced;
                }
            }
            var result = new CommandResult { SelectionStart = selection };
            result.Edits.Add(edits[0]);
            return result;
        }
        return new CommandResult { SelectionStart = start, SelectionLength = length };
    }

    static bool PlacementStructureGate(TextDocument document, BlockCache cache, IList<SourceEdit> edits) {
        var ordered = new List<SourceEdit>(edits);
        if (ordered.Count > 1) ordered.Sort(delegate(SourceEdit a, SourceEdit b) { return a.Offset.CompareTo(b.Offset); });
        if (!RectangleSelectionHelper.JoinsNewline(document, ordered)) return Session.StructureGate(document, cache, ordered);
        var candidate = new CommandResult();
        for (int i = ordered.Count - 1; i >= 0; i--) candidate.Edits.Add(ordered[i]);
        List<DocumentHistory.Edit> parts;
        try { parts = MainWindow.PrepareCommandParts(document, candidate); }
        catch (ArgumentException) { return true; }
        var effective = new List<SourceEdit>(parts.Count);
        for (int i = 0; i < parts.Count; i++) effective.Add(new SourceEdit(parts[i].At, parts[i].Removed.Length, parts[i].Inserted));
        return Session.StructureGate(document, cache, effective);
    }

    static bool PlacementKeepsShape(TextDocument document, BlockCache cache, DocumentLine first, DocumentLine last,
        string[] rows, PlacementRow[] shape, int tail, int before, int after, string suffix, bool literal, bool linewise) {
        int front = cache.FrontMatter.EndLine;
        BlockState state = cache.Before(first.LineNumber);
        for (int i = 0; i < rows.Length; i++) {
            var placed = PlacementShape(new PlannedBlockSource(document, first, last, rows, first.LineNumber + i, false), front, state);
            state = placed.Block.After;
            int p = i - before;
            if (p >= 0 && p <= tail) {
                if (!literal && shape[p].Standalone && !SamePlacementShape(shape[p], placed)) return false;
                if (!shape[p].Block.InTable && placed.Block.InTable) return false;
            }
            if (i == rows.Length - 1 && suffix.Length > 0 && (before != 0 || after != 0)) {
                var old = GateBlock(new DocumentLineSource(document, last), front, cache.Before(last.LineNumber), cache.After(last.LineNumber));
                if (!SamePlannedRow(old, placed.Block) || !linewise && after != 0 &&
                    ((old.After.List == null && state.List != null) || state.Quote > old.After.Quote)) return false;
            }
        }
        return true;
    }

    static bool BalancedKeepsShape(TextDocument document, BlockCache cache, DocumentLine line, IList<SourceEdit> edits,
        int rowCount, PlacementRow[] shape, int tail, int before, int after, string suffix) {
        var ordered = new List<SourceEdit>(edits);
        ordered.Sort(delegate(SourceEdit a, SourceEdit b) { return b.Offset.CompareTo(a.Offset); });
        string text = document.GetText(line.Offset, line.Length);
        foreach (SourceEdit edit in ordered) {
            int at = edit.Offset - line.Offset;
            if (at < 0 || at + edit.Length > text.Length) return false;
            text = text.Substring(0, at) + (edit.Text ?? string.Empty) + text.Substring(at + edit.Length);
        }
        string[] rows = MarkdownInlineSpans.PasteLines(text);
        return rows.Length == rowCount && PlacementKeepsShape(document, cache, line, line, rows, shape, tail, before, after, suffix, false, false);
    }

    internal static bool PlacementKeepsShape(TextDocument document, BlockCache cache, IList<SourceEdit> edits, SourceEdit primary) {
        if (PlacementStructureGate(document, cache, edits)) return false;
        int end = primary.Offset + primary.Length;
        DocumentLine first = document.GetLineByOffset(primary.Offset), last = document.GetLineByOffset(end);
        string prefix = document.GetText(first.Offset, primary.Offset - first.Offset);
        string suffix = document.GetText(end, last.EndOffset - end);
        string[] rows = MarkdownInlineSpans.PasteLines(prefix + primary.Text + suffix);
        var shape = new PlacementRow[rows.Length];
        BlockState state = new BlockState();
        for (int i = 0; i < rows.Length; i++) {
            shape[i] = PlacementShape(new LinesBlockSource(rows, i), 0, state);
            state = shape[i].Block.After;
        }
        return PlacementKeepsShape(document, cache, first, last, rows, shape, rows.Length - 1, 0, 0, suffix, false, false);
    }

    internal enum LineOrderRefusal { None, Structure, Mixed, Dependent, Spanning, Position }

    internal static LineOrderRefusal CheckLineOrder(TextDocument document, int first, int last, string[] rows, int[] origin, string[] original) {
        int front;
        BlockCache attached = AttachedBlocks(document, out front);
        if (attached != null) return CheckLineOrder(document, attached, first, last, rows, origin, MaxQuoteMarkers, original);
        using (var cache = new BlockCache(document)) return CheckLineOrder(document, cache, first, last, rows, origin, MaxQuoteMarkers, original);
    }
    static LineOrderRefusal CheckLineOrder(TextDocument document, BlockCache cache, int first, int last, string[] rows, int[] origin, int quoteLevels, string[] original = null) {
        PlacementRow[] shape;
        PlacementRow model;
        LineOrderRefusal refusal = ReadLineOrder(document, cache, first, last, original, out shape, out model);
        if (refusal != LineOrderRefusal.None) return refusal;
        DocumentLine firstLine = document.GetLineByNumber(first), lastLine = document.GetLineByNumber(last);
        if (model.Quote > 0) {
            if (quoteLevels > 0) {
                refusal = CheckQuotedLineOrder(document, cache, firstLine, lastLine, rows, origin, quoteLevels - 1);
                if (refusal != LineOrderRefusal.None) return refusal;
            }
        } else if (model.List == 0) {
            if (original == null) {
                original = new string[last - first + 1];
                DocumentLine line = firstLine;
                for (int i = 0; i < original.Length; i++, line = line.NextLine) original[i] = ShortText(document, line);
            }
            List<string> above = ParagraphBeyond(document, cache, firstLine, true), below = ParagraphBeyond(document, cache, lastLine, false);
            if (InlineSpansLines(original, above, below)) return LineOrderRefusal.Spanning;
            if (InlineSpansLines(rows, above, below)) return LineOrderRefusal.Position;
        }
        return KeepsLineOrder(document, cache, firstLine, lastLine, rows, origin, shape) ? LineOrderRefusal.None : LineOrderRefusal.Position;
    }
    static LineOrderRefusal ReadLineOrder(TextDocument document, BlockCache cache, int first, int last, string[] original, out PlacementRow[] shape, out PlacementRow model) {
        int front = cache.FrontMatter.EndLine, quoteGap = 0;
        int count = last - first + 1;
        shape = new PlacementRow[1];
        model = new PlacementRow();
        bool found = false, mixed = false, dependent = false;
        ListState item = null;
        HtmlCommentAbove comments = null;
        DocumentLine line = document.GetLineByNumber(first), lastLine = line;
        if (OwnedByFootnote(line, ShortText(document, line), document)) return LineOrderRefusal.Structure;
        for (int i = 0; i < count; i++, lastLine = line, line = line.NextLine) {
            string text = original != null && line.Length <= ParseLimit ? original[i] : ShortText(document, line);
            var source = new DocumentLineSource(document, line);
            var before = cache.Before(first + i);
            var block = i == count - 1 && !cache.IsKnown(last) ? GateBlock(source, front, before)
                : BuildLineBlockInfo(source, ref text, front, before, cache.After(first + i));
            var row = PlacementShape(source, block, text);
            if (i > 0 && shape.Length == 1 && !SameLineOrderRow(shape[0], row)) {
                Array.Resize(ref shape, count);
                for (int k = 1; k < i; k++) shape[k] = shape[0];
            }
            if (i == 0 || shape.Length > 1) shape[i] = row;
            int tagStart;
            if (line.Length > ParseLimit || block.IsVerbatim || block.InTable || block.IsThematicBreak || block.IsToc || row.Heading != 0 || row.Html != null ||
                InlineHtml.LeadingBlockTag(text, out tagStart) != null || block.Before.HtmlDepth > 0 || block.After.HtmlDepth > 0 || block.After.HtmlPendingLi.Kind != 0 ||
                ReferenceTable.CanDefine(block) && PossibleDefinitionText(text, true)) return LineOrderRefusal.Structure;
            if (row.Setext != 0) {
                if (i < count - 1 || ReadSetextUnderlineLevel(text) != 0) return LineOrderRefusal.Structure;
                dependent = true;
            }
            int close = text.IndexOf("-->", StringComparison.Ordinal), open = text.IndexOf("<!--", StringComparison.Ordinal);
            if (open >= 0 && close < open && BlankLine(text.Substring(0, open))) return LineOrderRefusal.Structure;
            if (close >= 0 && open < 0) {
                if (comments == null) comments = new HtmlCommentAbove(document, first - HtmlTableModel.BlockLines, cache);
                if (comments.StartsInComment(line)) return LineOrderRefusal.Structure;
            }
            if (BlankLine(text, QuoteMarkers(text).BodyStart)) {
                if (row.Quote == 0) continue;
                if (quoteGap != 0 && quoteGap != row.Quote) mixed = true;
                quoteGap = row.Quote;
                continue;
            }
            if (row.List != 0) {
                item = block.After.List;
                if (item == null) return LineOrderRefusal.Structure;
                if (block.After.ItemQuote != 0) mixed = true;
            } else if (block.After.List != null || block.After.ItemQuote != 0 || block.After.Quote != row.Quote) mixed = true;
            if (!found) { model = row; found = true; }
            else if (model.List != row.List || model.Quote != row.Quote || !SameLineOrderList(model.Block.After.List, block.After.List)) mixed = true;
        }
        if (mixed || quoteGap != 0 && found && quoteGap != model.Quote) return LineOrderRefusal.Mixed;
        return dependent || FollowsLineOrder(document, cache, lastLine, model.Quote > 0, item) ? LineOrderRefusal.Dependent : LineOrderRefusal.None;
    }
    static bool FollowsLineOrder(TextDocument document, BlockCache cache, DocumentLine last, bool quoted, ListState item) {
        for (DocumentLine line = last.NextLine; line != null; line = line.NextLine) {
            var row = PlacementShape(new DocumentLineSource(document, line), cache.FrontMatter.EndLine, cache.Before(line.LineNumber));
            if (quoted && line == last.NextLine && !row.Block.IsVerbatim && row.Quote == 0 && row.Block.After.Quote > 0) return true;
            string text = ShortText(document, line);
            if (!row.Block.IsVerbatim && BlankLine(text, quoted ? QuoteMarkers(text).BodyStart : 0)) continue;
            ListState owner = row.Block.After.List;
            if (row.List != 0 && owner != null) owner = owner.Parent;
            for (; item != null && owner != null; owner = owner.Parent) if (owner.Same(item)) return true;
            return false;
        }
        return false;
    }
    static bool KeepsLineOrder(TextDocument document, BlockCache cache, DocumentLine first, DocumentLine last, string[] rows, int[] origin, PlacementRow[] shape) {
        int front = cache.FrontMatter.EndLine, number = first.LineNumber;
        int nextFront = number > 200 ? front : PlannedFrontMatterEnd(new PlannedBlockSource(document, first, last, rows, 1, false));
        if (front != nextFront || OwnedByFootnote(first, rows[0], document)) return false;
        BlockState state = cache.Before(number);
        var source = new PlannedBlockSource(document, first, last, rows, number, false);
        for (int i = 0; i < rows.Length; i++, number++, source.Advance()) {
            var placed = PlacementShape(source, front, state);
            if (rows[i].Length > ParseLimit || !SameLineOrderRow(shape[shape.Length == 1 ? 0 : origin[i]], placed)) return false;
            state = placed.Block.After;
        }
        for (DocumentLine line = last.NextLine; line != null; line = line.NextLine, number++) {
            var expected = PlacementShape(new DocumentLineSource(document, line), front, cache.Before(line.LineNumber));
            var placed = PlacementShape(new PlannedBlockSource(document, first, last, rows, number, false), front, state);
            if (!SameLineOrderRow(expected, placed)) return false;
            if (expected.Block.IsVerbatim || !BlankLine(ShortText(document, line))) break;
            state = placed.Block.After;
        }
        return !PlacementStructureGate(document, cache, new[] { new SourceEdit(first.Offset, last.EndOffset - first.Offset, String.Join("\r\n", rows)) });
    }
    internal static bool KeepsListOwnership(TextDocument document, List<SourceEdit> removal, List<SourceEdit> renumbered) {
        int front;
        BlockCache attached = AttachedBlocks(document, out front);
        if (attached != null) return KeepsListOwnership(document, attached, removal, renumbered);
        using (var cache = new BlockCache(document)) return KeepsListOwnership(document, cache, removal, renumbered);
    }
    static bool KeepsListOwnership(TextDocument document, BlockCache cache, List<SourceEdit> removal, List<SourceEdit> renumbered) {
        SourceEdit[] kept = MarkdownCommands.AscendingEdits(removal), numbered = MarkdownCommands.AscendingEdits(renumbered);
        SourceEdit keptEnd = kept[kept.Length - 1], numberedEnd = numbered[numbered.Length - 1];
        DocumentLine first = document.GetLineByOffset(Math.Min(kept[0].Offset, numbered[0].Offset));
        DocumentLine last = document.GetLineByOffset(Math.Max(keptEnd.Offset + keptEnd.Length, numberedEnd.Offset + numberedEnd.Length));
        string text = document.GetText(first.Offset, last.EndOffset - first.Offset);
        string[] expectedRows = MarkdownInlineSpans.PasteLines(MarkdownCommands.ApplyOrderedEdits(text, first.Offset, kept, 0, kept.Length));
        string[] rows = MarkdownInlineSpans.PasteLines(MarkdownCommands.ApplyOrderedEdits(text, first.Offset, numbered, 0, numbered.Length));
        if (rows.Length != expectedRows.Length) return false;
        int front = cache.FrontMatter.EndLine, firstNumber = first.LineNumber;
        BlockState before = cache.Before(firstNumber), after = before;
        for (int number = firstNumber; ; number++) {
            var source = new PlannedBlockSource(document, first, last, rows, number, false);
            if (number - firstNumber >= rows.Length && (SameGuardState(before, after) || !source.HasLine(0))) return true;
            var expected = PlacementShape(new PlannedBlockSource(document, first, last, expectedRows, number, false), front, before);
            var placed = PlacementShape(source, front, after);
            if (!SameLineOrderRow(expected, placed, true)) return false;
            before = expected.Block.After;
            after = placed.Block.After;
        }
    }
    static bool SameLineOrderRow(PlacementRow expected, PlacementRow actual, bool renumbered = false) {
        BlockState a = expected.Block.After, b = actual.Block.After;
        return SamePlacementShape(expected, actual) && a.Setext == b.Setext && a.Quote == b.Quote && a.QuoteParagraph == b.QuoteParagraph &&
            a.ItemQuote == b.ItemQuote && a.Alert == b.Alert && a.AlertLevel == b.AlertLevel && a.ItemAlert == b.ItemAlert && a.ItemAlertLevel == b.ItemAlertLevel &&
            a.HtmlDepth == b.HtmlDepth && a.Fence == b.Fence && a.Math == b.Math && a.HtmlTable == b.HtmlTable && SameLineOrderList(a.List, b.List, renumbered);
    }
    static bool SameLineOrderList(ListState a, ListState b, bool renumbered = false) {
        for (; a != b; a = a.Parent, b = b.Parent) {
            if (a == null || b == null || (renumbered ? a.Number != b.Number : a.Indent != b.Indent) || a.Depth != b.Depth || a.QuoteDepth != b.QuoteDepth ||
                !SameListKind(a.Ordered, a.Task, a.Delimiter, b.Ordered, b.Task, b.Delimiter)) return false;
        }
        return true;
    }
    static bool OwnedByFootnote(DocumentLine line, string text, TextDocument document) {
        if (ReferenceTable.FootnoteContinuationStart(text) < 0) return false;
        for (line = line.PreviousLine; line != null; line = line.PreviousLine) {
            string above = ShortText(document, line);
            if (ReferenceTable.FootnoteContinuationStart(above) >= 0) continue;
            string id, body; bool note;
            return MarkdownPlainText.TryDefinition(above, out id, out body, out note) && note;
        }
        return false;
    }
    static string StripQuoteLevel(string text) {
        QuotePrefix quote = QuoteMarkers(text);
        return quote.Depth > 0 ? text.Substring(quote.FirstBodyStart) : text.TrimStart(' ', '\t');
    }
    static LineOrderRefusal CheckQuotedLineOrder(TextDocument document, BlockCache cache, DocumentLine first, DocumentLine last, string[] rows, int[] origin, int quoteLevels) {
        DocumentLine top = first, bottom = last;
        while (top.PreviousLine != null && cache.After(top.LineNumber - 1).Quote > 0) top = top.PreviousLine;
        while (bottom.NextLine != null && cache.After(bottom.LineNumber + 1).Quote > 0) bottom = bottom.NextLine;
        var text = new StringBuilder("\n");
        for (DocumentLine line = top; ; line = line.NextLine) {
            text.Append(StripQuoteLevel(document.GetText(line.Offset, line.Length)));
            if (line == bottom) break;
            text.Append('\n');
        }
        var inner = new string[rows.Length];
        for (int i = 0; i < rows.Length; i++) inner[i] = StripQuoteLevel(rows[i]);
        int shift = top.LineNumber - 2;
        var quoted = new TextDocument(text.ToString());
        using (var quotedCache = new BlockCache(quoted))
            return CheckLineOrder(quoted, quotedCache, first.LineNumber - shift, last.LineNumber - shift, inner, origin, quoteLevels);
    }
    static List<string> ParagraphBeyond(TextDocument document, BlockCache cache, DocumentLine from, bool up) {
        var result = new List<string>();
        for (DocumentLine line = up ? from.PreviousLine : from.NextLine; line != null; line = up ? line.PreviousLine : line.NextLine) {
            string text = ShortText(document, line);
            if (line.Length > ParseLimit || BlankLine(text)) break;
            var row = PlacementShape(new DocumentLineSource(document, line), cache.FrontMatter.EndLine, cache.Before(line.LineNumber));
            if (row.Standalone || row.Block.After.List != null || row.Block.After.Quote > 0) break;
            result.Add(text);
        }
        if (up) result.Reverse();
        return result;
    }
    static bool InlineSpansLines(string[] rows, List<string> above, List<string> below) {
        var run = new List<string>(above);
        int first = run.Count;
        foreach (string row in rows) {
            if (!BlankLine(row)) { run.Add(row); continue; }
            if (InlineSpansLines(run, first, run.Count)) return true;
            run.Clear();
            first = 0;
        }
        int end = run.Count;
        run.AddRange(below);
        return InlineSpansLines(run, first, end);
    }
    static bool InlineSpansLines(List<string> run, int first, int stop) {
        if (first == stop || run.Count < 2 || !run.Exists(delegate(string line) { return line.IndexOfAny(new[] { '*', '_', '~', '=', '`', '<', '$', '[' }) >= 0; })) return false;
        int index = 0, end = run[0].Length;
        foreach (InlineToken token in InlineTokens(String.Join(" ", run), limit: int.MaxValue, conservativeReferences: true)) {
            while (token.Start > end) end += 1 + run[++index].Length;
            if (index >= stop) return false;
            int last = index;
            for (int reach = end; token.End > reach; reach += 1 + run[last].Length) last++;
            if (last > index && last >= first) return true;
        }
        return false;
    }

    static LineBlockInfo GateBlock<TSource>(TSource source, int front, BlockState before, BlockState? after = null)
        where TSource : struct, IBlockLineSource {
        string text = null; bool sawHtml;
        BlockState state = after ?? StepBlockCore(source, before, front, false, out sawHtml, out text);
        return BuildLineBlockInfo(source, ref text, front, before, state);
    }

    struct RingLineEntry {
        internal int Number;
        internal int Offset;
        internal int Length;
        internal string Text;
        internal bool Pipe;
        internal bool NonWhitePastCap;
        internal bool BacktickPastCap;
    }

    sealed class StreamRingBuffer : IDisposable {
        const int RingCapacity = HtmlLineLimit + HtmlTableModel.BlockLines + 2;
        const int MaxLineChars = HtmlTableModel.SourceLimit;
        sealed class Buffers {
            internal readonly RingLineEntry[] Rows = new RingLineEntry[RingCapacity];
            internal readonly char[] Chunk = new char[8192];
        }
        [ThreadStatic] static Buffers available;
        readonly Buffers buffers;
        internal readonly ITextSource Source;
        readonly TextReader reader;
        readonly CancellationToken cancellation;
        readonly RingLineEntry[] ring;
        readonly char[] chunk;
        int head, count, chunkStart, chunkPos, chunkLen, nextNumber = 1, curOffset;
        bool eof, previousCR, pipe, nonWhitePastCap, backtickPastCap;

        internal StreamRingBuffer(ITextSource source, CancellationToken cancellation) {
            Source = source;
            reader = source.CreateReader();
            this.cancellation = cancellation;
            buffers = available ?? new Buffers();
            available = null;
            ring = buffers.Rows;
            chunk = buffers.Chunk;
        }

        void PushLine(int end) {
            int tail = (head + count) % RingCapacity;
            ring[tail] = new RingLineEntry {
                Number = nextNumber++,
                Offset = curOffset,
                Length = end - curOffset,
                Pipe = pipe,
                NonWhitePastCap = nonWhitePastCap,
                BacktickPastCap = backtickPastCap
            };
            count++;
            pipe = false;
            nonWhitePastCap = false;
            backtickPastCap = false;
        }

        internal bool Ensure(int lookahead) {
            if (lookahead < 0 || lookahead >= RingCapacity) return false;
            while (count <= lookahead && !eof) {
                if (chunkPos >= chunkLen) {
                    cancellation.ThrowIfCancellationRequested();
                    chunkStart += chunkLen;
                    chunkLen = reader.Read(chunk, 0, chunk.Length);
                    chunkPos = 0;
                    if (chunkLen == 0) {
                        PushLine(chunkStart);
                        eof = true;
                        break;
                    }
                }
                if (previousCR) {
                    previousCR = false;
                    if (chunk[chunkPos] == '\n') { chunkPos++; curOffset++; continue; }
                }
                int p = chunkPos;
                while (p < chunkLen) {
                    char c = chunk[p];
                    if (c == '\r' || c == '\n' || c == '\u2028' || c == '\u2029') break;
                    if (c == '|') pipe = true;
                    p++;
                }
                int cap = MaxLineChars - (chunkStart - curOffset);
                if (p > cap) {
                    for (int i = Math.Max(chunkPos, cap); i < p; i++) {
                        char c = chunk[i];
                        if (c != ' ' && c != '\t') nonWhitePastCap = true;
                        if (c == '`') backtickPastCap = true;
                    }
                }
                chunkPos = p;
                if (p == chunkLen) continue;
                PushLine(chunkStart + p);
                previousCR = chunk[p] == '\r';
                curOffset = chunkStart + ++chunkPos;
            }
            return lookahead < count;
        }

        internal RingLineEntry At(int lookahead) { return ring[(head + lookahead) % RingCapacity]; }
        internal char Character(int offset) {
            int i = offset - chunkStart;
            return i >= 0 && i < chunkLen ? chunk[i] : Source.GetCharAt(offset);
        }
        internal string ReadText(int lookahead, int limit) {
            int i = (head + lookahead) % RingCapacity;
            int n = Math.Min(ring[i].Length, limit);
            if (n == 0) return string.Empty;
            if (ring[i].Text != null && ring[i].Text.Length == n) return ring[i].Text;
            int at = ring[i].Offset - chunkStart;
            string text = at >= 0 && at <= chunkLen - n ? new string(chunk, at, n) : Source.GetText(ring[i].Offset, n);
            ring[i].Text = text;
            return text;
        }
        internal void Pop() {
            if (count <= 0) return;
            ring[head].Text = null;
            head = (head + 1) % RingCapacity;
            count--;
        }
        public void Dispose() {
            reader.Dispose();
            while (count > 0) Pop();
            available = buffers;
        }
    }

    struct StreamBlockSource : IBlockLineSource {
        readonly StreamRingBuffer ring;
        internal StreamBlockSource(StreamRingBuffer ring) { this.ring = ring; }
        public bool HasLine(int lookahead) { return ring.Ensure(lookahead); }
        public int LineNumber(int lookahead) { return ring.Ensure(lookahead) ? ring.At(lookahead).Number : 0; }
        public int LineLength(int lookahead) { return ring.Ensure(lookahead) ? ring.At(lookahead).Length : 0; }
        public int CharScanLimit(int lookahead) {
            if (!ring.Ensure(lookahead)) return 0;
            return Math.Min(ring.At(lookahead).Length, HtmlTableModel.SourceLimit + 1);
        }
        public char CharAt(int lookahead, int column) {
            if (!ring.Ensure(lookahead) || column < 0) return '\0';
            RingLineEntry e = ring.At(lookahead);
            if (column < e.Length && column < HtmlTableModel.SourceLimit) return ring.Character(e.Offset + column);
            if (e.BacktickPastCap) return '`';
            return e.NonWhitePastCap ? 'x' : ' ';
        }
        public string ShortText(int lookahead) {
            return ring.Ensure(lookahead) ? ring.ReadText(lookahead, ParseLimit) : string.Empty;
        }
        public string Text(int lookahead, int maxChars) {
            if (!ring.Ensure(lookahead)) return null;
            return ring.At(lookahead).Length <= maxChars ? ring.ReadText(lookahead, HtmlTableModel.SourceLimit) : null;
        }
        public DocumentLine DocumentLineAt(int lookahead) { return null; }
        public TextDocument DocumentAt() { return null; }
    }

    internal static bool TryReadFence(TextDocument document, DocumentLine line, out int markerStart, out int markerLength) {
        char fence;
        bool tailBlank;
        ReadFenceAt(new DocumentLineSource(document, line), 0, out fence, out markerLength, out tailBlank, out markerStart);
        return fence != '\0';
    }

    static void ReadFenceAt<TSource>(TSource source, int lookahead, out char fence, out int length, out bool tailBlank)
        where TSource : struct, IBlockLineSource {
        int markerStart;
        ReadFenceAt(source, lookahead, out fence, out length, out tailBlank, out markerStart);
    }

    static void ReadFenceAt<TSource>(TSource source, int lookahead, out char fence, out int length, out bool tailBlank, out int markerStart)
        where TSource : struct, IBlockLineSource {
        markerStart = -1;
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
        markerStart = start;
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
        return IsTableHeaderPair(source.ShortText(0), source.ShortText(1));
    }

    internal static bool ValidFootnoteId(string text, int start, int end) {
        if (end <= start || end - start > 128) return false;
        for (int p = start; p < end; p++) {
            char c = text[p];
            if (Char.IsWhiteSpace(c) || Char.IsControl(c) || c == '[' || c == ']') return false;
        }
        return true;
    }

    static bool IsTableRowStateAt<TSource>(TSource source, string text, bool beforeTable, bool beforeHeader, bool inQuote, int htmlListKind)
        where TSource : struct, IBlockLineSource {
        string ignoredMath;
        if (!inQuote && text.Length > 4 && text.Length <= ParseLimit && MathRender.OneLineDisplay(text, out ignoredMath)) return false;
        bool row = (beforeHeader && IsTableDelimiter(text)) ||
            (beforeTable ? CanBePipeTableRow(text) : CanBePipeTableHeader(text) && NextIsDelimiterAt(source));
        return row && !IsHtmlBlockTableBreaker(text, htmlListKind);
    }

    internal static bool CanLazyContinueQuote(BlockState before) {
        return before.Quote > 0 && before.QuoteParagraph;
    }

    internal static bool IsHtmlBlockTableBreaker(string text, int htmlListKind) {
        if (String.IsNullOrEmpty(text) || text.IndexOf('<') < 0) return false;
        int tagStart;
        if (InlineHtml.BlockTagLine(text, out tagStart) != null) return true;
        InlineHtml.Tag open, detailsOpen;
        int align;
        if (TryFrameTags(text, out open, out detailsOpen)) return IsBlockFrame(open, text, htmlListKind, out align);
        InlineHtml.Tag lead = InlineHtml.LeadingBlockTag(text, out tagStart);
        return lead != null && !lead.Closing && lead.Name == "li" && htmlListKind != 0;
    }

    static bool CanBePipeTableHeader(string text) {
        if (String.IsNullOrEmpty(text)) return false;
        int marker = SkipHeadingSpace(text, 0);
        return !(marker <= 3 && AtxStart(text, marker)) && QuoteMarkers(text).Depth == 0 && HasTablePipe(text);
    }

    static bool CanBePipeTableRow(string text) {
        ListPrefix list;
        return CanBePipeTableHeader(text) && !ReadList(text, out list);
    }

    static bool BlockSuppressesOpeners(BlockState before) {
        return before.Fence != '\0' || before.Math > 0 || before.HtmlTable > 0 || HtmlHas(before, HtmlPre);
    }

    static bool TryOneLineMath(BlockState before, int lineLength, string text, out string mathOne) {
        mathOne = null;
        if (before.Fence != '\0' || CanLazyContinueQuote(before) || before.HtmlTable != 0 || HtmlHas(before, HtmlPre)) return false;
        return lineLength > 4 && lineLength <= ParseLimit && MathRender.OneLineDisplay(text, out mathOne);
    }

    static bool ReadMathOpenerAt<TSource>(TSource source, BlockState before, out char marker, out int markerLength)
        where TSource : struct, IBlockLineSource {
        marker = '\0';
        markerLength = 0;
        if (BlockSuppressesOpeners(before)) return false;
        int lineLength = source.LineLength(0);
        if (lineLength < 2 || lineLength > 64) return false;
        int p = 0;
        while (p < lineLength && p < 4 && source.CharAt(0, p) == ' ') p++;
        if (p > 3 || p >= lineLength) return false;
        char first = source.CharAt(0, p);
        if (first != '$' && first != '`' && first != '~') return false;
        if (first == '$' && CanLazyContinueQuote(before)) return false;
        string text = source.ShortText(0);
        return first == '$' ? MathRender.IsDollarLine(text) : MathRender.IsMathFence(text, out marker, out markerLength);
    }

    static bool DollarMathOpenerAt<TSource>(TSource source)
        where TSource : struct, IBlockLineSource {
        int lineLength = source.LineLength(0), p = 0;
        while (p < lineLength && p < 4 && source.CharAt(0, p) == ' ') p++;
        return p < lineLength && source.CharAt(0, p) == '$';
    }

    static int MathOpenAt<TSource>(TSource source, BlockState before, bool markSeen = true)
        where TSource : struct, IBlockLineSource {
        BlockClosure closure;
        return MathOpenAt(source, before, MathRender.BlockLines, out closure, markSeen);
    }

    static int MathOpenAt<TSource>(TSource source, BlockState before, int limit, out BlockClosure closure, bool markSeen = true)
        where TSource : struct, IBlockLineSource {
        closure = BlockClosure.None;
        char marker;
        int markerLength;
        if (!ReadMathOpenerAt(source, before, out marker, out markerLength)) return 0;
        if (markSeen) MathRender.Seen = true;
        closure = BlockClosure.Unknown;
        int count = 1;
        for (; count <= limit && source.HasLine(count); count++) {
            if (source.LineLength(count) > ParseLimit) return 0;
            string value = source.ShortText(count);
            if (BlankLine(value)) {
                if (marker == '\0' && count == 1 && limit >= 2 && source.HasLine(2) &&
                    source.LineLength(2) <= ParseLimit && MathRender.IsDollarLine(source.ShortText(2))) {
                    closure = BlockClosure.Closed;
                    return 2;
                }
                if (!source.HasLine(count + 1)) closure = BlockClosure.Unclosed;
                return 0;
            }
            if (marker == '\0') {
                if (!MathRender.IsDollarLine(value)) continue;
            } else {
                char other;
                int otherLength;
                bool otherBlank;
                ReadFenceAt(source, count, out other, out otherLength, out otherBlank);
                if (other != marker || otherLength < markerLength || !otherBlank) continue;
            }
            closure = BlockClosure.Closed;
            return count;
        }
        if (!source.HasLine(count)) closure = BlockClosure.Unclosed;
        return 0;
    }

    static string HtmlTableOpenerAt<TSource>(TSource source, BlockState before)
        where TSource : struct, IBlockLineSource {
        if (BlockSuppressesOpeners(before) || CanLazyContinueQuote(before)) return null;
        int lineLength = source.LineLength(0);
        if (lineLength < 6 || lineLength > ParseLimit) return null;
        int p = 0;
        while (p < lineLength && p < 4 && source.CharAt(0, p) == ' ') p++;
        if (p > 3 || p + 6 > lineLength || source.CharAt(0, p) != '<') return null;
        char c1 = source.CharAt(0, p + 1);
        if (c1 != 't' && c1 != 'T') return null;
        string text = source.ShortText(0);
        return HtmlTableRender.IsTableOpener(text) ? text : null;
    }

    static int HtmlTableOpenAt<TSource>(TSource source, BlockState before, out bool sawOpener)
        where TSource : struct, IBlockLineSource {
        bool hitLimit;
        return HtmlTableOpenAt(source, before, out sawOpener, out hitLimit);
    }

    static int HtmlTableOpenAt<TSource>(TSource source, BlockState before, out bool sawOpener, out bool hitLimit)
        where TSource : struct, IBlockLineSource {
        BlockClosure closure;
        int distance = HtmlTableOpenAt(source, before, HtmlTableModel.BlockLines - 1, out closure, out hitLimit);
        sawOpener = closure != BlockClosure.None;
        return distance;
    }

    static int HtmlTableOpenAt<TSource>(TSource source, BlockState before, int limit, out BlockClosure closure)
        where TSource : struct, IBlockLineSource {
        bool hitLimit;
        return HtmlTableOpenAt(source, before, limit, out closure, out hitLimit);
    }

    static int HtmlTableOpenAt<TSource>(TSource source, BlockState before, int limit, out BlockClosure closure, out bool hitLimit)
        where TSource : struct, IBlockLineSource {
        closure = BlockClosure.None;
        hitLimit = false;
        string text = HtmlTableOpenerAt(source, before);
        if (text == null) return -1;
        closure = BlockClosure.Unknown;
        var scanner = new HtmlTableModel.TableCloseScanner(true);
        int firstScan = scanner.ScanLine(text);
        if (firstScan < 0) return -1;
        if (firstScan > 0) { closure = BlockClosure.Closed; return 0; }
        int totalChars = source.LineLength(0) + 1, count = 1;
        for (; count <= limit && source.HasLine(count); count++) {
            totalChars += source.LineLength(count) + 1;
            if (totalChars > HtmlTableModel.SourceLimit + 2) { hitLimit = true; return -1; }
            string nextText = source.Text(count, HtmlTableModel.SourceLimit);
            if (nextText != null) {
                int scanState = scanner.ScanLine(nextText);
                if (scanState < 0) return -1;
                if (scanState > 0) { closure = BlockClosure.Closed; return count; }
            }
        }
        if (!source.HasLine(count)) closure = BlockClosure.Unclosed;
        else hitLimit = true;
        return -1;
    }

    static BlockClosure LookaheadClosure<TSource>(TSource source, BlockState before, int limit, out int closerLine)
        where TSource : struct, IBlockLineSource {
        BlockClosure closure;
        int distance = MathOpenAt(source, before, Math.Min(limit, MathRender.BlockLines), out closure);
        if (closure == BlockClosure.None)
            distance = HtmlTableOpenAt(source, before, Math.Min(limit, HtmlTableModel.BlockLines - 1), out closure);
        closerLine = closure == BlockClosure.Closed ? source.LineNumber(0) + distance : 0;
        return closure;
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
        if (columns <= 3 && text[p] == '<' && text.Length <= ParseLimit && StartsHtmlBlock(p == 0 ? text : text.Substring(p))) return true;
        return false;
    }

    static bool StartsHtmlBlock(string slice) {
        int tagStart;
        if (InlineHtml.BlockTagLine(slice, out tagStart) != null) return true;
        InlineHtml.Tag singleTag, detTag, sumTag;
        if (InlineHtml.SingleLineBlock(slice, out singleTag) || InlineHtml.DetailsSummaryLine(slice, out detTag, out sumTag)) return true;
        InlineHtml.Tag leadTag = InlineHtml.LeadingBlockTag(slice, out tagStart);
        return leadTag != null && !leadTag.Closing && leadTag.Name == "li";
    }

    internal static bool StartsShallowBlock(string text, int start, bool becomingShallow = true) {
        if (text == null || start < 0 || start >= text.Length) return false;
        if (IsRule(text, start, 0)) return true;
        if (AtxStart(text, start)) return true;
        bool note; int idStart, idEnd, colon, bodyStart;
        if (DefinitionLine(text, start, out note, out idStart, out idEnd, out colon, out bodyStart)) return true;
        bool unquoted = true;
        for (int i = 0; i < start; i++) if (text[i] != ' ' && text[i] != '\t') { unquoted = false; break; }
        if (!unquoted) return false;
        if (FenceStart(text, start)) return true;
        if (text.Length > ParseLimit) return false;
        string slice = start == 0 ? text : text.Substring(start);
        if (SetextUnderlineLevel(slice) > 0) return true;
        char c = text[start];
        if (c == '<') return StartsHtmlBlock(slice) || HtmlTableRender.IsTableOpener(slice);
        if (c == '$') {
            string mathUnused;
            return MathRender.IsDollarLine(slice) || MathRender.OneLineDisplay(slice, out mathUnused);
        }
        if (becomingShallow && c == '[' && string.Equals(slice.TrimEnd(' ', '\t'), "[TOC]", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    internal struct StreamBlockLine {
        internal int LineNumber;
        internal int Offset;
        internal int Length;
        internal ITextSource Source;
        internal int AtxLevel;
        internal bool HeadingCandidate, UnderlineCandidate;
        string text;
        internal string Text {
            get {
                if (text == null && Source != null)
                    text = Length == 0 ? String.Empty : Source.GetText(Offset, Math.Min(Length, ParseLimit));
                return text;
            }
            set { text = value; Source = null; }
        }
        internal LineBlockInfo Block;
    }

    internal struct ArrayBlockLine {
        internal int Index;
        internal int LineNumber;
        internal BlockState Before;
        internal BlockState After;
        internal LineBlockInfo Block;
    }

    internal static bool IsHtmlPre(BlockState state) { return HtmlHas(state, HtmlPre); }
    internal static bool HtmlOnlyDetails(BlockState state) {
        for (int i = 0; i < state.HtmlDepth; i++) if (state.HtmlKindAt(i) != HtmlDetails) return false;
        return true;
    }

    static int SkipHeadingSpace(string text, int start) {
        while (start < text.Length && (text[start] == ' ' || text[start] == '\t')) start++;
        return start;
    }

    internal static bool IsRule(string text) {
        if (text == null || text.Length > ParseLimit) return false;
        int indent = 0, start = 0;
        while (start < text.Length && (text[start] == ' ' || text[start] == '\t')) {
            indent += text[start++] == '\t' ? 4 : 1;
            if (indent > 3) return false;
        }
        return IsRule(text, start, indent);
    }

    internal static bool IsContainerRule(string text, int bodyStart, int indent) {
        return text.Length <= ParseLimit && IsRule(text, bodyStart, indent);
    }

    internal static int TableRowColumnCount(string text) { return text != null && HasTablePipe(text) ? SplitCells(text).Count : 0; }

    internal sealed class TableShape {
        internal List<Cell> HeaderCells, DelimiterCells;
        internal readonly List<int> HeaderPipes = new List<int>();
        internal readonly List<int> HeaderEscapedPipes = new List<int>();
        internal readonly List<int> DelimiterPipes = new List<int>();
        internal readonly List<TableAlignment> Alignments = new List<TableAlignment>();
    }

    internal static bool IsTableHeaderPair(string header, string delimiter) { return ReadTableShape(header, delimiter, null); }

    internal static bool TryTableShape(string header, string delimiter, out TableShape shape) {
        shape = new TableShape();
        if (ReadTableShape(header, delimiter, shape)) return true;
        shape = null;
        return false;
    }

    static bool ReadTableShape(string header, string delimiter, TableShape shape) {
        if (header == null || header.Length > ParseLimit || delimiter == null || delimiter.Length > ParseLimit ||
            !CanBePipeTableHeader(header) || !IsDelimiter(delimiter, shape == null ? null : shape.Alignments)) return false;
        if (shape == null) return SplitCells(header).Count == SplitCells(delimiter).Count;
        shape.HeaderCells = SplitCells(header, shape.HeaderPipes, shape.HeaderEscapedPipes);
        shape.DelimiterCells = SplitCells(delimiter, shape.DelimiterPipes, null);
        return shape.HeaderCells.Count == shape.DelimiterCells.Count;
    }

    internal static bool IsThematicBreakAt(TextDocument document, DocumentLine line, int maxScanLines) {
        if (document == null || line == null || line.IsDeleted || line.Length > ParseLimit) return false;
        int start;
        if (!TryThematicBreak(document.GetText(line), new BlockState(), true, out start)) return false;
        return BlockAt(document, line, false, maxScanLines).IsThematicBreak;
    }

    internal static string NeutralizeDashRule(string line) {
        if (line == null || line.Length > ParseLimit || ReadSetextUnderlineLevel(line) != 2) return null;
        int dashes = 0;
        for (int i = 0; i < line.Length; i++) if (line[i] == '-') dashes++;
        return dashes >= 3 ? line.Replace('-', '*') : null;
    }

    static bool TryThematicBreak(string text, BlockState before, bool suppressSetext, out int start) {
        start = 0;
        if (String.IsNullOrEmpty(text) || text.Length > ParseLimit) return false;
        QuotePrefix quote = QuoteMarkers(text);
        start = quote.Depth > 0 ? quote.BodyStart : 0;
        int columns = 0;
        while (start < text.Length && (text[start] == ' ' || text[start] == '\t')) {
            columns += text[start++] == '\t' ? 4 : 1;
        }
        if (start == text.Length || columns > 3) return false;
        char marker = text[start];
        if (marker == '<' && quote.Depth == 0) {
            int tagStart;
            InlineHtml.Tag tag = InlineHtml.BlockTagLine(text, out tagStart);
            return tag != null && tag.Name == "hr";
        }
        if (marker != '*' && marker != '_' && marker != '-') return false;
        if (marker == '-' && quote.Depth == 0 && before.Setext && !suppressSetext && SetextUnderlineLevel(text) > 0) return false;
        return IsRule(text, start, columns);
    }

    internal static bool IsListMarkerLine(string text) {
        ListPrefix prefix;
        return text != null && ReadList(text, out prefix);
    }

    internal static int SetextPairLevel(string text, string underline) {
        int level = ReadSetextUnderlineLevel(underline);
        return level > 0 && CanStartSetext(text) ? level : 0;
    }

    internal static bool IsSetextUnderline(TextDocument document, DocumentLine line, int maxScanLines) {
        if (line == null || line.Length > ParseLimit || !SetextUnderlineStart(document, line)
            || ReadSetextUnderlineLevel(ShortText(document, line)) == 0) return false;
        LineBlockInfo block = BlockAt(document, line, false, maxScanLines);
        return block.StateKnown && !block.IsVerbatim && block.Before.Setext;
    }

    internal static bool CanStartSetext(string text) {
        return text != null && text.Length <= ParseLimit && SetextText(text, false);
    }

    internal static int ReadSetextUnderlineLevel(string text) {
        return text != null && text.Length <= ParseLimit ? SetextUnderlineLevel(text) : 0;
    }

    internal static int SetextHeadingBodyStart(string text) { return SkipHeadingSpace(text, 0); }

    internal static string SetextHeadingBody(string text) {
        return text.Substring(SetextHeadingBodyStart(text));
    }

    internal struct HeadingRange {
        internal int Level, OpenStart, OpenEnd, BodyStart, BodyEnd, CloseStart, CloseEnd;
        internal bool Html;
        internal string Body(string text) { return text.Substring(BodyStart, BodyEnd - BodyStart); }
    }

    internal static bool TryAtxHeadingAt(string text, int marker, out HeadingRange heading) {
        heading = new HeadingRange();
        if (text == null || text.Length > ParseLimit || marker < 0 || !AtxStart(text, marker)) return false;
        int end = marker + 1;
        while (end < text.Length && text[end] == '#') end++;
        int body = SkipHeadingSpace(text, end);
        int tail = text.Length;
        while (tail > body && (text[tail - 1] == ' ' || text[tail - 1] == '\t')) tail--;
        int closing = AtxClosingStart(text, body);
        heading = new HeadingRange { Level = end - marker, OpenStart = marker, OpenEnd = end,
            BodyStart = body, BodyEnd = closing < 0 ? tail : closing,
            CloseStart = closing, CloseEnd = closing < 0 ? -1 : tail };
        return true;
    }

    internal static bool TryAtxHeading(string text, out int level, out string body) {
        level = 0; body = string.Empty;
        if (text == null || text.Length > ParseLimit) return false;
        int marker = SkipHeadingSpace(text, 0);
        HeadingRange heading;
        if (marker > 3 || !TryAtxHeadingAt(text, marker, out heading)) return false;
        level = heading.Level;
        body = heading.Body(text);
        return true;
    }

    internal static bool TryHtmlHeading(InlineHtml.Tag tag, out HeadingRange heading) {
        heading = new HeadingRange();
        string name = tag.Name;
        if (name.Length != 2 || name[0] != 'h' || name[1] < '1' || name[1] > '6') return false;
        heading = new HeadingRange { Level = name[1] - '0', Html = true, OpenStart = tag.Start,
            OpenEnd = tag.End, BodyStart = tag.End, BodyEnd = tag.CloseStart,
            CloseStart = tag.CloseStart, CloseEnd = tag.CloseEnd };
        return true;
    }

    internal static bool TryHeadingLine(string text, out HeadingRange heading) {
        InlineHtml.Tag html;
        return TryHeadingLine(text, out heading, out html);
    }

    static bool TryHeadingLine(string text, out HeadingRange heading, out InlineHtml.Tag html) {
        heading = new HeadingRange();
        html = null;
        if (string.IsNullOrEmpty(text) || text.Length > ParseLimit) return false;
        QuotePrefix quote = QuoteMarkers(text);
        int lead = quote.IndentEnd;
        if (lead == text.Length) return false;
        if (lead <= 3 && text[lead] == '<' && InlineHtml.SingleLineBlock(text, out html))
            return TryHtmlHeading(html, out heading);
        int from = quote.Depth > 0 ? quote.BodyStart : 0;
        int marker = SkipHeadingSpace(text, from);
        if (marker - from <= 3 && TryAtxHeadingAt(text, marker, out heading)) return true;
        ListPrefix prefix;
        if (!ReadList(text, from, out prefix)) return false;
        return TryAtxHeadingAfterQuote(text, QuoteMarkersAt(text, prefix.Body, quote.Depth).BodyStart, out heading);
    }

    static bool TryAtxHeadingAfterQuote(string text, int start, out HeadingRange heading) {
        int marker = SkipHeadingSpace(text, start);
        if (marker - start <= 3) return TryAtxHeadingAt(text, marker, out heading);
        heading = new HeadingRange();
        return false;
    }

    internal static string HeadingLineBody(string text, bool setext) {
        if (setext) return SetextHeadingBody(text);
        HeadingRange heading;
        return TryHeadingLine(text, out heading) ? heading.Body(text) : null;
    }

    internal static bool IsHeadingLine(string text) {
        HeadingRange heading;
        return TryHeadingLine(text, out heading);
    }

    internal static bool PossibleDefinitionText(string text, bool includeFootnotes) {
        if (String.IsNullOrEmpty(text) || text.Length < 4 || text.Length > ParseLimit) return false;
        int first = 0, limit = Math.Min(text.Length, 3);
        while (first < limit && text[first] == ' ') first++;
        if (first >= text.Length || text[first] != '[') return false;
        string id, body; bool note;
        return MarkdownPlainText.TryDefinition(text, out id, out body, out note) && (includeFootnotes || !note);
    }

    internal static bool PossibleLinkDefinitionText(string text) {
        return PossibleDefinitionText(text, false);
    }

    internal static void WalkHeadings(ITextSource snapshot, CancellationToken cancellation, Action<int, int, string> visit, Action<StreamBlockLine> observe = null) {
        WalkHeadingRows(snapshot, cancellation, false, true, delegate(HeadingEntry entry) {
            visit(entry.Offset, entry.Level, entry.RawTitle);
        }, observe);
    }

    internal static int WalkHeadingRows(ITextSource snapshot, CancellationToken cancellation, bool sectionsOnly, bool titles,
        Action<HeadingEntry> visit, Action<StreamBlockLine> observe) {
        var pending = new StreamBlockLine();
        int last = 0;
        WalkBlocks(snapshot, cancellation, delegate(StreamBlockLine entry) {
            last = entry.LineNumber;
            if (observe != null) observe(entry);
            if (!entry.HeadingCandidate && !entry.UnderlineCandidate && !entry.Block.After.Setext ||
                !HeadingBlock(entry.Block)) { pending.LineNumber = 0; return; }
            HeadingRange heading;
            if (sectionsOnly && !titles && entry.AtxLevel > 0 && entry.Block.Before.List == null && entry.Block.After.List == null) {
                visit(new HeadingEntry { LineNumber = entry.LineNumber, Offset = entry.Offset, Level = entry.AtxLevel,
                    BodyStartLine = entry.LineNumber + 1 });
                pending.LineNumber = 0;
                return;
            }
            if (entry.HeadingCandidate && TryHeadingLine(entry.Text, out heading)) {
                if (!sectionsOnly || IsTopLevelSectionHeading(entry.Text, entry.Block))
                    visit(new HeadingEntry { LineNumber = entry.LineNumber, Offset = entry.Offset, Level = heading.Level,
                        BodyStartLine = entry.LineNumber + 1, RawTitle = titles ? heading.Body(entry.Text) : null });
                pending.LineNumber = 0;
                return;
            }
            if (pending.LineNumber != 0 && entry.UnderlineCandidate && TrySetextHeading(pending.Text, entry.Text, entry.Block, out heading) &&
                (!sectionsOnly || IsTopLevelSectionHeading(pending.Text, pending.Block, true, entry.Block)))
                visit(new HeadingEntry { LineNumber = pending.LineNumber, Offset = pending.Offset, Level = heading.Level,
                    IsSetext = true, BodyStartLine = pending.LineNumber + 2, RawTitle = titles ? heading.Body(pending.Text) : null });
            if (entry.Block.After.Setext) pending = entry;
            else pending.LineNumber = 0;
        });
        return last;
    }

    internal static string HeadingBodyAt(TextDocument document, DocumentLine line, int maxScanLines, out bool stateKnown) {
        stateKnown = true;
        if (document == null || line == null || line.Length > CodeLineLimit) return null;
        LineBlockInfo block = BlockAt(document, line, false, maxScanLines);
        stateKnown = block.StateKnown;
        if (!block.StateKnown || !HeadingBlock(block)) return null;
        string text = ShortText(document, line);
        HeadingRange heading; InlineHtml.Tag html;
        if (TryHeadingLine(text, out heading, out html)) return heading.Body(text);
        if (block.After.Setext && line.NextLine != null && line.NextLine.Length <= CodeLineLimit) {
            string nextText = ShortText(document, line.NextLine);
            if (ReadSetextUnderlineLevel(nextText) == 0) return null;
            LineBlockInfo nextBlock = BlockAt(document, line.NextLine, false, maxScanLines);
            stateKnown = nextBlock.StateKnown;
            if (!nextBlock.StateKnown) return null;
            if (TrySetextHeading(text, nextText, nextBlock, out heading)) return heading.Body(text);
        }
        return null;
    }

    internal static bool IsTableDelimiter(string text) { return !String.IsNullOrEmpty(text) && IsDelimiter(text); }
    internal static TableAlignment[] DelimiterAlignments(string text) {
        if (text == null || text.Length > ParseLimit) return new TableAlignment[0];
        var alignments = new List<TableAlignment>();
        return IsDelimiter(text, alignments) ? alignments.ToArray() : new TableAlignment[0];
    }

    struct StreamSlice {
        readonly StreamRingBuffer ring;
        readonly int offset;
        internal readonly int Length;
        internal StreamSlice(StreamRingBuffer ring, RingLineEntry row) {
            this.ring = ring;
            offset = row.Offset;
            Length = row.Length;
        }
        internal char this[int p] { get { return ring.Character(offset + p); } }
        internal static bool Space(char c) { return c == ' ' || c == '\t'; }
        internal int Skip(int p) {
            while (p < Length && Space(this[p])) p++;
            return p;
        }
        internal int Indent(int p, out int columns) {
            columns = 0;
            while (p < Length) {
                char c = this[p];
                if (c == ' ') columns++;
                else if (c == '\t') columns += 4;
                else break;
                p++;
            }
            return p;
        }
        internal int Atx(int p) {
            int first = p;
            while (p < Length && p - first < 7 && this[p] == '#') p++;
            return p - first <= 6 && (p == Length || Space(this[p])) ? p - first : 0;
        }
        internal bool Rule(int p, char marker) {
            int count = 0;
            for (; p < Length; p++) {
                char c = this[p];
                if (c == marker) count++;
                else if (!Space(c)) return false;
            }
            return count >= 3;
        }
        internal bool Underline(int p, char marker) {
            int first = p;
            while (p < Length && this[p] == marker) p++;
            return (marker == '=' || p - first >= 2) && Skip(p) == Length;
        }
        internal bool ReadMarker(int p, int columns, char marker, out ListPrefix prefix) {
            prefix = new ListPrefix();
            int first = p;
            if (marker == '-' || marker == '+' || marker == '*') {
                if (++p >= Length || !Space(this[p])) return false;
            } else {
                int number = 0;
                while (p < Length && p - first < 9) {
                    char c = this[p];
                    if (c < '0' || c > '9') break;
                    number = number * 10 + c - '0';
                    p++;
                }
                if (p == first || p + 1 >= Length || (this[p] != '.' && this[p] != ')') || !Space(this[p + 1])) return false;
                marker = this[p++];
                prefix.Number = ListDisplayNumber(number);
                prefix.Ordered = true;
            }
            prefix.Delimiter = marker;
            prefix.Indent = columns;
            int space;
            int body = Indent(p, out space);
            prefix.Content = columns + p - first + space;
            prefix.Task = !prefix.Ordered && body + 2 < Length && this[body] == '[' && this[body + 2] == ']' &&
                (this[body + 1] == ' ' || this[body + 1] == 'x' || this[body + 1] == 'X') &&
                (body + 3 == Length || this[body + 3] != '(' && this[body + 3] != '[');
            prefix.Body = prefix.Task ? Skip(body + 3) : body;
            return true;
        }
        internal int PipeCells() {
            int pipes = 0;
            bool content = false, left = false;
            for (int p = 0; p < Length; p++) {
                char c = this[p];
                if (c == '|') {
                    if (pipes++ == 0) left = content;
                    content = false;
                } else if (!Space(c)) {
                    content = true;
                    if (c == '\\') p++;
                }
            }
            return pipes == 0 ? -1 : pipes - 1 + (left ? 1 : 0) + (content ? 1 : 0);
        }
        internal int DelimiterCells() {
            int p = Skip(0), cells = 0;
            bool pipe = p < Length && this[p] == '|';
            if (pipe) p++;
            while ((p = Skip(p)) < Length) {
                if (this[p] == ':') p++;
                int first = p;
                while (p < Length && this[p] == '-') p++;
                if (first == p) return 0;
                cells++;
                if (p < Length && this[p] == ':') p++;
                p = Skip(p);
                if (p == Length) break;
                if (this[p++] != '|') return 0;
                pipe = true;
            }
            return pipe ? cells : 0;
        }
        internal bool Starts(int p, string token) {
            if (Length - p < token.Length) return false;
            for (int i = 0; i < token.Length; i++) if (this[p + i] != token[i]) return false;
            return true;
        }
        bool Summary(int p) {
            if (!Starts(p, "<summary>")) return false;
            p += "<summary>".Length;
            while (p < Length && this[p] != '<') {
                char c = this[p++];
                if (c == '\\' || c == '`' || c == '$' || c == ']') return false;
            }
            return Starts(p, "</summary>") && Skip(p + "</summary>".Length) == Length;
        }
        internal bool SimpleHtml(int p, bool inPre, ref LineBlockInfo info) {
            if (p > 3 || info.Before.Quote != 0 || info.Before.List != null || info.Before.HtmlOl != null) return false;
            bool close = p + 1 < Length && this[p + 1] == '/';
            int name = p + (close ? 2 : 1);
            int end, kind;
            if (Starts(name, "details>")) { end = name + "details>".Length; kind = HtmlDetails; }
            else if (!close && Starts(name, "details open>")) { end = name + "details open>".Length; kind = HtmlDetails; }
            else if (Starts(name, "pre>")) { end = name + "pre>".Length; kind = HtmlPre; }
            else if (Starts(name, "div>")) { end = name + "div>".Length; kind = HtmlDiv; }
            else if (Starts(name, "blockquote>")) { end = name + "blockquote>".Length; kind = HtmlQuoteTag; }
            else return !inPre && Summary(p);
            if (inPre && !(close && kind == HtmlPre)) return false;
            end = Skip(end);
            if (end != Length && (close || kind != HtmlDetails || !Summary(end))) return false;
            if (end == Length) info.Kind = LineBlockKind.NonInline;
            if (close) {
                int depth = info.After.HtmlDepth;
                while (depth > 0) {
                    int found = info.After.HtmlKindAt(--depth);
                    if (found != kind && !(kind == HtmlDiv && (found == HtmlDivCenter || found == HtmlDivRight))) continue;
                    info.After.HtmlDepth = depth;
                    info.After.HtmlKinds &= (1L << (4 * depth)) - 1;
                    if (depth == 0) info.After.HtmlSince = 0;
                    break;
                }
            } else if (info.After.HtmlDepth < HtmlMaxLevels) {
                HtmlSetLevel(ref info.After.HtmlKinds, info.After.HtmlDepth, kind);
                if (info.After.HtmlDepth++ == 0) info.After.HtmlSince = ring.At(0).Number;
            }
            return true;
        }
    }

    static bool StreamFence(ref StreamSlice slice, int p, int columns, char marker, ref LineBlockInfo info) {
        bool open = info.Before.Fence != '\0';
        bool match = p <= 3 && columns == p && (marker == '~' || marker == '`');
        int end = p;
        if (match) while (end < slice.Length && slice[end] == marker) end++;
        if (open) {
            info.InFence = true;
            info.Kind = LineBlockKind.Code;
            info.FenceChar = info.Before.Fence;
            info.FenceLength = info.Before.FenceLength;
            if (match && marker == info.FenceChar && end - p >= info.FenceLength && slice.Skip(end) == slice.Length) {
                info.IsFenceLine = info.IsFenceCloser = true;
                info.Fence = FenceStatus.Closed;
                info.After.List = info.Before.List;
                info.After.ListGap = info.Before.ListGap;
            } else {
                info.Fence = FenceStatus.Unknown;
                info.After = info.Before;
            }
            return true;
        }
        if (end - p < 3) return false;
        int first = slice.Skip(end);
        if (slice.Length <= 64 && first < slice.Length && (slice[first] == 'm' || slice[first] == 'M' ||
            Char.IsWhiteSpace(slice[first]) || slice[first] > 127)) return false;
        if (marker == '`') for (int i = first; i < slice.Length; i++) if (slice[i] == '`') return false;
        info.InFence = info.IsFenceLine = info.IsFenceOpener = true;
        info.Kind = LineBlockKind.Code;
        info.Fence = FenceStatus.Unknown;
        info.FenceChar = info.After.Fence = marker;
        info.FenceLength = info.After.FenceLength = end - p;
        if (info.Before.Quote == 0) info.After.List = TableOwnerList(info.Before.List, columns);
        info.After.ListGap = info.After.List != null && info.Before.ListGap;
        return true;
    }

    static bool StreamQuote(ref StreamSlice slice, int p, ref StreamBlockLine row) {
        if (row.Block.Before.List != null) return false;
        int depth = 0;
        while (depth < MaxQuoteMarkers && p < slice.Length && slice[p] == '>') {
            depth++; p++;
            if (p < slice.Length && StreamSlice.Space(slice[p])) p++;
        }
        int body = slice.Skip(p);
        bool paragraph = body < slice.Length;
        if (paragraph) {
            char c = slice[body];
            if (c == '[' || c == '-' || c == '_' || c == '*' || c == '+' || c == '~' || c == '`' ||
                c >= '0' && c <= '9') return false;
            if (c == '#' && slice.Atx(body) != 0) {
                paragraph = false;
                row.HeadingCandidate = body - p <= 3;
            }
        }
        row.Block.After.Quote = depth;
        row.Block.After.QuoteParagraph = paragraph;
        if (row.Block.Before.Alert != AlertKind.None && depth >= row.Block.Before.AlertLevel) {
            row.Block.After.Alert = row.Block.Before.Alert;
            row.Block.After.AlertLevel = row.Block.Before.AlertLevel;
        }
        return true;
    }

    static ListState StreamList(ListState previous, ref ListPrefix prefix) {
        while (previous != null && previous.QuoteDepth == 0 && (previous.Indent > prefix.Indent ||
            previous.Indent == prefix.Indent && !SameListKind(previous.Ordered, previous.Task, previous.Delimiter, prefix.Ordered, prefix.Task, prefix.Delimiter) ||
            previous.Indent < prefix.Indent && prefix.Indent < previous.Content)) previous = previous.Parent;
        bool same = previous != null && previous.QuoteDepth == 0 && previous.Indent == prefix.Indent;
        return new ListState { Indent = prefix.Indent, Content = prefix.Content,
            Depth = same ? previous.Depth : previous == null || previous.QuoteDepth != 0 ? 0 : previous.Depth + 1,
            Ordered = prefix.Ordered, Task = prefix.Task, Delimiter = prefix.Delimiter,
            Number = prefix.Ordered ? same ? previous.Number + 1 : prefix.Number : 0,
            Parent = same ? previous.Parent : previous };
    }

    static bool StreamTable(StreamRingBuffer ring, ref StreamSlice slice, bool atx, bool list, int columns, ref LineBlockInfo info) {
        if (info.Before.Table) {
            if (!(info.Before.TableHeader && slice.DelimiterCells() > 0) && (atx || list || slice.PipeCells() < 0)) return false;
            info.After.List = info.Before.List;
            info.After.TableColumns = info.Before.TableColumns;
        } else {
            if (atx || !ring.Ensure(1)) return false;
            RingLineEntry next = ring.At(1);
            if (next.Length > ParseLimit || !next.Pipe) return false;
            int cells = new StreamSlice(ring, next).DelimiterCells();
            if (cells == 0 || cells != slice.PipeCells()) return false;
            info.After.TableHeader = true;
            info.After.TableColumns = columns;
            info.After.List = TableOwnerList(info.Before.List, columns, !info.Before.ListGap && info.Before.Quote == 0);
        }
        info.After.Table = info.InTable = true;
        info.Table = TableExtentStatus.Unknown;
        return true;
    }

    static bool TryStreamStep(StreamRingBuffer ring, ref RingLineEntry entry, int frontMatter, ref StreamBlockLine row) {
        if (entry.Number <= frontMatter) {
            row.Block.InFrontMatter = true;
            row.Block.Kind = LineBlockKind.Code;
            return true;
        }
        if (row.Block.Before.HtmlPendingLi.Kind != 0) return false;
        if (row.Block.Before.HtmlDepth != 0) {
            row.Block.After.HtmlDepth = row.Block.Before.HtmlDepth;
            row.Block.After.HtmlKinds = row.Block.Before.HtmlKinds;
            row.Block.After.HtmlSince = row.Block.Before.HtmlSince;
            row.Block.After.HtmlOl = row.Block.Before.HtmlOl;
        }
        if (row.Block.Before.Math > 0) {
            row.Block.After.Math = row.Block.Before.Math - 1;
            row.Block.After.List = row.Block.Before.List;
            row.Block.After.ListGap = row.Block.Before.ListGap;
            row.Block.InMath = true;
            row.Block.Kind = LineBlockKind.NonInline;
            return true;
        }
        if (row.Block.Before.HtmlTable > 0) {
            row.Block.After.HtmlTable = row.Block.Before.HtmlTable - 1;
            row.Block.After.List = row.Block.Before.List;
            row.Block.InHtmlTable = true;
            row.Block.Kind = LineBlockKind.NonInline;
            return true;
        }
        if (entry.Length > ParseLimit) return false;
        var slice = new StreamSlice(ring, entry);
        int columns;
        int p = slice.Indent(0, out columns);
        char marker = p == entry.Length ? '\0' : slice[p];
        bool pre = row.Block.Before.HtmlDepth > 0 && HtmlHas(row.Block.Before, HtmlPre);
        if (row.Block.Before.Fence != '\0' || !pre && (marker == '~' || marker == '`'))
            return StreamFence(ref slice, p, columns, marker, ref row.Block);
        if (row.Block.After.HtmlDepth > 0 && entry.Number - row.Block.After.HtmlSince > HtmlLineLimit)
            row.Block.After = new BlockState();
        if (marker == '<') return slice.SimpleHtml(p, pre, ref row.Block);
        if (pre) {
            row.Block.Kind = LineBlockKind.Code;
            row.Block.InHtmlPre = true;
            return true;
        }
        if (marker == '[' || marker == '$') return false;
        if (marker == '>') return StreamQuote(ref slice, p, ref row);
        ListState previous = row.Block.Before.List;
        if (previous != null && row.Block.Before.Quote > 0) return false;
        if (p == entry.Length) {
            row.Block.After.List = previous;
            row.Block.After.ListGap = previous != null;
            return true;
        }
        int level = marker == '#' ? slice.Atx(p) : 0;
        bool atx = level != 0;
        bool rule = columns <= 3 && (marker == '-' || marker == '_' || marker == '*') && slice.Rule(p, marker);
        bool underline = p <= 3 && (marker == '-' || marker == '=') && slice.Underline(p, marker);
        ListPrefix prefix = new ListPrefix();
        bool list = !rule && (marker == '-' || marker == '*' || marker == '+' || marker >= '0' && marker <= '9') &&
            slice.ReadMarker(p, columns, marker, out prefix);
        if (entry.Pipe && StreamTable(ring, ref slice, p <= 3 && atx, list, columns, ref row.Block)) return true;
        if (list) {
            if (prefix.Body < entry.Length && slice[prefix.Body] == '>') return false;
            row.HeadingCandidate = prefix.Body < entry.Length && slice[prefix.Body] == '#';
            row.Block.After.List = StreamList(previous, ref prefix);
            return true;
        }
        bool paired = row.Block.Before.Setext && underline;
        if (previous != null && (!rule || paired)) {
            while (previous != null && (previous.QuoteDepth != 0 || previous.Content > columns)) previous = previous.Parent;
            row.Block.After.List = previous;
        }
        if (row.Block.Before.Quote > 0 && row.Block.Before.QuoteParagraph && !rule && !atx && !underline) {
            row.Block.After.Quote = row.Block.Before.Quote;
            row.Block.After.QuoteParagraph = true;
            row.Block.After.Alert = row.Block.Before.Alert;
            row.Block.After.AlertLevel = row.Block.Before.AlertLevel;
            return true;
        }
        row.HeadingCandidate = atx && p <= 3;
        if (row.HeadingCandidate) row.AtxLevel = level;
        row.UnderlineCandidate = paired;
        row.Block.IsThematicBreak = rule && !paired;
        row.Block.After.Setext = !rule && !atx && !paired;
        return true;
    }

    internal static void WalkBlocks(ITextSource source, CancellationToken cancellation, Action<StreamBlockLine> visitor) {
        if (source == null || visitor == null) return;
        int frontMatter = FrontMatterEnd(source);
        using (var ring = new StreamRingBuffer(source.CreateSnapshot(), cancellation)) {
            var blockSource = new StreamBlockSource(ring);
            var row = new StreamBlockLine();
            while (ring.Ensure(0)) {
                cancellation.ThrowIfCancellationRequested();
                RingLineEntry entry = ring.At(0);
                row.Block = new LineBlockInfo { Before = row.Block.After, StateKnown = true };
                row.LineNumber = entry.Number;
                row.Offset = entry.Offset;
                row.Length = entry.Length;
                row.AtxLevel = 0;
                row.HeadingCandidate = row.UnderlineCandidate = false;
                row.Text = entry.Text != null && entry.Text.Length <= ParseLimit ? entry.Text : null;
                row.Source = ring.Source;
                if (!TryStreamStep(ring, ref entry, frontMatter, ref row)) {
                    bool sawHtmlTable;
                    string text;
                    BlockState after = StepBlockCore(blockSource, row.Block.Before, frontMatter, false, out sawHtmlTable, out text);
                    row.Block = BuildLineBlockInfo(blockSource, ref text, frontMatter, row.Block.Before, after);
                    row.HeadingCandidate = row.UnderlineCandidate = true;
                    if (text != null) row.Text = text;
                }
                visitor(row);
                ring.Pop();
            }
        }
    }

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

    internal static string FenceInfo(string line) {
        char fence; int length; bool blank;
        if (!TryReadFence(line, out fence, out length, out blank) || blank) return null;
        int start = 0;
        while (line[start] == ' ') start++;
        string info = line.Substring(start + length).Trim();
        return info.Length == 0 ? null : info;
    }

    internal struct OutputCodeLine {
        internal bool Fence, Opens, Closes;
        internal InlineHtml.Tag Pre;
        internal bool Single { get { return Pre != null && Opens && Closes; } }
        internal bool Exists { get { return Fence || Pre != null || Opens || Closes || PreBody; } }
        internal bool PreBody;
    }

    internal static OutputCodeLine DescribeOutputCode(string line, LineBlockInfo block) {
        if (block.InFence) return new OutputCodeLine { Fence = true, Opens = block.IsFenceOpener, Closes = block.IsFenceCloser };
        if (block.InFrontMatter || block.InMath || block.InHtmlTable) return new OutputCodeLine();
        bool before = IsHtmlPre(block.Before), after = IsHtmlPre(block.After);
        InlineHtml.Tag tag;
        if (!before && !after && block.InHtmlPre && TrySingleLineCodeBlock(line, out tag))
            return new OutputCodeLine { Opens = true, Closes = true, Pre = tag };
        if (before && after) return new OutputCodeLine { PreBody = true };
        if (!before && !after && block.Kind != LineBlockKind.NonInline) return new OutputCodeLine();
        int tagStart;
        tag = InlineHtml.BlockTagLine(line, out tagStart);
        if (tag != null && tag.Name != "pre") tag = null;
        return new OutputCodeLine { Opens = !before && after, Closes = before || tag != null && tag.Closing, Pre = tag };
    }

    internal static bool ExpireOutputPre(int lineNumber, ref BlockState before) {
        int origin = before.HtmlOriginLine();
        if (!IsHtmlPre(before) || origin <= 0 || lineNumber - origin <= HtmlLineLimit) return false;
        before.HtmlDepth = 0; before.HtmlKinds = 0; before.HtmlOl = null; before.HtmlSince = 0; before.HtmlStart = null;
        before.HtmlPendingLi = new HtmlItemMarker();
        return true;
    }

    internal static LineBlockInfo SelectionBlockInfo(TextDocument document, DocumentLine line, ref string text, int frontMatter, BlockState before, BlockState after) {
        return BuildLineBlockInfo(new DocumentLineSource(document, line), ref text, frontMatter, before, after);
    }

    internal struct OutputCodeRange {
        internal int Opener, BodyFirst, BodyEnd, Closer;
        internal string Info;
        internal OutputCodeLine Start, End;
        internal int Last { get { return Closer >= 0 ? Closer : Math.Max(Opener, BodyEnd - 1); } }
        internal string Body(string[] lines) {
            if (Start.Single) return lines[Opener].Substring(Start.Pre.End, Start.Pre.CloseStart - Start.Pre.End);
            return String.Join("\n", lines, BodyFirst, BodyEnd - BodyFirst);
        }
    }

    internal static bool TryOutputCodeRange(string[] lines, int index, int frontMatter, LineBlockInfo block,
        out OutputCodeRange range, out BlockState state, Action checkpoint = null) {
        state = block.After;
        var start = DescribeOutputCode(lines[index], block);
        range = new OutputCodeRange { Start = start, Opener = index, BodyFirst = index + 1, BodyEnd = index + 1, Closer = -1 };
        if (!start.Opens) return false;
        if (start.Single) { range.Closer = index; return true; }
        if (start.Fence) range.Info = FenceInfo(lines[index]);
        for (int i = index + 1; i < lines.Length; i++) {
            if (checkpoint != null) checkpoint();
            LineBlockInfo next;
            var following = StepOutputBlock(lines, i, frontMatter, state, out next);
            if (!start.Fence && !IsHtmlPre(next.Before)) break;
            var end = DescribeOutputCode(lines[i], next);
            if (end.Closes) {
                if (start.Fence || end.Pre != null && end.Pre.Closing) {
                    range.Closer = i; range.End = end; state = following;
                }
                break;
            }
            state = following;
            range.BodyEnd = i + 1;
        }
        return true;
    }

    internal static BlockState StepOutputBlock(string[] lines, int index, int frontMatter, BlockState before, out LineBlockInfo info) {
        ExpireOutputPre(index + 1, ref before);
        BlockState state = StepBlock(lines, index, frontMatter, before, out info);
        if (state.Quote > 0 || IsOutputThematicBreak(lines[index], info)) {
            state.List = null;
            state.ListGap = false;
            info.After = state;
        }
        return state;
    }

    internal static bool IsOutputThematicBreak(string line, LineBlockInfo block) {
        return block.IsThematicBreak && QuoteMarkers(line).Depth == 0;
    }

    internal static ListState OutputHeadingOwner(LineBlockInfo block, LineBlockInfo underline) {
        return underline.StateKnown ? (underline.After.List != null ? block.After.List : null) : block.After.List;
    }

    internal static bool TryOutputListItem(string line, LineBlockInfo block, out ListPrefix prefix) {
        prefix = new ListPrefix();
        return block.After.List != null && block.Kind == LineBlockKind.None && !block.IsVerbatim &&
            !block.InTable && !block.IsThematicBreak && ReadList(line, out prefix);
    }

    internal static bool OutputListSiblings(ListState a, ListState b) {
        return a != null && b != null && a.Parent == b.Parent && a.Indent == b.Indent &&
            SameListKind(a.Ordered, a.Task, a.Delimiter, b.Ordered, b.Task, b.Delimiter);
    }

    internal static ListState OutputTableOwner(LineBlockInfo block) {
        return TableOwnerList(block.Before.List, block.After.TableColumns);
    }

    static bool HeadingBlock(LineBlockInfo block) {
        return !block.IsVerbatim && !block.InTable && block.Kind == LineBlockKind.None && !block.IsToc;
    }

    internal static bool IsTopLevelSectionHeading(string headingText, LineBlockInfo headingBlock, bool isSetext = false, LineBlockInfo underlineBlock = default(LineBlockInfo)) {
        if (!headingBlock.StateKnown || !HeadingBlock(headingBlock) || String.IsNullOrEmpty(headingText) ||
            (isSetext && (!headingBlock.After.Setext || !underlineBlock.StateKnown)) || QuoteMarkers(headingText).Depth != 0 ||
            DocumentQuoteDepthAt(headingBlock) != 0 || ItemQuoteOwnerAt(headingBlock) != null) return false;
        if (headingBlock.Before.List == null && headingBlock.After.List == null) return true;
        return OutputHeadingOwner(headingBlock, isSetext ? underlineBlock : new LineBlockInfo()) == null;
    }

    static bool TrySetextHeading(string text, string underline, LineBlockInfo block, out HeadingRange heading) {
        heading = new HeadingRange();
        if (!HeadingBlock(block) || !block.Before.Setext) return false;
        int level = ReadSetextUnderlineLevel(underline);
        if (level == 0) return false;
        heading = new HeadingRange { Level = level, BodyStart = SetextHeadingBodyStart(text), BodyEnd = text.Length };
        return true;
    }

    internal static bool TryOutputHeading(string[] lines, int index, int frontMatter, LineBlockInfo block,
        out HeadingRange heading, out LineBlockInfo underline) {
        heading = new HeadingRange(); underline = new LineBlockInfo();
        if (!HeadingBlock(block)) return false;
        string text = lines[index];
        if (QuoteMarkers(text).Depth == 0 && ItemQuoteOwnerAt(block) == null && TryHeadingLine(text, out heading)) return true;
        if (!block.After.Setext || index + 1 >= lines.Length || ReadSetextUnderlineLevel(lines[index + 1]) == 0) return false;
        StepOutputBlock(lines, index + 1, frontMatter, block.After, out underline);
        return TrySetextHeading(text, lines[index + 1], underline, out heading);
    }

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

    internal static int GuardFrontMatterEnd(TextDocument document) {
        return document == null ? 0 : EffectiveFrontMatterEnd(document);
    }

    internal static int GuardPlannedFrontMatterEnd(TextDocument document, DocumentLine first, DocumentLine last,
        List<string> finalized, List<string> pending, int pendingStart, int originalFront) {
        if (document == null || first == null || last == null) return originalFront;
        return first.LineNumber > 200 ? originalFront : PlannedFrontMatterEnd(new GuardPlannedBlockSource(document, first, last, finalized, pending, pendingStart, 1));
    }

    internal static BlockState StepGuardDocumentRow(TextDocument document, DocumentLine line, int frontMatter, BlockState before, out bool isSetextUnderline) {
        var src = new DocumentLineSource(document, line);
        bool sawHtml;
        string lineText;
        BlockState after = StepBlockCore(src, before, frontMatter, false, out sawHtml, out lineText);
        LineBlockInfo info = BuildLineBlockInfo(src, ref lineText, frontMatter, before, after);
        isSetextUnderline = !info.IsVerbatim && before.Setext && ReadSetextUnderlineLevel(lineText) > 0;
        return after;
    }

    internal static BlockState StepGuardPlannedRow(TextDocument document, DocumentLine first, DocumentLine last,
        List<string> finalized, List<string> pending, int pendingStart, int lineNumber, int frontMatter, BlockState before, out bool isSetextUnderline) {
        var src = new GuardPlannedBlockSource(document, first, last, finalized, pending, pendingStart, lineNumber);
        bool sawHtml;
        string lineText;
        BlockState after = StepBlockCore(src, before, frontMatter, false, out sawHtml, out lineText);
        LineBlockInfo info = BuildLineBlockInfo(src, ref lineText, frontMatter, before, after);
        isSetextUnderline = !info.IsVerbatim && before.Setext && ReadSetextUnderlineLevel(lineText) > 0;
        return after;
    }

    internal static bool StepFence(TextDocument document, DocumentLine line, ref char openFence, ref int openLength, out bool isFenceLine) {
        if (document == null || line == null) { isFenceLine = false; return openFence != '\0'; }
        return StepFenceAt(new DocumentLineSource(document, line), 0, ref openFence, ref openLength, out isFenceLine);
    }

    internal static int InlineLinkLabelEnd(string text, int open, ref int budget) { return LinkLabelEnd(text, open, ref budget); }
    internal static int InlineLinkTargetEnd(string text, int start, ref int budget) { return ImageEnd(text, start, ref budget); }
    internal static int InlineLinkTargetEnd(string text, int start, int limit, ref int budget) {
        int initial = Math.Min(budget, limit - start), bounded = initial;
        int close = ImageEnd(text, start, ref bounded);
        budget -= initial - bounded;
        return close < limit ? close : -1;
    }

    internal static bool IsTableRowState(TextDocument document, DocumentLine line, string text, bool beforeTable, bool beforeHeader, bool inQuote, int htmlListKind = 0) {
        if (document == null || line == null || String.IsNullOrEmpty(text)) return false;
        return IsTableRowStateAt(new DocumentLineSource(document, line), text, beforeTable, beforeHeader, inQuote, htmlListKind);
    }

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

    internal static bool HasAttachedSession(TextDocument document) {
        return AttachedSession(document) != null;
    }

    internal static CommandResult PlanPlainCommit(TextDocument document, int at, string text) {
        int lineBreak = text.IndexOfAny(new[] { '\r', '\n' });
        Session session = lineBreak < 0 ? null : AttachedSession(document);
        if (session != null) {
            string newline = NewlineConverter.ForLine(document, document.GetLineByOffset(at),
                NewlineConverter.DelimiterAt(text[lineBreak], lineBreak + 1 < text.Length ? text[lineBreak + 1] : '\0'));
            CommandResult placement = Session.PlanBlockPlacement(document, session, at, 0, text, newline, false, false, false);
            if (placement != null) return placement.Edits.Count == 0 ? null : placement;
            if (session.StructureGate(at, 0, text)) return null;
        }
        var plain = new CommandResult { SelectionStart=at + text.Length };
        plain.Add(at, 0, text);
        return plain;
    }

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

    static void TrackRejectedHtmlTable(HashSet<DocumentLine> rejected, DocumentLine line, BlockState next, bool sawHtmlTable, bool htmlTableLimit) {
        if (sawHtmlTable && next.HtmlTable == 0 && !next.HtmlTableOne && htmlTableLimit) rejected.Add(line);
        else if (rejected.Count != 0) rejected.Remove(line);
    }

    static void VisitRejectedHtmlTablesAbove(HashSet<DocumentLine> rejected, DocumentLine edited, Action<DocumentLine> visit) {
        if (rejected.Count == 0 || edited == null) return;
        for (int distance = 1; distance < HtmlTableModel.BlockLines && edited.PreviousLine != null; distance++) {
            edited = edited.PreviousLine;
            if (rejected.Contains(edited)) visit(edited);
        }
    }

    internal sealed class DetachedBlockCache : ILineTracker, IDisposable {
        readonly TextDocument document;
        readonly CompressingTreeList<BlockState> states = new CompressingTreeList<BlockState>(delegate(BlockState a, BlockState b) { return a.Equals(b); });
        readonly CompressingTreeList<bool> valid = new CompressingTreeList<bool>(delegate(bool a, bool b) { return a == b; });
        readonly WeakLineTracker tracker;
        int firstInvalid;
        int warmThrough;
        bool warmQueued;
        int frontMatterEnd;
        bool frontMatterValid;
        bool sawHtmlTableOpener;
        readonly HashSet<DocumentLine> rejectedHtmlTableOpeners = new HashSet<DocumentLine>();
        int previousLineCount;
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
                    rejectedHtmlTableOpeners.Clear();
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
            rejectedHtmlTableOpeners.Clear();
            previousLineCount = document.LineCount;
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

        internal void RequestWarmThrough(int targetLine) {
            if (frontMatterValid && (targetLine <= frontMatterEnd || targetLine < firstInvalid)) return;
            Dispatcher dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
            if (dispatcher == null || dispatcher.HasShutdownStarted) return;
            warmThrough = Math.Max(warmThrough, targetLine);
            if (warmQueued) return;
            warmQueued = true;
            var weak = new WeakReference<DetachedBlockCache>(this);
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                DetachedBlockCache cache;
                if (weak.TryGetTarget(out cache)) cache.WarmSlice();
            }));
        }

        void WarmSlice() {
            warmQueued = false;
            int target = Math.Min(warmThrough, document.LineCount);
            warmThrough = 0;
            if (target <= 0 || AttachedSession(document) != null) return;
            BlockState before, after;
            if (!TryEnsure(target, 256, out before, out after)) RequestWarmThrough(target);
        }

        void AdvanceFirstInvalid(int number) {
            int next = number + 1;
            if (next >= valid.Count) firstInvalid = int.MaxValue;
            else if (!valid[next]) firstInvalid = next;
            else {
                int invalid = valid.IndexOf(false);
                firstInvalid = invalid < 0 ? int.MaxValue : invalid;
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
                    AdvanceFirstInvalid(number);
                    continue;
                }
                if (steps >= budget) return false;
                DocumentLine line = document.GetLineByNumber(number);
                BlockState old = states[number];
                bool sawHtmlTable, htmlTableLimit;
                string unusedText;
                BlockState next = StepBlock(document, line, states[number - 1], frontMatterEnd, out sawHtmlTable, out htmlTableLimit, out unusedText);
                if (sawHtmlTable) sawHtmlTableOpener = true;
                TrackRejectedHtmlTable(rejectedHtmlTableOpeners, line, next, sawHtmlTable, htmlTableLimit);
                steps++;
#if PROBES
                DiagDetachedBlockScans++;
#endif
                states[number] = next;
                valid[number] = true;
                if (!old.Equals(next) && number + 1 < valid.Count) valid[number + 1] = false;
                AdvanceFirstInvalid(number);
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
            if (rejectedHtmlTableOpeners.Count != 0) rejectedHtmlTableOpeners.Remove(line);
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
            bool shrank = e.RemovalLength > e.InsertionLength || document.LineCount < previousLineCount;
            previousLineCount = document.LineCount;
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
                if (shrank && rejectedHtmlTableOpeners.Count != 0)
                    VisitRejectedHtmlTablesAbove(rejectedHtmlTableOpeners, edited, delegate(DocumentLine rejected) { Invalidate(rejected.LineNumber); });
                if (opener != null && (opener.IsDeleted || opener.LineNumber > document.LineCount || !Object.ReferenceEquals(document.GetLineByNumber(opener.LineNumber), opener)))
                    opener = null;
                if (opener == null) {
                    bool tag = IsHtmlTableTagRange(document, number, lastNumber, 32);
                    if (!tag && !known) tag = true;
                    if (!tag && HtmlTableBoundaryChanged(document, e, number, lastNumber)) tag = true;
                    if (tag) opener = FindHtmlTableOpenerAbove(document, edited, lastNumber, null, this);
                }
                if (opener != null) Invalidate(opener.LineNumber);
            }
        }

        public void Dispose() { tracker.Deregister(); }
    }

    internal static int InvalidateMathLookback(TextDocument document, DocumentLine edited, BlockCache liveBlocks, DetachedBlockCache detachedBlocks, ref List<DocumentLine> dirtyPath) {
        if (!MathRender.Seen || document == null || edited == null) return 0;
        int farthest = 0;
        int walkedPath = 0;
        DocumentLine at = edited.PreviousLine;
        for (int walked = 0; at != null && walked <= MathRender.BlockLines; walked++, at = at.PreviousLine) {
            if (dirtyPath != null) dirtyPath.Add(at);
            walkedPath++;
            if (at.Length == 0) {
                if (walked == 0) continue;
                break;
            }
            if (at.Length > 64) continue;
            int p = 0;
            while (p < at.Length && (document.GetCharAt(at.Offset + p) == ' ' || document.GetCharAt(at.Offset + p) == '\t')) p++;
            if (p >= at.Length) {
                if (walked == 0) continue;
                break;
            }
            int spaces = 0;
            while (spaces < p && document.GetCharAt(at.Offset + spaces) == ' ') spaces++;
            if (spaces != p || p > 3) continue;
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

    static int HtmlTableTextSignature(string text, out bool hasTag) {
        hasTag = false;
        if (string.IsNullOrEmpty(text)) return 0;
        int sig = 0, start = 0, len = text.Length;
        while (start <= len) {
            int end = start;
            while (end < len && text[end] != '\r' && text[end] != '\n') end++;
            if (end > start) {
                string line = start == 0 && end == len ? text : text.Substring(start, end - start);
                if (line.Length <= HtmlTableModel.SourceLimit) {
                    sig = unchecked(sig * 31 + HtmlTableModel.TableCloseScanner.LineSignature(line));
                    if (!hasTag && line.Length >= 3 && (HtmlTableModel.IsTableOpener(line) || HtmlTableModel.ContainsTableClose(line)))
                        hasTag = true;
                }
            }
            if (end >= len) break;
            start = text[end] == '\r' && end + 1 < len && text[end + 1] == '\n' ? end + 2 : end + 1;
        }
        return sig;
    }

    static bool HtmlTableBoundaryChanged(TextDocument document, DocumentChangeEventArgs e, int firstLine, int lastNumber) {
        if (document == null || e == null) return false;
        if (e.RemovalLength > HtmlTableModel.SourceLimit || e.InsertionLength > HtmlTableModel.SourceLimit) return true;
        if (lastNumber - firstLine > 32) return true;
        DocumentLine first = document.GetLineByNumber(Math.Max(1, Math.Min(firstLine, document.LineCount)));
        DocumentLine last = document.GetLineByNumber(Math.Max(1, Math.Min(lastNumber, document.LineCount)));
        int spanLength = last.EndOffset - first.Offset;
        if (spanLength > HtmlTableModel.SourceLimit) return true;
        string after = document.GetText(first.Offset, spanLength);
        string removed = e.RemovalLength > 0 && e.RemovedText != null ? e.RemovedText.Text : string.Empty;
        int localOffset = Math.Max(0, Math.Min(e.Offset - first.Offset, after.Length));
        int localInsertEnd = Math.Min(after.Length, localOffset + Math.Max(0, e.InsertionLength));
        string before = after.Substring(0, localOffset) + removed + after.Substring(localInsertEnd);
        bool beforeTag, afterTag;
        int beforeSig = HtmlTableTextSignature(before, out beforeTag);
        if (beforeTag) return true;
        int afterSig = HtmlTableTextSignature(after, out afterTag);
        return afterTag || beforeSig != afterSig;
    }

    internal static int HtmlTableRangeSignature(TextDocument document, int firstLine, int lastNumber) {
        if (document == null) return 0;
        int sig = 0;
        int last = Math.Min(lastNumber, document.LineCount);
        for (int n = Math.Max(1, firstLine); n <= last; n++) {
            DocumentLine line = document.GetLineByNumber(n);
            if (line == null || line.Length == 0 || line.Length > HtmlTableModel.SourceLimit) continue;
            string text = line.Length <= ParseLimit ? ShortText(document, line) : document.GetText(line);
            sig = unchecked(sig * 31 + HtmlTableModel.TableCloseScanner.LineSignature(text));
        }
        return sig;
    }

    internal static DocumentLine FindHtmlTableOpenerAbove(TextDocument document, DocumentLine edited, BlockCache liveBlocks, DetachedBlockCache detachedBlocks) {
        return FindHtmlTableOpenerAbove(document, edited, edited != null ? edited.LineNumber : 0, liveBlocks, detachedBlocks);
    }

    internal static DocumentLine FindHtmlTableOpenerAbove(TextDocument document, DocumentLine edited, int lastNumber, BlockCache liveBlocks, DetachedBlockCache detachedBlocks) {
        if (document == null || edited == null) return null;
        DocumentLine at = edited.PreviousLine;
        var comments = new HtmlCommentAbove(document, edited.LineNumber - 1 - HtmlTableModel.BlockLines, liveBlocks, detachedBlocks);
        for (int walked = 0; at != null && walked <= HtmlTableModel.BlockLines; walked++, at = at.PreviousLine) {
#if PROBES
            HtmlTableRender.DiagInvalidateWalks++;
#endif
            if (at.Length < 3 || at.Length > HtmlTableModel.SourceLimit) continue;
            string text = at.Length <= ParseLimit ? ShortText(document, at) : document.GetText(at);
            bool lineKnown = liveBlocks != null ? liveBlocks.IsKnown(at.LineNumber) : (detachedBlocks != null && detachedBlocks.IsKnown(at.LineNumber));
            bool tableText = text.IndexOf("table", StringComparison.OrdinalIgnoreCase) >= 0;
            if (lineKnown) {
                BlockState afterAt = liveBlocks != null ? liveBlocks.After(at.LineNumber) : detachedBlocks.After(at.LineNumber);
                if (afterAt.HtmlTable > 0) {
                    BlockState beforeAt = liveBlocks != null ? liveBlocks.Before(at.LineNumber) : detachedBlocks.Before(at.LineNumber);
                    DocumentLine start = beforeAt.HtmlTableStart ?? afterAt.HtmlTableStart;
                    if (start != null && !start.IsDeleted && start.LineNumber <= document.LineCount && Object.ReferenceEquals(document.GetLineByNumber(start.LineNumber), start))
                        return start;
                }
                if (afterAt.HtmlTableOne && !comments.StartsInComment(at)) break;
            }
            if (!tableText) continue;
            bool startInComment = comments.StartsInComment(at);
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

    internal sealed class HtmlCommentAbove {
        readonly TextDocument document;
        readonly int floor;
        readonly BlockCache liveBlocks;
        readonly DetachedBlockCache detachedBlocks;
        int scannedFrom, markerLine, fenceScanned, frontMatter;
        bool markerOpen;
        BlockState fenceState;
        HashSet<int> fencedLines;

        internal HtmlCommentAbove(TextDocument document, int floor, BlockCache liveBlocks = null, DetachedBlockCache detachedBlocks = null) {
            this.document = document;
            this.floor = Math.Max(1, floor);
            this.liveBlocks = liveBlocks;
            this.detachedBlocks = detachedBlocks;
            this.frontMatter = -1;
        }

        bool IsFencedLine(int lineNumber) {
            if (liveBlocks != null && liveBlocks.IsCurrentFor(document) && liveBlocks.IsKnown(lineNumber))
                return liveBlocks.Before(lineNumber).Fence != '\0' || liveBlocks.After(lineNumber).Fence != '\0';
            if (detachedBlocks != null && detachedBlocks.IsKnown(lineNumber) && (lineNumber == 1 || detachedBlocks.IsKnown(lineNumber - 1)))
                return detachedBlocks.Before(lineNumber).Fence != '\0' || detachedBlocks.After(lineNumber).Fence != '\0';
            EnsureFenceThrough(lineNumber);
            return fencedLines != null && fencedLines.Contains(lineNumber);
        }

        void EnsureFenceThrough(int target) {
            if (fenceScanned >= target) return;
            if (fenceScanned == 0) {
                fenceScanned = floor - 1;
                if (frontMatter < 0) {
                    int cachedFm = -1;
                    BlockCache live = liveBlocks ?? (detachedBlocks == null ? AttachedBlocks(document, out cachedFm) : null);
                    if (live != null && live.IsCurrentFor(document)) {
                        frontMatter = cachedFm >= 0 ? cachedFm : live.FrontMatter.EndLine;
                        if (floor > 1 && live.IsKnown(floor)) fenceState = live.Before(floor);
                    } else if (detachedBlocks != null && floor > 1 && detachedBlocks.IsKnown(floor - 1)) {
                        frontMatter = Math.Min(FrontMatterEnd(document), document.LineCount);
                        fenceState = detachedBlocks.Before(floor);
                    } else {
                        frontMatter = Math.Min(FrontMatterEnd(document), document.LineCount);
                    }
                }
            }
            int limit = Math.Min(target, document.LineCount);
            DocumentLine cur = fenceScanned < limit ? document.GetLineByNumber(fenceScanned + 1) : null;
            while (cur != null && cur.LineNumber <= limit) {
                bool beforeFence = fenceState.Fence != '\0';
                bool unusedHtmlTable;
                string unusedText;
                int unusedOl;
                fenceState = StepBlockCore(new DocumentLineSource(document, cur), fenceState, frontMatter, true, false, out unusedHtmlTable, out unusedText, out unusedOl, false);
                if (beforeFence || fenceState.Fence != '\0') {
                    if (fencedLines == null) fencedLines = new HashSet<int>();
                    fencedLines.Add(cur.LineNumber);
                }
                fenceScanned = cur.LineNumber;
                cur = cur.NextLine;
            }
        }

        static string MaskInlineCodeOutsideComments(string text) {
            if (text.IndexOf('`') < 0) return text;
            int len = text.Length;
            char[] buf = null;
            int i = 0;
            while (i < len) {
                char c = text[i];
                if (c == '\\' && i + 1 < len) {
                    i += 2;
                    continue;
                }
                if (c == '<' && i + 3 < len && text[i + 1] == '!' && text[i + 2] == '-' && text[i + 3] == '-') {
                    int end = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    if (end < 0) break;
                    i = end + 3;
                    continue;
                }
                if (c == '`') {
                    int run = 1;
                    while (i + run < len && text[i + run] == '`') run++;
                    int j = i + run;
                    int close = -1;
                    while (j < len) {
                        if (text[j] == '`') {
                            int endRun = 1;
                            while (j + endRun < len && text[j + endRun] == '`') endRun++;
                            if (endRun == run) { close = j; break; }
                            j += endRun;
                        } else j++;
                    }
                    if (close >= 0) {
                        int spanEnd = close + run;
                        if (buf == null) buf = text.ToCharArray();
                        for (int k = i; k < spanEnd; k++) buf[k] = ' ';
                        i = spanEnd;
                        continue;
                    }
                    i += run;
                    continue;
                }
                i++;
            }
            return buf == null ? text : new string(buf);
        }

        internal bool StartsInComment(DocumentLine line) {
            int number = line.LineNumber;
            if (number > markerLine && number <= scannedFrom) return markerOpen;
            scannedFrom = number;
            markerLine = 0;
            markerOpen = false;
            for (DocumentLine cur = line.PreviousLine; cur != null && cur.LineNumber >= floor; cur = cur.PreviousLine) {
                if (cur.Length < 3 || cur.Length > HtmlTableModel.SourceLimit) continue;
                string text = cur.Length <= ParseLimit ? ShortText(document, cur) : document.GetText(cur);
                if (text.IndexOf("-->", StringComparison.Ordinal) < 0 && text.IndexOf("<!--", StringComparison.Ordinal) < 0) continue;
                string masked = MaskInlineCodeOutsideComments(text);
                if (masked.IndexOf("-->", StringComparison.Ordinal) < 0 && masked.IndexOf("<!--", StringComparison.Ordinal) < 0) continue;
                if (IsFencedLine(cur.LineNumber)) continue;
                bool inComment, inTag;
                char quote;
                int pending;
                HtmlTableModel.TableCloseScanner.InspectLineEnd(masked, out inComment, out inTag, out quote, out pending);
                markerLine = cur.LineNumber;
                markerOpen = inComment;
                break;
            }
            return markerOpen;
        }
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

    internal static BlockState Step(TextDocument document, DocumentLine line, BlockState before) {
        if (document == null || line == null) return before;
        int frontMatter = EffectiveFrontMatterEnd(document);
        bool sawHtmlTable;
        string lineText;
        return StepBlock(document, line, before, frontMatter, out sawHtmlTable, out lineText);
    }

    static BlockState StepBlock(TextDocument document, DocumentLine line, BlockState before, int frontMatter, out bool sawHtmlTable, out string lineText) {
        bool htmlTableLimit;
        return StepBlock(document, line, before, frontMatter, out sawHtmlTable, out htmlTableLimit, out lineText);
    }

    static BlockState StepBlock(TextDocument document, DocumentLine line, BlockState before, int frontMatter, out bool sawHtmlTable, out bool htmlTableLimit, out string lineText) {
        if (document == null || line == null) { sawHtmlTable = false; htmlTableLimit = false; lineText = null; return before; }
        int countedOlLevel;
        return StepBlockCore(new DocumentLineSource(document, line), before, frontMatter, false, false, out sawHtmlTable, out htmlTableLimit, out lineText, out countedOlLevel);
    }

    internal static BlockState StepContainer(TextDocument document, DocumentLine line, BlockState before) {
        if (document == null || line == null) return before;
        int frontMatter = EffectiveFrontMatterEnd(document);
        bool sawHtmlTable;
        string unusedText;
        return StepBlockCore(new DocumentLineSource(document, line), before, frontMatter, true, out sawHtmlTable, out unusedText);
    }

    static ListState TableOwnerList(ListState list, int tableColumns, bool includeAligned = false) {
        if (tableColumns <= 0 && !includeAligned) return null;
        for (; list != null; list = list.Parent)
            if (tableColumns > list.Indent || includeAligned && tableColumns == list.Indent) return list;
        return null;
    }

    struct OffsetBlockSource<TSource> : IBlockLineSource where TSource : struct, IBlockLineSource {
        readonly TSource inner;
        readonly int offset;
        internal OffsetBlockSource(TSource inner, int offset) { this.inner = inner; this.offset = offset; }
        public bool HasLine(int lookahead) { return inner.HasLine(lookahead + offset); }
        public int LineNumber(int lookahead) { return inner.LineNumber(lookahead + offset); }
        public int LineLength(int lookahead) { return inner.LineLength(lookahead + offset); }
        public int CharScanLimit(int lookahead) { return inner.CharScanLimit(lookahead + offset); }
        public char CharAt(int lookahead, int column) { return inner.CharAt(lookahead + offset, column); }
        public string ShortText(int lookahead) { return inner.ShortText(lookahead + offset); }
        public string Text(int lookahead, int maxChars) { return inner.Text(lookahead + offset, maxChars); }
        public DocumentLine DocumentLineAt(int lookahead) { return inner.DocumentLineAt(lookahead + offset); }
        public TextDocument DocumentAt() { return inner.DocumentAt(); }
    }

    static int HtmlReversedItems<TSource>(TSource source, string text, BlockState before, int frontMatter, bool containersOnly) where TSource : struct, IBlockLineSource {
        if (text == null || text.IndexOf("reversed", StringComparison.OrdinalIgnoreCase) < 0) return -1;
        int at, explicitStart;
        InlineHtml.Tag tag = InlineHtml.BlockTagLine(text, out at);
        if (tag == null || tag.Closing || tag.Name != "ol" || HtmlIntAttribute(text, tag, "start", out explicitStart) ||
            !HtmlTagHasAttribute(text, tag, "reversed")) return -1;
        int lineNumber = source.LineNumber(0);
        int beforeOrigin = before.HtmlOriginLine();
        int effectiveBeforeDepth = before.HtmlDepth > 0 && beforeOrigin > 0 && lineNumber - beforeOrigin > HtmlLineLimit ? 0 : before.HtmlDepth;
        bool unusedSaw;
        string unusedText;
        int unusedCounted;
        BlockState state = StepBlockCore(source, before, frontMatter, containersOnly, true, out unusedSaw, out unusedText, out unusedCounted);
        int targetDepth = state.HtmlDepth;
        if (targetDepth != effectiveBeforeDepth + 1 || HtmlKindAt(state.HtmlKinds, targetDepth - 1) != HtmlOl) return -1;
        int origin = state.HtmlOriginLine();
        if (origin <= 0) origin = lineNumber;
        int last = origin + HtmlLineLimit - lineNumber, count = 0;
        for (int ahead = 1; ahead <= last && source.HasLine(ahead); ahead++) {
            var atAhead = new OffsetBlockSource<TSource>(source, ahead);
            int countedLevel;
            state = StepBlockCore(atAhead, state, frontMatter, containersOnly, true, out unusedSaw, out unusedText, out countedLevel);
            if (countedLevel == targetDepth - 1) {
                var liItems = MarkdownPlainText.HtmlLiItems(unusedText);
                count += liItems != null && liItems.Count > 1 ? liItems.Count : 1;
            }
            if (state.HtmlDepth < targetDepth || state.HtmlOriginLine() != origin) break;
        }
        return count;
    }

    static BlockState StepBlockCore<TSource>(TSource source, BlockState before, int frontMatter, bool containersOnly, out bool sawHtmlTable, out string lineText)
        where TSource : struct, IBlockLineSource {
        int countedOlLevel;
        return StepBlockCore(source, before, frontMatter, containersOnly, false, out sawHtmlTable, out lineText, out countedOlLevel);
    }

    static BlockState StepBlockCore<TSource>(TSource source, BlockState before, int frontMatter, bool containersOnly, bool skipReversed, out bool sawHtmlTable, out string lineText, out int countedOlLevel, bool markMathSeen = true)
        where TSource : struct, IBlockLineSource {
        bool htmlTableLimit;
        return StepBlockCore(source, before, frontMatter, containersOnly, skipReversed, out sawHtmlTable, out htmlTableLimit, out lineText, out countedOlLevel, markMathSeen);
    }

    static BlockState StepBlockCore<TSource>(TSource source, BlockState before, int frontMatter, bool containersOnly, bool skipReversed, out bool sawHtmlTable, out bool htmlTableLimit, out string lineText, out int countedOlLevel, bool markMathSeen = true)
        where TSource : struct, IBlockLineSource {
        sawHtmlTable = false;
        htmlTableLimit = false;
        lineText = null;
        countedOlLevel = -1;
        int lineNumber = source.LineNumber(0);
        if (frontMatter > 0 && lineNumber <= frontMatter) return new BlockState();
        if (before.HtmlPendingLi.Kind != 0 && before.HtmlOriginLine() > 0 && lineNumber - before.HtmlOriginLine() > HtmlLineLimit)
            before.HtmlPendingLi = new HtmlItemMarker();
        if (before.Math > 0) return HtmlCarry(before, before.Math == 1
            ? new BlockState { List = before.List, ListGap = before.ListGap }
            : new BlockState { Math = before.Math - 1, MathStart = before.MathStart, List = before.List, ListGap = before.ListGap });
        if (before.HtmlTable > 0) return HtmlCarry(before, before.HtmlTable == 1
            ? new BlockState { List = before.List }
            : new BlockState { List = before.List, HtmlTable = before.HtmlTable - 1, HtmlTableStart = before.HtmlTableStart });
        char openFence = before.Fence;
        int openLength = before.FenceLength;
        bool isFenceLine;
        if (openFence != '\0') {
            StepFenceAt(source, 0, ref openFence, ref openLength, out isFenceLine);
            return isFenceLine ? HtmlCarry(before, new BlockState { List = before.List, ListGap = before.ListGap }) : before;
        }
        DocumentLine docLine = source.DocumentLineAt(0);
        bool inHtmlPre = HtmlHas(before, HtmlPre);
        int lineLength = source.LineLength(0);
        if (containersOnly) {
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
                int origin = before.HtmlOriginLine();
                if (before.HtmlDepth > 0 && origin > 0 && lineNumber - origin > HtmlLineLimit)
                    return new BlockState();
                if (before.HtmlPendingLi.Kind != 0 && lead < scanCap && before.HtmlPendingLi.Depth == before.HtmlDepth && !inHtmlPre)
                    before.HtmlPendingLi = new HtmlItemMarker();
                return HtmlCarry(before, new BlockState());
            }
        }
        int math = MathOpenAt(source, before, markMathSeen);
        if (math > 0 && (!containersOnly || !DollarMathOpenerAt(source) || !PreviousLineEndsInQuote(source.DocumentAt(), docLine, frontMatter))) {
            int columns = 0;
            while (columns < lineLength && source.CharAt(0, columns) == ' ') columns++;
            ListState owner = containersOnly || before.Quote > 0 ? null : TableOwnerList(before.List, columns);
            return HtmlCarry(before, new BlockState { Math = math, MathStart = docLine, List = owner, ListGap = owner != null && before.ListGap });
        }
        if (!inHtmlPre && StepFenceAt(source, 0, ref openFence, ref openLength, out isFenceLine)) {
            int columns = 0;
            while (columns < lineLength && source.CharAt(0, columns) == ' ') columns++;
            ListState owner = containersOnly || before.Quote > 0 ? null : TableOwnerList(before.List, columns);
            return HtmlCarry(before, new BlockState { Fence = openFence, FenceLength = openLength, FenceStart = docLine, List = owner, ListGap = owner != null && before.ListGap });
        }
        int htmlTable = HtmlTableOpenAt(source, before, out sawHtmlTable, out htmlTableLimit);
        if (htmlTable >= 0 && (!containersOnly || !PreviousLineEndsInQuote(source.DocumentAt(), docLine, frontMatter))) {
            int htmlTableColumns = 0;
            while (htmlTableColumns < lineLength && source.CharAt(0, htmlTableColumns) == ' ') htmlTableColumns++;
            ListState owner = containersOnly ? null : TableOwnerList(before.List, htmlTableColumns, !before.ListGap && before.Quote == 0);
            return HtmlCarry(before, htmlTable == 0
                ? new BlockState { HtmlTableOne = true, List = owner, TableColumns = htmlTableColumns }
                : new BlockState { HtmlTable = htmlTable, HtmlTableStart = docLine, List = owner, TableColumns = htmlTableColumns });
        }
        bool oversized = lineLength > ParseLimit;
        string text = oversized ? null : source.ShortText(0);
        lineText = text;
        int htmlDepth = before.HtmlDepth, htmlSince = before.HtmlSince;
        DocumentLine htmlStart = before.HtmlStart;
        long htmlKinds = before.HtmlKinds;
        HtmlOlState htmlOl = before.HtmlOl;
        HtmlItemMarker pending = before.HtmlPendingLi;
        int reversedItems = skipReversed ? -1 : HtmlReversedItems(source, text, before, frontMatter, containersOnly);
        HtmlScanLine(text, lineNumber, docLine, ref htmlDepth, ref htmlKinds, ref htmlOl, ref htmlSince, ref htmlStart, ref pending, reversedItems, out countedOlLevel);
        if (oversized || inHtmlPre || containersOnly) {
            long oversizedOl;
            string shortRow = oversized && !inHtmlPre && !containersOnly && before.Table && !before.TableHeader ? source.ShortText(0) : null;
            if (shortRow != null && CanBePipeTableRow(shortRow) && !IsHtmlBlockTableBreaker(shortRow, HtmlListOf(before, out oversizedOl)))
                return new BlockState {
                    Table = true,
                    TableStart = before.TableStart,
                    TableColumns = before.TableColumns,
                    List = before.List,
                    HtmlDepth = htmlDepth,
                    HtmlKinds = htmlKinds,
                    HtmlOl = htmlOl,
                    HtmlPendingLi = pending,
                    HtmlSince = htmlSince,
                    HtmlStart = htmlStart
                };
            return new BlockState { HtmlDepth = htmlDepth, HtmlKinds = htmlKinds, HtmlOl = htmlOl, HtmlPendingLi = pending, HtmlSince = htmlSince, HtmlStart = htmlStart };
        }
        long tableOl;
        bool table = IsTableRowStateAt(source, text, before.Table, before.TableHeader, CanLazyContinueQuote(before), HtmlListOf(before, out tableOl));
        int quoteBody;
        int quote = QuoteMarkers(text, out quoteBody);
        if (table) quote = 0;
        bool plainBlank = BlankLine(text);
        bool blank = (before.Quote <= 0 && plainBlank) ||
            (quote > 0 && quote == before.Quote && BlankLine(text, quoteBody));
        int tableColumns = 0;
        if (table) {
            if (before.Table) tableColumns = before.TableColumns;
            else for (int p = 0; p < text.Length && (text[p] == ' ' || text[p] == '\t'); p++) tableColumns += text[p] == '\t' ? 4 : 1;
        }
        ListState quoteItemList = quote > 0 && before.Quote <= 0 && !table && !blank && before.List != null ? QuoteContinuationList(text, before.List) : null;
        ListState prevList = quoteItemList != null ? null : PreviousListForQuote(before.List, before.Quote, quote, text);
        bool quotedGap = plainBlank && before.Quote > 0 && !table;
        ListState list = quoteItemList != null ? quoteItemList
            : quotedGap ? prevList
            : table ? (before.Table ? before.List : TableOwnerList(prevList, tableColumns, !before.ListGap && before.Quote == quote))
            : blank ? prevList : NextList(text, ListScanStart(text), docLine, prevList, quote);
        if (list == null && !table && !blank && before.List != null && (before.Quote <= 0 || quote > 0))
            list = ContinuationList(text, ListScanStart(text), prevList, before.Setext && quote == 0 && SetextUnderlineLevel(text) > 0, quote);
        int itemQuote = 0, itemAlertLevel = 0;
        AlertKind itemAlert = AlertKind.None;
        if (quoteItemList != null) {
            bool join = Object.ReferenceEquals(list, before.List);
            int above = join ? before.ItemQuote : 0;
            itemQuote = quote;
            int itemEnd, itemTitle; string itemWord;
            if (quote > above) itemAlert = MarkdownPlainText.AlertMarker(text, quoteBody, out itemEnd, out itemTitle, out itemWord);
            if (itemAlert != AlertKind.None) itemAlertLevel = quote;
            else if (join && before.ItemAlert != AlertKind.None && quote >= before.ItemAlertLevel) { itemAlert = before.ItemAlert; itemAlertLevel = before.ItemAlertLevel; }
            quote = 0;
        }
        if (itemQuote == 0 && !table && !blank && list != null) {
            ListPrefix itemPrefix;
            if (ReadList(text, quote > 0 ? quoteBody : 0, out itemPrefix)) {
                QuotePrefix markers = QuoteMarkersAt(text, itemPrefix.Body, quote);
                if (markers.Depth > 0) {
                    itemQuote = quote + markers.Depth;
                    int itemEnd, itemTitle; string itemWord;
                    itemAlert = MarkdownPlainText.AlertMarker(text, markers.BodyStart, out itemEnd, out itemTitle, out itemWord);
                    if (itemAlert != AlertKind.None) itemAlertLevel = itemQuote;
                }
            }
        }
        bool listGap = (blank || quotedGap) && list != null;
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
        string oneLineMath;
        int tagStart;
        InlineHtml.Tag singleHtml, detHtml, sumHtml;
        InlineHtml.Tag leadHtml = InlineHtml.LeadingBlockTag(text, out tagStart);
        if (pending.Kind != 0 && pending.Depth == htmlDepth && !plainBlank && !table && leadHtml == null &&
            !TryOneLineMath(before, lineLength, text, out oneLineMath) && !IsRule(text))
            pending = new HtmlItemMarker();
        long unusedListNum;
        bool leadingHtmlLi = leadHtml != null && !leadHtml.Closing && leadHtml.Name == "li" && HtmlListOf(before, out unusedListNum) != 0;
        bool toc = list == null && quote == 0 && itemQuote == 0 && before.HtmlDepth == 0 && htmlDepth == 0 && MarkdownPlainText.TocLine(text);
        bool setext = !table && quote == 0 && itemQuote == 0 && !toc &&
            !TryOneLineMath(before, lineLength, text, out oneLineMath) &&
            InlineHtml.BlockTagLine(text, out tagStart) == null && !MarkdownPlainText.SingleLineHtmlBlock(text, out singleHtml) &&
            !InlineHtml.DetailsSummaryLine(text, out detHtml, out sumHtml) && !leadingHtmlLi &&
            SetextText(text, before.Setext);
        return new BlockState {
            Table = table,
            TableHeader = table && !before.Table,
            TableStart = table ? before.Table ? before.TableStart : docLine : null,
            TableColumns = tableColumns,
            List = list,
            ListGap = listGap,
            Setext = setext,
            Quote = quote,
            QuoteParagraph = quoteParagraph,
            Alert = alert,
            AlertLevel = alertLevel,
            ItemQuote = itemQuote,
            ItemAlert = itemAlert,
            ItemAlertLevel = itemAlertLevel,
            HtmlDepth = htmlDepth,
            HtmlKinds = htmlKinds,
            HtmlOl = htmlOl,
            HtmlPendingLi = pending,
            HtmlSince = htmlSince,
            HtmlStart = htmlStart
        };
    }

    static bool TrySingleLineCodeBlock(string text, out InlineHtml.Tag open) {
        if (InlineHtml.SingleLineBlock(text, out open) && open.Name == "pre") return true;
        open = null;
        return false;
    }

    internal static LineBlockKind ClassifyLineBlock(TextDocument document, DocumentLine line, ref string text, int frontMatter, BlockState before, BlockState after) {
        if (document == null || line == null) return LineBlockKind.None;
        string oneLineMath;
        return ClassifyLineBlockCore(new DocumentLineSource(document, line), ref text, frontMatter, before, after, out oneLineMath);
    }

    static LineBlockKind ClassifyLineBlockCore<TSource>(TSource source, ref string text, int frontMatter, BlockState before, BlockState after, out string oneLineMath)
        where TSource : struct, IBlockLineSource {
        oneLineMath = null;
        int lineNumber = source.LineNumber(0);
        int lineLength = source.LineLength(0);
        if (frontMatter > 0 && lineNumber <= frontMatter) return LineBlockKind.Code;
        if (before.Math > 0 || after.Math > 0) return LineBlockKind.NonInline;
        if (before.Fence != '\0' || after.Fence != '\0') return LineBlockKind.Code;
        if (lineLength > ParseLimit) return HtmlHas(before, HtmlPre) ? LineBlockKind.Code : LineBlockKind.NonInline;
        if (text == null) text = source.ShortText(0);
        if (TryOneLineMath(before, lineLength, text, out oneLineMath)) return LineBlockKind.NonInline;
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
        info.Kind = ClassifyLineBlockCore(source, ref lineText, frontMatter, before, after, out info.OneLineMath);
        info.InMath = before.Math > 0 || after.Math > 0 || info.OneLineMath != null;
        info.IsToc = info.Kind == LineBlockKind.None && !info.InTable && after.Quote == 0 &&
            after.ItemQuote == 0 && after.List == null && before.HtmlDepth == 0 && after.HtmlDepth == 0 &&
            MarkdownPlainText.TocLine(lineText);
        info.InHtmlTable = before.HtmlTable > 0 || after.HtmlTable > 0 || after.HtmlTableOne;
        bool openBefore = before.Fence != '\0';
        bool openAfter = after.Fence != '\0';
        info.InFence = openBefore || openAfter;
        info.IsFenceOpener = !openBefore && openAfter;
        info.IsFenceCloser = openBefore && !openAfter;
        info.IsFenceLine = info.IsFenceOpener || info.IsFenceCloser;
        info.InHtmlPre = info.Kind == LineBlockKind.Code && !info.InFrontMatter && !info.InFence;
        int ruleStart;
        info.IsThematicBreak = !info.IsVerbatim && !info.InTable &&
            TryThematicBreak(lineText, before, false, out ruleStart);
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

    internal static bool IsImageBang(string text, int bracketIndex) {
        if (bracketIndex <= 0 || text[bracketIndex - 1] != '!') return false;
        int back = bracketIndex - 2;
        while (back >= 0 && text[back] == '\\') back--;
        return ((bracketIndex - 2 - back) & 1) == 0;
    }

    static bool ParseInlineCore(LineInfo info, string text, int start, bool table, Session session, List<int> codeRanges, int lineOffset, bool includeMarkers, bool includeHtmlCode, int queryIndex) {
        return ParseInlineCore(info, text, start, table, session, codeRanges, lineOffset, includeMarkers, includeHtmlCode, queryIndex, null);
    }

    internal enum InlineTokenKind { Emphasis, Strong, Strike, Highlight, Code, Link, Image, Reference, Footnote, Autolink, Html, HtmlLiteral, HtmlComment, Math }
    internal struct InlineToken {
        internal InlineTokenKind Kind;
        internal int Start, End, BodyStart, BodyEnd, TargetStart, TargetEnd;
        internal int DelimiterLength;
        internal InlineHtml.Tag Tag;
        internal string Destination;
        internal InlineToken(InlineTokenKind kind, int start, int end, int bodyStart, int bodyEnd, int targetStart = -1, int targetEnd = -1, InlineHtml.Tag tag = null, int delimiterLength = 0, string destination = null) {
            Kind = kind; Start = start; End = end; BodyStart = bodyStart; BodyEnd = bodyEnd;
            TargetStart = targetStart; TargetEnd = targetEnd; Tag = tag; DelimiterLength = delimiterLength; Destination = destination;
        }
    }

    internal static bool InlineMathOverlaps(InlineToken token, int from, int to) {
        return token.Kind == InlineTokenKind.Math && token.Start < to && token.End > from;
    }

    internal static bool IsInsideInlineMath(string text, int from, int to, bool table) {
        if (text == null || text.IndexOf('$') < 0) return false;
        foreach (InlineToken token in InlineTokens(text, 0, table))
            if (token.Kind == InlineTokenKind.Math && token.Start < from && token.End > to) return true;
        return false;
    }

    internal static List<InlineToken> InlineTokens(string line, int start = 0, bool table = false, ReferenceTable references = null, int limit = ParseLimit, bool conservativeReferences = false) {
        return CollectInlineTokens(line, start, table, references, limit, conservativeReferences, null);
    }

    internal static List<InlineToken> CommandInlineTokens(TextDocument document, string line, bool table = false, bool linkEdit = false) {
        var lookup = CommandReferenceLookup(document, line, !linkEdit);
        return CollectInlineTokens(line, 0, table, null, ParseLimit, false, lookup, linkEdit);
    }

    internal static List<InlineToken> RawInlineTokens(string line) {
        return CollectInlineTokens(line, 0, false, null, int.MaxValue, true, null, ordered: false);
    }

    static List<InlineToken> CollectInlineTokens(string line, int start, bool table, ReferenceTable references, int limit, bool conservativeReferences, Func<Dictionary<string,string>> referenceLookup, bool protectUnknownReferences = false, bool ordered = true) {
        var result = new List<InlineToken>();
        if (line != null && line.Length <= limit && start >= 0 && start < line.Length) {
            ParseInlineCore(null, line, start, table, null, null, 0, false, false, -1, null, result, references, conservativeReferences, referenceLookup, protectUnknownReferences);
            if (ordered) OrderInlineTokens(result);
        }
        return result;
    }

    static void OrderInlineTokens(List<InlineToken> tokens) {
        if (tokens.Count < 2) return;
        tokens.Sort(delegate(InlineToken a, InlineToken b) { return a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End); });
        Stack<InlineToken> parents = null;
        InlineToken parent = tokens[0];
        int kept = 1;
        for (int i = 1; i < tokens.Count; i++) {
            InlineToken token = tokens[i];
            while (token.Start >= parent.End && parents != null && parents.Count > 0) parent = parents.Pop();
            if (token.Start < parent.End) {
                if (token.Start <= parent.Start || token.End >= parent.End ||
                    token.Start < parent.BodyStart || token.End > parent.BodyEnd) continue;
                if (parents == null) parents = new Stack<InlineToken>();
                parents.Push(parent);
            }
            tokens[kept++] = parent = token;
        }
        if (kept < tokens.Count) tokens.RemoveRange(kept, tokens.Count - kept);
    }

    struct InlineDelimiter {
        internal int Start, End, Group, Previous;
    }

    sealed class InlineDelimiters {
        readonly List<InlineDelimiter> runs = new List<InlineDelimiter>();
        readonly int[] latest = { -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1 };

        internal void Push(int start, int end, int group) {
            int previous = latest[group];
            latest[group] = runs.Count;
            runs.Add(new InlineDelimiter { Start = start, End = end, Group = group, Previous = previous });
        }

        void Pop() {
            int last = runs.Count - 1;
            InlineDelimiter run = runs[last];
            latest[run.Group] = run.Previous;
            runs.RemoveAt(last);
        }

        internal void DiscardFrom(int start) {
            while (runs.Count > 0 && runs[runs.Count - 1].Start >= start) Pop();
        }

        internal bool HasExtension(int group, int floor) {
            int index = latest[group];
            return index >= 0 && runs[index].Start >= floor;
        }

        internal int Match(int at, int floor, int group, bool emphasis, bool canOpen, int runLength, int available, out int width) {
            int index = -1;
            int groups = emphasis ? 6 : 1;
            for (int t = 0; t < groups; t++) {
                int candidate = latest[group + t];
                if (candidate <= index) continue;
                InlineDelimiter run = runs[candidate];
                if (emphasis && (canOpen || t >= 3) && (t % 3 != 0 || runLength % 3 != 0) && (t % 3 + runLength) % 3 == 0) {
                    int openLength = run.End - run.Start;
                    if ((runLength & 1) != 0 || openLength < 2 || (openLength & 1) != 0) continue;
                }
                if (run.Start >= floor && run.End < at) index = candidate;
            }
            if (index < 0) { width = 0; return -1; }
            while (runs.Count - 1 > index) Pop();
            InlineDelimiter open = runs[index];
            width = emphasis && (available == 1 || open.End - open.Start == 1) ? 1 : 2;
            open.End -= width;
            if (open.End == open.Start) Pop();
            else runs[index] = open;
            return open.End;
        }
    }

    internal static int ReferenceIdEnd(string text, int start, ref int budget) {
        for (int p = start; p < text.Length && p - start <= 128 && budget > 0; p++, budget--) {
            char c = text[p];
            if (c == ']') return p;
            if (c == '[' || c == '\r' || c == '\n') break;
            if (c == '\\' && p + 1 < text.Length && (text[p + 1] == '[' || text[p + 1] == ']' || text[p + 1] == '\\')) p++;
        }
        return -1;
    }

    static bool TryInlineReference(string text, int labelStart, int labelEnd, int limit, bool table,
        Session session, ReferenceTable references, Func<Dictionary<string,string>> referenceLookup, bool conservativeReferences, bool protectUnknownReferences,
        ref int budget, out int close, out int targetStart, out string id, out string destination) {
        close = -1; targetStart = -1; id = null; destination = null;
        if (labelEnd < labelStart || labelEnd >= limit ||
            (!conservativeReferences && session == null && references == null && referenceLookup == null)) return false;
        bool explicitId = Matches(text, labelEnd, "][");
        if (Matches(text, labelEnd, "](")) return false;
        if (explicitId) {
            targetStart = labelEnd + 2;
            close = ReferenceIdEnd(text, targetStart, ref budget);
            if (close < targetStart || close >= limit) return false;
            if (close > targetStart && close + 2 < limit && Matches(text, close, "](")) {
                int inlineClose = ImageEnd(text, close + 2, ref budget);
                if (inlineClose >= 0 && inlineClose < limit) return false;
            }
            id = ReferenceTable.LinkId(text.Substring(targetStart, close - targetStart));
        } else close = labelEnd;
        if (String.IsNullOrEmpty(id)) id = text.Substring(labelStart, labelEnd - labelStart);
        id = ReferenceTable.LinkId(table ? UnescapeTablePipes(id) : id);
        return id.Length > 0 && (TryInlineReferenceDestination(id, session, references, referenceLookup, out destination) ||
            explicitId && conservativeReferences || protectUnknownReferences && referenceLookup != null && referenceLookup() == null);
    }

    sealed class CommandReferenceIndex {
        internal object Version, PendingVersion;
        internal Dictionary<string,string> Destinations;
        internal System.Threading.Tasks.Task<Dictionary<string,string>> Pending;
        internal object NotesVersion;
        internal Dictionary<string,int> Notes;
    }
    internal sealed class CopyReferences : Dictionary<string,string> {
        internal readonly IReadOnlyDictionary<string,int> Notes;
        internal CopyReferences(Dictionary<string,string> destinations, IReadOnlyDictionary<string,int> notes) : base(destinations, StringComparer.OrdinalIgnoreCase) { Notes = notes; }
    }
    static Dictionary<string,int> ScanNoteNumbers(ITextSource snapshot) {
        var notes = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        WalkBlocks(snapshot, CancellationToken.None, delegate(StreamBlockLine line) {
            string id, body; bool note;
            if (ReferenceTable.CanDefine(line.Block) && MarkdownPlainText.TryDefinition(line.Text, out id, out body, out note) && note && !notes.ContainsKey(id))
                notes.Add(id, notes.Count + 1);
        });
        return notes;
    }
    static readonly ConditionalWeakTable<TextDocument, CommandReferenceIndex> commandReferenceIndices = new ConditionalWeakTable<TextDocument, CommandReferenceIndex>();

    static Func<Dictionary<string,string>> CommandReferenceLookup(TextDocument document, string text, bool allowStale = true) {
        if (document == null || String.IsNullOrEmpty(text) || text.IndexOf('[') < 0) return null;
        Dictionary<string,string> destinations = null;
        bool resolved = false;
        return delegate {
            if (resolved) return destinations;
            resolved = true;
            return destinations = DocumentReferenceDestinations(document, allowStale);
        };
    }

    internal static IReadOnlyDictionary<string,string> CopyReferenceDestinations(TextDocument document, List<MarkdownPlainText.SelectionSegment> segments) {
        if (document == null || segments == null) return null;
        foreach (var segment in segments) {
            if ((segment.Kind == MarkdownPlainText.SelectionSegmentKind.Markdown ||
                 segment.Kind == MarkdownPlainText.SelectionSegmentKind.InlineMarkdown) &&
                !segment.PureInlineCode && !String.IsNullOrEmpty(segment.Text) && segment.Text.IndexOf('[') >= 0)
                return CopyReferencesWithNotes(document, DocumentReferenceDestinations(document, false));
        }
        return null;
    }

    static IReadOnlyDictionary<string,string> CopyReferencesWithNotes(TextDocument document, Dictionary<string,string> destinations) {
        if (destinations == null || !Session.CanScanReferencesSynchronously(document)) return destinations;
        var index = commandReferenceIndices.GetValue(document, delegate { return new CommandReferenceIndex(); });
        object version = document.Version;
        if (!Object.ReferenceEquals(index.NotesVersion, version)) {
            index.Notes = ScanNoteNumbers(document.CreateSnapshot());
            index.NotesVersion = version;
        }
        return index.Notes.Count == 0 ? destinations : new CopyReferences(destinations, index.Notes);
    }

    internal static Dictionary<string,string> DocumentReferenceDestinations(TextDocument document, bool allowStale) {
        Session session = AttachedSession(document);
        Dictionary<string,string> live = null;
        if (session != null) {
            live = session.ReferenceDestinationsForParse();
            var current = session.CurrentReferenceDestinations();
            if (current != null) return current;
        }
        object version = document.Version;
        var index = commandReferenceIndices.GetValue(document, delegate { return new CommandReferenceIndex(); });
        if (index.Pending != null && index.Pending.IsCompleted) {
            if (index.Pending.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) {
                index.Destinations = index.Pending.Result;
                index.Version = index.PendingVersion;
            } else if (index.Pending.IsFaulted) {
                var error = index.Pending.Exception;
                System.Diagnostics.Debug.WriteLine(error);
            }
            index.Pending = null; index.PendingVersion = null;
        }
        if (Object.ReferenceEquals(index.Version, version)) return index.Destinations;
        if (allowStale ? document.TextLength <= 4096 : Session.CanScanReferencesSynchronously(document)) {
            index.Destinations = Session.ReferenceDestinations(Session.ScanFootnotes(document.CreateSnapshot(), true));
            index.Version = version;
            return index.Destinations;
        }
        if (session == null && index.Pending == null) {
            ITextSource snapshot = document.CreateSnapshot();
            index.PendingVersion = version;
            index.Pending = System.Threading.Tasks.Task.Run(delegate { return Session.ReferenceDestinations(Session.ScanFootnotes(snapshot, true)); });
        }
        return allowStale ? live ?? index.Destinations : null;
    }

    static bool TryInlineReferenceDestination(string id, Session session, ReferenceTable references, Func<Dictionary<string,string>> referenceLookup, out string destination) {
        if (session != null) return session.TryReferenceDestination(id, out destination);
        destination = null;
        if (referenceLookup != null) {
            var destinations = referenceLookup();
            return destinations != null && destinations.TryGetValue(ReferenceTable.LinkId(id), out destination);
        }
        return references != null && references.FindLink(id, out destination);
    }

    struct InlineLabelSearch {
        int noBracketCloseFrom;
        Stack<int> outer;
        Dictionary<int, int> nestedEnds;

        internal int End(string text, int open, ref int budget) {
            if (open < noBracketCloseFrom) return -1;
            int close;
            if (nestedEnds != null && nestedEnds.TryGetValue(open, out close)) return close;
            int inner = open;
            int p = open + 1;
            while (p < text.Length && budget > 0) {
                char c = text[p];
                if (c == ']' || c == '`' || (c == '!' && Matches(text, p, "!["))) break;
                if (c == '[') {
                    if (outer == null) outer = new Stack<int>();
                    outer.Push(inner);
                    inner = p;
                }
                p += c == '\\' && p + 1 < text.Length ? 2 : 1;
                budget--;
            }
            close = LinkLabelEnd(text, p - 1, ref budget);
            while (close >= 0 && inner != open) {
                if (nestedEnds == null) nestedEnds = new Dictionary<int, int>();
                nestedEnds.Add(inner, close);
                inner = outer.Pop();
                close = LinkLabelEnd(text, close, ref budget);
            }
            if (close < 0) {
                noBracketCloseFrom = inner + 1;
                if (inner != open) outer.Clear();
            }
            return close;
        }
    }

    static bool ParseInlineCore(LineInfo info, string text, int start, bool table, Session session, List<int> codeRanges, int lineOffset, bool includeMarkers, bool includeHtmlCode, int queryIndex, List<InlineImageSpan> images, List<InlineToken> inlineTokens = null, ReferenceTable references = null, bool conservativeReferences = false, Func<Dictionary<string,string>> referenceLookup = null, bool protectUnknownReferences = false) {
        if (string.IsNullOrEmpty(text)) return false;
        int budget = text.Length * 4;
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
        Dictionary<int, InlineHtml.Tag> html = (info != null || text.IndexOf('<') >= 0) ? InlineHtml.Parse(text, nextPipe) : null;
        bool trackStyles = info != null || inlineTokens != null;
        InlineDelimiters delimiters = null;
        InlineLabelSearch labels = new InlineLabelSearch();
        var mathScan = new MathRender.InlineMathScan();
        int linkStart = -1, linkResume = -1, linkSkip = -1, lastCodeEnd = -1;
        HashSet<int> matchedHtmlCloses = null;
        for (int i = start; i < text.Length && (info == null || info.Styles.Count < MaxSpans) && budget > 0; ) {
            if (linkResume >= 0 && i >= linkResume) {
                if (delimiters != null) delimiters.DiscardFrom(linkStart);
                i = linkSkip; linkStart = linkResume = linkSkip = -1;
                continue;
            }
            if (queryIndex >= 0 && linkResume < 0 && i > queryIndex) return false;
            budget--;
            char c = text[i];
            if (c == '\\') {
                if (info != null) {
                    if (i + 1 >= text.Length) info.Hide(i, 1);
                    else if (IsEscapableAsciiPunctuation(text[i + 1])) info.Hide(i, 1);
                }
                i += Math.Min(2, text.Length - i);
                continue;
            }
            if (trackStyles && c == '&') {
                int semicolon = MarkdownPlainText.FindEntityEnd(text, i, text.Length);
                string decoded = semicolon > i + 1 ? DecodeEntity(text.Substring(i, semicolon + 1 - i)) : null;
                if (decoded != null) {
                    if (info != null) info.Replacements.Add(new Replacement { Start = i, Length = semicolon + 1 - i, Kind = ReplacementKind.Glyph, Label = decoded });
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
                    bool padded = (info != null || inlineTokens != null) && close - i - run >= 2 &&
                        text[i + run] == ' ' && text[close - 1] == ' ' && !OnlySpaces(text, i + run, close);
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Code, i, close + run, i + run + (padded ? 1 : 0), close - (padded ? 1 : 0), delimiterLength: run));
                    if (info != null) {
                        info.Hide(i, run);
                        info.Hide(close, run);
                        if (padded) {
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
                    lastCodeEnd = close + run;
                    i = close + run;
                    continue;
                }
                i += run;
                continue;
            }
            if (c == '$') {
                if (i + 1 < text.Length && text[i + 1] == '$') { i += 2; continue; }
                int mathClose = MathRender.InlineEnd(text, i, ref budget, ref mathScan);
                if (mathClose > i + 1 && table && nextPipe[i + 1] < mathClose) mathClose = -1;
                if (mathClose > i + 1 && !(linkResume >= 0 && mathClose >= linkResume)) {
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Math, i, mathClose + 1, i + 1, mathClose));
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
                int labelEnd = labels.End(text, i + 1, ref budget);
                int targetStart = -1, targetEnd = -1, close = -1;
                string destination = null, id = null;
                if (labelEnd >= 0 && Matches(text, labelEnd, "](")) {
                    targetStart = labelEnd + 2;
                    targetEnd = close = ImageEnd(text, targetStart, ref budget);
                } else {
                    int referenceClose, referenceStart;
                    int limit = linkResume >= 0 ? linkResume : text.Length;
                    if (table) limit = Math.Min(limit, nextPipe[i + 2]);
                    if (TryInlineReference(text, i + 2, labelEnd, limit, table, session, references, referenceLookup,
                        conservativeReferences, false, ref budget, out referenceClose, out referenceStart, out id, out destination)) close = referenceClose;
                }
                if (close >= 0 && (linkResume < 0 || close < linkResume) && !(table && nextPipe[i + 2] < close)) {
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Image, i, close + 1, i + 2, labelEnd, targetStart, targetEnd, destination: destination));
                    if (targetStart >= 0 && (images != null || info != null)) {
                        destination = ImageSource(text.Substring(targetStart, targetEnd - targetStart));
                        if (table) destination = UnescapeTablePipes(destination);
                    }
                    if (images != null && targetStart >= 0) {
                        int destOffset, destLength;
                        bool angle;
                        ImageDestinationSpan(text, targetStart, targetEnd, out destOffset, out destLength, out angle);
                        if (destLength > 0) images.Add(new InlineImageSpan {
                            Offset = lineOffset + destOffset,
                            Length = destLength,
                            Angle = angle,
                            Source = destination
                        });
                    }
                    if (images != null && targetStart < 0 && id != null) {
                        var imageReferences = references as ImageReferenceTable;
                        InlineImageSpan span;
                        if (imageReferences != null && imageReferences.Spans.TryGetValue(id, out span)) {
                            images.Add(span);
                            imageReferences.Spans.Remove(id);
                        }
                    }
                    if (info != null) {
                        string alt = text.Substring(i + 2, labelEnd - i - 2);
                        if (table) alt = UnescapeTablePipes(alt);
                        info.Replacements.Add(new Replacement {
                            Start = i, Length = close + 1 - i, Kind = ReplacementKind.Image,
                            Label = alt, Source = destination
                        });
                    }
                    i = close + 1;
                    continue;
                }
            }
            if (c == '[' && i + 2 < text.Length && text[i + 1] == '^' && linkResume < 0) {
                int note = Find(text, "]", i + 2, ref budget);
                bool footnoteOk = note > i + 2 && (note + 1 >= text.Length || text[note + 1] != ':' || i != MarkdownPlainText.DefinitionStart(text)) && !(table && nextPipe[i + 2] < note) && ValidFootnoteId(text, i + 2, note);
                if (footnoteOk && note + 1 < text.Length && text[note + 1] == '(') {
                    int probeBudget = budget;
                    int linkClose = ImageEnd(text, note + 2, ref probeBudget);
                    if (linkClose >= 0 && !(table && nextPipe[i + 1] < linkClose)) footnoteOk = false;
                } else if (footnoteOk && note + 1 < text.Length && text[note + 1] == '[' && !(note + 2 < text.Length && text[note + 2] == '^')) {
                    int probeBudget = budget;
                    int probeClose, probeStart;
                    string probeId, probeDestination;
                    if (TryInlineReference(text, i + 1, note, table ? nextPipe[i + 1] : text.Length,
                        table, session, references, referenceLookup, conservativeReferences, protectUnknownReferences, ref probeBudget,
                        out probeClose, out probeStart, out probeId, out probeDestination)) footnoteOk = false;
                }
                if (footnoteOk) {
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Footnote, i, note + 1, i + 2, note));
                    if (info != null) {
                        info.Hide(i, 2);
                        info.Hide(note, 1);
                        info.AddStyle(i + 2, note - i - 2, Style.Link | Style.Superscript | Style.HtmlSup, null);
                        if (info.Links == null) info.Links = new List<LinkPart>();
                        info.Links.Add(new LinkPart { Start = i, Length = note + 1 - i, Url = "#^" + text.Substring(i + 2, note - i - 2), IsFootnote = true });
                    }
                    i = note + 1;
                    continue;
                }
            }
            if (c == '[' && linkResume < 0 && !IsImageBang(text, i)) {
                int labelEnd = labels.End(text, i, ref budget);
                int referenceClose, referenceStart;
                string id, destination;
                if (labelEnd > i + 1 && TryInlineReference(text, i + 1, labelEnd, table ? nextPipe[i + 1] : text.Length,
                    table, session, references, referenceLookup, conservativeReferences, protectUnknownReferences, ref budget,
                    out referenceClose, out referenceStart, out id, out destination)) {
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Reference, i, referenceClose + 1, i + 1, labelEnd,
                        referenceStart, referenceStart < 0 ? -1 : referenceClose, destination: destination));
                    if (info != null) {
                        info.Hide(i, 1);
                        info.Hide(labelEnd, referenceClose + 1 - labelEnd);
                        info.AddStyle(i + 1, labelEnd - i - 1, Style.Link, null);
                        if (info.Links == null) info.Links = new List<LinkPart>();
                        info.Links.Add(new LinkPart { Start = i, Length = referenceClose + 1 - i, Url = "ref:" + id });
                    }
                    linkStart = i + 1; linkResume = labelEnd; linkSkip = referenceClose + 1;
                    i++;
                    continue;
                }
                int middle = labelEnd > i + 1 && Matches(text, labelEnd, "](") ? labelEnd : -1;
                int close = middle < 0 ? -1 : ImageEnd(text, middle + 2, ref budget);
                if (close >= 0 && !(table && nextPipe[i + 1] < close)) {
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Link, i, close + 1, i + 1, middle, middle + 2, close));
                    if (info != null) {
                        info.Hide(i, 1);
                        info.Hide(middle, close + 1 - middle);
                        info.AddStyle(i + 1, middle - i - 1, Style.Link, null);
                        if (info.Links == null) info.Links = new List<LinkPart>();
                        string url = ImageSource(text.Substring(middle + 2, close - middle - 2));
                        if (info.Table) url = UnescapeTablePipes(url);
                        info.Links.Add(new LinkPart { Start = i, Length = close + 1 - i, Url = url });
                    }
                    linkStart = i + 1; linkResume = middle; linkSkip = close + 1;
                    i++;
                    continue;
                }
            }
            if (c == '<') {
                InlineHtml.Tag tag, pictureImage = null;
                if (html != null && html.TryGetValue(i, out tag) && (linkResume < 0 || tag.CloseEnd <= linkResume) &&
                    !(table && nextPipe[i] < tag.CloseEnd) && (tag.Name != "picture" || (pictureImage = InlineHtml.PictureImage(html, tag)) != null)) {
                    if (inlineTokens != null) {
                        inlineTokens.Add(new InlineToken(InlineTokenKind.Html, i, tag.CloseEnd, tag.End, tag.CloseStart, tag: tag));
                        if (tag.CloseEnd > tag.End) {
                            if (matchedHtmlCloses == null) matchedHtmlCloses = new HashSet<int>();
                            matchedHtmlCloses.Add(tag.CloseStart);
                        }
                    }
                    if (tag.Name == "span" || tag.Name == "font") {
                        if (info != null) {
                            string rawTag = InlineHtml.StyleSource(text, tag);
                            Brush color = SpanColor(rawTag); double em;
                            double size = SpanSize(rawTag, out em);
                            info.Hide(i, tag.End - i); info.Hide(tag.CloseStart, tag.CloseEnd - tag.CloseStart);
                            if (color != null || size > 0 || em > 0)
                                info.AddStyle(tag.End, tag.CloseStart - tag.End, Style.None, color, size, em);
                        }
                        i = tag.End; continue;
                    } else if (tag.Name == "img" || tag.Name == "picture") {
                        InlineHtml.Tag image = pictureImage ?? tag;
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
                        if (InlineHtml.Code(tag.Name) || tag.Name == "pre") {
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
                if (literal != null && (linkResume < 0 || literal.End <= linkResume) && !(table && nextPipe[i] < literal.End)) {
                    if (inlineTokens != null && (matchedHtmlCloses == null || !matchedHtmlCloses.Contains(i)))
                        inlineTokens.Add(new InlineToken(InlineTokenKind.HtmlLiteral, i, literal.End, literal.End, literal.End, tag: literal));
                    i = literal.End; continue;
                }
                int lineBreak = LineBreakEnd(text, i);
                if (lineBreak > i) {
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Html, i, lineBreak, lineBreak, lineBreak));
                    if (info != null) info.Replacements.Add(new Replacement { Start = i, Length = lineBreak - i, Kind = ReplacementKind.LineBreak });
                    i = lineBreak;
                    continue;
                }
                if (Matches(text, i, "<!--")) {
                    int comment = Find(text, "-->", i + 4, ref budget);
                    if (comment >= 0 && (linkResume < 0 || comment + 3 <= linkResume) &&
                        text.IndexOf('\n', i + 4, comment - i - 4) < 0 && !(table && nextPipe[i + 4] < comment)) {
                        if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.HtmlComment, i, comment + 3, i + 4, comment));
                        if (info != null) info.Hide(i, comment + 3 - i);
                        i = comment + 3;
                        continue;
                    }
                }
                int autolink = AutolinkEnd(text, i);
                if (autolink > i && (linkResume < 0 || autolink <= linkResume) && !(table && nextPipe[i + 1] < autolink - 1)) {
                    if (inlineTokens != null) inlineTokens.Add(new InlineToken(InlineTokenKind.Autolink, i, autolink, i + 1, autolink - 1, i + 1, autolink - 1));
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
            if (!trackStyles) {
                i++;
                continue;
            }
            if (c == ':') {
                int emojiEnd;
                if (MarkdownPlainText.EmojiAt(text, i, out emojiEnd)) {
                    if (info != null) info.Replacements.Add(new Replacement {
                        Start = i, Length = emojiEnd - i, Kind = ReplacementKind.Glyph,
                        Label = EmojiShortcodes.Lookup(text.Substring(i + 1, emojiEnd - i - 2)), Emoji = true
                    });
                    i = emojiEnd;
                    continue;
                }
            }
            if (table && c == '|') {
                if (delimiters != null) delimiters.DiscardFrom(start);
                i++;
                continue;
            }
            if (c == '*' || c == '_' || (c == '~' || c == '=') && i + 1 < text.Length && text[i + 1] == c) {
                int codeLimit = linkResume >= 0 ? linkResume : text.Length;
                if (table) codeLimit = Math.Min(codeLimit, nextPipe[i]);
                i = ParseInlineDelimiter(text, i, linkStart >= 0 ? linkStart : start, lastCodeEnd, codeLimit, info, inlineTokens, ref delimiters, ref budget);
            } else i++;
        }
        return false;
    }

    static int ParseInlineDelimiter(string text, int at, int floor, int lastCodeEnd, int codeLimit, LineInfo info, List<InlineToken> tokens,
        ref InlineDelimiters delimiters, ref int budget) {
        char marker = text[at];
        bool emphasis = marker == '*' || marker == '_';
        int group = marker == '*' ? 0 : marker == '_' ? 6 : marker == '~' ? 12 : 13;
        int end = at + (emphasis ? 1 : 2);
        bool canOpen, canClose;
        if (emphasis) {
            while (end < text.Length && text[end] == marker) end++;
            EmphasisFlanks(text, floor, at, end, marker, lastCodeEnd, codeLimit, ref budget, out canOpen, out canClose);
        } else {
            canOpen = end < text.Length && !IsInlineFlankingWhitespace(text[end], true);
            canClose = at > floor && !IsInlineFlankingWhitespace(text[at - 1], true);
        }
        int length = end - at;
        budget -= length - 1;
        if (canClose && delimiters != null) {
            while (at < end && (info == null || info.Styles.Count < MaxSpans)) {
                int width;
                int open = delimiters.Match(at, floor, group, emphasis, canOpen, length, end - at, out width);
                if (open < 0) break;
                if (tokens != null) {
                    InlineTokenKind kind = emphasis ? (width == 1 ? InlineTokenKind.Emphasis : InlineTokenKind.Strong) :
                        marker == '~' ? InlineTokenKind.Strike : InlineTokenKind.Highlight;
                    tokens.Add(new InlineToken(kind, open, at + width, open + width, at));
                }
                if (info != null) {
                    Style style = emphasis ? (width == 1 ? Style.Italic : Style.Bold) : marker == '~' ? Style.Strike : Style.Highlight;
                    info.Hide(open, width);
                    info.Hide(at, width);
                    info.AddStyle(open + width, at - open - width, style, null);
                }
                at += width;
            }
        }
        if (at < end && canOpen && (emphasis || delimiters == null || !delimiters.HasExtension(group, floor))) {
            if (delimiters == null) delimiters = new InlineDelimiters();
            delimiters.Push(at, end, group + (emphasis ? length % 3 + (canClose ? 3 : 0) : 0));
        }
        return end;
    }

    static int EmphasisSide(string text, int index) {
        char c = text[index];
        if (c < 128) {
            if (c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\f') return 1;
            return (c >= '!' && c <= '/') || (c >= ':' && c <= '@') ||
                (c >= '[' && c <= '`') || (c >= '{' && c <= '~') ? 2 : 0;
        }
        if (c == '﷐' || (c >= '' && c <= '')) return 2;
        if (char.IsLowSurrogate(c) && index > 0 && char.IsHighSurrogate(text[index - 1])) index--;
        UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(text, index);
        if (category == UnicodeCategory.SpaceSeparator) return 1;
        if ((int)category >= (int)UnicodeCategory.ConnectorPunctuation && (int)category <= (int)UnicodeCategory.OtherSymbol) return 2;
        int code = char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]) ? char.ConvertToUtf32(text[index], text[index + 1]) : text[index];
        return IsCjkLetter(code) ? 3 : 0;
    }

    static bool IsCjkLetter(int code) {
        return (code >= 0x1100 && code <= 0x11FF) || (code >= 0x3040 && code <= 0x30FF) || (code >= 0x3130 && code <= 0x318F) ||
            (code >= 0x3400 && code <= 0x4DBF) || (code >= 0x4E00 && code <= 0x9FFF) || (code >= 0xA960 && code <= 0xA97F) ||
            (code >= 0xAC00 && code <= 0xD7FF) || (code >= 0xF900 && code <= 0xFAFF) || (code >= 0xFF66 && code <= 0xFF9F) ||
            (code >= 0x20000 && code <= 0x3FFFF);
    }

    static void EmphasisFlanks(string text, int floor, int start, int end, char marker, int lastCodeEnd, int codeLimit, ref int budget, out bool canOpen, out bool canClose) {
        int before = start <= floor ? 1 : (start == lastCodeEnd ? 0 : EmphasisSide(text, start - 1));
        int after = end >= text.Length ? 1 : EmphasisSide(text, end);
        if (after == 2 && before == 0 && text[end] == '`' && end < codeLimit) {
            int codeRun, codeClose;
            if (MatchCodeSpan(text, end, codeLimit, ref budget, out codeRun, out codeClose)) after = 0;
        }
        bool left = after != 1 && (after != 2 || before != 0);
        bool right = before != 1 && (before != 2 || after != 0);
        canOpen = left && (marker != '_' || !right || before == 2);
        canClose = right && (marker != '_' || !left || after == 2);    }

    internal static bool StarCanFlank(string text, int open, int openLen, int close, int closeLen) {
        if (string.IsNullOrEmpty(text)) return false;
        int openEnd = open + openLen, closeEnd = close + closeLen;
        if (open < 0 || openEnd > close || closeEnd > text.Length) return false;
        int openBefore = open <= 0 ? 1 : EmphasisSide(text, open - 1);
        int openAfter = openEnd >= text.Length ? 1 : EmphasisSide(text, openEnd);
        int closeBefore = close <= 0 ? 1 : EmphasisSide(text, close - 1);
        int closeAfter = closeEnd >= text.Length ? 1 : EmphasisSide(text, closeEnd);
        bool left = openAfter != 1 && (openAfter != 2 || openBefore != 0);
        bool right = closeBefore != 1 && (closeBefore != 2 || closeAfter != 0);
        return left && right;
    }

    internal static bool IsInlineFlankingWhitespace(char c, bool includeLineSeparators = false) {
        return char.IsWhiteSpace(c) && (includeLineSeparators ||
            (c != '\r' && c != '\n' && c != '\v' && c != '\f' && c != '\u0085' && c != '\u2028' && c != '\u2029'));
    }

    static void ImageDestinationSpan(string text, int regionStart, int regionEnd, out int offset, out int length, out bool angle) {
        MarkdownLivePreview.ImageDestinationRange(text, regionStart, regionEnd, out offset, out length, out angle);
    }

    internal static List<InlineImageSpan> ImageSpans(TextDocument document, string fullBody = null) {
        var images = new List<InlineImageSpan>();
        if (document == null || document.TextLength == 0) return images;
        var referenceImages = new ImageReferenceTable();
        var candidates = new List<StreamBlockLine>();
        WalkBlocks(document.CreateSnapshot(), CancellationToken.None, delegate(StreamBlockLine line) {
            if (line.Length > ParseLimit) {
                if (line.Block.Kind != LineBlockKind.NonInline || line.Block.Before.Math > 0 || line.Block.After.Math > 0
                    || line.Block.Before.HtmlTable > 0 || line.Block.After.HtmlTable > 0 || line.Block.After.HtmlTableOne) return;
                int total = fullBody != null ? fullBody.Length : document.TextLength;
                if (line.Offset < 0 || line.Length < 0 || line.Offset + line.Length > total) return;
                string full = fullBody != null ? fullBody.Substring(line.Offset, line.Length) : document.GetText(line.Offset, line.Length);
                string oneLineMath;
                if (TryOneLineMath(line.Block.Before, line.Length, full, out oneLineMath)) return;
                int blockTagStart;
                if (InlineHtml.BlockTagLine(full, out blockTagStart) != null) return;
                InlineHtml.Tag singlePre;
                if (TrySingleLineCodeBlock(full, out singlePre)) return;
                line.Text = full;
                line.Block.Kind = LineBlockKind.None;
            } else if (line.Block.Kind != LineBlockKind.None || line.Text == null) return;
            if (!referenceImages.CollectImageDefinition(line) && line.Text.IndexOf("![", StringComparison.Ordinal) >= 0) candidates.Add(line);
        });
        foreach (var line in candidates)
            ParseInlineCore(null, line.Text, 0, line.Block.InTable, null, null, line.Offset, false, false, -1, images, references: referenceImages);
        return images;
    }

    sealed class ImageReferenceTable : ReferenceTable {
        internal readonly Dictionary<string, InlineImageSpan> Spans = new Dictionary<string, InlineImageSpan>(StringComparer.OrdinalIgnoreCase);

        internal bool CollectImageDefinition(StreamBlockLine line) {
            if (!CanDefine(line.Block)) return false;
            string text = line.Text;
            bool note; int idStart, idEnd, colon, bodyStart, end;
            MarkdownPlainText.TargetRange target;
            if (!MarkdownPlainText.DefinitionAt(text, MarkdownPlainText.DefinitionStart(text), out note, out idStart, out idEnd,
                out colon, out bodyStart, out end, out target) || note) return false;
            string id = LinkId(text.Substring(idStart, idEnd - idStart));
            if (Links.ContainsKey(id)) return true;
            int start = target.DestinationStart - (target.Angle ? 1 : 0);
            AddLink(id, text.Substring(start, end - start));
            if (target.DestinationEnd > target.DestinationStart) Spans.Add(id, new InlineImageSpan {
                Offset = line.Offset + start, Length = end - start, Angle = target.Angle,
                Source = text.Substring(target.DestinationStart, target.DestinationEnd - target.DestinationStart)
            });
            return true;
        }
    }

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
                if (line.Length <= ParseLimit || before.Math > 0 || state.Math > 0 || before.HtmlTable > 0 || state.HtmlTable > 0 || state.HtmlTableOne || before.Fence != '\0' || state.Fence != '\0' || HtmlHas(before, HtmlPre))
                    AddMergedRange(ranges, line.Offset, line.EndOffset);
                continue;
            }
            if (line.Length > ParseLimit) continue;
            if (text == null) text = ShortText(document, line);
            CollectLineCodeSpans(text, line.Offset, state.Table, true, true, null, ranges);
        }
        return ranges;
    }

    internal static LineBlockInfo BlockAt(TextDocument document, DocumentLine line) {
        return BlockAtCore(document, line, -1, false, false, KeystrokeBlockScanLimit);
    }

    internal static LineBlockInfo BlockAt(TextDocument document, DocumentLine line, bool includePair, int maxScanLines) {
        return BlockAtCore(document, line, -1, includePair, false, maxScanLines);
    }

    internal static bool PlannedLineReadsAsBlock(TextDocument document, DocumentLine line, string text, int maxScanLines) {
        LineBlockInfo current = BlockAt(document, line, false, maxScanLines);
        if (ReadSetextUnderlineLevel(text) > 0 && (!current.StateKnown || current.Before.Setext)) return true;
        LineBlockInfo block = GateBlock(new PlannedBlockSource(document, line, line, new[] { text }, line.LineNumber, false),
            EffectiveFrontMatterEnd(document), current.Before);
        // Other Markdown readers open a block inside a quote or list item even where this app shows inline text.
        while (!block.IsVerbatim && !block.IsThematicBreak) {
            QuotePrefix quote = QuoteMarkers(text);
            ListPrefix list = new ListPrefix();
            if (quote.Depth == 0 && (!ReadList(text, out list) || list.Task)) return false;
            text = text.Substring(quote.Depth > 0 ? quote.BodyStart : list.Body);
            StepBlock(new[] { text }, 0, 0, new BlockState(), out block);
        }
        return true;
    }

    internal static FenceStatus TryFencePair(TextDocument document, DocumentLine line, int maxScanLines, out DocumentLine opener, out char fenceChar, out int fenceLength, out DocumentLine closer) {
        LineBlockInfo info = BlockAtCore(document, line, -1, true, true, maxScanLines);
        opener = info.FenceOpener;
        fenceChar = info.FenceChar;
        fenceLength = info.FenceLength;
        closer = info.FenceCloser;
        return info.Fence;
    }

    internal static bool TryVerbatimBlockExtent(TextDocument doc, DocumentLine line, int maxScanLines, out int firstLine, out int lastLine, out bool unknown) {
        bool atomic;
        return TryVerbatimBlockExtent(doc, line, maxScanLines, out firstLine, out lastLine, out unknown, out atomic);
    }

    internal static bool TryVerbatimBlockExtent(TextDocument doc, DocumentLine line, int maxScanLines, out int firstLine, out int lastLine, out bool unknown, out bool atomic) {
        firstLine = lastLine = 0;
        unknown = atomic = false;
        if (doc == null || line == null) return false;
        int limit = maxScanLines > 0 ? maxScanLines : KeystrokeBlockScanLimit;
        LineBlockInfo block = BlockAtCore(doc, line, -1, false, false, limit);
        if (!block.StateKnown) { unknown = true; return false; }
        int number = line.LineNumber;
        int first = number, last = number;
        if (HasDetailsContainer(block.Before) || HasDetailsContainer(block.After)) {
            if (!TryHtmlDetailsExtent(doc, line, block, limit, out first, out last)) {
                unknown = true; return false;
            }
            atomic = true;
        } else if (block.InFrontMatter) {
            first = 1;
            last = EffectiveFrontMatterEnd(doc);
        } else if (block.InFence) {
            if (block.FenceOpener == null) { unknown = true; return false; }
            first = block.FenceOpener.LineNumber;
            if (!block.IsFenceCloser) {
                int remaining = limit - (number - first + 1);
                DocumentLine opener, closer;
                char marker;
                int length;
                if (remaining <= 0 || TryFencePair(doc, line, remaining, out opener, out marker, out length, out closer) != FenceStatus.Closed || closer == null) {
                    unknown = true; return false;
                }
                last = closer.LineNumber;
            }
        } else if (block.InMath && (block.Before.Math > 0 || block.After.Math > 0)) {
            DocumentLine opener = block.Before.Math > 0 ? block.Before.MathStart : block.After.MathStart;
            if (opener == null) { unknown = true; return false; }
            first = opener.LineNumber;
            last = number + block.After.Math;
        } else if (block.InHtmlTable && (block.Before.HtmlTable > 0 || block.After.HtmlTable > 0)) {
            DocumentLine opener = block.Before.HtmlTable > 0 ? block.Before.HtmlTableStart : block.After.HtmlTableStart;
            if (opener == null) { unknown = true; return false; }
            first = opener.LineNumber;
            last = number + block.After.HtmlTable;
        } else if (IsHtmlPre(block.Before) || IsHtmlPre(block.After)) {
            if (!TryHtmlPreExtent(doc, line, block, Math.Min(limit, HtmlLineLimit + 1), out first, out last)) {
                unknown = true; return false;
            }
        } else if (!block.IsVerbatim) {
            var source = new DocumentLineSource(doc, line);
            char marker;
            int length;
            unknown = ReadMathOpenerAt(source, block.Before, out marker, out length) || HtmlTableOpenerAt(source, block.Before) != null;
            return false;
        } else {
            atomic = true;
        }
        if (first > number || last < number || last > doc.LineCount || last - first >= limit) {
            unknown = true; return false;
        }
        firstLine = first;
        lastLine = last;
        return true;
    }

    internal static bool HasDetailsContainer(BlockState state) {
        return HtmlHas(state, HtmlDetails);
    }

    static bool TryHtmlDetailsExtent(TextDocument doc, DocumentLine line, LineBlockInfo block, int limit, out int first, out int last) {
        first = last = line.LineNumber;
        int span = Math.Min(limit, HtmlLineLimit + 1);
        DocumentLine start = line;
        LineBlockInfo at = block;
        while (HasDetailsContainer(at.Before)) {
            start = start.PreviousLine;
            if (start == null || line.LineNumber - start.LineNumber >= span) return false;
            at = BlockAtCore(doc, start, -1, false, false, limit);
            if (!at.StateKnown || !HasDetailsContainer(at.After)) return false;
        }
        if (start.Length > ParseLimit) return false;
        first = start.LineNumber;
        for (DocumentLine cur = start.NextLine; cur != null && cur.LineNumber - first < span; cur = cur.NextLine) {
            if (cur.LineNumber - at.After.HtmlOriginLine() > HtmlLineLimit) return false;
            at = BlockAtCore(doc, cur, -1, false, false, limit);
            if (!at.StateKnown) return false;
            bool remains = HasDetailsContainer(at.After);
            if (!remains || (at.Before.HtmlDepth >= HtmlMaxLevels && !at.IsVerbatim)) {
                int tagStart;
                InlineHtml.Tag tag = cur.Length <= ParseLimit ? InlineHtml.BlockTagLine(ShortText(doc, cur), out tagStart) : null;
                if (!remains) {
                    last = cur.LineNumber;
                    return tag != null && tag.Name == "details" && tag.Closing;
                }
                if (tag != null && tag.Name == "details" && !tag.Closing) return false;
            }
        }
        return false;
    }

    static bool TryHtmlPreExtent(TextDocument doc, DocumentLine line, LineBlockInfo block, int limit, out int first, out int last) {
        first = last = line.LineNumber;
        DocumentLine start = line;
        LineBlockInfo startBlock = block;
        while (IsHtmlPre(startBlock.Before)) {
            start = start.PreviousLine;
            if (start == null || line.LineNumber - start.LineNumber >= limit) return false;
            startBlock = BlockAtCore(doc, start, -1, false, false, limit);
            if (!startBlock.StateKnown || !IsHtmlPre(startBlock.After)) return false;
        }
        first = start.LineNumber;
        BlockState state = startBlock.After;
        for (DocumentLine cur = start.NextLine; cur != null && cur.LineNumber - first < limit; cur = cur.NextLine) {
            int number = cur.LineNumber;
            if (number - state.HtmlOriginLine() > HtmlLineLimit) return false;
            int countedLevel;
            HtmlScanLine(ShortText(doc, cur), number, cur, ref state.HtmlDepth, ref state.HtmlKinds, ref state.HtmlOl, ref state.HtmlSince, ref state.HtmlStart, ref state.HtmlPendingLi, -1, out countedLevel);
            if (!IsHtmlPre(state)) { last = number; return true; }
        }
        return false;
    }

    internal static LineBlockInfo ContainerBlockAt(TextDocument document, DocumentLine line, int maxScanLines) {
        return BlockAtCore(document, line, -1, false, true, maxScanLines);
    }

    static bool PreviousLineEndsInQuote(TextDocument document, DocumentLine openerLine, int frontMatter) {
        if (document == null || openerLine == null || openerLine.PreviousLine == null) return false;
        DocumentLine cur = openerLine.PreviousLine;
        DocumentLine runStart = null;
        bool quoted = false;
        int steps = 0;
        while (cur != null && cur.LineNumber > frontMatter && steps < 200) {
            int end = cur.EndOffset;
            int p = cur.Offset;
            while (p < end && (document.GetCharAt(p) == ' ' || document.GetCharAt(p) == '\t')) p++;
            if (p >= end) break;
            runStart = cur;
            int scanEnd = Math.Min(end, p + ParseLimit);
            for (int q = p; !quoted && q < scanEnd; q++) quoted = document.GetCharAt(q) == '>';
            cur = cur.PreviousLine;
            steps++;
        }
        if (runStart == null || !quoted) return false;
        BlockState state = new BlockState();
        for (int n = runStart.LineNumber; n < openerLine.LineNumber; n++) {
            bool sawHtml;
            string unusedText;
            state = StepBlock(document, document.GetLineByNumber(n), state, frontMatter, out sawHtml, out unusedText);
        }
        return CanLazyContinueQuote(state);
    }

    internal static LineBlockInfo TableExtentAt(TextDocument document, DocumentLine line, int maxScanLines) {
        return BlockAtCore(document, line, -1, true, false, maxScanLines);
    }

    internal static TableExtentStatus TryTableExtent(TextDocument document, DocumentLine line, int maxScanLines, out int firstLine, out int lastLine) {
        LineBlockInfo info = BlockAtCore(document, line, -1, true, false, maxScanLines);
        firstLine = info.TableFirstLine;
        lastLine = info.TableLastLine;
        return info.Table;
    }

    internal static LineBlockInfo StructuralBlockAt(TextDocument document, DocumentLine line, int maxScanLines = KeystrokeBlockScanLimit) {
        return BlockAtCore(document, line, -1, false, true, maxScanLines, true);
    }

    internal static void WarmDetachedBlocksThrough(TextDocument document, DocumentLine line) {
        if (document == null || line == null || AttachedSession(document) != null) return;
        DetachedBlocks(document).RequestWarmThrough(line.LineNumber);
    }

    static LineBlockInfo UnknownBlockInfo() {
        return new LineBlockInfo { StateKnown = false, Fence = FenceStatus.Unknown, Closure = BlockClosure.Unknown, Table = TableExtentStatus.Unknown };
    }

    static LineBlockInfo BlockAtCore(TextDocument document, DocumentLine line, int frontMatterOverride, bool includePair, bool containersOnly, int maxScanLines, bool warmDetached = false) {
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
            info = BuildLineBlockInfo(new DocumentLineSource(document, line), ref lineText, floor, before, after);
            return ResolveBlockClosure(document, line, floor, info, limit);
        }
        bool usedAttached = blocks != null && (frontMatterOverride < 0 || floor == cachedFm);
        bool usedDetached = !usedAttached && detached != null && (frontMatterOverride < 0 || floor == detachedFm);
        if (usedAttached) {
            int prefixLimit = Math.Min(limit, CommandBlockScanLimit);
            if (!blocks.TryEnsure(line.LineNumber, prefixLimit)) {
                Session attachedSession = AttachedSession(document);
                if (attachedSession != null) attachedSession.QueueBlockWarmup(line.LineNumber);
                return UnknownBlockInfo();
            }
            before = blocks.Before(line.LineNumber);
            after = blocks.After(line.LineNumber);
        } else if (usedDetached) {
            if (!detached.TryEnsure(line.LineNumber, limit, out before, out after)) {
                if (warmDetached) detached.RequestWarmThrough(line.LineNumber);
                return UnknownBlockInfo();
            }
        } else {
            if (line.LineNumber - floor > limit) return UnknownBlockInfo();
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

        if (usedAttached && info.InFence && !info.IsFenceCloser) {
            DocumentLine fenceStart = info.IsFenceOpener ? line : info.Before.FenceStart;
            DocumentLine closer;
            if (fenceStart != null) {
                if (!blocks.TryGetFenceCloser(fenceStart, info.After.Fence, info.After.FenceLength, limit, out closer)) {
                    info.Fence = FenceStatus.Unknown;
                    info.Closure = BlockClosure.Unknown;
                    return info;
                }
                info.FenceCloser = closer;
                info.Fence = closer != null ? FenceStatus.Closed : FenceStatus.Unclosed;
                info.Closure = closer != null ? BlockClosure.Closed : BlockClosure.Unclosed;
                if (closer != null) info.CloserLine = closer.LineNumber;
                return info;
            }
        }

        return ResolveBlockClosure(document, line, floor, info, limit);
    }

    static LineBlockInfo ResolveBlockClosure(TextDocument document, DocumentLine line, int front, LineBlockInfo info, int limit, bool outerHtml = false) {
        int number = line.LineNumber;
        if (info.InFrontMatter || (!outerHtml && (info.InMath || info.InHtmlTable || info.IsFenceCloser))) {
            info.Closure = BlockClosure.Closed;
            info.CloserLine = info.InFrontMatter ? front : number + (info.InMath ? info.After.Math : info.InHtmlTable ? info.After.HtmlTable : 0);
            return info;
        }
        var source = new DocumentLineSource(document, line);
        if (FrontMatterCandidate(source, front)) {
            info.Closure = document.LineCount > Math.Min(200, limit) ? BlockClosure.Unknown : BlockClosure.Unclosed;
            return info;
        }
        BlockState state = info.After;
        bool followFence = !outerHtml && info.InFence;
        int htmlDepth = outerHtml ? 1 : state.HtmlDepth;
        if (!followFence) {
            if (info.Before.HtmlDepth > state.HtmlDepth && (!outerHtml || state.HtmlDepth == 0)) {
                info.Closure = number - info.Before.HtmlOriginLine() > HtmlLineLimit ? BlockClosure.Unknown : BlockClosure.Closed;
                if (info.Closure == BlockClosure.Closed) info.CloserLine = number;
                return info;
            }
            if (htmlDepth == 0) {
                if (info.InHtmlPre) {
                    info.Closure = BlockClosure.Closed;
                    info.CloserLine = number;
                } else info.Closure = LookaheadClosure(source, info.Before, limit, out info.CloserLine);
                return info;
            }
        }
        int steps = 0;
        DocumentLine next = line.NextLine;
        while (next != null && steps < limit) {
            if (followFence) {
                bool closes;
                StepFence(document, next, ref state.Fence, ref state.FenceLength, out closes);
                if (closes) {
                    info.FenceCloser = next;
                    info.Fence = FenceStatus.Closed;
                    info.Closure = BlockClosure.Closed;
                    info.CloserLine = next.LineNumber;
                    return info;
                }
            } else {
                if (next.LineNumber - state.HtmlOriginLine() > HtmlLineLimit) break;
                bool sawHtmlTable;
                string text;
                state = StepBlock(document, next, state, front, out sawHtmlTable, out text);
                if (state.HtmlDepth < htmlDepth) {
                    info.Closure = BlockClosure.Closed;
                    info.CloserLine = next.LineNumber;
                    return info;
                }
            }
            steps++;
            next = next.NextLine;
        }
        info.Closure = next == null ? BlockClosure.Unclosed : BlockClosure.Unknown;
        if (followFence) info.Fence = next == null ? FenceStatus.Unclosed : FenceStatus.Unknown;
        return info;
    }

    internal static bool IsEscapableAsciiPunctuation(char c) {
        return c < 128 && char.IsPunctuation(c) || "$+<=>^`|~".IndexOf(c) >= 0;
    }

    internal static bool IsInsideFence(TextDocument document, DocumentLine line, int frontMatter) {
        return BlockAtCore(document, line, frontMatter, false, true, CommandBlockScanLimit).InFence;
    }

    internal static bool IsVerbatimLine(TextDocument document, DocumentLine line, int maxScanLines = CommandBlockScanLimit) {
        if (document == null || line == null) return false;
        return StructuralBlockAt(document, line, maxScanLines).BlocksStructuralEditing;
    }

    internal static bool TouchesVerbatim(TextDocument document, List<DocumentLine> lines, int maxScanLines = CommandBlockScanLimit) {
        return VerbatimScan(document, lines, null, maxScanLines);
    }

    internal static List<DocumentLine> NonVerbatimLines(TextDocument document, List<DocumentLine> lines, int maxScanLines = CommandBlockScanLimit) {
        List<DocumentLine> kept = new List<DocumentLine>();
        VerbatimScan(document, lines, kept, maxScanLines);
        return kept;
    }

    static bool VerbatimScan(TextDocument document, List<DocumentLine> lines, List<DocumentLine> kept, int maxScanLines = CommandBlockScanLimit) {
        if (document == null || lines == null || lines.Count == 0) return false;
        LineBlockInfo info = StructuralBlockAt(document, lines[0], maxScanLines);
        bool seen = info.BlocksStructuralEditing;
        if (seen && (kept == null || !info.StateKnown)) return true;
        if (!seen && kept != null) kept.Add(lines[0]);
        int frontMatter = EffectiveFrontMatterEnd(document);
        BlockState cur = info.After;
        for (int i = 1; i < lines.Count; i++) {
            BlockState before = cur;
            var source = new DocumentLineSource(document, lines[i]);
            bool sawHtmlTable;
            string text;
            cur = StepBlockCore(source, before, frontMatter, false, out sawHtmlTable, out text);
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
        if (!CanBePipeTableHeader(lineText) && !IsTableDelimiter(lineText)) return false;
        DocumentLine top = line;
        int steps = 0;
        while (top.PreviousLine != null && top.PreviousLine.LineNumber > frontMatter && steps < TableLookbackLimit) {
            DocumentLine prev = top.PreviousLine;
            if (prev.Length > ParseLimit) break;
            string previous = ShortText(document, prev);
            if (!CanBePipeTableHeader(previous) && !IsTableDelimiter(previous)) break;
            top = prev;
            steps++;
        }
        bool table = false, header = false, inQuote = false;
        for (DocumentLine cur = top; cur != null; cur = cur.NextLine) {
            string text = cur.LineNumber == line.LineNumber ? lineText : ShortText(document, cur);
            int qBody;
            int q = QuoteMarkers(text, out qBody);
            bool next = IsTableRowState(document, cur, text, table, header, inQuote);
            inQuote = (q > 0 && QuoteBodyParagraph(text, qBody)) || (inQuote && !BlankLine(text) && !next);
            header = next && !table;
            table = next;
            if (cur.LineNumber == line.LineNumber) return table;
        }
        return false;
    }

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

    static bool EvaluateLineCodeAt(TextDocument document, DocumentLine line, int column, string text, int frontMatter, BlockState before, BlockState after, bool includeBefore = true) {
        LineBlockKind kind = ClassifyLineBlock(document, line, ref text, frontMatter, before, after);
        if (kind == LineBlockKind.Code) return true;
        if (kind == LineBlockKind.NonInline || line.Length > ParseLimit) return false;
        if (text == null) text = ShortText(document, line);
        var spans = new List<int>();
        CollectLineCodeSpans(text, 0, after.Table, false, true, null, spans);
        for (int i = 0; i < spans.Count; i += 2) {
            int start = spans[i], end = spans[i + 1];
            if ((column >= start && column < end) || (includeBefore && column > 0 && column - 1 >= start && column - 1 < end)) return true;
        }
        return false;
    }

    internal static void ClassifyCodeEndpoints(TextDocument document, int offsetA, int offsetB, out bool codeA, out bool codeB) {
        codeA = false;
        codeB = false;
        if (document == null) return;
        offsetA = Math.Max(0, Math.Min(offsetA, document.TextLength));
        offsetB = Math.Max(0, Math.Min(offsetB, document.TextLength));
        bool includeBeforeA = offsetA <= offsetB;
        bool includeBeforeB = offsetB <= offsetA;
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
            else codeA = EvaluateLineCodeAt(document, lineA, colA, null, frontMatter, blocks.Before(lineA.LineNumber), blocks.After(lineA.LineNumber), includeBeforeA);
            if (fmB) codeB = true;
            else if (lineB.LineNumber == lineA.LineNumber && colB == colA) codeB = codeA;
            else codeB = EvaluateLineCodeAt(document, lineB, colB, null, frontMatter, blocks.Before(lineB.LineNumber), blocks.After(lineB.LineNumber), includeBeforeB);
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
                codeA = fmA || EvaluateLineCodeAt(document, lineA, colA, null, frontMatter, beforeA, afterA, includeBeforeA);
                if (fmB) codeB = true;
                else if (lineB.LineNumber == lineA.LineNumber && colB == colA) codeB = codeA;
                else codeB = EvaluateLineCodeAt(document, lineB, colB, null, frontMatter, beforeB, afterB, includeBeforeB);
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
        codeA = fmA || EvaluateLineCodeAt(document, lineA, colA, textA, frontMatter, beforeA, afterA, includeBeforeA);
        if (fmB) codeB = true;
        else if (lineB.LineNumber == lineA.LineNumber && colB == colA) codeB = codeA;
        else codeB = EvaluateLineCodeAt(document, lineB, colB, textB, frontMatter, beforeB, afterB, includeBeforeB);
    }

    internal static bool IsCodeAt(TextDocument document, int offset) {
        bool codeA, codeB;
        ClassifyCodeEndpoints(document, offset, offset, out codeA, out codeB);
        return codeA;
    }
}
}
