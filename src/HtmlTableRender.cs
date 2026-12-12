using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
internal enum HtmlTableAlign { None = 0, Left = 1, Center = 2, Right = 3 }

internal sealed class HtmlTableRun {
    internal string Text;
    internal bool Break, Bold, Italic, Code, Strike, Underline;
}

internal sealed class HtmlTableCell {
    internal int Row, Col, ColSpan, RowSpan;
    internal bool IsTh, IsHeader;
    internal HtmlTableAlign Align;
    internal HtmlTableRun[] Runs;
}

internal sealed class HtmlTableRow {
    internal bool InHead;
    internal HtmlTableCell[] Cells;
}

internal sealed class HtmlTableModel {
    internal const int BlockLines = 400;
    internal const int SourceLimit = 20000;
    internal const int MaxColumns = 64;

    internal HtmlTableRun[] Caption;
    internal HtmlTableRow[] Rows;
    internal int ColumnCount;

    internal static bool IsTableOpener(string text) {
        if (text == null || text.Length < 6) return false;
        int p = 0;
        while (p < text.Length && p < 4 && text[p] == ' ') p++;
        if (p > 3 || p + 6 > text.Length || text[p] != '<') return false;
        if ((text[p + 1] != 't' && text[p + 1] != 'T') ||
            (text[p + 2] != 'a' && text[p + 2] != 'A') ||
            (text[p + 3] != 'b' && text[p + 3] != 'B') ||
            (text[p + 4] != 'l' && text[p + 4] != 'L') ||
            (text[p + 5] != 'e' && text[p + 5] != 'E')) return false;
        if (p + 6 >= text.Length) { HtmlTableRender.Seen = true; return true; }
        char next = text[p + 6];
        if (next == ' ' || next == '\t' || next == '>') { HtmlTableRender.Seen = true; return true; }
        return false;
    }

    internal static bool ContainsTableClose(string text) {
        return ContainsTableClose(text, false);
    }

    internal static bool ContainsTableClose(string text, bool startInComment) {
        if (string.IsNullOrEmpty(text) || text.Length < 8) return false;
        if (text.IndexOf("</table>", StringComparison.OrdinalIgnoreCase) < 0 &&
            text.IndexOf("</table", StringComparison.OrdinalIgnoreCase) < 0) return false;
        var scanner = new TableCloseScanner(false);
        if (startInComment) scanner.SetInComment(true);
        return scanner.ScanLine(text) > 0;
    }

    internal static bool BackwardCommentState(string line, bool endInComment) {
        if (string.IsNullOrEmpty(line) || line.Length < 3) return endInComment;
        if (line.IndexOf("--", StringComparison.Ordinal) < 0) return endInComment;
        bool state = endInComment;
        int pos = line.Length;
        while (pos > 0) {
            int close = line.LastIndexOf("-->", pos - 1, StringComparison.Ordinal);
            int open = line.LastIndexOf("<!--", pos - 1, StringComparison.Ordinal);
            if (close < 0 && open < 0) break;
            if (close > open) {
                state = true;
                pos = close;
            } else {
                state = false;
                pos = open;
            }
        }
        return state;
    }

    internal static string HtmlEscapeCellText(string value) {
        if (string.IsNullOrEmpty(value)) return value;
        if (value.IndexOf('&') < 0 && value.IndexOf('<') < 0 && value.IndexOf('>') < 0) return value;
        var sb = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            if (c == '&') sb.Append("&amp;");
            else if (c == '<') sb.Append("&lt;");
            else if (c == '>') sb.Append("&gt;");
            else sb.Append(c);
        }
        return sb.ToString();
    }

    internal static bool IsAsciiLetter(char c) {
        return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    }
    internal static bool IsAsciiLetterOrDigit(char c) {
        return IsAsciiLetter(c) || (c >= '0' && c <= '9');
    }
    internal static bool IsTagDelimiter(char c) {
        return c == '>' || c == '/' || c == ' ' || c == '\t' || c == '\r' || c == '\n';
    }

    internal static string RunsPlainText(HtmlTableRun[] runs) {
        if (runs == null || runs.Length == 0) return string.Empty;
        var sb = new StringBuilder();
        for (int i = 0; i < runs.Length; i++) {
            HtmlTableRun r = runs[i];
            if (r.Break) sb.Append('\n');
            else if (!string.IsNullOrEmpty(r.Text)) sb.Append(r.Text);
        }
        return sb.ToString();
    }

    internal static int RunsBreakCount(HtmlTableRun[] runs) {
        if (runs == null || runs.Length == 0) return 0;
        int count = 0;
        for (int i = 0; i < runs.Length; i++) {
            if (runs[i].Break) count++;
        }
        return count;
    }

    internal interface IHtmlTagSink {
        bool ShouldConsumeIgnoredSubtrees();
        bool OnText(int start, int end);
        bool OnTag(string tag, bool closing, bool selfClosing, int tagStart, int tagEnd);
    }

    internal sealed class HtmlTagTokenizer {
        internal bool InComment, InTag;
        internal char TagQuote;
        internal int PendingKind;
        string pendingTagName;
        bool pendingClosing, pendingSelfClosing;
        int pendingTagStart = -1;
        string rawTextTag;
        int headDepth;

        internal bool InIgnoredSubtree { get { return rawTextTag != null || headDepth > 0; } }

        internal int Feed(string src, bool stopOnTableSignal, bool trackCrossLineStart, IHtmlTagSink sink) {
            pendingSelfClosing = false;
            if (string.IsNullOrEmpty(src)) return 0;
            int pos = 0, len = src.Length;
            while (pos < len) {
                if (rawTextTag != null) {
                    if (InTag) {
                        while (pos < len) {
                            char c = src[pos++];
                            if (c == '<') { InTag = false; pos--; break; }
                            if (c == '>') { InTag = false; rawTextTag = null; break; }
                        }
                        continue;
                    }
                    int ltRaw = src.IndexOf('<', pos);
                    if (ltRaw < 0) return 0;
                    int rq = ltRaw + 1;
                    int rlen = rawTextTag.Length;
                    if (rq < len && src[rq] == '/' &&
                        rq + 1 + rlen <= len &&
                        string.Compare(src, rq + 1, rawTextTag, 0, rlen, StringComparison.OrdinalIgnoreCase) == 0 &&
                        (rq + 1 + rlen == len || IsTagDelimiter(src[rq + 1 + rlen]))) {
                        InTag = true;
                        pos = rq + 1 + rlen;
                        continue;
                    }
                    pos = ltRaw + 1;
                    continue;
                }
                if (InComment) {
                    int endComment = src.IndexOf("-->", pos, StringComparison.Ordinal);
                    if (endComment < 0) return 0;
                    InComment = false;
                    pos = endComment + 3;
                    continue;
                }
                if (InTag) {
                    while (pos < len) {
                        char c = src[pos++];
                        if (TagQuote != '\0') {
                            if (c == TagQuote) TagQuote = '\0';
                            pendingSelfClosing = false;
                            continue;
                        }
                        if (c == '"' || c == '\'') { TagQuote = c; pendingSelfClosing = false; continue; }
                        if (c == '<') {
                            InTag = false;
                            PendingKind = 0;
                            pendingTagName = null;
                            if (sink != null && pendingTagStart >= 0 && !InIgnoredSubtree) {
                                if (!sink.OnText(pendingTagStart, pendingTagStart + 1)) return 0;
                            }
                            if (pendingTagStart >= 0) pos = pendingTagStart + 1;
                            else pos--;
                            pendingTagStart = -1;
                            break;
                        }
                        if (c == '>') {
                            InTag = false;
                            int kind = PendingKind;
                            PendingKind = 0;
                            string tag = pendingTagName;
                            bool closing = pendingClosing;
                            bool selfClosing = pendingSelfClosing;
                            int tagStart = pendingTagStart;
                            pendingTagName = null;
                            pendingTagStart = -1;
                            if (tag != null) {
                                if (headDepth > 0) {
                                    if (tag == "head") {
                                        if (closing) headDepth--;
                                        else if (!selfClosing) headDepth++;
                                    } else if (!closing && !selfClosing && (tag == "script" || tag == "style")) {
                                        rawTextTag = tag;
                                    }
                                    break;
                                }
                                if (!closing && !selfClosing && sink != null && sink.ShouldConsumeIgnoredSubtrees()) {
                                    if (tag == "script" || tag == "style") { rawTextTag = tag; break; }
                                    if (tag == "head") { headDepth = 1; break; }
                                }
                            }
                            if (stopOnTableSignal) {
                                if (kind == 1) return -1;
                                if (kind == 2) return 1;
                            }
                            if (sink != null) {
                                if (!sink.OnTag(tag, closing, selfClosing, tagStart, pos)) return 0;
                            }
                            break;
                        }
                        pendingSelfClosing = c == '/';
                    }
                    continue;
                }
                int lt = src.IndexOf('<', pos);
                if (lt < 0) {
                    if (sink != null && !InIgnoredSubtree && pos < len) {
                        if (!sink.OnText(pos, len)) return 0;
                    }
                    return 0;
                }
                if (lt > pos && sink != null && !InIgnoredSubtree) {
                    if (!sink.OnText(pos, lt)) return 0;
                }
                pos = lt;
                if (pos + 3 < len && src[pos + 1] == '!' && src[pos + 2] == '-' && src[pos + 3] == '-') {
                    InComment = true;
                    pos += 4;
                    continue;
                }
                int q = pos + 1;
                bool isClosing = false;
                if (q < len && src[q] == '/') { isClosing = true; q++; }
                if (q >= len || !IsAsciiLetter(src[q])) {
                    pos++;
                    if (sink != null && !InIgnoredSubtree) {
                        if (!sink.OnText(lt, lt + 1)) return 0;
                    }
                    continue;
                }
                int nameStart = q;
                while (q < len && (IsAsciiLetterOrDigit(src[q]) || src[q] == '-' || src[q] == '_')) q++;
                if (q < len && !IsTagDelimiter(src[q])) {
                    pos++;
                    if (sink != null && !InIgnoredSubtree) {
                        if (!sink.OnText(lt, lt + 1)) return 0;
                    }
                    continue;
                }
                string name = src.Substring(nameStart, q - nameStart).ToLowerInvariant();
                int kindNow = 0;
                if (name == "table") kindNow = isClosing ? 2 : 1;
                InTag = true;
                TagQuote = '\0';
                PendingKind = kindNow;
                pendingTagName = name;
                pendingClosing = isClosing;
                pendingSelfClosing = false;
                pendingTagStart = trackCrossLineStart ? -1 : lt;
                pos = q;
            }
            return 0;
        }
    }

    internal static bool IsAsciiSpaceOnly(string s, int start, int end) {
        for (int i = start; i < end; i++) {
            char c = s[i];
            if (c != ' ' && c != '\t' && c != '\r' && c != '\n') return false;
        }
        return true;
    }

    internal static int FindCloseLine(string[] lines, int from) {
        if (lines == null || from < 0 || from >= lines.Length) return -1;
        int limit = Math.Min(lines.Length, from + BlockLines);
        int total = 0;
        var scanner = new TableCloseScanner(true);
        for (int k = from; k < limit; k++) {
            string line = lines[k] ?? string.Empty;
            total += line.Length + 1;
            if (total > SourceLimit + 2) return -1;
            int state = scanner.ScanLine(line);
            if (state > 0) return k;
            if (state < 0) return -1;
        }
        return -1;
    }

    internal static string JoinSource(string[] lines, int from, int to) {
        if (lines == null || from < 0 || to < from || to >= lines.Length) return null;
        if (from == to) {
            string single = lines[from] ?? string.Empty;
            return single.Length <= SourceLimit ? single : null;
        }
        var text = new StringBuilder();
        for (int k = from; k <= to; k++) {
            if (k > from) text.Append('\n');
            text.Append(lines[k]);
            if (text.Length > SourceLimit) return null;
        }
        return text.ToString();
    }

    internal sealed class TableCloseScanner : IHtmlTagSink {
        readonly bool requireOpener;
        readonly HtmlTagTokenizer tokenizer = new HtmlTagTokenizer();
        bool seenOpener;
        bool seenClose;
        string currentLine;
        int pendingResult;

        internal TableCloseScanner(bool requireOpener) {
            this.requireOpener = requireOpener;
        }

        internal void SetInComment(bool value) { tokenizer.InComment = value; }

        internal static void InspectLineEnd(string line, out bool outInComment, out bool outInTag, out char outTagQuote, out int outPendingKind) {
            var scanner = new TableCloseScanner(false);
            scanner.tokenizer.Feed(line, false, true, null);
            outInComment = scanner.tokenizer.InComment;
            outInTag = scanner.tokenizer.InTag;
            outTagQuote = scanner.tokenizer.TagQuote;
            outPendingKind = scanner.tokenizer.PendingKind;
        }

        internal static int LineSignature(string text) {
            if (string.IsNullOrEmpty(text)) return 0;
            int len = text.Length;
            bool interesting = false;
            for (int i = 0; i < len; i++) {
                char c = text[i];
                if (c == '<' || c == '>' || c == '"' || c == '\'') {
                    interesting = true;
                    break;
                }
            }
            if (!interesting) return 0;
            uint h = 2166136261u;
            int openerEnd = -1;
            bool afterGt = false;
            for (int i = 0; i < len; i++) {
                char c = text[i];
                if (c == '"') {
                    h = (h ^ 1u) * 16777619u;
                    afterGt = false;
                } else if (c == '\'') {
                    h = (h ^ 2u) * 16777619u;
                    afterGt = false;
                } else if (c == '>') {
                    bool slashBefore = i > 0 && text[i - 1] == '/';
                    h = (h ^ (slashBefore ? 4u : 3u)) * 16777619u;
                    afterGt = true;
                } else if (c == '-' && i + 2 < len && text[i + 1] == '-' && text[i + 2] == '>') {
                    h = (h ^ (i < openerEnd ? 12u : 5u)) * 16777619u;
                    afterGt = false;
                } else if (c == '<') {
                    afterGt = false;
                    if (i + 3 < len && text[i + 1] == '!' && text[i + 2] == '-' && text[i + 3] == '-') {
                        h = (h ^ 6u) * 16777619u;
                        openerEnd = i + 4;
                    } else {
                        int q = i + 1;
                        bool closing = q < len && text[q] == '/';
                        if (closing) q++;
                        if (q < len && IsAsciiLetter(text[q])) {
                            int nameStart = q;
                            while (q < len && (IsAsciiLetterOrDigit(text[q]) || text[q] == '-' || text[q] == '_')) q++;
                            bool validDelim = q >= len || IsTagDelimiter(text[q]);
                            h = (h ^ (closing ? 8u : 7u)) * 16777619u;
                            for (int k = nameStart; k < q; k++) {
                                char nc = text[k];
                                if (nc >= 'A' && nc <= 'Z') nc = (char)(nc + 32);
                                h = (h ^ (uint)nc) * 16777619u;
                            }
                            h = (h ^ (validDelim ? 10u : 9u)) * 16777619u;
                        } else {
                            h = (h ^ 11u) * 16777619u;
                        }
                    }
                } else if (afterGt && c != ' ' && c != '\t' && c != '\r' && c != '\n') {
                    h = (h ^ 13u) * 16777619u;
                    afterGt = false;
                }
            }
            int sig = unchecked((int)h);
            return sig == 0 ? 1 : sig;
        }

        internal int ScanLine(string line) {
            currentLine = line;
            pendingResult = 0;
            tokenizer.Feed(line, false, true, this);
            currentLine = null;
            if (requireOpener && seenClose && pendingResult > 0 &&
                (tokenizer.InComment || tokenizer.InTag || tokenizer.InIgnoredSubtree))
                pendingResult = -1;
            return pendingResult;
        }

        public bool ShouldConsumeIgnoredSubtrees() { return !requireOpener || (seenOpener && !seenClose); }
        public bool OnText(int start, int end) {
            if (requireOpener && seenClose && !IsAsciiSpaceOnly(currentLine, start, end)) {
                pendingResult = -1;
                return false;
            }
            return true;
        }
        public bool OnTag(string tag, bool closing, bool selfClosing, int tagStart, int tagEnd) {
            if (requireOpener && seenClose) {
                pendingResult = -1;
                return false;
            }
            if (tag == "table") {
                if (!closing && !selfClosing) {
                    if (requireOpener && seenOpener) { pendingResult = -1; return false; }
                    seenOpener = true;
                } else if (closing) {
                    if (!requireOpener) { pendingResult = 1; return false; }
                    if (seenOpener) { seenClose = true; pendingResult = 1; return true; }
                }
            }
            return true;
        }
    }

    struct SpanToken {
        internal char Ch;
        internal int Start;
        internal int End;
        internal int MinCover;
        internal bool Protected;
    }

    sealed class RawCell {
        internal int Row, Col, ColSpan, RowSpan;
        internal bool IsTh, IsHeader;
        internal HtmlTableAlign Align;
        internal readonly List<HtmlTableRun> Runs = new List<HtmlTableRun>();
        internal List<SpanToken> Spans;
        internal int CloseTagOffset = -1;
        internal int CloseTagEnd = -1;
        internal bool AtLineStart = true;
        internal bool PendingBreak;
        internal int PendingBreakStart, PendingBreakEnd;
    }

    sealed class RawRow {
        internal bool InHead;
        internal HtmlTableAlign Align;
        internal readonly List<RawCell> Cells = new List<RawCell>();
        internal int CloseTagOffset = -1;
        internal int CloseTagEnd = -1;
        internal bool ClosedByCaption;
    }

    struct InlineFrame {
        internal string Tag;
        internal bool Bold, Italic, Code, Strike, Underline, Skip;
    }

    internal static HtmlTableModel Parse(string source) {
        HtmlTableVisibleMap unused;
        return ParseCore(source, false, 0, out unused);
    }

    internal static bool ParseVisible(string source, int baseOffset, out HtmlTableVisibleMap visibleMap) {
        return ParseCore(source, true, baseOffset, out visibleMap) != null;
    }

    static HtmlTableModel ParseCore(string source, bool recordMap, int baseOffset, out HtmlTableVisibleMap visibleMap) {
        visibleMap = null;
        if (string.IsNullOrEmpty(source) || source.Length > SourceLimit) return null;
        int lineCount = 1;
        for (int i = 0; i < source.Length; i++) {
            if (source[i] == '\n') {
                lineCount++;
                if (lineCount > BlockLines) return null;
            }
        }
        var parser = new Parser(source, recordMap, baseOffset);
        return parser.Run(out visibleMap);
    }

    sealed class Parser : IHtmlTagSink {
        readonly string src;
        readonly int len;
        readonly bool recordMap;
        readonly int baseOffset;
        bool inTable, tableClosed, inThead, inCaption, hasCaption;
        readonly List<RawRow> rows = new List<RawRow>();
        readonly List<HtmlTableRun> captionRuns = new List<HtmlTableRun>();
        readonly List<SpanToken> captionSpans;
        int captionOpenOffset = -1;
        int captionCloseOffset = -1;
        int captionCloseEnd = -1;
        int captionSourceEndOffset = -1;
        bool captionLineStart = true;
        bool captionPendingBreak;
        int captionBreakStart, captionBreakEnd;
        RawRow currentRow;
        RawCell currentCell;
        readonly List<InlineFrame> inlineStack = new List<InlineFrame>();

        internal Parser(string source, bool recordMap, int baseOffset) {
            src = source;
            len = source.Length;
            this.recordMap = recordMap;
            this.baseOffset = baseOffset;
            if (recordMap) captionSpans = new List<SpanToken>();
        }

        internal HtmlTableModel Run(out HtmlTableVisibleMap visibleMap) {
            visibleMap = null;
            var tokenizer = new HtmlTagTokenizer();
            tokenizer.Feed(src, false, false, this);
            if (tableFailed || tokenizer.InComment || tokenizer.InTag || tokenizer.InIgnoredSubtree || !inTable && !tableClosed) return null;
            if (!tableClosed || currentRow != null || currentCell != null) return null;
            return BuildModel(out visibleMap);
        }

        public bool ShouldConsumeIgnoredSubtrees() { return inTable; }
        public bool OnText(int start, int end) { HandleTextSegment(start, end); return true; }
        public bool OnTag(string tag, bool closing, bool selfClosing, int tagStart, int tagEnd) {
            string rawTag = src.Substring(tagStart, tagEnd - tagStart);
            return HandleTag(tag, closing, selfClosing, rawTag, tagStart, tagEnd);
        }

        static int FindEntitySemicolon(string s, int ampPos, int limitEnd) {
            int p = ampPos + 1;
            if (p >= limitEnd) return -1;
            if (s[p] == '#') {
                p++;
                if (p < limitEnd && (s[p] == 'x' || s[p] == 'X')) p++;
            }
            int limit = Math.Min(limitEnd, ampPos + 64);
            while (p < limit) {
                char c = s[p];
                if (c == ';') return p;
                if (!IsAsciiLetterOrDigit(c)) return -1;
                p++;
            }
            return -1;
        }
        static string DecodeAllEntities(string s) {
            if (string.IsNullOrEmpty(s) || s.IndexOf('&') < 0) return s;
            var result = new StringBuilder(s.Length);
            int at = 0;
            for (int p = 0; p < s.Length; p++) {
                if (s[p] != '&') continue;
                int semi = FindEntitySemicolon(s, p, s.Length);
                if (semi <= p + 1) continue;
                string decoded = MarkdownPlainText.DecodeEntity(s.Substring(p, semi + 1 - p));
                if (decoded == null) continue;
                result.Append(s, at, p - at).Append(decoded);
                at = semi + 1;
                p = semi;
            }
            if (at == 0) return s;
            if (at < s.Length) result.Append(s, at, s.Length - at);
            return result.ToString();
        }

        void HandleTextSegment(int segStart, int segEnd) {
            if (!inTable) {
                if (!IsAsciiSpaceOnly(src, segStart, segEnd)) tableFailed = true;
                return;
            }
            if (currentCell == null && !inCaption) return;
            if (inlineStack.Count > 0 && inlineStack[inlineStack.Count - 1].Skip) return;
            if (segEnd <= segStart) return;
            InlineFrame style = inlineStack.Count > 0 ? inlineStack[inlineStack.Count - 1] : new InlineFrame();
            List<HtmlTableRun> targetRuns = inCaption ? captionRuns : currentCell.Runs;
            List<SpanToken> targetSpans = recordMap ? (inCaption ? captionSpans : currentCell.Spans) : null;
            if (!recordMap) {
                bool needsTransform = false;
                bool prevSpace = false;
                for (int p = segStart; p < segEnd; p++) {
                    char c = src[p];
                    if (c == '&' || c == '\t' || c == '\r' || c == '\n') { needsTransform = true; break; }
                    if (c == ' ') {
                        if (prevSpace) { needsTransform = true; break; }
                        prevSpace = true;
                    } else prevSpace = false;
                }
                if (!needsTransform) {
                    string plain = (segStart == 0 && segEnd == src.Length) ? src : src.Substring(segStart, segEnd - segStart);
                    if (inCaption) AppendTextRun(targetRuns, null, ref captionLineStart, ref captionPendingBreak, captionBreakStart, captionBreakEnd, plain, style, null, 0, 0);
                    else AppendTextRun(targetRuns, null, ref currentCell.AtLineStart, ref currentCell.PendingBreak, currentCell.PendingBreakStart, currentCell.PendingBreakEnd, plain, style, null, 0, 0);
                    return;
                }
            }
            var sb = new StringBuilder(segEnd - segStart);
            List<SpanToken> tokenBuf = recordMap ? new List<SpanToken>(segEnd - segStart) : null;
            int posNow = segStart;
            while (posNow < segEnd) {
                char c = src[posNow];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') {
                    int wsEnd = posNow + 1;
                    while (wsEnd < segEnd) {
                        char wc = src[wsEnd];
                        if (wc != ' ' && wc != '\t' && wc != '\r' && wc != '\n') break;
                        wsEnd++;
                    }
                    sb.Append(' ');
                    if (tokenBuf != null) {
                        tokenBuf.Add(new SpanToken {
                            Ch = ' ',
                            Start = baseOffset + posNow,
                            End = baseOffset + wsEnd,
                            MinCover = baseOffset + posNow + 1,
                            Protected = false
                        });
                    }
                    posNow = wsEnd;
                    continue;
                }
                if (c == '&') {
                    int semi = FindEntitySemicolon(src, posNow, segEnd);
                    if (semi > posNow + 1) {
                        string decoded = MarkdownPlainText.DecodeEntity(src.Substring(posNow, semi + 1 - posNow));
                        if (!string.IsNullOrEmpty(decoded)) {
                            sb.Append(decoded);
                            if (tokenBuf != null) {
                                int docStart = baseOffset + posNow;
                                int docEnd = baseOffset + semi + 1;
                                int spanLen = docEnd - docStart;
                                int minCover = docStart + Math.Min(decoded.Length, spanLen);
                                for (int k = 0; k < decoded.Length; k++) {
                                    tokenBuf.Add(new SpanToken {
                                        Ch = decoded[k],
                                        Start = docStart + Math.Min(k, Math.Max(0, spanLen - 1)),
                                        End = docEnd,
                                        MinCover = minCover,
                                        Protected = false
                                    });
                                }
                            }
                            posNow = semi + 1;
                            continue;
                        }
                    }
                }
                sb.Append(c);
                if (tokenBuf != null) {
                    tokenBuf.Add(new SpanToken {
                        Ch = c,
                        Start = baseOffset + posNow,
                        End = baseOffset + posNow + 1,
                        MinCover = baseOffset + posNow + 1,
                        Protected = false
                    });
                }
                posNow++;
            }
            if (sb.Length == 0) return;
            string finalText = sb.ToString();
            SpanToken[] tokenArr = tokenBuf != null ? tokenBuf.ToArray() : null;
            if (inCaption) AppendTextRun(targetRuns, targetSpans, ref captionLineStart, ref captionPendingBreak, captionBreakStart, captionBreakEnd, finalText, style, tokenArr, 0, 0);
            else AppendTextRun(targetRuns, targetSpans, ref currentCell.AtLineStart, ref currentCell.PendingBreak, currentCell.PendingBreakStart, currentCell.PendingBreakEnd, finalText, style, tokenArr, 0, 0);
        }
        bool tableFailed;

        bool HandleTag(string tag, bool closing, bool selfClosing, string rawTag, int tagStart, int tagEnd) {
            if (tableFailed) return false;
            if (!inTable) {
                if (tableClosed) { tableFailed = true; return false; }
                if (closing || selfClosing || tag != "table") { tableFailed = true; return false; }
                inTable = true;
                return true;
            }
            if (tag == "table") {
                if (closing) {
                    CloseCell(tagStart, tagEnd);
                    CloseRow(tagStart, tagEnd);
                    CloseCaption(tagStart, tagEnd, false);
                    inlineStack.Clear();
                    inTable = false;
                    tableClosed = true;
                    return true;
                }
                tableFailed = true;
                return false;
            }
            if (!inCaption && tag == "caption") {
                if (!closing && !selfClosing && !hasCaption) {
                    CloseRow(tagStart, tagEnd, true);
                    inCaption = true;
                    hasCaption = true;
                    captionOpenOffset = tagStart;
                    inlineStack.Clear();
                }
                return true;
            }
            if (currentCell == null && !inCaption) {
                if (tag == "thead") { CloseRow(tagStart, tagEnd); inThead = !closing; return true; }
                if (tag == "tbody" || tag == "tfoot") {
                    CloseRow(tagStart, tagEnd);
                    inThead = false;
                    return true;
                }
                if (tag == "tr") {
                    if (closing) { CloseRow(tagStart, tagEnd); return true; }
                    CloseRow(tagStart, tagEnd);
                    currentRow = new RawRow { InHead = inThead, Align = ParseAlign(rawTag) };
                    rows.Add(currentRow);
                    return true;
                }
                if ((tag == "td" || tag == "th") && !closing) {
                    if (currentRow == null) {
                        currentRow = new RawRow { InHead = inThead };
                        rows.Add(currentRow);
                    }
                    OpenCell(tag, rawTag);
                    if (selfClosing) CloseCell(tagStart, tagEnd);
                    return true;
                }
                return true;
            }
            if (inCaption) {
                if (tag == "caption" && closing) {
                    CloseCaption(tagStart, tagEnd, true);
                    return true;
                }
                if (tag == "tr" || tag == "thead" || tag == "tbody" || tag == "tfoot" || tag == "td" || tag == "th") {
                    CloseCaption(tagStart, tagEnd, false);
                    return HandleTag(tag, closing, selfClosing, rawTag, tagStart, tagEnd);
                }
                HandleInlineTag(tag, closing, selfClosing, rawTag, tagStart, tagEnd, captionRuns, captionSpans, ref captionLineStart, ref captionPendingBreak, ref captionBreakStart, ref captionBreakEnd);
                return true;
            }
            if (closing && (tag == "td" || tag == "th")) {
                CloseCell(tagStart, tagEnd);
                return true;
            }
            if (!closing && (tag == "td" || tag == "th")) {
                CloseCell(tagStart, tagEnd);
                OpenCell(tag, rawTag);
                if (selfClosing) CloseCell(tagStart, tagEnd);
                return true;
            }
            if (tag == "tr") {
                CloseCell(tagStart, tagEnd);
                CloseRow(tagStart, tagEnd);
                if (!closing) {
                    currentRow = new RawRow { InHead = inThead, Align = ParseAlign(rawTag) };
                    rows.Add(currentRow);
                }
                return true;
            }
            if (tag == "thead" || tag == "tbody" || tag == "tfoot") {
                CloseCell(tagStart, tagEnd);
                CloseRow(tagStart, tagEnd);
                inThead = !closing && tag == "thead";
                return true;
            }
            HandleInlineTag(tag, closing, selfClosing, rawTag, tagStart, tagEnd, currentCell.Runs, currentCell.Spans, ref currentCell.AtLineStart, ref currentCell.PendingBreak, ref currentCell.PendingBreakStart, ref currentCell.PendingBreakEnd);
            return true;
        }

        void OpenCell(string tag, string rawTag) {
            inlineStack.Clear();
            bool isTh = tag == "th";
            HtmlTableAlign align = ParseAlign(rawTag);
            if (align == HtmlTableAlign.None && currentRow != null) align = currentRow.Align;
            currentCell = new RawCell {
                IsTh = isTh,
                IsHeader = isTh || (currentRow != null && currentRow.InHead),
                ColSpan = ParseSpan(rawTag, "colspan", MaxColumns + 1),
                RowSpan = ParseSpan(rawTag, "rowspan", BlockLines),
                Align = align,
                Spans = recordMap ? new List<SpanToken>() : null
            };
            currentRow.Cells.Add(currentCell);
        }

        void CloseCaption(int tagStart, int tagEnd, bool explicitClose) {
            if (!inCaption) return;
            TrimTrailingSpace(captionRuns, captionSpans);
            if (captionCloseOffset < 0) {
                captionCloseOffset = tagStart;
                captionCloseEnd = tagEnd;
                captionSourceEndOffset = explicitClose ? tagEnd : tagStart;
            }
            inCaption = false;
            inlineStack.Clear();
        }

        void CloseCell(int tagStart, int tagEnd) {
            if (currentCell == null) return;
            TrimTrailingSpace(currentCell.Runs, currentCell.Spans);
            if (currentCell.CloseTagOffset < 0) {
                currentCell.CloseTagOffset = tagStart;
                currentCell.CloseTagEnd = tagEnd;
            }
            currentCell = null;
            inlineStack.Clear();
        }

        void CloseRow(int tagStart, int tagEnd, bool closedByCaption = false) {
            CloseCell(tagStart, tagEnd);
            if (currentRow != null && currentRow.CloseTagOffset < 0) {
                currentRow.CloseTagOffset = tagStart;
                currentRow.CloseTagEnd = tagEnd;
                currentRow.ClosedByCaption = closedByCaption;
            }
            currentRow = null;
        }

        static bool IsCellBlockTag(string tag) {
            return tag == "p" || tag == "div" || tag == "li" || tag == "ul" || tag == "ol" ||
                tag == "dl" || tag == "dt" || tag == "dd" || tag == "blockquote" || tag == "pre" || tag == "hr" ||
                (tag.Length == 2 && tag[0] == 'h' && tag[1] >= '1' && tag[1] <= '6');
        }

        static void EmitLineBreak(List<HtmlTableRun> runs, List<SpanToken> spans, int spanStart, int spanEnd, ref bool lineStart) {
            TrimTrailingSpace(runs, spans);
            runs.Add(new HtmlTableRun { Break = true, Text = "" });
            if (spans != null) {
                spans.Add(new SpanToken {
                    Ch = '\n',
                    Start = spanStart,
                    End = spanEnd,
                    MinCover = spanEnd,
                    Protected = true
                });
            }
            lineStart = true;
        }

        void HandleInlineTag(string tag, bool closing, bool selfClosing, string rawTag, int tagStart, int tagEnd,
            List<HtmlTableRun> runs, List<SpanToken> spans, ref bool lineStart,
            ref bool pendingBreak, ref int breakStart, ref int breakEnd) {
            bool skip = inlineStack.Count > 0 && inlineStack[inlineStack.Count - 1].Skip;
            if (closing) {
                if (!skip && IsCellBlockTag(tag) && runs.Count > 0 && !lineStart && !pendingBreak) {
                    pendingBreak = true;
                    breakStart = baseOffset + tagStart;
                    breakEnd = baseOffset + tagEnd;
                }
                for (int i = inlineStack.Count - 1; i >= 0; i--) {
                    if (inlineStack[i].Tag == tag) {
                        inlineStack.RemoveRange(i, inlineStack.Count - i);
                        break;
                    }
                }
                return;
            }
            if (tag == "br") {
                if (!skip) {
                    if (pendingBreak) {
                        EmitLineBreak(runs, spans, breakStart, breakEnd, ref lineStart);
                        pendingBreak = false;
                    }
                    EmitLineBreak(runs, spans, baseOffset + tagStart, baseOffset + tagEnd, ref lineStart);
                }
                return;
            }
            if (tag == "img") {
                if (!skip) {
                    string alt = Attribute(rawTag, "alt");
                    if (!string.IsNullOrEmpty(alt)) {
                        string clean = CollapseAsciiWhitespace(alt);
                        InlineFrame style = inlineStack.Count > 0 ? inlineStack[inlineStack.Count - 1] : new InlineFrame();
                        AppendTextRun(runs, spans, ref lineStart, ref pendingBreak, breakStart, breakEnd, clean, style, null, baseOffset + tagStart, baseOffset + tagEnd);
                    }
                }
                return;
            }
            if (!skip && IsCellBlockTag(tag) && runs.Count > 0 && !lineStart && !pendingBreak) {
                pendingBreak = true;
                breakStart = baseOffset + tagStart;
                breakEnd = baseOffset + tagEnd;
            }
            if (selfClosing || tag == "hr" || tag == "wbr" || tag == "meta" || tag == "link" || tag == "input" || tag == "col" || tag == "colgroup") return;
            InlineFrame parent = inlineStack.Count > 0 ? inlineStack[inlineStack.Count - 1] : new InlineFrame();
            var next = new InlineFrame {
                Tag = tag,
                Bold = parent.Bold || tag == "b" || tag == "strong",
                Italic = parent.Italic || tag == "i" || tag == "em",
                Code = parent.Code || tag == "code" || tag == "kbd" || tag == "samp",
                Strike = parent.Strike || tag == "s" || tag == "del" || tag == "strike",
                Underline = parent.Underline || tag == "u" || tag == "ins",
                Skip = parent.Skip
            };
            inlineStack.Add(next);
        }

        static string CollapseAsciiWhitespace(string s) {
            bool hasMultiOrControl = false;
            bool prevSpace = false;
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                if (c == '\t' || c == '\r' || c == '\n') { hasMultiOrControl = true; break; }
                if (c == ' ') {
                    if (prevSpace) { hasMultiOrControl = true; break; }
                    prevSpace = true;
                } else prevSpace = false;
            }
            if (!hasMultiOrControl) return s;
            var sb = new StringBuilder(s.Length);
            prevSpace = false;
            for (int i = 0; i < s.Length; i++) {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') {
                    if (!prevSpace) { sb.Append(' '); prevSpace = true; }
                } else {
                    sb.Append(c);
                    prevSpace = false;
                }
            }
            return sb.ToString();
        }

        static void AppendTextRun(List<HtmlTableRun> runs, List<SpanToken> spans, ref bool lineStart,
            ref bool pendingBreak, int breakStart, int breakEnd,
            string text, InlineFrame style, SpanToken[] segSpans, int tagSpanStart, int tagSpanEnd) {
            int skip = 0;
            if ((lineStart || pendingBreak) && text.Length > 0 && text[0] == ' ') skip = 1;
            if (skip >= text.Length) return;
            if (pendingBreak) {
                EmitLineBreak(runs, spans, breakStart, breakEnd, ref lineStart);
                pendingBreak = false;
            }
            if (!lineStart && runs.Count > 0 && text[skip] == ' ') {
                HtmlTableRun prev = runs[runs.Count - 1];
                if (!prev.Break && prev.Text.Length > 0 && prev.Text[prev.Text.Length - 1] == ' ') {
                    skip++;
                    if (skip >= text.Length) return;
                }
            }
            lineStart = false;
            string appended = skip == 0 ? text : text.Substring(skip);
            if (spans != null) {
                if (segSpans != null) {
                    for (int i = skip; i < segSpans.Length; i++) spans.Add(segSpans[i]);
                } else {
                    for (int i = 0; i < appended.Length; i++) {
                        spans.Add(new SpanToken {
                            Ch = appended[i],
                            Start = tagSpanStart,
                            End = tagSpanEnd,
                            MinCover = tagSpanEnd,
                            Protected = true
                        });
                    }
                }
            }
            if (runs.Count > 0) {
                HtmlTableRun last = runs[runs.Count - 1];
                if (!last.Break && last.Bold == style.Bold && last.Italic == style.Italic && last.Code == style.Code && last.Strike == style.Strike && last.Underline == style.Underline) {
                    last.Text += appended;
                    return;
                }
            }
            runs.Add(new HtmlTableRun {
                Text = appended, Bold = style.Bold, Italic = style.Italic, Code = style.Code, Strike = style.Strike, Underline = style.Underline
            });
        }

        static void TrimTrailingSpace(List<HtmlTableRun> runs, List<SpanToken> spans) {
            while (runs.Count > 0) {
                HtmlTableRun last = runs[runs.Count - 1];
                if (last.Break) break;
                if (last.Text.Length > 0 && last.Text[last.Text.Length - 1] == ' ') {
                    last.Text = last.Text.Substring(0, last.Text.Length - 1);
                    if (spans != null && spans.Count > 0) spans.RemoveAt(spans.Count - 1);
                    if (last.Text.Length == 0) { runs.RemoveAt(runs.Count - 1); continue; }
                }
                break;
            }
        }

        static string Attribute(string rawTag, string name) {
            int p = 1;
            int stop = rawTag.Length - 1;
            while (p < stop && !IsTagDelimiter(rawTag[p])) p++;
            while (p < stop) {
                while (p < stop && char.IsWhiteSpace(rawTag[p])) p++;
                int keyStart = p;
                while (p < stop && (char.IsLetterOrDigit(rawTag[p]) || rawTag[p] == '-' || rawTag[p] == '_' || rawTag[p] == ':')) p++;
                if (p == keyStart) { p++; continue; }
                string key = rawTag.Substring(keyStart, p - keyStart);
                while (p < stop && char.IsWhiteSpace(rawTag[p])) p++;
                if (p >= stop || rawTag[p] != '=') continue;
                p++;
                while (p < stop && char.IsWhiteSpace(rawTag[p])) p++;
                if (p >= stop) break;
                char quote = rawTag[p] == '"' || rawTag[p] == '\'' ? rawTag[p++] : '\0';
                int valStart = p;
                while (p < stop && (quote != '\0' ? rawTag[p] != quote : (!char.IsWhiteSpace(rawTag[p]) && !(rawTag[p] == '/' && p + 1 == stop)))) p++;
                int valEnd = p;
                if (quote != '\0' && p < stop) p++;
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                    return DecodeAllEntities(rawTag.Substring(valStart, valEnd - valStart));
            }
            return string.Empty;
        }

        static HtmlTableAlign ParseAlign(string rawTag) {
            string style = Attribute(rawTag, "style");
            if (!string.IsNullOrEmpty(style)) {
                HtmlTableAlign cssAlign = ParseCssTextAlign(style);
                if (cssAlign != HtmlTableAlign.None) return cssAlign;
            }
            string align = Attribute(rawTag, "align").Trim();
            if (string.Equals(align, "left", StringComparison.OrdinalIgnoreCase)) return HtmlTableAlign.Left;
            if (string.Equals(align, "center", StringComparison.OrdinalIgnoreCase)) return HtmlTableAlign.Center;
            if (string.Equals(align, "right", StringComparison.OrdinalIgnoreCase)) return HtmlTableAlign.Right;
            return HtmlTableAlign.None;
        }

        static HtmlTableAlign ParseCssTextAlign(string style) {
            string[] parts = style.Split(';');
            HtmlTableAlign found = HtmlTableAlign.None;
            for (int i = 0; i < parts.Length; i++) {
                string part = parts[i];
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                string key = part.Substring(0, colon).Trim();
                if (!string.Equals(key, "text-align", StringComparison.OrdinalIgnoreCase)) continue;
                string val = part.Substring(colon + 1).Trim();
                const string important = "important";
                if (val.EndsWith(important, StringComparison.OrdinalIgnoreCase)) {
                    int bang = val.Length - important.Length - 1;
                    while (bang >= 0 && char.IsWhiteSpace(val[bang])) bang--;
                    if (bang >= 0 && val[bang] == '!') val = val.Substring(0, bang).TrimEnd();
                }
                if (string.Equals(val, "left", StringComparison.OrdinalIgnoreCase)) found = HtmlTableAlign.Left;
                else if (string.Equals(val, "center", StringComparison.OrdinalIgnoreCase)) found = HtmlTableAlign.Center;
                else if (string.Equals(val, "right", StringComparison.OrdinalIgnoreCase)) found = HtmlTableAlign.Right;
            }
            return found;
        }

        static int ParseSpan(string rawTag, string name, int cap) {
            string val = Attribute(rawTag, name).Trim();
            int n;
            if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n <= 1) return 1;
            return Math.Min(cap, n);
        }

        HtmlTableModel BuildModel(out HtmlTableVisibleMap visibleMap) {
            visibleMap = null;
            if (tableFailed) return null;
            while (rows.Count > 0 && rows[rows.Count - 1].Cells.Count == 0) rows.RemoveAt(rows.Count - 1);
            if (rows.Count == 0) return null;
            int[] carry = new int[MaxColumns];
            int maxCols = 0;
            int cellCount = 0;
            var outList = new List<HtmlTableRow>(rows.Count);
            List<RawRow> keptRows = recordMap ? new List<RawRow>(rows.Count) : null;
            for (int r = 0; r < rows.Count; r++) {
                RawRow row = rows[r];
                bool hasCarry = false;
                for (int c = 0; c < MaxColumns; c++) {
                    if (carry[c] > 0) { hasCarry = true; break; }
                }
                if (row.Cells.Count == 0 && !hasCarry) continue;
                int outIndex = outList.Count;
                int col = 0;
                for (int i = 0; i < row.Cells.Count; i++) {
                    RawCell cell = row.Cells[i];
                    while (col < MaxColumns && carry[col] > 0) col++;
                    if (col >= MaxColumns || col + cell.ColSpan > MaxColumns) return null;
                    for (int k = 1; k < cell.ColSpan; k++) {
                        if (carry[col + k] > 0) { cell.ColSpan = k; break; }
                    }
                    cell.Row = outIndex;
                    cell.Col = col;
                    int effRowSpan = Math.Min(cell.RowSpan, rows.Count - r);
                    if (effRowSpan < 1) effRowSpan = 1;
                    cell.RowSpan = effRowSpan;
                    if (effRowSpan > 1) {
                        for (int k = 0; k < cell.ColSpan; k++) {
                            if (carry[col + k] < effRowSpan) carry[col + k] = effRowSpan;
                        }
                    }
                    col += cell.ColSpan;
                    if (col > maxCols) maxCols = col;
                    cellCount++;
                }
                for (int c = col; c < MaxColumns; c++) {
                    if (carry[c] > 0 && c + 1 > maxCols) maxCols = c + 1;
                }
                for (int c = 0; c < MaxColumns; c++) {
                    if (carry[c] > 0) carry[c]--;
                }
                var outCells = new HtmlTableCell[row.Cells.Count];
                for (int i = 0; i < row.Cells.Count; i++) {
                    RawCell c = row.Cells[i];
                    outCells[i] = new HtmlTableCell {
                        Row = c.Row,
                        Col = c.Col,
                        ColSpan = c.ColSpan,
                        RowSpan = c.RowSpan,
                        IsTh = c.IsTh,
                        IsHeader = c.IsHeader,
                        Align = c.Align,
                        Runs = c.Runs.ToArray()
                    };
                }
                outList.Add(new HtmlTableRow { InHead = row.InHead, Cells = outCells });
                if (keptRows != null) keptRows.Add(row);
            }
            if (cellCount == 0 || maxCols <= 0 || maxCols > MaxColumns || outList.Count == 0) return null;
            HtmlTableRow[] outRows = outList.ToArray();
            for (int r = 0; r < outRows.Length; r++) {
                HtmlTableCell[] cells = outRows[r].Cells;
                for (int i = 0; i < cells.Length; i++) {
                    if (cells[i].Row + cells[i].RowSpan > outRows.Length)
                        cells[i].RowSpan = outRows.Length - cells[i].Row;
                }
            }
            var model = new HtmlTableModel {
                Caption = captionRuns.Count > 0 ? captionRuns.ToArray() : null,
                Rows = outRows,
                ColumnCount = maxCols
            };
            if (recordMap) visibleMap = BuildVisibleMap(model, keptRows);
            return model;
        }

        static void AppendRecordedTokens(List<SpanToken> tokens, int unitId, StringBuilder text,
            List<int> starts, List<int> ends, List<int> minCovers, List<bool> prot, List<int> unitIds,
            ref int pendingSepKind, ref int pendingSepStart, ref int pendingSepEnd,
            ref bool pendingSepFromCaption, ref int captionImplicitRowSep) {
            if (pendingSepKind > 0 && text.Length > 0) {
                if (pendingSepFromCaption) captionImplicitRowSep = starts.Count;
                char sep = pendingSepKind >= 2 ? '\n' : ' ';
                text.Append(sep);
                starts.Add(pendingSepStart);
                ends.Add(pendingSepEnd);
                minCovers.Add(pendingSepEnd);
                prot.Add(true);
                unitIds.Add(-1);
            }
            pendingSepKind = 0;
            pendingSepFromCaption = false;
            for (int i = 0; i < tokens.Count; i++) {
                SpanToken tok = tokens[i];
                text.Append(tok.Ch);
                starts.Add(tok.Start);
                ends.Add(tok.End);
                minCovers.Add(tok.MinCover);
                prot.Add(tok.Protected);
                unitIds.Add(unitId);
            }
        }

        HtmlTableVisibleMap BuildVisibleMap(HtmlTableModel model, List<RawRow> keptRows) {
            var text = new StringBuilder();
            var starts = new List<int>();
            var ends = new List<int>();
            var minCovers = new List<int>();
            var prot = new List<bool>();
            var unitIds = new List<int>();
            var unitRows = new List<int>();
            var unitCells = new List<int>();
            var unitTokenStarts = new List<int>();
            var unitTexts = new List<string>();
            int pendingSepKind = 0;
            int pendingSepStart = 0;
            int pendingSepEnd = 0;
            bool pendingSepFromCaption = false;
            int captionImplicitRowSep = -1;
            if (captionSpans != null && captionSpans.Count > 0) {
                int u = unitTexts.Count;
                unitRows.Add(-1);
                unitCells.Add(-1);
                unitTokenStarts.Add(text.Length);
                unitTexts.Add(HtmlTableModel.RunsPlainText(model.Caption));
                AppendRecordedTokens(captionSpans, u, text, starts, ends, minCovers, prot, unitIds, ref pendingSepKind, ref pendingSepStart, ref pendingSepEnd, ref pendingSepFromCaption, ref captionImplicitRowSep);
                if (text.Length > 0) {
                    pendingSepKind = 2;
                    pendingSepStart = baseOffset + Math.Max(0, captionCloseOffset);
                    pendingSepEnd = baseOffset + Math.Max(1, captionCloseEnd);
                }
            }
            for (int r = 0; r < keptRows.Count; r++) {
                RawRow row = keptRows[r];
                for (int c = 0; c < row.Cells.Count; c++) {
                    RawCell cell = row.Cells[c];
                    if (cell.Spans != null && cell.Spans.Count > 0) {
                        int u = unitTexts.Count;
                        unitRows.Add(r);
                        unitCells.Add(c);
                        int tokenStart = pendingSepKind > 0 && text.Length > 0 ? text.Length + 1 : text.Length;
                        unitTokenStarts.Add(tokenStart);
                        unitTexts.Add(HtmlTableModel.RunsPlainText(model.Rows[r].Cells[c].Runs));
                        AppendRecordedTokens(cell.Spans, u, text, starts, ends, minCovers, prot, unitIds, ref pendingSepKind, ref pendingSepStart, ref pendingSepEnd, ref pendingSepFromCaption, ref captionImplicitRowSep);
                        pendingSepKind = 1;
                        pendingSepStart = baseOffset + Math.Max(0, cell.CloseTagOffset);
                        pendingSepEnd = baseOffset + Math.Max(1, cell.CloseTagEnd);
                        pendingSepFromCaption = false;
                    }
                }
                if (text.Length > 0 && pendingSepKind < 2) {
                    pendingSepKind = 2;
                    pendingSepStart = baseOffset + Math.Max(0, row.CloseTagOffset);
                    pendingSepEnd = baseOffset + Math.Max(1, row.CloseTagEnd);
                    pendingSepFromCaption = row.ClosedByCaption;
                }
            }
            bool outOfOrder = false;
            for (int i = 1; i < starts.Count; i++) {
                if (starts[i] < starts[i - 1]) { outOfOrder = true; break; }
            }
            int[] sourceOrder = null;
            if (outOfOrder && starts.Count > 0) {
                sourceOrder = new int[starts.Count];
                for (int i = 0; i < sourceOrder.Length; i++) sourceOrder[i] = i;
                Array.Sort(sourceOrder, delegate(int a, int b) {
                    int cmp = starts[a].CompareTo(starts[b]);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
            }
            return new HtmlTableVisibleMap {
                OpenerOffset = baseOffset,
                CloserEndOffset = baseOffset + len,
                Source = src,
                Model = model,
                Text = text.ToString(),
                SourceStarts = starts.ToArray(),
                SourceEnds = ends.ToArray(),
                MinCoverEnds = minCovers.ToArray(),
                Protected = prot.ToArray(),
                UnitIds = unitIds.ToArray(),
                UnitRows = unitRows.ToArray(),
                UnitCells = unitCells.ToArray(),
                UnitTokenStarts = unitTokenStarts.ToArray(),
                UnitTexts = unitTexts.ToArray(),
                OutOfOrder = outOfOrder,
                SourceOrder = sourceOrder,
                CaptionSourceStart = hasCaption && captionOpenOffset >= 0 && captionSourceEndOffset >= 0 ? baseOffset + captionOpenOffset : -1,
                CaptionSourceEnd = hasCaption && captionOpenOffset >= 0 && captionSourceEndOffset >= 0 ? baseOffset + captionSourceEndOffset : -1,
                CaptionTokenCount = captionSpans != null ? captionSpans.Count : 0,
                CaptionImplicitRowSep = captionImplicitRowSep
            };
        }
    }
}

internal sealed class HtmlTableLayout {
    internal Drawing Drawing;
    internal double Width, Height;

    static Pen MakeRulePen(byte r, byte g, byte b) {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        var pen = new Pen(brush, 0.5);
        pen.Freeze();
        return pen;
    }

    static readonly Pen LightRulePen = MakeRulePen(0xAD, 0xB8, 0xC6);
    static readonly Pen DarkRulePen = MakeRulePen(0x70, 0x7C, 0x8E);

    [ThreadStatic] static string cachedFamilyName;
    [ThreadStatic] static FontFamily cachedFontFamily;
    [ThreadStatic] static Typeface cachedNormalFace;

    static void ResolveFace(string family, out Typeface normalFace) {
        string name = string.IsNullOrEmpty(family) ? "Malgun Gothic" : family;
        if (cachedNormalFace != null && string.Equals(cachedFamilyName, name, StringComparison.Ordinal)) {
            normalFace = cachedNormalFace;
            return;
        }
        cachedFontFamily = new FontFamily(name);
        cachedNormalFace = new Typeface(cachedFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        cachedFamilyName = name;
        normalFace = cachedNormalFace;
    }

    sealed class CellMeasure {
        internal HtmlTableCell Cell;
        internal string Text;
        internal FormattedText Formatted;
        internal int[] CodeStarts, CodeLengths;
        internal double MinWidth, NatWidth, ReqHeight;
    }

    static FormattedText MakeText(HtmlTableRun[] runs, Typeface normalFace, FontFamily codeFamily, double fontSize, Brush foreground, double dip, bool isTh, out string plainText, out int[] codeStarts, out int[] codeLengths) {
        var sb = new StringBuilder();
        var starts = new List<int>();
        var lengths = new List<int>();
        if (runs != null) {
            for (int i = 0; i < runs.Length; i++) {
                HtmlTableRun r = runs[i];
                if (r.Break) { sb.Append('\n'); continue; }
                if (string.IsNullOrEmpty(r.Text)) continue;
                int s = sb.Length;
                sb.Append(r.Text);
                if (r.Code) { starts.Add(s); lengths.Add(r.Text.Length); }
            }
        }
        plainText = sb.ToString();
        codeStarts = starts.Count > 0 ? starts.ToArray() : null;
        codeLengths = lengths.Count > 0 ? lengths.ToArray() : null;
        var ft = new FormattedText(plainText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            normalFace, fontSize, foreground, (NumberSubstitution)null, TextFormattingMode.Display, dip);
        if (isTh && plainText.Length > 0) ft.SetFontWeight(FontWeights.Bold, 0, plainText.Length);
        if (runs != null && plainText.Length > 0) {
            int offset = 0;
            for (int i = 0; i < runs.Length; i++) {
                HtmlTableRun r = runs[i];
                if (r.Break) { offset += 1; continue; }
                if (string.IsNullOrEmpty(r.Text)) continue;
                int len = r.Text.Length;
                if (r.Bold) ft.SetFontWeight(FontWeights.Bold, offset, len);
                if (r.Italic) ft.SetFontStyle(FontStyles.Italic, offset, len);
                if (r.Code) ft.SetFontFamily(codeFamily, offset, len);
                if (r.Strike || r.Underline) {
                    var decorations = new TextDecorationCollection();
                    if (r.Strike) decorations.Add(TextDecorations.Strikethrough[0]);
                    if (r.Underline) decorations.Add(TextDecorations.Underline[0]);
                    ft.SetTextDecorations(decorations, offset, len);
                }
                offset += len;
            }
        }
        return ft;
    }

    internal static HtmlTableLayout Build(HtmlTableModel model, double availableWidth, string family, double fontSize, MarkdownLivePreview.Palette colors, bool dark, double dip) {
        if (model == null || model.Rows == null || model.Rows.Length == 0 || model.ColumnCount <= 0) return null;
#if PROBES
        HtmlTableRender.DiagLayouts++;
#endif
        double avail = Math.Max(80, availableWidth);
        double em = Math.Max(6, fontSize);
        double padX = 10.5;
        double padY = 6.5;
        double topMargin = 4;
        double bottomMargin = 4;
        Typeface normalFace;
        ResolveFace(family, out normalFace);
        FontFamily codeFamily = MarkdownLivePreview.InlineCodeFamily;
        Brush fg = colors != null && colors.Foreground != null ? colors.Foreground : (dark ? Brushes.White : Brushes.Black);
        Brush headBg = colors != null ? colors.TableHead : null;
        Brush cellBg = colors != null ? colors.TableCell : null;
        Brush codeBg = colors != null ? colors.InlineCode : null;
        var emptySample = new FormattedText(" ", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            normalFace, em, fg, (NumberSubstitution)null, TextFormattingMode.Display, dip);
        double emptyLineHeight = Math.Max(em, emptySample.Height);

        int colCount = model.ColumnCount;
        int rowCount = model.Rows.Length;
        var measures = new List<CellMeasure>();
        var colMin = new double[colCount];
        var colNat = new double[colCount];

        for (int r = 0; r < rowCount; r++) {
            HtmlTableCell[] cells = model.Rows[r].Cells;
            for (int i = 0; i < cells.Length; i++) {
                HtmlTableCell cell = cells[i];
                string plain;
                int[] cStarts, cLengths;
                FormattedText ft = MakeText(cell.Runs, normalFace, codeFamily, em, fg, dip, cell.IsTh, out plain, out cStarts, out cLengths);
                double natW = Math.Max(padX * 2 + 8, Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + padX * 2);
                double minW = Math.Min(natW, Math.Max(Math.Ceiling(ft.MinWidth) + padX * 2, padX * 2 + em));
                var cm = new CellMeasure {
                    Cell = cell, Text = plain, Formatted = ft,
                    CodeStarts = cStarts, CodeLengths = cLengths,
                    MinWidth = minW, NatWidth = natW
                };
                measures.Add(cm);
                if (cell.ColSpan == 1) {
                    if (minW > colMin[cell.Col]) colMin[cell.Col] = minW;
                    if (natW > colNat[cell.Col]) colNat[cell.Col] = natW;
                }
            }
        }
        for (int i = 0; i < measures.Count; i++) {
            CellMeasure cm = measures[i];
            int span = cm.Cell.ColSpan;
            if (span <= 1) continue;
            double sumMin = 0, sumNat = 0;
            for (int k = 0; k < span; k++) {
                sumMin += colMin[cm.Cell.Col + k];
                sumNat += colNat[cm.Cell.Col + k];
            }
            if (cm.MinWidth > sumMin) {
                double add = (cm.MinWidth - sumMin) / span;
                for (int k = 0; k < span; k++) colMin[cm.Cell.Col + k] += add;
            }
            if (cm.NatWidth > sumNat) {
                double add = (cm.NatWidth - sumNat) / span;
                for (int k = 0; k < span; k++) colNat[cm.Cell.Col + k] += add;
            }
        }

        double totalMin = 0, totalNat = 0;
        for (int c = 0; c < colCount; c++) {
            if (colMin[c] < padX * 2 + 8) colMin[c] = padX * 2 + 8;
            if (colNat[c] < colMin[c]) colNat[c] = colMin[c];
            totalMin += colMin[c];
            totalNat += colNat[c];
        }

        var colW = new double[colCount];
        if (totalNat <= avail) {
            for (int c = 0; c < colCount; c++) colW[c] = Math.Ceiling(colNat[c]);
        } else if (totalMin <= avail) {
            double extra = avail - totalMin;
            double diff = totalNat - totalMin;
            for (int c = 0; c < colCount; c++) {
                colW[c] = Math.Floor(colMin[c] + (diff > 0 ? extra * (colNat[c] - colMin[c]) / diff : 0));
            }
        } else {
            for (int c = 0; c < colCount; c++) {
                colW[c] = Math.Max(12, Math.Floor(avail * (totalMin > 0 ? colMin[c] / totalMin : 1.0 / colCount)));
            }
        }

        var colX = new double[colCount + 1];
        for (int c = 0; c < colCount; c++) colX[c + 1] = colX[c] + colW[c];
        double tableWidth = colX[colCount];

        var rowH = new double[rowCount];
        for (int r = 0; r < rowCount; r++) rowH[r] = emptyLineHeight + padY * 2;

        for (int i = 0; i < measures.Count; i++) {
            CellMeasure cm = measures[i];
            HtmlTableCell cell = cm.Cell;
            double boxW = colX[cell.Col + cell.ColSpan] - colX[cell.Col];
            double cellPadX = Math.Min(padX, Math.Max(0, (boxW - 4) / 2));
            double contentMax = Math.Max(4, boxW - cellPadX * 2);
            cm.Formatted.MaxTextWidth = contentMax;
            cm.Formatted.Trimming = TextTrimming.None;
            TextAlignment ta = TextAlignment.Left;
            if (cell.Align == HtmlTableAlign.Center || (cell.Align == HtmlTableAlign.None && cell.IsTh)) ta = TextAlignment.Center;
            else if (cell.Align == HtmlTableAlign.Right) ta = TextAlignment.Right;
            cm.Formatted.TextAlignment = ta;
            double contentH = cm.Text.Length == 0 ? emptyLineHeight : Math.Max(emptyLineHeight, cm.Formatted.Height);
            cm.ReqHeight = Math.Ceiling(contentH + padY * 2);
            if (cell.RowSpan == 1 && cm.ReqHeight > rowH[cell.Row]) rowH[cell.Row] = cm.ReqHeight;
        }
        for (int i = 0; i < measures.Count; i++) {
            CellMeasure cm = measures[i];
            int rSpan = cm.Cell.RowSpan;
            if (rSpan <= 1) continue;
            double sumH = 0;
            for (int k = 0; k < rSpan; k++) sumH += rowH[cm.Cell.Row + k];
            if (cm.ReqHeight > sumH) {
                double add = (cm.ReqHeight - sumH) / rSpan;
                for (int k = 0; k < rSpan; k++) rowH[cm.Cell.Row + k] += add;
            }
        }

        FormattedText captionFt = null;
        double captionHeight = 0;
        double totalWidth = tableWidth;
        if (model.Caption != null && model.Caption.Length > 0) {
            string capPlain;
            int[] capStarts, capLengths;
            captionFt = MakeText(model.Caption, normalFace, codeFamily, em, fg, dip, false, out capPlain, out capStarts, out capLengths);
            if (capPlain.Length > 0) {
                double capMax = Math.Max(tableWidth, Math.Min(avail, Math.Max(tableWidth, Math.Ceiling(captionFt.WidthIncludingTrailingWhitespace))));
                captionFt.MaxTextWidth = Math.Max(40, capMax);
                captionFt.TextAlignment = TextAlignment.Center;
                captionHeight = Math.Ceiling(captionFt.Height) + 4;
                if (captionFt.MaxTextWidth > totalWidth) totalWidth = captionFt.MaxTextWidth;
            } else {
                captionFt = null;
            }
        }

        double tableTop = topMargin + captionHeight;
        var rowY = new double[rowCount + 1];
        rowY[0] = tableTop;
        for (int r = 0; r < rowCount; r++) rowY[r + 1] = rowY[r] + Math.Ceiling(rowH[r]);
        double tableHeight = rowY[rowCount] - tableTop;

        Pen rulePen = dark ? DarkRulePen : LightRulePen;
        double tableLeft = Math.Max(0, Math.Floor((totalWidth - tableWidth) / 2));

        var group = new DrawingGroup();
        using (DrawingContext dc = group.Open()) {
            if (captionFt != null) {
                dc.DrawText(captionFt, new Point(0, topMargin));
            }
            for (int i = 0; i < measures.Count; i++) {
                CellMeasure cm = measures[i];
                HtmlTableCell cell = cm.Cell;
                double x = tableLeft + colX[cell.Col];
                double y = rowY[cell.Row];
                double w = colX[cell.Col + cell.ColSpan] - colX[cell.Col];
                double h = rowY[cell.Row + cell.RowSpan] - y;
                var rect = new Rect(x, y, w, h);
                Brush bg = cell.IsHeader ? headBg : cellBg;
                if (bg != null) dc.DrawRectangle(bg, null, rect);
                if (cm.Text.Length > 0) {
                    double cellPadX = Math.Min(padX, Math.Max(0, (w - 4) / 2));
                    var textOrigin = new Point(x + cellPadX, y + padY);
                    dc.PushClip(new RectangleGeometry(rect));
                    if (cm.CodeStarts != null && codeBg != null) {
                        for (int k = 0; k < cm.CodeStarts.Length; k++) {
                            Geometry hi = cm.Formatted.BuildHighlightGeometry(textOrigin, cm.CodeStarts[k], cm.CodeLengths[k]);
                            if (hi != null) dc.DrawGeometry(codeBg, null, hi);
                        }
                    }
                    dc.DrawText(cm.Formatted, textOrigin);
                    dc.Pop();
                }
                dc.DrawRectangle(null, rulePen, rect);
            }
            dc.DrawRectangle(null, rulePen, new Rect(tableLeft, tableTop, tableWidth, tableHeight));
        }
        group.Freeze();
        return new HtmlTableLayout {
            Drawing = group,
            Width = totalWidth,
            Height = topMargin + captionHeight + tableHeight + bottomMargin
        };
    }
}

static class HtmlTableRender {
    internal const int BlockLines = HtmlTableModel.BlockLines;
    internal const int SourceLimit = HtmlTableModel.SourceLimit;
    internal const int DebounceMilliseconds = 300;
#if PROBES
    internal static long DiagInvalidateWalks;
    internal static long DiagParses, DiagLayouts, DiagScans, DiagLayoutScans, DiagCaretChecks;
    internal static bool CaretAnchorOff;
    internal static long DiagVisibleMapBuilds;
#endif
    internal static bool Seen;
#if PROBES
    internal static Point? ProbeMousePoint;
#endif

    internal static bool IsTableOpener(string text) {
        return HtmlTableModel.IsTableOpener(text);
    }
}

internal sealed class HtmlTableElement : VisualLineElement {
    readonly DocumentLine opener;
    readonly Func<DocumentLine, double, HtmlTableLayout> getLayout;
    readonly Func<double> available;
    internal HtmlTableLayout Layout;

    internal HtmlTableElement(int documentLength, DocumentLine opener, Func<DocumentLine, double, HtmlTableLayout> getLayout, Func<double> available)
        : base(1, documentLength) {
        this.opener = opener;
        this.getLayout = getLayout;
        this.available = available;
    }

    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
        return new HtmlTableObjectRun(this, TextRunProperties, opener, getLayout, available);
    }
}

internal sealed class HtmlTableObjectRun : TextEmbeddedObject {
    readonly HtmlTableElement owner;
    readonly TextRunProperties properties;
    readonly DocumentLine opener;
    readonly Func<DocumentLine, double, HtmlTableLayout> getLayout;
    readonly Func<double> available;
    HtmlTableLayout layout;

    internal HtmlTableObjectRun(HtmlTableElement owner, TextRunProperties properties, DocumentLine opener, Func<DocumentLine, double, HtmlTableLayout> getLayout, Func<double> available) {
        this.owner = owner;
        this.properties = properties;
        this.opener = opener;
        this.getLayout = getLayout;
        this.available = available;
    }

    public override int Length { get { return 1; } }
    public override TextRunProperties Properties { get { return properties; } }
    public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
    public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakDesired; } }
    public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakDesired; } }
    public override bool HasFixedSize { get { return false; } }

    public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
        double view = MathRun.FiniteNonNegative(available == null ? 0 : available());
        double room = view > 0
            ? MathRun.AvailableRoom(remainingParagraphWidth, view)
            : remainingParagraphWidth > 2 && !double.IsInfinity(remainingParagraphWidth) ? remainingParagraphWidth - 2 : 0;
        if (room <= 0) room = 600;
        layout = getLayout == null ? null : getLayout(opener, room);
        owner.Layout = layout;
        if (layout == null) return new TextEmbeddedObjectMetrics(0, 0, 0);
        return new TextEmbeddedObjectMetrics(layout.Width, layout.Height, layout.Height);
    }

    public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
        if (layout == null) return Rect.Empty;
        return new Rect(0, -layout.Height, layout.Width, layout.Height);
    }

    public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) {
        if (layout == null || layout.Drawing == null) return;
        drawingContext.PushTransform(new TranslateTransform(origin.X, origin.Y - layout.Height));
        drawingContext.DrawDrawing(layout.Drawing);
        drawingContext.Pop();
    }
}

internal sealed class HtmlTableVisibleMap {
    internal DocumentLine Opener, Closer;
    internal int OpenerOffset, CloserEndOffset;
    internal string Source;
    internal HtmlTableModel Model;
    internal string Text;
    internal int[] SourceStarts;
    internal int[] SourceEnds;
    internal int[] MinCoverEnds;
    internal bool[] Protected;
    internal int[] UnitIds;
    internal int[] UnitRows;
    internal int[] UnitCells;
    internal int[] UnitTokenStarts;
    internal string[] UnitTexts;
    internal bool OutOfOrder;
    internal int[] SourceOrder;
    internal int CaptionSourceStart = -1, CaptionSourceEnd = -1, CaptionTokenCount, VisibleBase, CaptionImplicitRowSep = -1;
}

internal static partial class MarkdownLivePreview {
    internal sealed partial class Session {
        sealed class RenderSuffix {
            internal TextAnchor From;
            internal long Revision;
            internal bool Pending(DocumentLine opener, long checkedRevision) {
                return From != null && checkedRevision != Revision && opener != null && !opener.IsDeleted && opener.LineNumber >= From.Line;
            }
            internal void Invalidate(Session session, int first) {
                Revision++;
                if (From == null || first < From.Line)
                    From = session.FoldAnchor(session.Document.GetLineByNumber(first).Offset, AnchorMovementType.BeforeInsertion);
            }
        }
        void ValidateRenderSuffix<T>(RenderSuffix suffix, List<T> order, int start, Func<T, DocumentLine> openerOf,
            Func<T, bool> pending, Func<LineInfo, bool> recognizes, Action<T> discard) {
            int at = start, kept = start;
            TextAnchor remaining = null;
            bool warmed = false;
            for (; at < order.Count; at++) {
                T block = order[at];
                DocumentLine opener = openerOf(block);
                if (opener == null || opener.IsDeleted) { discard(block); continue; }
                if (pending(block)) {
                    int n = opener.LineNumber;
                    if (!blocks.HasResolvedBefore(n + 1)) {
                        if (!warmed) {
                            blocks.TryEnsure(Math.Min(Document.LineCount, n + KeystrokeBlockScanLimit - 1), KeystrokeBlockScanLimit);
                            warmed = true;
                        }
                        if (!blocks.HasResolvedBefore(n + 1)) {
                            remaining = FoldAnchor(opener.Offset, AnchorMovementType.BeforeInsertion);
                            break;
                        }
                    }
                    bool cached = lines.Remove(opener);
                    LineInfo info = Info(opener);
                    if (!cached) lines.Remove(opener);
                    if (!info.StateKnown) {
                        remaining = FoldAnchor(opener.Offset, AnchorMovementType.BeforeInsertion);
                        break;
                    }
                    if (!recognizes(info)) {
                        discard(block);
                        if (cached) View.Redraw(opener.Offset, opener.Length);
                        continue;
                    }
                }
                if (kept != at) order[kept] = block;
                kept++;
            }
            if (kept < at) order.RemoveRange(kept, at - kept);
            suffix.From = remaining;
        }
        bool TryRenderState(int number, out BlockState state) {
            state = new BlockState();
            if (!blocks.TryEnsure(number, HtmlTableRender.BlockLines)) return false;
            state = blocks.After(number);
            return true;
        }
        bool RenderStructureChanged(int first, int last, bool known, BlockState before, bool longPlain) {
            BlockState after;
            if (!known || !TryRenderState(last, out after)) {
                if (!longPlain || first != last) return true;
                DocumentLine line = Document.GetLineByNumber(first);
                return line.Length <= ParseLimit || HtmlTableBoundaryMask(line) != 0;
            }
            return before.Fence != after.Fence || before.FenceLength != after.FenceLength || before.Math != after.Math ||
                before.HtmlTable != after.HtmlTable || before.HtmlDepth != after.HtmlDepth || before.HtmlKinds != after.HtmlKinds ||
                before.Table != after.Table || before.Quote != after.Quote || before.QuoteParagraph != after.QuoteParagraph ||
                before.ItemQuote != after.ItemQuote ||
                (before.List == null) != (after.List == null) || before.List != null && !before.List.Same(after.List);
        }
        sealed class HtmlTableBlock {
            internal DocumentLine Opener, Closer;
            internal long CheckedRevision;
            internal string Source;
            internal HtmlTableModel Model;
            internal HtmlTableLayout Layout;
            internal string LayoutSource, LayoutFamily;
            internal double LayoutWidth, LayoutSize, LayoutDip;
            internal bool LayoutDark;
            internal Color? LayoutTextColor;
            internal bool Dirty, Folded, Wait;
            internal CollapsedLineSection Section;
        }

        Dictionary<DocumentLine, HtmlTableBlock> htmlTables;
        readonly RenderSuffix htmlTableSuffix = new RenderSuffix();
        List<HtmlTableBlock> htmlTableOrder;
        HashSet<HtmlTableBlock> htmlTableWatch;
        List<HtmlTableBlock> htmlTableWorkList;
        HashSet<HtmlTableBlock> htmlTableCaretSeen;
        DispatcherTimer htmlTableTimer;
        List<HtmlTableBlock> htmlTableReleased;
        List<int> htmlTableFlips;
        DispatcherOperation htmlTableTopWork;
        DocumentLine htmlTableTopSeen;
        double htmlTableTopSeenOffset = double.NaN;
        int htmlTableAnchorLine;
        double htmlTableAnchorY;
        int htmlTableAnchorCaretLine;
        DispatcherOperation htmlTableAnchorWork;
        bool htmlTableEdited;
        bool htmlTableBoundaryEdit;
        List<int> htmlTableBeforeMasks;
        bool htmlTablePreStateKnown, htmlTableLongPlain;
        BlockState htmlTablePreState;
        bool htmlTableEditSeen;
        int htmlTableEditTick;
        DocumentLine htmlTableChangeOpener;
        bool htmlTableChangeKnown;
        bool htmlTableChangeTag;
        bool htmlTableChangeSigValid;
        int htmlTableChangeSig;

        internal int HtmlTableBlockCount { get { return htmlTables == null ? 0 : htmlTables.Count; } }
#if PROBES
        internal int HtmlTableFoldCount {
            get {
                int count = 0;
                if (htmlTables != null) {
                    foreach (HtmlTableBlock block in htmlTables.Values)
                        if (HtmlTableFoldInstalled(block)) count++;
                }
                return count;
            }
        }
        internal bool HtmlTableAnchorPending { get { return htmlTableAnchorWork != null; } }
        internal bool HtmlTableIsFrozen { get { return frozen; } }
#endif

        void HtmlTableUpdateWatch(HtmlTableBlock block) {
            if (htmlTableWatch == null || block == null) return;
            if (!HtmlTableAlive(block.Opener) || htmlTables == null || !htmlTables.ContainsKey(block.Opener)) {
                htmlTableWatch.Remove(block);
                return;
            }
            bool watch = block.Dirty ||
                (block.Closer != null && (!HtmlTableAlive(block.Closer) || (block.Model != null && !HtmlTableFoldInstalled(block))));
            if (watch) htmlTableWatch.Add(block);
            else htmlTableWatch.Remove(block);
        }

        void HtmlTableDropAt(int index) {
            HtmlTableBlock block = htmlTableOrder[index];
            HtmlTableDiscard(block);
            htmlTableOrder.RemoveAt(index);
        }

        int HtmlTableLowerBound(int minOpenerLine) {
            if (htmlTableOrder == null) return 0;
            int lo = 0, hi = htmlTableOrder.Count;
            while (lo < hi) {
                int mid = lo + ((hi - lo) >> 1);
                HtmlTableBlock b = htmlTableOrder[mid];
                if (!HtmlTableAlive(b.Opener)) {
                    HtmlTableDropAt(mid);
                    hi--;
                    continue;
                }
                if (b.Opener.LineNumber < minOpenerLine) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        int HtmlTableUpperBound(int maxOpenerLine) {
            if (htmlTableOrder == null || htmlTableOrder.Count == 0) return -1;
            int lo = 0, hi = htmlTableOrder.Count - 1, ans = -1;
            while (lo <= hi) {
                int mid = lo + ((hi - lo) >> 1);
                HtmlTableBlock b = htmlTableOrder[mid];
                if (!HtmlTableAlive(b.Opener)) {
                    HtmlTableDropAt(mid);
                    hi--;
                    continue;
                }
                if (b.Opener.LineNumber <= maxOpenerLine) {
                    ans = mid;
                    lo = mid + 1;
                } else {
                    hi = mid - 1;
                }
            }
            return ans;
        }

        void HtmlTableRegister(HtmlTableBlock block) {
            if (htmlTables == null) HtmlTableStart();
            block.CheckedRevision = htmlTableSuffix.Revision;
            htmlTables[block.Opener] = block;
            if (HtmlTableAlive(block.Opener)) {
                int at = HtmlTableLowerBound(block.Opener.LineNumber);
                if (at < htmlTableOrder.Count && Object.ReferenceEquals(htmlTableOrder[at], block)) return;
                htmlTableOrder.Insert(at, block);
            }
            HtmlTableUpdateWatch(block);
        }

        void HtmlTableCollectRange(int fromLine, int toLine, List<HtmlTableBlock> into) {
            into.Clear();
            if (htmlTableOrder == null || htmlTableOrder.Count == 0 || toLine < fromLine) return;
            int idx = HtmlTableUpperBound(toLine);
            for (int i = idx; i >= 0; i--) {
                HtmlTableBlock b = htmlTableOrder[i];
                if (!HtmlTableAlive(b.Opener)) { HtmlTableDropAt(i); continue; }
                int first = b.Opener.LineNumber;
                bool closerAlive = HtmlTableAlive(b.Closer);
                int last = closerAlive ? b.Closer.LineNumber : first + HtmlTableRender.BlockLines;
                if (last < first) last = first + HtmlTableRender.BlockLines;
                if (last >= fromLine) {
                    if (first <= toLine) into.Add(b);
                } else if (first < fromLine && closerAlive) {
                    break;
                }
                if (first < fromLine - HtmlTableRender.BlockLines) break;
            }
        }

        void HtmlTableForgetTop() {
            htmlTableTopSeen = null;
            htmlTableTopSeenOffset = double.NaN;
            if (htmlTables != null && htmlTables.Count > 0) {
                foreach (HtmlTableBlock block in htmlTables.Values) {
                    block.Folded = false;
                    HtmlTableUpdateWatch(block);
                }
                HtmlTableKick(true);
            }
        }

        bool HtmlTableTagLine(DocumentLine line, ref int sig) {
            if (line == null || line.Length == 0 || line.Length > HtmlTableRender.SourceLimit) return false;
            string text = line.Length <= ParseLimit ? ShortText(Document, line) : Document.GetText(line);
            sig = unchecked(sig * 31 + HtmlTableModel.TableCloseScanner.LineSignature(text));
            return line.Length >= 3 && (HtmlTableModel.IsTableOpener(text) || HtmlTableModel.ContainsTableClose(text));
        }

        void HtmlTablePrepareInvalidate(DocumentLine first, DocumentLine last) {
            htmlTableChangeOpener = null;
            htmlTableChangeKnown = false;
            htmlTableChangeTag = false;
            htmlTableChangeSigValid = false;
            htmlTableChangeSig = 0;
            if (!blocks.SawHtmlTableOpener && htmlTables == null) return;
            int prevNum = first.LineNumber - 1;
            if (prevNum >= 1 && blocks.HasResolvedBefore(prevNum + 1)) {
                htmlTableChangeKnown = true;
                BlockState prev = blocks.Before(first.LineNumber);
                if (prev.HtmlTable > 0 && prev.HtmlTableStart != null && HtmlTableAlive(prev.HtmlTableStart))
                    htmlTableChangeOpener = prev.HtmlTableStart;
            }
            if (htmlTableChangeOpener == null) {
                if (last.LineNumber - first.LineNumber > HtmlTableBoundaryLines) {
                    htmlTableChangeTag = true;
                } else {
                    int sig = 0;
                    for (DocumentLine line = first; line != null; line = line.NextLine) {
                        if (HtmlTableTagLine(line, ref sig)) { htmlTableChangeTag = true; break; }
                        if (Object.ReferenceEquals(line, last)) break;
                    }
                    if (!htmlTableChangeTag) { htmlTableChangeSigValid = true; htmlTableChangeSig = sig; }
                }
            }
        }

        internal HashSet<DocumentLine> HtmlTableInvalidate(DocumentLine edited, int lastNumber) {
            DocumentLine opener = htmlTableChangeOpener;
            bool known = htmlTableChangeKnown;
            bool tag = htmlTableChangeTag;
            bool sigValid = htmlTableChangeSigValid;
            int sigBefore = htmlTableChangeSig;
            htmlTableChangeOpener = null;
            htmlTableChangeKnown = false;
            htmlTableChangeTag = false;
            htmlTableChangeSigValid = false;
            htmlTableChangeSig = 0;
            if (edited == null || (!blocks.SawHtmlTableOpener && htmlTables == null)) return null;
            if (opener != null && !HtmlTableAlive(opener)) opener = null;
            if (opener == null) {
                if (!tag) tag = IsHtmlTableTagRange(Document, edited.LineNumber, lastNumber, HtmlTableBoundaryLines);
                if (!tag && sigValid && HtmlTableRangeSignature(Document, edited.LineNumber, lastNumber) != sigBefore) tag = true;
                if (known && !tag) return null;
                if (!tag && htmlTables != null) {
                    int num = edited.LineNumber;
                    if (htmlTableWorkList == null) htmlTableWorkList = new List<HtmlTableBlock>();
                    HtmlTableCollectRange(num, num, htmlTableWorkList);
                    for (int i = 0; i < htmlTableWorkList.Count; i++) {
                        HtmlTableBlock block = htmlTableWorkList[i];
                        int first, last;
                        if (HtmlTableRange(block, out first, out last) && num > first && num <= last) {
                            opener = block.Opener;
                            break;
                        }
                    }
                }
                if (opener == null && tag) opener = FindHtmlTableOpenerAbove(Document, edited, lastNumber, blocks, null);
            }
            if (opener == null) return null;
            blocks.Invalidate(opener.LineNumber);
            var dirty = new HashSet<DocumentLine>();
            for (DocumentLine cur = opener; cur != null && cur.LineNumber < edited.LineNumber; cur = cur.NextLine) {
                dirty.Add(cur);
                lines.Remove(cur);
            }
            return dirty;
        }

        internal bool HtmlTableNoMerge(DocumentLine line, LineInfo info) {
            if (line == null || info == null) return false;
            if (info.HtmlTable || info.Before.HtmlTable > 0) return true;
            if (line.Length >= 8 && line.Length <= ParseLimit && HtmlTableModel.ContainsTableClose(ShortText(Document, line))) return true;
            if (htmlTables != null) {
                int num = line.LineNumber;
                if (htmlTableWorkList == null) htmlTableWorkList = new List<HtmlTableBlock>();
                HtmlTableCollectRange(num, num, htmlTableWorkList);
                for (int i = 0; i < htmlTableWorkList.Count; i++) {
                    int first, last;
                    if (HtmlTablePending(htmlTableWorkList[i]) || !HtmlTableRange(htmlTableWorkList[i], out first, out last)) continue;
                    if (num >= first && num <= last) return true;
                }
            }
            return false;
        }

        void HtmlTableEditing() { htmlTableEditSeen = true; htmlTableEditTick = Environment.TickCount; }
        bool HtmlTableEditRecent() {
            return htmlTableEditSeen && unchecked(Environment.TickCount - htmlTableEditTick) < HtmlTableRender.DebounceMilliseconds;
        }

        void HtmlTableStart() {
            htmlTables = new Dictionary<DocumentLine, HtmlTableBlock>();
            htmlTableOrder = new List<HtmlTableBlock>();
            htmlTableWatch = new HashSet<HtmlTableBlock>();
            htmlTableWorkList = new List<HtmlTableBlock>();
            htmlTableCaretSeen = new HashSet<HtmlTableBlock>();
            htmlTableTimer = new DispatcherTimer(DispatcherPriority.Background, View.Dispatcher);
            htmlTableTimer.Interval = TimeSpan.FromMilliseconds(HtmlTableRender.DebounceMilliseconds);
            htmlTableTimer.Tick += HtmlTableTick;
        }

        void HtmlTableDispose() {
            htmlTableSuffix.From = null;
            if (htmlTableTimer != null) { htmlTableTimer.Stop(); htmlTableTimer.Tick -= HtmlTableTick; htmlTableTimer = null; }
            if (htmlTableTopWork != null) { htmlTableTopWork.Abort(); htmlTableTopWork = null; }
            HtmlTableAnchorCancel();
            htmlTables = null;
            htmlTableOrder = null;
            htmlTableWatch = null;
            htmlTableWorkList = null;
            htmlTableCaretSeen = null;
            htmlTableReleased = null;
            htmlTableFlips = null;
            htmlTableBeforeMasks = null;
            htmlTableChangeOpener = null;
            htmlTableChangeKnown = false;
            htmlTableChangeTag = false;
            htmlTableChangeSigValid = false;
            htmlTableChangeSig = 0;
        }

        void HtmlTableRebuilt() {
            htmlTableSuffix.From = null;
            if (htmlTableTimer != null) htmlTableTimer.Stop();
            HtmlTableAnchorCancel();
            if (htmlTables != null) htmlTables.Clear();
            if (htmlTableOrder != null) htmlTableOrder.Clear();
            if (htmlTableWatch != null) htmlTableWatch.Clear();
            if (htmlTableWorkList != null) htmlTableWorkList.Clear();
            if (htmlTableCaretSeen != null) htmlTableCaretSeen.Clear();
            if (htmlTableReleased != null) htmlTableReleased.Clear();
            if (htmlTableFlips != null) htmlTableFlips.Clear();
            htmlTableTopSeen = null;
            htmlTableTopSeenOffset = double.NaN;
            htmlTableEdited = false;
            htmlTableBoundaryEdit = false;
            htmlTablePreStateKnown = false;
            if (htmlTableBeforeMasks != null) htmlTableBeforeMasks.Clear();
            htmlTableChangeOpener = null;
            htmlTableChangeKnown = false;
            htmlTableChangeTag = false;
            htmlTableChangeSigValid = false;
            htmlTableChangeSig = 0;
        }

        void HtmlTableKick(bool restart) {
            if (disposed || htmlTableTimer == null) return;
            if (restart) htmlTableTimer.Stop();
            if (!htmlTableTimer.IsEnabled) htmlTableTimer.Start();
        }

        bool HtmlTableAlive(DocumentLine line) {
            return line != null && Object.ReferenceEquals(CurrentDocumentLine(line), line);
        }

        bool HtmlTableRange(HtmlTableBlock block, out int first, out int last) {
            first = last = 0;
            if (!HtmlTableAlive(block.Opener) || !HtmlTableAlive(block.Closer)) return false;
            first = block.Opener.LineNumber;
            last = block.Closer.LineNumber;
            return last >= first;
        }

        bool HtmlTablePending(HtmlTableBlock block) {
            return htmlTableSuffix.Pending(block.Opener, block.CheckedRevision);
        }

        bool HtmlTableFoldInstalled(HtmlTableBlock block) {
            if (block == null || !block.Folded || HtmlTablePending(block)) return false;
            if (block.Closer == block.Opener) return true;
            return OwnsFoldSection(block.Opener, block.Section);
        }

        bool HtmlTableActive(int first, int last) {
            if (Options.ReadOnly || Editor.IsReadOnly) return false;
            if (!BlockActive(first, last, caretLine, selectionStart, selectionEnd)) return false;
            if (last > first && caretLine == last && last == Document.LineCount &&
                Editor.TextArea.Selection.IsEmpty && Editor.TextArea.Caret.Offset == Document.TextLength)
                return false;
            return true;
        }

        bool FindHtmlTableCloser(DocumentLine opener, out DocumentLine closer) {
            closer = null;
            if (!HtmlTableAlive(opener) || !blocks.TryEnsure(opener.LineNumber, HtmlTableRender.BlockLines) || !Info(opener).HtmlTable) return false;
            int count = 0;
            int totalChars = 0;
            var scanner = new HtmlTableModel.TableCloseScanner(true);
            for (DocumentLine cur = opener; cur != null && count < HtmlTableRender.BlockLines; cur = cur.NextLine) {
                count++;
                totalChars += cur.Length + 1;
                if (totalChars > HtmlTableRender.SourceLimit + 2) break;
                string lineText = Document.GetText(cur);
                int scanState = scanner.ScanLine(lineText);
                if (scanState > 0) { closer = cur; return true; }
                if (scanState < 0) break;
            }
            return false;
        }

        HtmlTableModel ParseHtmlTableRange(DocumentLine opener, bool countDiag, out DocumentLine closer, out string text) {
            text = null;
            if (!FindHtmlTableCloser(opener, out closer)) return null;
            int start = opener.Offset;
            int length = closer.EndOffset - start;
            if (length <= 0 || length > HtmlTableRender.SourceLimit) return null;
            text = Document.GetText(start, length);
            if (text.IndexOf('\r') >= 0) text = text.Replace("\r\n", "\n").Replace('\r', '\n');
#if PROBES
            if (countDiag) HtmlTableRender.DiagParses++;
#endif
            return HtmlTableModel.Parse(text);
        }

        bool HtmlTableResolveValidSpan(DocumentLine opener, out DocumentLine closer) {
            closer = null;
            if (!HtmlTableAlive(opener)) return false;
            if (htmlTables != null) {
                HtmlTableBlock block;
                if (htmlTables.TryGetValue(opener, out block) && !block.Dirty && !HtmlTablePending(block)) {
                    if (block.Model == null || !HtmlTableAlive(block.Closer)) return false;
                    closer = block.Closer;
                    return true;
                }
            }
            string text;
            if (ParseHtmlTableRange(opener, false, out closer, out text) == null) {
                closer = null;
                return false;
            }
            return HtmlTableAlive(closer);
        }

        internal bool HtmlTableIsValidBlock(DocumentLine opener) {
            DocumentLine closer;
            return HtmlTableResolveValidSpan(opener, out closer);
        }

        internal bool HtmlTableTryBuildVisibleMap(DocumentLine opener, out HtmlTableVisibleMap map) {
            map = null;
            if (!HtmlTableAlive(opener)) return false;
            DocumentLine closer = null;
            if (htmlTables != null) {
                HtmlTableBlock block;
                if (htmlTables.TryGetValue(opener, out block) && !block.Dirty && !HtmlTablePending(block)) {
                    if (block.Model == null || !HtmlTableAlive(block.Closer)) return false;
                    closer = block.Closer;
                }
            }
            if (closer == null && (!FindHtmlTableCloser(opener, out closer) || !HtmlTableAlive(closer))) return false;
            int startOffset = opener.Offset;
            int length = closer.EndOffset - startOffset;
            if (length <= 0 || length > HtmlTableRender.SourceLimit) return false;
            string src = Document.GetText(startOffset, length);
            HtmlTableVisibleMap built;
            if (!HtmlTableModel.ParseVisible(src, startOffset, out built)) return false;
#if PROBES
            HtmlTableRender.DiagVisibleMapBuilds++;
#endif
            built.Opener = opener;
            built.Closer = closer;
            map = built;
            return true;
        }

        void HtmlTableScan(HtmlTableBlock block) {
#if PROBES
            HtmlTableRender.DiagScans++;
#endif
            block.Dirty = false;
            block.Wait = false;
            block.Closer = null;
            block.Source = null;
            block.Model = null;
            DocumentLine closer;
            string text;
            HtmlTableModel model = ParseHtmlTableRange(block.Opener, true, out closer, out text);
            if (closer != null) block.Closer = closer;
            if (model == null) { block.Layout = null; HtmlTableUpdateWatch(block); return; }
            block.Source = text;
            block.Model = model;
            if (!string.Equals(block.LayoutSource, text, StringComparison.Ordinal)) block.Layout = null;
            HtmlTableUpdateWatch(block);
        }

        bool HtmlTableDecide(HtmlTableBlock block, LineInfo openerInfo = null) {
            if (block.Dirty || HtmlTablePending(block)) return false;
            int first, last;
            if (!HtmlTableRange(block, out first, out last)) return false;
            if (block.Model == null) return false;
            if (!(openerInfo ?? Info(block.Opener)).HtmlTable) return false;
            return !HtmlTableActive(first, last);
        }

        void HtmlTableFold(HtmlTableBlock block, bool show) {
            HtmlTableFoldCore(block, show);
            HtmlTableUpdateWatch(block);
        }

        void HtmlTableFoldCore(HtmlTableBlock block, bool show) {
            DocumentLine opener = block.Opener;
            if (show && HtmlTablePending(block)) show = false;
            if (show && block.Folded && block.Section == null && block.Closer == opener && !mathSections.ContainsKey(opener)) return;
            if (show && block.Closer != null && block.Closer != opener && OwnsFoldSection(opener, block.Section) &&
                block.Section.Start == opener.NextLine && block.Section.End == block.Closer) {
                block.Folded = true;
                return;
            }
            ReleaseOwnedFoldSection(opener, block.Section);
            block.Section = null;
            block.Folded = false;
            if (!show || block.Closer == null) return;
            if (block.Closer != opener) {
                if (opener.NextLine == null) return;
                ReleaseRenderedFoldBelow(opener);
                FoldRenderedBlock(opener, block.Closer);
                CollapsedLineSection installed;
                mathSections.TryGetValue(opener, out installed);
                block.Section = installed;
            } else {
                ReleaseRenderedFoldBelow(opener);
            }
            block.Folded = true;
        }

        void HtmlTableOnFoldReleased(DocumentLine opener) {
            HtmlTableBlock block;
            if (htmlTables == null || opener == null || !htmlTables.TryGetValue(opener, out block) || !block.Folded || block.Closer == opener) return;
            block.Section = null;
            block.Folded = false;
            if (htmlTableWatch == null) htmlTableWatch = new HashSet<HtmlTableBlock>();
            htmlTableWatch.Add(block);
            if (htmlTableReleased == null) htmlTableReleased = new List<HtmlTableBlock>();
            htmlTableReleased.Add(block);
            htmlTableEdited = true;
        }

        void HtmlTableUnfold(HtmlTableBlock block) {
            ReleaseOwnedFoldSection(block.Opener, block.Section);
            block.Section = null;
            block.Folded = false;
            HtmlTableUpdateWatch(block);
        }

        void HtmlTableDiscard(HtmlTableBlock block) {
            HtmlTableUnfold(block);
            if (htmlTables != null) htmlTables.Remove(block.Opener);
            if (htmlTableWatch != null) htmlTableWatch.Remove(block);
        }

        void HtmlTableDrop(HtmlTableBlock block) {
            HtmlTableDiscard(block);
            if (htmlTableOrder != null) htmlTableOrder.Remove(block);
        }

        internal void PrepareHtmlTable(DocumentLine line, LineInfo info) {
            HtmlTableBlock block = null;
            if (htmlTables != null) htmlTables.TryGetValue(line, out block);
            if ((!info.HtmlTable && block == null) || IsDetailsCollapsedLine(line)) return;
            if (block != null && HtmlTablePending(block)) { HtmlTableDefer(block); return; }
            if (!info.HtmlTable) {
                HtmlTableUnfold(block);
                bool fresh = !block.Dirty;
                block.Dirty = true;
                block.Wait = true;
                HtmlTableUpdateWatch(block);
                HtmlTableKick(fresh);
                return;
            }
            if (disposed) return;
            if (block == null) {
                block = new HtmlTableBlock { Opener = line };
                HtmlTableRegister(block);
                if (HtmlTableEditRecent()) { block.Dirty = true; block.Wait = true; HtmlTableUpdateWatch(block); HtmlTableKick(true); }
                else {
#if PROBES
                    HtmlTableRender.DiagLayoutScans++;
#endif
                    HtmlTableScan(block);
                }
            } else if (block.Dirty) {
                HtmlTableKick(false);
            } else if (block.Closer != null && !HtmlTableAlive(block.Closer)) {
                block.Dirty = true;
                block.Wait = true;
                HtmlTableUpdateWatch(block);
                HtmlTableKick(true);
            }
            HtmlTableFold(block, HtmlTableDecide(block));
        }

        internal bool HtmlTableCanShow(DocumentLine opener) {
            if (disposed || opener == null || Options.Busy) return false;
            HtmlTableBlock block;
            if (htmlTables == null || !htmlTables.TryGetValue(opener, out block)) return !HtmlTableEditRecent();
            return HtmlTableDecide(block);
        }

        internal HtmlTableElement HtmlTableCreateElement(DocumentLine opener) {
            if (htmlTables == null || opener == null) return null;
            HtmlTableBlock block;
            if (!htmlTables.TryGetValue(opener, out block)) return null;
            if (block.Dirty || block.Model == null || !HtmlTableFoldInstalled(block)) return null;
            return new HtmlTableElement(opener.Length, opener, HtmlTableLayoutFor, MathAvailable);
        }

        HtmlTableLayout HtmlTableLayoutFor(DocumentLine opener, double availableWidth) {
            if (htmlTables == null || opener == null) return null;
            availableWidth = Math.Max(80, availableWidth);
            HtmlTableBlock block;
            if (!htmlTables.TryGetValue(opener, out block) || block.Model == null || HtmlTablePending(block)) return null;
            double dip = PixelsPerDip();
            if (block.Layout != null &&
                string.Equals(block.LayoutSource, block.Source, StringComparison.Ordinal) &&
                Math.Abs(block.LayoutWidth - availableWidth) < 0.5 &&
                string.Equals(block.LayoutFamily, Options.Family, StringComparison.Ordinal) &&
                block.LayoutSize == Options.FontSize &&
                block.LayoutDark == Options.Dark &&
                block.LayoutTextColor == Options.TextColor &&
                Math.Abs(block.LayoutDip - dip) < 0.001) {
                return block.Layout;
            }
            HtmlTableLayout built = HtmlTableLayout.Build(block.Model, availableWidth, Options.Family, Options.FontSize, Colors, Options.Dark, dip);
            if (built == null) return null;
            block.Layout = built;
            block.LayoutSource = block.Source;
            block.LayoutWidth = availableWidth;
            block.LayoutFamily = Options.Family;
            block.LayoutSize = Options.FontSize;
            block.LayoutDark = Options.Dark;
            block.LayoutTextColor = Options.TextColor;
            block.LayoutDip = dip;
            return built;
        }

        static bool LooksLikeHtmlTableInner(TextDocument doc, DocumentLine line) {
            int len = line.Length;
            if (len < 4 || len > HtmlTableRender.SourceLimit) return false;
            int offset = line.Offset;
            int p = 0;
            while (p < len && p < 16) {
                char c = doc.GetCharAt(offset + p);
                if (c != ' ' && c != '\t') break;
                p++;
            }
            if (p + 3 >= len || doc.GetCharAt(offset + p) != '<') return false;
            int tagStart = p + 1;
            if (doc.GetCharAt(offset + tagStart) == '/') tagStart++;
            if (tagStart + 2 > len) return false;
            char a = char.ToLowerInvariant(doc.GetCharAt(offset + tagStart));
            char b = char.ToLowerInvariant(doc.GetCharAt(offset + tagStart + 1));
            if (a == 't' && (b == 'r' || b == 'd' || b == 'h')) {
                if (tagStart + 2 == len) return true;
                char after = doc.GetCharAt(offset + tagStart + 2);
                return after == '>' || after == ' ' || after == '\t';
            }
            string s = doc.GetText(offset + tagStart, Math.Min(8, len - tagStart)).ToLowerInvariant();
            return s.StartsWith("thead", StringComparison.Ordinal) || s.StartsWith("tbody", StringComparison.Ordinal) ||
                   s.StartsWith("tfoot", StringComparison.Ordinal) || s.StartsWith("table", StringComparison.Ordinal) ||
                   s.StartsWith("caption", StringComparison.Ordinal);
        }

        bool HtmlTableVisibleCandidate(out DocumentLine candidate) {
            candidate = null;
            int limit = Math.Min(View.VisualLines.Count, 10);
            for (int i = 0; i < limit; i++) {
                VisualLine line = View.VisualLines[i];
                if (line == null || line.IsDisposed) continue;
                DocumentLine docLine = CurrentDocumentLine(line.FirstDocumentLine);
                if (docLine == null) continue;
                LineInfo info = Info(docLine);
                if (info.Code) continue;
                if (info.Before.HtmlTable > 0 || LooksLikeHtmlTableInner(Document, docLine)) {
                    candidate = docLine;
                    return true;
                }
            }
            return false;
        }

        internal void HtmlTableSeeTop() {
            if (disposed || htmlTableTopWork != null) return;
            if (Document == null || Editor.Document != Document) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) return;
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) return;
            VisualLine first = View.VisualLines[0];
            if (first == null || first.IsDisposed) return;
            DocumentLine top = first.FirstDocumentLine;
            if (Object.ReferenceEquals(top, htmlTableTopSeen) && View.VerticalOffset == htmlTableTopSeenOffset) return;
            htmlTableTopSeen = top;
            htmlTableTopSeenOffset = View.VerticalOffset;
            DocumentLine candidate;
            if (!HtmlTableVisibleCandidate(out candidate)) return;
            htmlTableTopWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(HtmlTableSeeTopNow));
        }

        void HtmlTableSeeTopNow() {
            htmlTableTopWork = null;
            if (disposed || Editor.Document != Document) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) return;
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) return;
            DocumentLine top;
            if (!HtmlTableVisibleCandidate(out top)) return;
            DocumentLine cur = top;
            int walked = 0;
            var comments = new HtmlCommentAbove(Document, top.LineNumber - HtmlTableRender.BlockLines);
            while (cur != null && walked < HtmlTableRender.BlockLines) {
                LineInfo info = Info(cur);
                if (info.Code) return;
                if (info.HtmlTable) {
                    if (IsDetailsCollapsedLine(cur)) return;
                    HtmlTableBlock block;
                    if (htmlTables != null && htmlTables.TryGetValue(cur, out block)) {
                        if (HtmlTablePending(block)) { HtmlTableDefer(block); return; }
                        if (!block.Dirty && block.Closer != null && !HtmlTableAlive(block.Closer)) {
                            block.Dirty = true;
                            block.Wait = true;
                            HtmlTableUpdateWatch(block);
                            HtmlTableKick(true);
                            return;
                        }
                        if (block.Dirty || HtmlTableFoldInstalled(block) || !HtmlTableDecide(block)) return;
                    } else {
                        block = new HtmlTableBlock { Opener = cur };
                        HtmlTableRegister(block);
                        if (HtmlTableEditRecent()) {
                            block.Dirty = true;
                            block.Wait = true;
                            HtmlTableUpdateWatch(block);
                            HtmlTableKick(true);
                            return;
                        }
#if PROBES
                        HtmlTableRender.DiagLayoutScans++;
#endif
                        HtmlTableScan(block);
                        if (!HtmlTableDecide(block)) return;
                    }
                    var changed = new List<HtmlTableBlock>(1);
                    changed.Add(block);
                    var shows = new List<bool>(1);
                    shows.Add(true);
                    HtmlTableApply(changed, shows);
                    return;
                }
                if (walked > 0 && cur.Length >= 8 && cur.Length <= HtmlTableRender.SourceLimit) {
                    string curText = cur.Length <= ParseLimit ? ShortText(Document, cur) : Document.GetText(cur);
                    if (curText.IndexOf("</table", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        HtmlTableModel.ContainsTableClose(curText, comments.StartsInComment(cur)) &&
                        blocks.HasResolvedBefore(cur.LineNumber + 1) && blocks.After(cur.LineNumber).HtmlTable <= 0)
                        return;
                }
                cur = cur.PreviousLine;
                walked++;
            }
        }
        const int HtmlTableBoundaryLines = 16;

        int HtmlTableBoundaryMask(DocumentLine line) {
            if (line == null) return 0;
            int mask = 0;
            if (MermaidFenceStart(line)) mask |= 1;
            if (line.Length < 2) return mask;
            string text = line.Length > ParseLimit && line.Length <= HtmlTableRender.SourceLimit ? Document.GetText(line) : ShortText(Document, line);
            if (MathRender.IsDollarLine(text)) mask |= 4096;
            if (line.Length < 3) return mask;
            if (HtmlTableModel.IsTableOpener(text)) mask |= 2;
            if (HtmlTableModel.ContainsTableClose(text)) mask |= 4;
            if (text.IndexOf("<!--", StringComparison.Ordinal) >= 0) mask |= 8;
            if (text.IndexOf("-->", StringComparison.Ordinal) >= 0) mask |= 16;
            if (text.IndexOf("<table", StringComparison.OrdinalIgnoreCase) >= 0) mask |= 2048;
            int p = 0;
            while (p < text.Length && p < 4 && (text[p] == ' ' || text[p] == '\t')) p++;
            if (p + 4 <= text.Length && text[p] == '<') {
                if (string.Compare(text, p, "<pre", 0, 4, StringComparison.OrdinalIgnoreCase) == 0 ||
                    (p + 5 <= text.Length && string.Compare(text, p, "</pre", 0, 5, StringComparison.OrdinalIgnoreCase) == 0))
                    mask |= 32;
            }
            if ((mask & (2 | 4 | 8 | 16)) != 0 || text.IndexOf('<') >= 0) {
                bool inComment, inTag;
                char quote;
                int pending;
                HtmlTableModel.TableCloseScanner.InspectLineEnd(text, out inComment, out inTag, out quote, out pending);
                if (inComment) mask |= 64;
                if (inTag) mask |= 128;
                if (quote == '"') mask |= 256;
                else if (quote == '\'') mask |= 512;
                if (pending != 0) mask |= 1024;
            }
            return mask;
        }

        void HtmlTableDefer(HtmlTableBlock block) {
            block.CheckedRevision = htmlTableSuffix.Revision;
            if (!block.Dirty) block.Wait = true;
            block.Dirty = true;
            HtmlTableFold(block, false);
            HtmlTableKick(false);
        }

        void HtmlTableChangingMark(HtmlTableBlock block, bool deferred) {
            bool wasFolded = block.Folded;
            htmlTableEdited = true;
            if (deferred) HtmlTableDefer(block);
            else {
                block.Dirty = true;
                HtmlTableFold(block, false);
            }
            if (wasFolded) {
                if (htmlTableReleased == null) htmlTableReleased = new List<HtmlTableBlock>();
                htmlTableReleased.Add(block);
            }
        }

        void HtmlTableChanging(DocumentLine firstLine, DocumentLine lastLine) {
            int from = firstLine.LineNumber, to = lastLine.LineNumber;
            htmlTableBoundaryEdit = to - from > HtmlTableBoundaryLines;
            htmlTablePreStateKnown = !htmlTableBoundaryEdit && TryRenderState(to, out htmlTablePreState);
            if (htmlTableBeforeMasks == null) htmlTableBeforeMasks = new List<int>();
            htmlTableBeforeMasks.Clear();
            if (!htmlTableBoundaryEdit) {
                for (DocumentLine line = firstLine; line != null; line = line.NextLine) {
                    int mask = HtmlTableBoundaryMask(line);
                    if (mask != 0) htmlTableBeforeMasks.Add(mask);
                    if (Object.ReferenceEquals(line, lastLine)) break;
                }
            }
            htmlTableLongPlain = firstLine == lastLine && firstLine.Length > ParseLimit && htmlTableBeforeMasks.Count == 0;
            if (htmlTableOrder == null || htmlTableOrder.Count == 0) return;
            if (htmlTableWorkList == null) htmlTableWorkList = new List<HtmlTableBlock>();
            HtmlTableCollectRange(from, to, htmlTableWorkList);
            for (int i = 0; i < htmlTableWorkList.Count; i++) {
                HtmlTableBlock block = htmlTableWorkList[i];
                if (!HtmlTableAlive(block.Opener)) { HtmlTableDrop(block); htmlTableEdited = true; continue; }
                HtmlTableChangingMark(block, false);
            }
        }

        void HtmlTableChanged(int number, int lastNumber) {
            if (htmlTableWatch != null && htmlTableWatch.Count > 0) {
                List<HtmlTableBlock> dead = null;
                foreach (HtmlTableBlock block in htmlTableWatch) {
                    if (!HtmlTableAlive(block.Opener)) {
                        if (dead == null) dead = new List<HtmlTableBlock>();
                        dead.Add(block);
                    }
                }
                if (dead != null) {
                    for (int i = 0; i < dead.Count; i++) { HtmlTableDrop(dead[i]); htmlTableEdited = true; }
                }
            }
            if (htmlTableOrder != null && htmlTableOrder.Count > 0) {
                bool boundary = htmlTableBoundaryEdit || lastNumber - number > HtmlTableBoundaryLines;
                if (!boundary) {
                    int beforeCount = htmlTableBeforeMasks == null ? 0 : htmlTableBeforeMasks.Count;
                    int matched = 0;
                    for (int n = number; n <= lastNumber && !boundary; n++) {
                        int mask = HtmlTableBoundaryMask(Document.GetLineByNumber(n));
                        if (mask == 0) continue;
                        if (matched >= beforeCount || htmlTableBeforeMasks[matched] != mask) { boundary = true; break; }
                        matched++;
                    }
                    if (!boundary && matched != beforeCount) boundary = true;
                }
                if (!boundary) boundary = RenderStructureChanged(number, lastNumber, htmlTablePreStateKnown, htmlTablePreState, htmlTableLongPlain);
                if (boundary) {
                    htmlTableSuffix.Invalidate(this, number);
                    htmlTableEdited = true;
                    htmlTableTopSeen = null;
                    foreach (VisualLine row in visible) {
                        HtmlTableBlock block;
                        if (row.IsDisposed || !htmlTables.TryGetValue(row.FirstDocumentLine, out block) || !HtmlTablePending(block)) continue;
                        HtmlTableChangingMark(block, true);
                    }
                }
            }
            htmlTableBoundaryEdit = false;
            htmlTablePreStateKnown = false;
            if (htmlTableBeforeMasks != null) htmlTableBeforeMasks.Clear();
            if (htmlTableReleased != null && htmlTableReleased.Count > 0) {
                foreach (HtmlTableBlock block in htmlTableReleased)
                    if (HtmlTableAlive(block.Opener)) View.Redraw(block.Opener.Offset, block.Opener.Length);
                htmlTableReleased.Clear();
            }
            if (htmlTableEdited) { htmlTableEdited = false; HtmlTableKick(true); }
        }

        void HtmlTableTick(object sender, EventArgs e) {
            if (htmlTableTimer != null) htmlTableTimer.Stop();
            HtmlTableSync();
        }

        void HtmlTableSync() {
            if (disposed || htmlTableWatch == null || htmlTableWatch.Count == 0 && htmlTableSuffix.From == null) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy || Editor.Document != Document) { HtmlTableKick(true); return; }
            if (htmlTableSuffix.From != null) {
                ValidateRenderSuffix(htmlTableSuffix, htmlTableOrder, HtmlTableLowerBound(htmlTableSuffix.From.Line),
                    b => b.Opener, HtmlTablePending, info => info.HtmlTable, HtmlTableDiscard);
                if (htmlTableSuffix.From != null) HtmlTableKick(false);
            }
            if (htmlTableWorkList == null) htmlTableWorkList = new List<HtmlTableBlock>();
            htmlTableWorkList.Clear();
            foreach (HtmlTableBlock block in htmlTableWatch) htmlTableWorkList.Add(block);
            List<HtmlTableBlock> dead = null, changed = null;
            List<bool> shows = null;
            for (int i = 0; i < htmlTableWorkList.Count; i++) {
                HtmlTableBlock block = htmlTableWorkList[i];
                if (IsDetailsCollapsedLine(block.Opener)) continue;
                if (HtmlTablePending(block)) continue;
                if (HtmlTableAlive(block.Opener) && !blocks.TryEnsure(block.Opener.LineNumber, HtmlTableRender.BlockLines)) {
                    HtmlTableKick(false);
                    continue;
                }
                if (!HtmlTableAlive(block.Opener) || !Info(block.Opener).HtmlTable) {
                    if (dead == null) dead = new List<HtmlTableBlock>();
                    dead.Add(block);
                    continue;
                }
                int first, last;
                if (block.Dirty || (block.Closer != null && !HtmlTableRange(block, out first, out last))) HtmlTableScan(block);
                bool was = HtmlTableFoldInstalled(block);
                bool show = HtmlTableDecide(block);
                if (show == was) { HtmlTableUpdateWatch(block); continue; }
                if (changed == null) { changed = new List<HtmlTableBlock>(); shows = new List<bool>(); }
                changed.Add(block);
                shows.Add(show);
            }
            bool all = false;
            if (dead != null) {
                foreach (HtmlTableBlock block in dead) {
                    if (HtmlTableFoldInstalled(block)) all = true;
                    bool wasFolded = block.Folded;
                    HtmlTableDrop(block);
                    if (wasFolded && HtmlTableAlive(block.Opener)) View.Redraw(block.Opener.Offset, block.Opener.Length);
                }
            }
            if (changed != null) HtmlTableApply(changed, shows);
            if (all) View.Redraw();
        }

        bool HtmlTableLineVisible(int number) {
            if (visible == null) return false;
            for (int i = 0; i < visible.Length; i++) {
                VisualLine row = visible[i];
                if (row == null || row.IsDisposed || row.FirstDocumentLine.IsDeleted) continue;
                if (row.FirstDocumentLine.LineNumber == number) return true;
            }
            return false;
        }

        void HtmlTableApply(List<HtmlTableBlock> changed, List<bool> shows) {
            DocumentLine anchor = AnchorLine(caretLine);
            int anchorNumber = anchor == null || anchor.IsDeleted ? 0 : anchor.LineNumber;
            int postAnchor = anchorNumber;
            bool snapOpenerTop = false;
            for (int i = 0; i < changed.Count; i++) {
                if (!shows[i] || anchorNumber <= 0) continue;
                int first, last;
                if (!HtmlTableRange(changed[i], out first, out last) || anchorNumber <= first || anchorNumber > last) continue;
                int below = last < Document.LineCount ? last + 1 : 0;
                if (below > 0 && HtmlTableLineVisible(below)) {
                    anchorNumber = below;
                    postAnchor = below;
                } else {
                    postAnchor = first;
                    snapOpenerTop = true;
                }
                break;
            }
            bool above = snapOpenerTop;
            if (!above && anchorNumber > 0) {
                foreach (HtmlTableBlock block in changed)
                    if (block.Opener.LineNumber < anchorNumber) { above = true; break; }
            }
            double before = snapOpenerTop ? 0 : (above ? View.GetVisualTopByDocumentLine(anchorNumber) - View.VerticalOffset : 0);
            for (int i = 0; i < changed.Count; i++) {
                HtmlTableBlock block = changed[i];
                if (IsDetailsCollapsedLine(block.Opener)) continue;
                HtmlTableFold(block, shows[i]);
                int start = block.Opener.Offset;
                int end = HtmlTableAlive(block.Closer) ? block.Closer.EndOffset : block.Opener.EndOffset;
                View.Redraw(start, Math.Max(0, end - start));
                if (above && (!snapOpenerTop || block.Opener.LineNumber < postAnchor) &&
                    !disposed && HtmlTableAlive(block.Opener) && View.GetVisualLine(block.Opener.LineNumber) == null)
                    View.GetOrConstructVisualLine(block.Opener);
            }
            if (!above || mermaidAnchorWork != null || htmlTableAnchorWork != null) return;
            View.EnsureVisualLines();
            double after = View.GetVisualTopByDocumentLine(postAnchor) - View.VerticalOffset;
            if (Math.Abs(after - before) <= 0.5) return;
            scrolling = true;
            try { Editor.ScrollToVerticalOffset(View.VerticalOffset + (after - before)); }
            finally { scrolling = false; }
        }

        void HtmlTableRowNow(DocumentLine opener) {
#if PROBES
            if (HtmlTableRender.CaretAnchorOff) return;
#endif
            if (disposed || !HtmlTableAlive(opener)) return;
            if (View.GetVisualLine(opener.LineNumber) != null) return;
            View.GetOrConstructVisualLine(opener);
        }

        void HtmlTableCaretMoved() {
            if (htmlTableFlips != null) htmlTableFlips.Clear();
            if (htmlTables == null || htmlTables.Count == 0) return;
            if (htmlTableWorkList == null) htmlTableWorkList = new List<HtmlTableBlock>();
            if (htmlTableCaretSeen == null) htmlTableCaretSeen = new HashSet<HtmlTableBlock>();
            var candidates = new List<HtmlTableBlock>();
            htmlTableCaretSeen.Clear();
            if (htmlTableWatch != null) {
                foreach (HtmlTableBlock b in htmlTableWatch) {
                    if (htmlTableCaretSeen.Add(b)) candidates.Add(b);
                }
            }
            if (caretLine > 0) {
                HtmlTableCollectRange(caretLine, caretLine, htmlTableWorkList);
                for (int i = 0; i < htmlTableWorkList.Count; i++) {
                    HtmlTableBlock b = htmlTableWorkList[i];
                    if (htmlTableCaretSeen.Add(b)) candidates.Add(b);
                }
            }
            if (selectionStart > 0 && selectionEnd >= selectionStart) {
                HtmlTableCollectRange(selectionStart, selectionEnd, htmlTableWorkList);
                for (int i = 0; i < htmlTableWorkList.Count; i++) {
                    HtmlTableBlock b = htmlTableWorkList[i];
                    if (htmlTableCaretSeen.Add(b)) candidates.Add(b);
                }
            }
            int anchorLine = 0;
            double anchorY = 0;
            for (int i = 0; i < candidates.Count; i++) {
                HtmlTableBlock block = candidates[i];
                if (IsDetailsCollapsedLine(block.Opener)) continue;
#if PROBES
                HtmlTableRender.DiagCaretChecks++;
#endif
                if (HtmlTablePending(block)) {
                    if (block.Folded && anchorLine == 0) HtmlTableAnchorTake(out anchorLine, out anchorY);
                    HtmlTableDefer(block);
                    HtmlTableRowNow(block.Opener);
                    continue;
                }
                if (block.Closer == null && !block.Dirty) { HtmlTableUpdateWatch(block); continue; }
                int first, last;
                if (!HtmlTableRange(block, out first, out last)) {
                    if (HtmlTableFoldInstalled(block)) {
                        if (anchorLine == 0) HtmlTableAnchorTake(out anchorLine, out anchorY);
                        HtmlTableFold(block, false);
                        HtmlTableRowNow(block.Opener);
                    }
                    if (!block.Dirty) { block.Dirty = true; HtmlTableKick(true); }
                    HtmlTableUpdateWatch(block);
                    continue;
                }
                if (block.Dirty) {
                    if (block.Wait || HtmlTableActive(first, last) || !Info(block.Opener).HtmlTable) continue;
                    HtmlTableScan(block);
                    if (!HtmlTableRange(block, out first, out last)) continue;
                }
                bool was = HtmlTableFoldInstalled(block);
                bool show = HtmlTableDecide(block);
                if (show == was) { HtmlTableUpdateWatch(block); continue; }
                if (anchorLine == 0) HtmlTableAnchorTake(out anchorLine, out anchorY);
                HtmlTableFold(block, show);
                HtmlTableRowNow(block.Opener);
                if (htmlTableFlips == null) htmlTableFlips = new List<int>();
                htmlTableFlips.Add(first);
                htmlTableFlips.Add(last);
            }
#if PROBES
            if (HtmlTableRender.CaretAnchorOff) return;
#endif
            if (anchorLine > 0) HtmlTableAnchorSchedule(anchorLine, anchorY);
        }

        bool HtmlTableFlipped(int number) {
            if (htmlTableFlips == null) return false;
            for (int i = 0; i + 1 < htmlTableFlips.Count; i += 2)
                if (number >= htmlTableFlips[i] && number <= htmlTableFlips[i + 1]) return true;
            return false;
        }

        void HtmlTableMouseDown(object sender, MouseButtonEventArgs e) {
            if (htmlTables == null || htmlTables.Count == 0) return;
            if (disposed || e.Handled || Options.Busy || e.ChangedButton != MouseButton.Left || e.ClickCount != 1) return;
#if PROBES
            Point? forced = HtmlTableRender.ProbeMousePoint;
            if (!forced.HasValue)
#endif
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
            }
            if (Options.ReadOnly || Editor.IsReadOnly) return;
            Point pt;
#if PROBES
            if (forced.HasValue) pt = forced.Value;
            else
#endif
                pt = e.GetPosition(View);
            if (!HtmlTablePress(pt)) return;
            e.Handled = true;
        }

        internal bool HtmlTablePress(Point point) {
            if (htmlTables == null || htmlTables.Count == 0) return false;
            int openerNumber;
            int target = HtmlTablePressTarget(new Point(point.X + View.HorizontalOffset, point.Y + View.VerticalOffset), out openerNumber);
            if (target < 0) return false;
            if (openerNumber > 0 && openerNumber <= Document.LineCount) {
                Editor.Focus();
                Editor.TextArea.ClearSelection();
                Editor.TextArea.Caret.Offset = target;
                return true;
            }
            Editor.Focus();
            Editor.TextArea.ClearSelection();
            Editor.TextArea.Caret.Offset = target;
            Editor.TextArea.Caret.BringCaretToView();
            return true;
        }

        internal int HtmlTablePressTarget(Point point) {
            int openerNumber;
            return HtmlTablePressTarget(point, out openerNumber);
        }

        internal int HtmlTablePressTarget(Point point, out int openerNumber) {
            openerNumber = 0;
            if (htmlTables == null || htmlTables.Count == 0) return -1;
            if (Document == null || Document.LineCount < 1 || !View.VisualLinesValid) return -1;
            double height = View.DocumentHeight;
            if (height <= 0) return -1;
            DocumentLine lastLine = Document.GetLineByNumber(Document.LineCount);
            HtmlTableBlock block = null;
            if (point.Y >= height) {
                if (htmlTableOrder != null) {
                    while (htmlTableOrder.Count > 0 && !HtmlTableAlive(htmlTableOrder[htmlTableOrder.Count - 1].Opener))
                        HtmlTableDropAt(htmlTableOrder.Count - 1);
                    if (htmlTableOrder.Count > 0) {
                        HtmlTableBlock candidate = htmlTableOrder[htmlTableOrder.Count - 1];
                        if (candidate.Closer != candidate.Opener && Object.ReferenceEquals(candidate.Closer, lastLine) && HtmlTableFoldInstalled(candidate))
                            block = candidate;
                    }
                }
                return block == null ? -1 : Document.TextLength;
            }
            VisualLine row = View.GetVisualLineFromVisualTop(point.Y);
            if (row == null || row.IsDisposed) return -1;
            if (!htmlTables.TryGetValue(row.FirstDocumentLine, out block) || !HtmlTableFoldInstalled(block)) return -1;
            HtmlTableElement elem = null;
            foreach (VisualLineElement element in row.Elements) {
                elem = element as HtmlTableElement;
                if (elem != null) break;
            }
            if (elem == null || elem.Layout == null) return -1;
            if (block.Closer != block.Opener && Object.ReferenceEquals(block.Closer, lastLine)) {
                TextLine text = row.GetTextLine(elem.VisualColumn);
                double slotLeft = row.GetTextLineVisualXPosition(text, elem.VisualColumn);
                if (point.X < slotLeft - 2 || point.X > slotLeft + elem.Layout.Width + 2) return Document.TextLength;
            }
            DocumentLine targetLine = block.Closer != block.Opener && block.Opener.NextLine != null ? block.Opener.NextLine : block.Opener;
            openerNumber = block.Opener.LineNumber;
            return targetLine.Offset;
        }

        void HtmlTableAnchorTake(out int line, out double y) {
            line = 0;
            y = 0;
            if (Document == null || caretLine < 1 || caretLine > Document.LineCount) return;
            int number = caretLine;
            foreach (VisualLine row in visible) {
                if (row.IsDisposed || row.FirstDocumentLine.IsDeleted) continue;
                if (number < row.FirstDocumentLine.LineNumber || number > row.LastDocumentLine.LineNumber) continue;
                line = row.FirstDocumentLine.LineNumber;
                y = row.VisualTop - View.VerticalOffset;
                return;
            }
        }

        void HtmlTableAnchorSchedule(int line, double y) {
            HtmlTableAnchorCancel();
            double viewport = Editor.ViewportHeight;
            if (viewport <= 0) viewport = View.ActualHeight;
            double limit = viewport - View.DefaultLineHeight;
            if (limit < 0) limit = 0;
            if (y > limit) y = limit;
            if (y < 0) y = 0;
            htmlTableAnchorLine = line;
            htmlTableAnchorY = y;
            htmlTableAnchorCaretLine = Editor.TextArea.Caret.Line;
            htmlTableAnchorWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(HtmlTableAnchorSettle));
        }

        void HtmlTableAnchorCancel() {
            if (htmlTableAnchorWork != null) { htmlTableAnchorWork.Abort(); htmlTableAnchorWork = null; }
            htmlTableAnchorLine = 0;
            htmlTableAnchorY = double.NaN;
            htmlTableAnchorCaretLine = 0;
        }

        void HtmlTableAnchorSettle() {
            htmlTableAnchorWork = null;
            int line = htmlTableAnchorLine;
            double anchorY = htmlTableAnchorY;
            int savedCaretLine = htmlTableAnchorCaretLine;
            htmlTableAnchorLine = 0;
            htmlTableAnchorY = double.NaN;
            htmlTableAnchorCaretLine = 0;
            if (disposed || Document == null || !Object.ReferenceEquals(Editor.Document, Document)) return;
            if (line <= 0 || double.IsNaN(anchorY)) return;
            if (savedCaretLine > 0 && Editor.TextArea.Caret.Line != savedCaretLine) return;
            if (line > Document.LineCount) line = Document.LineCount;
            View.EnsureVisualLines();
            double target = View.GetVisualTopByDocumentLine(line) - anchorY;
            double maximum = Editor.ExtentHeight - Editor.ViewportHeight;
            if (maximum < 0) maximum = 0;
            if (target < 0) target = 0;
            if (target > maximum) target = maximum;
            scrolling = true;
            try { Editor.ScrollToVerticalOffset(target); }
            finally { scrolling = false; }
            int caretNumber = Editor.TextArea.Caret.Line;
            if (caretNumber < 1 || caretNumber > Document.LineCount || View.ActualHeight <= 0) return;
            double caretTop = View.GetVisualTopByDocumentLine(caretNumber);
            if (caretTop < target - 0.5 || caretTop > target + View.ActualHeight - 4) Editor.TextArea.Caret.BringCaretToView();
        }
    }
}
}
