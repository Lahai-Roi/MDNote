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
    internal sealed class Picture {
        internal string Src, Alt;
        internal double Width, Height;
    }
    internal string Text, Href;
    internal Picture Image;
    internal string ImageSrc { get { return Image == null ? null : Image.Src; } }
    internal string ImageAlt { get { return Image == null ? null : Image.Alt; } }
    internal double ImageWidth { get { return Image == null ? 0 : Image.Width; } }
    internal double ImageHeight { get { return Image == null ? 0 : Image.Height; } }
    internal bool Break, Bold, Italic, Code, Strike, Underline, PlainAtom, Pre;
}

internal sealed class HtmlTableCell {
    internal int Row, Col, ColSpan, RowSpan;
    internal bool IsTh, IsHeader;
    internal HtmlTableAlign Align;
    internal HtmlTableRun[] Runs;
}

internal sealed class HtmlTableRow {
    internal bool InHead;
    internal int SourceStart;
    internal HtmlTableCell[] Cells;
}

internal sealed class HtmlTableModel {
    internal const int BlockLines = 400;
    internal const int SourceLimit = 20000;
    internal const int MaxColumns = 64;

    internal HtmlTableRun[] Caption;
    internal HtmlTableRow[] Rows;
    internal int ColumnCount;
    internal HtmlTableLayout.Measurements Intrinsic;
    internal DocumentLine Opener;

    internal static int ClampRowSpan(int rawSpan, int rowIndex, int groupEnd, int maxSpan) {
        int remaining = Math.Max(1, Math.Min(maxSpan, groupEnd - rowIndex));
        return rawSpan == 0 ? remaining : Math.Min(rawSpan, remaining);
    }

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

    static bool SliceEquals(string src, int start, int end, string name) {
        if (end - start != name.Length) return false;
        for (int i = 0; i < name.Length; i++) {
            char c = src[start + i];
            if (c == name[i]) continue;
            if (c > 127) return string.Compare(src, start, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0;
            if (c < 'A' || c > 'Z' || c + 32 != name[i]) return false;
        }
        return true;
    }

    static string RunText(HtmlTableRun run) {
        return run.Break ? "\n" : run.Text ?? string.Empty;
    }

    internal static string RunsPlainText(HtmlTableRun[] runs) {
        if (runs == null || runs.Length == 0) return string.Empty;
        if (runs.Length == 1) return RunText(runs[0]);
        if (runs.Length == 2) return RunText(runs[0]) + RunText(runs[1]);
        if (runs.Length == 3) return RunText(runs[0]) + RunText(runs[1]) + RunText(runs[2]);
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

        static string TagName(string src, int start, int end) {
            int first = src[start] | 32;
            int length = end - start;
            if (length == 1) {
                switch (first) {
                    case 'a': return "a";
                    case 'b': return "b";
                    case 'i': return "i";
                    case 'p': return "p";
                    case 's': return "s";
                    case 'u': return "u";
                }
            } else if (length == 2) {
                int last = src[start + 1] | 32;
                if (first == 't') {
                    if (last == 'd') return "td";
                    if (last == 'h') return "th";
                    if (last == 'r') return "tr";
                }
                if (first == 'b' && last == 'r') return "br";
                if (first == 'e' && last == 'm') return "em";
                if (first == 'l' && last == 'i') return "li";
                if (first == 'u' && last == 'l') return "ul";
                if (first == 'o' && last == 'l') return "ol";
            } else if (length == 3) {
                if (first == 'i' && SliceEquals(src, start, end, "img")) return "img";
                if (first == 'i' && SliceEquals(src, start, end, "ins")) return "ins";
                if (first == 'k' && SliceEquals(src, start, end, "kbd")) return "kbd";
                if (first == 'd' && SliceEquals(src, start, end, "div")) return "div";
                if (first == 'd' && SliceEquals(src, start, end, "del")) return "del";
            } else if (length == 4) {
                if (first == 'c' && (src[start + 1] | 32) == 'o' && (src[start + 2] | 32) == 'd' &&
                    (src[start + 3] | 32) == 'e') return "code";
                if (first == 'h' && SliceEquals(src, start, end, "head")) return "head";
                if (first == 's' && SliceEquals(src, start, end, "span")) return "span";
            } else if (length == 5) {
                if (first == 't') {
                    if (SliceEquals(src, start, end, "table")) return "table";
                    if (SliceEquals(src, start, end, "thead")) return "thead";
                    if (SliceEquals(src, start, end, "tbody")) return "tbody";
                    if (SliceEquals(src, start, end, "tfoot")) return "tfoot";
                }
                if (first == 's' && SliceEquals(src, start, end, "style")) return "style";
            } else if (length == 6 && first == 's') {
                if (SliceEquals(src, start, end, "script")) return "script";
                if (SliceEquals(src, start, end, "strong")) return "strong";
            } else if (length == 7 && first == 'c' && SliceEquals(src, start, end, "caption")) return "caption";
            for (int i = start; i < end; i++)
                if (src[i] >= 'A' && src[i] <= 'Z') return src.Substring(start, length).ToLowerInvariant();
            return src.Substring(start, length);
        }

        internal int Feed(string src, bool stopOnTableSignal, bool trackCrossLineStart, IHtmlTagSink sink) {
            pendingSelfClosing = false;
            if (string.IsNullOrEmpty(src)) return 0;
            Parser parser = stopOnTableSignal || trackCrossLineStart ? null : sink as Parser;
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
                int lt = src[pos] == '<' ? pos : src.IndexOf('<', pos);
                if (lt < 0) {
                    if (sink != null && !InIgnoredSubtree && pos < len) {
                        if (!sink.OnText(pos, len)) return 0;
                    }
                    return 0;
                }
                if (lt > pos && sink != null && !InIgnoredSubtree) {
                    if (!sink.OnText(pos, lt)) return 0;
                }
                if (parser != null && headDepth == 0 && lt + 1 < len && (src[lt + 1] | 32) == 't') {
                    pos = parser.FlatCells(lt);
                    if (pos != lt) continue;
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
                int nameStart = q++;
                while (q < len && (IsAsciiLetterOrDigit(src[q]) || src[q] == '-' || src[q] == '_')) q++;
                if (q < len && !IsTagDelimiter(src[q])) {
                    pos++;
                    if (sink != null && !InIgnoredSubtree) {
                        if (!sink.OnText(lt, lt + 1)) return 0;
                    }
                    continue;
                }
                string name = TagName(src, nameStart, q);
                if (q < len && src[q] == '>' && headDepth == 0 && name.Length <= 4 && name != "head") {
                    pos = q + 1;
                    if (sink != null && !sink.OnTag(name, isClosing, false, trackCrossLineStart ? -1 : lt, pos)) return 0;
                    continue;
                }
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
        internal int PlainLength;
        internal int Start;
        internal int End;
        internal int MinCover;
        internal bool Protected;
    }

    struct CellSource {
        internal int SpanStart, SpanCount, CloseTagOffset, CloseTagEnd;
    }

    struct RawRow {
        internal bool InHead;
        internal int SourceStart;
        internal HtmlTableAlign Align;
        internal HtmlTableCell[] Cells;
        internal int CloseTagOffset, CloseTagEnd;
        internal bool ClosedByCaption;
        internal int Group;
    }

    struct InlineFrame {
        internal int PreDepth;
        internal string Tag, Href;
        internal bool Bold, Italic, Code, Strike, Underline, Skip;
    }

    struct FlatRun {
        internal int Start, Length;
        internal char Style;
    }

    struct FlatAtom {
        internal int Start, Length;
        internal HtmlTableRun[] Runs;
    }

    sealed class Buffers {
        internal readonly List<RawRow> Rows = new List<RawRow>();
        internal readonly List<HtmlTableCell> RowCells = new List<HtmlTableCell>();
        internal readonly List<HtmlTableRun> Caption = new List<HtmlTableRun>();
        internal readonly List<HtmlTableRun> Cell = new List<HtmlTableRun>();
        internal readonly List<InlineFrame> Stack = new List<InlineFrame>();
        internal readonly List<FlatRun> Flat = new List<FlatRun>();
        internal readonly FlatAtom[] Atoms = new FlatAtom[MaxColumns];
        internal List<SpanToken> Spans, SegmentSpans;
        internal List<CellSource> Sources;
        internal StringBuilder Text, Visible;
        internal int[] Carry;

        internal void Release() {
            Rows.Clear();
            RowCells.Clear();
            Caption.Clear();
            Cell.Clear();
            Stack.Clear();
            Flat.Clear();
            Array.Clear(Atoms, 0, Atoms.Length);
            if (Spans != null) Spans.Clear();
            if (Sources != null) Sources.Clear();
            if (SegmentSpans != null) SegmentSpans.Clear();
            if (Visible != null) Visible.Clear();
            if (Text != null) Text.Clear();
            if (Carry != null) Array.Clear(Carry, 0, Carry.Length);
            spare = this;
        }
    }

    [ThreadStatic] static Buffers spare;
    [ThreadStatic] static WeakReference<HtmlTableModel> runDonor;

    internal static HtmlTableModel Parse(string source, bool keepTargets = false, List<InlineHtml.Tag> targets = null) {
        HtmlTableVisibleMap unused;
        return ParseCore(source, false, 0, out unused, keepTargets, targets);
    }

    internal static bool ParseVisible(string source, int baseOffset, out HtmlTableVisibleMap visibleMap) {
        return ParseCore(source, true, baseOffset, out visibleMap, false) != null;
    }

    static HtmlTableModel ParseCore(string source, bool recordMap, int baseOffset, out HtmlTableVisibleMap visibleMap, bool keepTargets, List<InlineHtml.Tag> targets = null) {
        visibleMap = null;
        if (string.IsNullOrEmpty(source) || source.Length > SourceLimit) return null;
        int lineCount = 1;
        for (int i = source.IndexOf('\n'); i >= 0; i = source.IndexOf('\n', i + 1))
            if (++lineCount > BlockLines) return null;
        Buffers buffers = spare ?? new Buffers();
        spare = null;
        try {
            var parser = new Parser(source, recordMap, baseOffset, keepTargets && !recordMap, targets, buffers);
            HtmlTableModel result = parser.Run(out visibleMap);
            if (result != null && !keepTargets) {
                if (runDonor == null) runDonor = new WeakReference<HtmlTableModel>(result);
                else runDonor.SetTarget(result);
            }
            return result;
        } finally { buffers.Release(); }
    }

    sealed class Parser : IHtmlTagSink {
        readonly string src;
        readonly int len;
        readonly bool recordMap;
        readonly int baseOffset;
        bool inTable, tableClosed, inThead, inCaption, hasCaption;
        int rowGroup;
        readonly Buffers buffers;
        readonly List<RawRow> rows;
        readonly List<HtmlTableCell> rowCells;
        readonly List<HtmlTableRun> captionRuns, cellRuns;
        readonly List<SpanToken> spans;
        readonly List<CellSource> cellSources;
        List<SpanToken> segmentSpans;
        StringBuilder segmentText;
        int captionSpanStart, captionSpanCount, cellSpanStart, units;
        int captionOpenOffset = -1;
        int captionCloseOffset = -1;
        int captionCloseEnd = -1;
        int captionSourceEndOffset = -1;
        bool captionLineStart = true;
        bool captionPendingBreak;
        int captionBreakStart, captionBreakEnd;
        RawRow currentRow;
        bool rowOpen;
        HtmlTableCell currentCell;
        bool cellLineStart, cellPendingBreak;
        int cellBreakStart, cellBreakEnd;
        int preContentStart = -1;
        readonly List<InlineFrame> inlineStack;
        readonly HtmlTableRow[] donor;
        readonly bool keepTargets;
        readonly List<InlineHtml.Tag> targets;

        internal Parser(string source, bool recordMap, int baseOffset, bool keepTargets, List<InlineHtml.Tag> targets, Buffers buffers) {
            src = source;
            len = source.Length;
            this.buffers = buffers;
            rows = buffers.Rows;
            rowCells = buffers.RowCells;
            captionRuns = buffers.Caption;
            cellRuns = buffers.Cell;
            inlineStack = buffers.Stack;
            segmentText = buffers.Text;
            this.keepTargets = keepTargets;
            this.targets = targets;
            this.recordMap = recordMap;
            this.baseOffset = baseOffset;
            HtmlTableModel previous;
            if (!keepTargets && runDonor != null && runDonor.TryGetTarget(out previous)) donor = previous.Rows;
            if (recordMap) {
                spans = buffers.Spans ?? (buffers.Spans = new List<SpanToken>());
                cellSources = buffers.Sources ?? (buffers.Sources = new List<CellSource>());
                segmentSpans = buffers.SegmentSpans;
            }
        }

        internal HtmlTableModel Run(out HtmlTableVisibleMap visibleMap) {
            visibleMap = null;
            var tokenizer = new HtmlTagTokenizer();
            tokenizer.Feed(src, false, false, this);
            if (tableFailed || tokenizer.InComment || tokenizer.InTag || tokenizer.InIgnoredSubtree || !inTable && !tableClosed) return null;
            if (!tableClosed || rowOpen || currentCell != null) return null;
            return BuildModel(out visibleMap);
        }

        public bool ShouldConsumeIgnoredSubtrees() { return inTable; }
        public bool OnText(int start, int end) { HandleTextSegment(start, end); return true; }
        static string Entity(string s, int amp, int semi) {
            int length = semi - amp;
            if (length == 3 && s[amp + 2] == 't') {
                if (s[amp + 1] == 'l') return "<";
                if (s[amp + 1] == 'g') return ">";
            }
            if (length == 4) {
                if (s[amp + 1] == 'a' && s[amp + 2] == 'm' && s[amp + 3] == 'p') return "&";
                if (s[amp + 1] == '#' && s[amp + 2] == '3' && s[amp + 3] == '9') return "'";
            }
            if (length == 5 && s[amp + 1] == 'n' && s[amp + 2] == 'b' &&
                s[amp + 3] == 's' && s[amp + 4] == 'p') return "\u00A0";
            return MarkdownPlainText.DecodeEntity(s.Substring(amp, length + 1));
        }

        static string DecodeAllEntities(string s) {
            if (string.IsNullOrEmpty(s) || s.IndexOf('&') < 0) return s;
            var result = new StringBuilder(s.Length);
            int at = 0;
            for (int p = 0; p < s.Length; p++) {
                if (s[p] != '&') continue;
                int semi = MarkdownPlainText.FindEntityEnd(s, p, s.Length);
                if (semi <= p + 1) continue;
                string decoded = Entity(s, p, semi);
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
            if (!inTable || currentCell == null && !inCaption) {
                if (!IsAsciiSpaceOnly(src, segStart, segEnd)) tableFailed = true;
                return;
            }
            if (inlineStack.Count > 0 && inlineStack[inlineStack.Count - 1].Skip) return;
            if (segEnd <= segStart) return;
            InlineFrame style = inlineStack.Count > 0 ? inlineStack[inlineStack.Count - 1] : new InlineFrame();
            if (style.PreDepth > 0) {
                if (segStart == preContentStart) {
                    if (src[segStart] == '\n') segStart++;
                    else if (src[segStart] == '\r' && segStart + 1 < segEnd && src[segStart + 1] == '\n') segStart += 2;
                }
                for (int i = segStart; i < segEnd; i++) {
                    if (src[i] != '\r' && src[i] != '\n') continue;
                    if (i > segStart) AppendDecodedSegment(segStart, i, style);
                    int from = i;
                    if (src[i] == '\r' && i + 1 < segEnd && src[i + 1] == '\n') i++;
                    if (inCaption) HandleInlineTag("br", false, true, from, i + 1, captionRuns, ref captionLineStart, ref captionPendingBreak, ref captionBreakStart, ref captionBreakEnd);
                    else HandleInlineTag("br", false, true, from, i + 1, cellRuns, ref cellLineStart, ref cellPendingBreak, ref cellBreakStart, ref cellBreakEnd);
                    segStart = i + 1;
                }
            }
            if (segStart < segEnd) AppendDecodedSegment(segStart, segEnd, style);
        }

        void AppendDecodedSegment(int segStart, int segEnd, InlineFrame style) {
            int p = segStart, plain = segStart;
            while (p < segEnd) {
                char ch = src[p];
                if (ch > ' ' && ch != '&') { p++; continue; }
                int start = p++;
                string decoded;
                if (ch == '&') {
                    int semi = MarkdownPlainText.FindEntityEnd(src, start, segEnd);
                    if (semi <= start + 1) continue;
                    decoded = Entity(src, start, semi);
                    if (string.IsNullOrEmpty(decoded)) continue;
                    p = semi + 1;
                } else {
                    if (style.PreDepth > 0 || !IsSpace(ch)) continue;
                    while (p < segEnd && IsSpace(src[p])) p++;
                    if (ch == ' ' && p == start + 1) continue;
                    decoded = " ";
                }
                if (plain == segStart) {
                    if (segmentText == null) segmentText = buffers.Text = new StringBuilder(segEnd - segStart);
                    else segmentText.Clear();
                    if (recordMap) {
                        if (segmentSpans == null) segmentSpans = buffers.SegmentSpans = new List<SpanToken>();
                        else segmentSpans.Clear();
                    }
                }
                CopyPlain(plain, start);
                segmentText.Append(decoded);
                if (recordMap) {
                    int minCover = baseOffset + start + Math.Min(decoded.Length, p - start);
                    for (int i = 0; i < decoded.Length; i++) {
                        segmentSpans.Add(new SpanToken {
                            Start = baseOffset + Math.Min(start + i, p - 1),
                            End = baseOffset + p, MinCover = minCover
                        });
                    }
                }
                plain = p;
            }
            if (plain == segStart) {
                AppendSegment(src.Substring(segStart, segEnd - segStart), style, null, baseOffset + segStart);
            } else {
                CopyPlain(plain, segEnd);
                AppendSegment(segmentText.ToString(), style, segmentSpans, baseOffset + segStart);
            }
        }

        static bool IsSpace(char c) {
            return c == ' ' || c == '\t' || c == '\r' || c == '\n';
        }

        void CopyPlain(int start, int end) {
            if (start == end) return;
            segmentText.Append(src, start, end - start);
            if (recordMap) segmentSpans.Add(new SpanToken { Start = baseOffset + start, PlainLength = end - start });
        }

        void AppendSegment(string text, InlineFrame style, List<SpanToken> tokens, int start) {
            if (inCaption) AppendTextRun(captionRuns, spans, ref captionLineStart, ref captionPendingBreak, captionBreakStart, captionBreakEnd, text, style, tokens, start, null);
            else AppendTextRun(cellRuns, spans, ref cellLineStart, ref cellPendingBreak, cellBreakStart, cellBreakEnd, text, style, tokens, start, null);
        }
        bool tableFailed;

        public bool OnTag(string tag, bool closing, bool selfClosing, int tagStart, int tagEnd) {
            if (tableFailed) return false;
            if (!inTable) {
                if (tableClosed) { tableFailed = true; return false; }
                if (closing || selfClosing || tag != "table") { tableFailed = true; return false; }
                inTable = true;
                return true;
            }
            if (!inCaption && tag.Length == 2 && tag[0] == 't') {
                if (tag[1] == 'd' || tag[1] == 'h') {
                    if (currentCell != null) CloseCell(tagStart, tagEnd);
                    if (closing) return true;
                    if (!rowOpen) {
                        currentRow = new RawRow { InHead = inThead, Group = rowGroup, SourceStart = tagStart };
                        rowOpen = true;
                    }
                    OpenCell(tag, tagStart, tagEnd);
                    return true;
                }
                if (tag[1] == 'r') {
                    CloseRow(tagStart, tagEnd);
                    if (!closing) {
                        currentRow = new RawRow { InHead = inThead, Group = rowGroup, SourceStart = tagStart };
                        if (tagEnd > tagStart + 4) currentRow.Align = ReadAttributes(tag, tagStart, tagEnd).Align;
                        rowOpen = true;
                    }
                    return true;
                }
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
                    if (recordMap) captionSpanStart = spans.Count;
                    inlineStack.Clear();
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
                    return OnTag(tag, closing, selfClosing, tagStart, tagEnd);
                }
                HandleInlineTag(tag, closing, selfClosing, tagStart, tagEnd, captionRuns, ref captionLineStart, ref captionPendingBreak, ref captionBreakStart, ref captionBreakEnd);
                return true;
            }
            if (tag == "thead" || tag == "tbody" || tag == "tfoot") {
                CloseRow(tagStart, tagEnd);
                inThead = !closing && tag == "thead";
                rowGroup++;
                return true;
            }
            if (currentCell != null)
                HandleInlineTag(tag, closing, selfClosing, tagStart, tagEnd, cellRuns, ref cellLineStart, ref cellPendingBreak, ref cellBreakStart, ref cellBreakEnd);
            return true;
        }

        HtmlTableCell NewCell(bool isTh, HtmlTableAlign align) {
            return new HtmlTableCell {
                IsTh = isTh, IsHeader = isTh || currentRow.InHead,
                ColSpan = 1, RowSpan = 1, Align = align == HtmlTableAlign.None ? currentRow.Align : align
            };
        }

        void OpenCell(string tag, int tagStart, int tagEnd) {
            currentCell = NewCell(tag[1] == 'h', HtmlTableAlign.None);
            if (tagEnd > tagStart + 4) {
                TagAttributes attrs = ReadAttributes(tag, tagStart, tagEnd);
                if (attrs.Align != HtmlTableAlign.None) currentCell.Align = attrs.Align;
                currentCell.ColSpan = attrs.ColSpan;
                currentCell.RowSpan = attrs.RowSpan;
            }
            cellLineStart = true;
            cellPendingBreak = false;
            if (recordMap) cellSpanStart = spans.Count;
            rowCells.Add(currentCell);
        }

        string lastPlain, lastStyled;

        HtmlTableRun[] PreviousRuns() {
            if (donor == null || rows.Count >= donor.Length) return null;
            HtmlTableCell[] cells = donor[rows.Count].Cells;
            return rowCells.Count < cells.Length ? cells[rowCells.Count].Runs : null;
        }

        static bool ClosesCell(string source, int at, int kind) {
            return at + 4 < source.Length && source[at] == '<' && source[at + 1] == '/' &&
                (source[at + 2] | 32) == 't' && (source[at + 3] | 32) == kind && source[at + 4] == '>';
        }

        HtmlTableRun[] SharedFlat(List<FlatRun> parts, HtmlTableRun[] runs) {
            if (runs == null || runs.Length != parts.Count) return null;
            for (int i = 0; i < runs.Length; i++) {
                FlatRun part = parts[i];
                HtmlTableRun run = runs[i];
                if (part.Style == '\n') {
                    if (!run.Break) return null;
                    continue;
                }
                if (run.Break || run.Text.Length != part.Length || run.Bold != (part.Style == 'b') ||
                    run.Italic != (part.Style == 'i') || run.Underline != (part.Style == 'u') ||
                    run.Strike != (part.Style == 's') || run.Code != (part.Style == 'c') ||
                    string.CompareOrdinal(src, part.Start, run.Text, 0, part.Length) != 0) return null;
            }
            return runs;
        }

        internal int FlatCells(int start) {
            if (!rowOpen || currentCell != null || inCaption || tableFailed) return start;
            while (start + 3 < len && src[start] == '<' && (src[start + 1] | 32) == 't') {
                int kind = src[start + 2] | 32;
                if (kind != 'd' && kind != 'h') break;
                int p = start + 3;
                HtmlTableAlign align = HtmlTableAlign.None;
                if (src[p] != '>') {
                    if (src[p++] != ' ' || p + 6 >= len || (src[p] | 32) != 'a' ||
                        (src[p + 1] | 32) != 'l' || (src[p + 2] | 32) != 'i' ||
                        (src[p + 3] | 32) != 'g' || (src[p + 4] | 32) != 'n' || src[p + 5] != '=') break;
                    p += 6;
                    char quote = src[p];
                    if (quote != '"' && quote != '\'') break;
                    int value = ++p;
                    while (p < len && IsAsciiLetter(src[p])) p++;
                    if (p + 1 >= len || src[p] != quote || src[p + 1] != '>') break;
                    align = ParseAlign(src, value, p);
                    p++;
                }
                HtmlTableRun[] previous = PreviousRuns();
                if (previous != null && previous.Length == 1 && previous[0].PlainAtom) {
                    string value = previous[0].Text;
                    int stop = p + 1 + value.Length;
                    if (ClosesCell(src, stop, kind) && string.CompareOrdinal(src, p + 1, value, 0, value.Length) == 0) {
                        HtmlTableCell plain = NewCell(kind == 'h', align);
                        plain.Runs = previous;
                        if (recordMap) {
                            cellSpanStart = spans.Count;
                            spans.Add(new SpanToken { Start = baseOffset + p + 1, PlainLength = value.Length });
                            RecordCellSource(stop, stop + 5);
                        }
                        rowCells.Add(plain);
                        start = stop + 5;
                        continue;
                    }
                }
                int next = ReadFlatRuns(p + 1, kind);
                if (next < 0) break;
                HtmlTableCell cell = NewCell(kind == 'h', align);
                var flat = buffers.Flat;
                int close = next - 5;
                int body = p + 1, size = close - body;
                cell.Runs = SharedFlat(flat, previous);
                if (cell.Runs == null && rowCells.Count < MaxColumns) {
                    FlatAtom atom = buffers.Atoms[rowCells.Count];
                    if (atom.Runs != null && atom.Length == size && string.CompareOrdinal(src, body, src, atom.Start, size) == 0)
                        cell.Runs = atom.Runs;
                }
                if (cell.Runs == null) {
                    cell.Runs = new HtmlTableRun[flat.Count];
                    for (int i = 0; i < flat.Count; i++) {
                        FlatRun part = flat[i];
                        if (part.Style == '\n') {
                            cell.Runs[i] = new HtmlTableRun { Text = "", Break = true };
                            continue;
                        }
                        string text = part.Style == '\0' ? lastPlain : lastStyled;
                        if (text == null || text.Length != part.Length || string.CompareOrdinal(src, part.Start, text, 0, part.Length) != 0) {
                            text = src.Substring(part.Start, part.Length);
                            if (part.Style == '\0') lastPlain = text;
                            else lastStyled = text;
                        }
                        cell.Runs[i] = new HtmlTableRun { Text = text, PlainAtom = part.Style == '\0', Bold = part.Style == 'b', Italic = part.Style == 'i',
                            Underline = part.Style == 'u', Strike = part.Style == 's', Code = part.Style == 'c' };
                    }
                    if (rowCells.Count < MaxColumns)
                        buffers.Atoms[rowCells.Count] = new FlatAtom { Start = body, Length = size, Runs = cell.Runs };
                }
                if (recordMap) {
                    cellSpanStart = spans.Count;
                    for (int i = 0; i < flat.Count; i++) {
                        FlatRun part = flat[i];
                        int at = baseOffset + part.Start;
                        if (part.Style == '\n') spans.Add(new SpanToken { Start = at, End = at + part.Length,
                            MinCover = at + part.Length, Protected = true });
                        else spans.Add(new SpanToken { Start = at, PlainLength = part.Length });
                    }
                    RecordCellSource(close, next);
                }
                rowCells.Add(cell);
                start = next;
            }
            return start;
        }

        int ReadFlatRuns(int p, int kind) {
            var flat = buffers.Flat;
            flat.Clear();
            char style = '\0', previous = '\0';
            string tag = null;
            bool space = false, lineStart = true;
            while (p < len) {
                int start = p;
                while (p < len) {
                    char ch = src[p];
                    if (ch == '<') break;
                    if (ch == '&' || ch < ' ' || ch == ' ' && (space || lineStart)) return -1;
                    space = ch == ' ';
                    lineStart = false;
                    p++;
                }
                if (p > start) {
                    if (flat.Count != 0 && previous == style) return -1;
                    flat.Add(new FlatRun { Start = start, Length = p - start, Style = style });
                    previous = style;
                }
                if (p + 2 >= len) return -1;
                if (src[p + 1] == '/') {
                    if (style == '\0') {
                        if (space || !ClosesCell(src, p, kind)) return -1;
                        return p + 5;
                    }
                    if (tag != null) {
                        int stop = p + 2 + tag.Length;
                        if (stop >= len || src[stop] != '>' || !SliceEquals(src, p + 2, stop, tag)) return -1;
                        p = stop + 1;
                        tag = null;
                    } else {
                        if (p + 3 >= len || (src[p + 2] | 32) != style || src[p + 3] != '>') return -1;
                        p += 4;
                    }
                    style = '\0';
                } else {
                    if (style != '\0') return -1;
                    if (src[p + 2] == '>') {
                        style = (char)(src[p + 1] | 32);
                        if (style != 'b' && style != 'i' && style != 's' && style != 'u') return -1;
                        p += 3;
                    } else {
                        int stop = p + 1;
                        while (stop < len && IsAsciiLetter(src[stop])) stop++;
                        if (stop >= len) return -1;
                        if (SliceEquals(src, p + 1, stop, "br")) {
                            if (space) return -1;
                            if (src[stop] == '/') stop++;
                            if (stop >= len || src[stop] != '>') return -1;
                            flat.Add(new FlatRun { Start = p, Length = stop + 1 - p, Style = '\n' });
                            lineStart = true;
                            previous = '\n';
                        } else if (src[stop] != '>') return -1;
                        else if (SliceEquals(src, p + 1, stop, "code")) { tag = "code"; style = 'c'; }
                        else if (SliceEquals(src, p + 1, stop, "strong")) { tag = "strong"; style = 'b'; }
                        else if (SliceEquals(src, p + 1, stop, "em")) { tag = "em"; style = 'i'; }
                        else if (SliceEquals(src, p + 1, stop, "del")) { tag = "del"; style = 's'; }
                        else if (SliceEquals(src, p + 1, stop, "ins")) { tag = "ins"; style = 'u'; }
                        else return -1;
                        p = stop + 1;
                    }
                }
            }
            return -1;
        }

        void CloseCaption(int tagStart, int tagEnd, bool explicitClose) {
            if (!inCaption) return;
            TrimTrailingSpace(captionRuns, spans);
            if (recordMap) {
                captionSpanCount = spans.Count - captionSpanStart;
                if (captionSpanCount > 0) units++;
            }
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
            TrimTrailingSpace(cellRuns, spans);
            if (recordMap) RecordCellSource(tagStart, tagEnd);
            currentCell.Runs = cellRuns.Count == 1 ? new[] { cellRuns[0] } : cellRuns.ToArray();
            cellRuns.Clear();
            currentCell = null;
            if (inlineStack.Count != 0) inlineStack.Clear();
        }

        void RecordCellSource(int tagStart, int tagEnd) {
            int count = spans.Count - cellSpanStart;
            if (count > 0) units++;
            cellSources.Add(new CellSource {
                SpanStart = cellSpanStart, SpanCount = count,
                CloseTagOffset = tagStart, CloseTagEnd = tagEnd
            });
        }

        void CloseRow(int tagStart, int tagEnd, bool closedByCaption = false) {
            CloseCell(tagStart, tagEnd);
            if (rowOpen) {
                currentRow.Cells = rowCells.ToArray();
                rowCells.Clear();
                currentRow.CloseTagOffset = tagStart;
                currentRow.CloseTagEnd = tagEnd;
                currentRow.ClosedByCaption = closedByCaption;
                rows.Add(currentRow);
                rowOpen = false;
            }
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
                    Start = spanStart,
                    End = spanEnd,
                    MinCover = spanEnd,
                    Protected = true
                });
            }
            lineStart = true;
        }

        void HandleInlineTag(string tag, bool closing, bool selfClosing, int tagStart, int tagEnd,
            List<HtmlTableRun> runs, ref bool lineStart,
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
                        if (tag == "picture") Report(tag, true, tagStart, tagEnd);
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
                    TagAttributes attrs = ReadAttributes(tag, tagStart, tagEnd);
                    string imgSrc = keepTargets && attrs.Src != null ? attrs.Src.Trim() : "";
                    if (keepTargets && imgSrc.Length > 0) {
                        if (pendingBreak) {
                            EmitLineBreak(runs, spans, breakStart, breakEnd, ref lineStart);
                            pendingBreak = false;
                        }
                        InlineFrame style = inlineStack.Count > 0 ? inlineStack[inlineStack.Count - 1] : new InlineFrame();
                        runs.Add(new HtmlTableRun {
                            Text = "", Image = new HtmlTableRun.Picture {
                                Src = imgSrc, Alt = attrs.Alt ?? "", Width = attrs.Width, Height = attrs.Height
                            },
                            Bold = style.Bold, Italic = style.Italic, Code = style.Code, Strike = style.Strike, Underline = style.Underline, Href = style.Href
                        });
                        Report(tag, false, tagStart, tagEnd);
                        lineStart = false;
                    } else if (!string.IsNullOrEmpty(attrs.Alt)) {
                        string clean = CollapseAsciiWhitespace(attrs.Alt);
                        InlineFrame style = inlineStack.Count > 0 ? inlineStack[inlineStack.Count - 1] : new InlineFrame();
                        AppendTextRun(runs, spans, ref lineStart, ref pendingBreak, breakStart, breakEnd, clean, style, null, baseOffset + tagStart, baseOffset + tagEnd);
                    }
                }
                return;
            }
            if (!skip && tag == "source") Report(tag, false, tagStart, tagEnd);
            if (!skip && IsCellBlockTag(tag) && runs.Count > 0 && !lineStart && !pendingBreak) {
                pendingBreak = true;
                breakStart = baseOffset + tagStart;
                breakEnd = baseOffset + tagEnd;
            }
            bool link = keepTargets && tag == "a";
            if (selfClosing && !link || tag == "hr" || tag == "wbr" || tag == "meta" || tag == "link" || tag == "input" || tag == "col" || tag == "colgroup") return;
            if (tag == "pre") preContentStart = tagEnd;
            InlineFrame parent = inlineStack.Count > 0 ? inlineStack[inlineStack.Count - 1] : new InlineFrame();
            string href = link ? InlineHtml.Attribute(src, new InlineHtml.Tag { Name = tag, Start = tagStart, End = tagEnd }, "href").Trim() : "";
            var next = new InlineFrame {
                PreDepth = parent.PreDepth + (tag == "pre" ? 1 : 0),
                Tag = tag,
                Bold = parent.Bold || tag == "b" || tag == "strong",
                Italic = parent.Italic || tag == "i" || tag == "em",
                Code = parent.Code || tag == "code" || tag == "kbd" || tag == "samp",
                Strike = parent.Strike || tag == "s" || tag == "del" || tag == "strike",
                Underline = parent.Underline || tag == "u" || tag == "ins",
                Href = href.Length > 0 ? href : parent.Href,
                Skip = parent.Skip
            };
            inlineStack.Add(next);
            if (href.Length > 0 || tag == "picture") Report(tag, false, tagStart, tagEnd);
        }

        void Report(string tag, bool closing, int tagStart, int tagEnd) {
            if (targets != null) targets.Add(new InlineHtml.Tag { Name = tag, Closing = closing, Start = tagStart, End = tagEnd });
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
            string text, InlineFrame style, List<SpanToken> segSpans, int sourceStart, int? imageEnd) {
            int skip = 0;
            if (style.PreDepth == 0 && (lineStart || pendingBreak) && text.Length > 0 && text[0] == ' ') skip = 1;
            if (skip >= text.Length) return;
            if (pendingBreak) {
                EmitLineBreak(runs, spans, breakStart, breakEnd, ref lineStart);
                pendingBreak = false;
            }
            if (style.PreDepth == 0 && !lineStart && runs.Count > 0 && text[skip] == ' ') {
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
                    for (int i = 0; i < segSpans.Count; i++) {
                        SpanToken part = segSpans[i];
                        if (skip > 0) {
                            if (part.PlainLength <= 1) { skip--; continue; }
                            part.Start++;
                            part.PlainLength--;
                            skip--;
                        }
                        spans.Add(part);
                    }
                } else if (!imageEnd.HasValue) {
                    spans.Add(new SpanToken { Start = sourceStart + skip, PlainLength = appended.Length });
                } else {
                    spans.Add(new SpanToken {
                        Start = sourceStart, End = imageEnd.Value, MinCover = imageEnd.Value,
                        Protected = true, PlainLength = appended.Length
                    });
                }
            }
            if (runs.Count > 0) {
                HtmlTableRun last = runs[runs.Count - 1];
                if (!last.Break && last.Pre == (style.PreDepth > 0) && last.ImageSrc == null && last.Href == style.Href && last.Bold == style.Bold && last.Italic == style.Italic && last.Code == style.Code && last.Strike == style.Strike && last.Underline == style.Underline) {
                    last.Text += appended;
                    return;
                }
            }
            runs.Add(new HtmlTableRun {
                Text = appended, Pre = style.PreDepth > 0, Bold = style.Bold, Italic = style.Italic, Code = style.Code, Strike = style.Strike, Underline = style.Underline, Href = style.Href
            });
        }

        static void TrimTrailingSpace(List<HtmlTableRun> runs, List<SpanToken> spans) {
            while (runs.Count > 0) {
                HtmlTableRun last = runs[runs.Count - 1];
                if (last.Break || last.Pre) break;
                if (last.Text.Length > 0 && last.Text[last.Text.Length - 1] == ' ') {
                    last.Text = last.Text.Substring(0, last.Text.Length - 1);
                    if (spans != null && spans.Count > 0) {
                        int index = spans.Count - 1;
                        SpanToken token = spans[index];
                        if (token.PlainLength > 1) { token.PlainLength--; spans[index] = token; }
                        else spans.RemoveAt(index);
                    }
                    if (last.Text.Length == 0) { runs.RemoveAt(runs.Count - 1); continue; }
                }
                break;
            }
        }

        struct TagAttributes {
            internal int ColSpan, RowSpan;
            internal HtmlTableAlign Align;
            internal string Alt, Src;
            internal double Width, Height;
        }

        TagAttributes ReadAttributes(string tag, int tagStart, int tagEnd) {
            var attrs = new TagAttributes { ColSpan = 1, RowSpan = 1 };
            HtmlTableAlign css = HtmlTableAlign.None;
            int seen = 0;
            int p = tagStart + 1 + tag.Length;
            int stop = tagEnd - 1;
            while (p < stop) {
                while (p < stop && char.IsWhiteSpace(src[p])) p++;
                int keyStart = p;
                while (p < stop && (char.IsLetterOrDigit(src[p]) || src[p] == '-' || src[p] == '_' || src[p] == ':')) p++;
                if (p == keyStart) { p++; continue; }
                int keyEnd = p;
                while (p < stop && char.IsWhiteSpace(src[p])) p++;
                if (p >= stop || src[p] != '=') continue;
                p++;
                while (p < stop && char.IsWhiteSpace(src[p])) p++;
                if (p >= stop) break;
                char quote = src[p] == '"' || src[p] == '\'' ? src[p++] : '\0';
                int valStart = p;
                while (p < stop && (quote != '\0' ? src[p] != quote : (!char.IsWhiteSpace(src[p]) && !(src[p] == '/' && p + 1 == stop)))) p++;
                int valEnd = p;
                if (quote != '\0' && p < stop) p++;
                if (tag == "img") {
                    if (!keepTargets) {
                        if (!SliceEquals(src, keyStart, keyEnd, "alt")) continue;
                        attrs.Alt = DecodeAllEntities(src.Substring(valStart, valEnd - valStart));
                        break;
                    }
                    int imgKey = SliceEquals(src, keyStart, keyEnd, "alt") ? 1 :
                        SliceEquals(src, keyStart, keyEnd, "src") ? 2 :
                        SliceEquals(src, keyStart, keyEnd, "width") ? 4 :
                        SliceEquals(src, keyStart, keyEnd, "height") ? 8 : 0;
                    if (imgKey == 0 || (seen & imgKey) != 0) continue;
                    seen |= imgKey;
                    if (imgKey == 1) attrs.Alt = DecodeAllEntities(src.Substring(valStart, valEnd - valStart));
                    else if (imgKey == 2) attrs.Src = DecodeAllEntities(src.Substring(valStart, valEnd - valStart));
                    else if (imgKey == 4) attrs.Width = InlineHtml.Dimension(src.Substring(valStart, valEnd - valStart));
                    else attrs.Height = InlineHtml.Dimension(src.Substring(valStart, valEnd - valStart));
                    continue;
                }
                int key = SliceEquals(src, keyStart, keyEnd, "align") ? 1 :
                    SliceEquals(src, keyStart, keyEnd, "style") ? 2 :
                    tag == "tr" ? 0 :
                    SliceEquals(src, keyStart, keyEnd, "colspan") ? 4 :
                    SliceEquals(src, keyStart, keyEnd, "rowspan") ? 8 : 0;
                if (key == 0 || (seen & key) != 0) continue;
                seen |= key;
                string value = src;
                if (value.IndexOf('&', valStart, valEnd - valStart) >= 0) {
                    value = DecodeAllEntities(src.Substring(valStart, valEnd - valStart));
                    valStart = 0;
                    valEnd = value.Length;
                }
                if (key == 1) attrs.Align = ParseAlign(value, valStart, valEnd);
                else if (key == 2) css = ParseCssTextAlign(value, valStart, valEnd);
                else if (key == 4) attrs.ColSpan = ParseSpan(value, valStart, valEnd, MaxColumns + 1);
                else attrs.RowSpan = IsExplicitZero(value, valStart, valEnd) ? 0 : ParseSpan(value, valStart, valEnd, BlockLines);
            }
            if (css != HtmlTableAlign.None) attrs.Align = css;
            return attrs;
        }

        static void Trim(string value, ref int start, ref int end) {
            while (start < end && char.IsWhiteSpace(value[start])) start++;
            while (end > start && char.IsWhiteSpace(value[end - 1])) end--;
        }

        static HtmlTableAlign ParseAlign(string value, int start, int end) {
            Trim(value, ref start, ref end);
            if (SliceEquals(value, start, end, "left")) return HtmlTableAlign.Left;
            if (SliceEquals(value, start, end, "center")) return HtmlTableAlign.Center;
            if (SliceEquals(value, start, end, "right")) return HtmlTableAlign.Right;
            return HtmlTableAlign.None;
        }

        static HtmlTableAlign ParseCssTextAlign(string style, int start, int end) {
            HtmlTableAlign found = HtmlTableAlign.None;
            while (start < end) {
                int part = start;
                int stop = style.IndexOf(';', start, end - start);
                if (stop < 0) stop = end;
                start = stop + 1;
                int colon = style.IndexOf(':', part, stop - part);
                if (colon <= part) continue;
                int value = colon + 1;
                Trim(style, ref part, ref colon);
                if (!SliceEquals(style, part, colon, "text-align")) continue;
                Trim(style, ref value, ref stop);
                const string important = "important";
                if (stop - value >= important.Length && SliceEquals(style, stop - important.Length, stop, important)) {
                    int bang = stop - important.Length - 1;
                    while (bang >= value && char.IsWhiteSpace(style[bang])) bang--;
                    if (bang >= value && style[bang] == '!') stop = bang;
                }
                HtmlTableAlign align = ParseAlign(style, value, stop);
                if (align != HtmlTableAlign.None) found = align;
            }
            return found;
        }

        static bool IsExplicitZero(string value, int start, int end) {
            Trim(value, ref start, ref end);
            if (end <= start) return false;
            for (int i = start; i < end; i++) if (value[i] != '0') return false;
            return true;
        }

        static int ParseSpan(string value, int start, int end, int cap) {
            Trim(value, ref start, ref end);
            int n = 0;
            for (int i = start; i < end; i++) {
                int digit = value[i] - '0';
                if (digit < 0 || digit > 9) {
                    if (!int.TryParse(value.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return 1;
                    break;
                }
                if (n > (int.MaxValue - digit) / 10) return 1;
                n = n * 10 + digit;
            }
            return n <= 1 ? 1 : Math.Min(cap, n);
        }

        HtmlTableModel BuildModel(out HtmlTableVisibleMap visibleMap) {
            visibleMap = null;
            if (tableFailed) return null;
            while (rows.Count > 0 && rows[rows.Count - 1].Cells.Length == 0) rows.RemoveAt(rows.Count - 1);
            if (rows.Count == 0) return null;
            int[] carry = null;
            int maxCols = 0, carryUntil = 0, outIndex = 0, groupEnd = 0;
            var outRows = new HtmlTableRow[rows.Count];
            for (int r = 0; r < rows.Count; r++) {
                RawRow row = rows[r];
                if (r == groupEnd) {
                    groupEnd = r + 1;
                    while (groupEnd < rows.Count && rows[groupEnd].Group == row.Group) groupEnd++;
                }
                if (row.Cells.Length == 0 && outIndex >= carryUntil) continue;
                int col = 0;
                for (int i = 0; i < row.Cells.Length; i++) {
                    HtmlTableCell cell = row.Cells[i];
                    if (outIndex < carryUntil) {
                        while (col < MaxColumns && carry[col] > outIndex) col++;
                        if (col + cell.ColSpan > MaxColumns) return null;
                        for (int k = 1; k < cell.ColSpan; k++) {
                            if (carry[col + k] > outIndex) { cell.ColSpan = k; break; }
                        }
                    } else if (col + cell.ColSpan > MaxColumns) return null;
                    cell.RowSpan = ClampRowSpan(cell.RowSpan, r, groupEnd, BlockLines);
                    if (cell.RowSpan > 1) {
                        if (carry == null) carry = buffers.Carry ?? (buffers.Carry = new int[MaxColumns]);
                        int until = outIndex + cell.RowSpan;
                        for (int k = 0; k < cell.ColSpan; k++) carry[col + k] = until;
                        if (until > carryUntil) carryUntil = until;
                    }
                    cell.Row = outIndex;
                    cell.Col = col;
                    col += cell.ColSpan;
                }
                if (col > maxCols) maxCols = col;
                if (recordMap && r != outIndex) rows[outIndex] = row;
                outRows[outIndex++] = new HtmlTableRow { InHead = row.InHead, Cells = row.Cells, SourceStart = row.SourceStart };
            }
            if (outIndex != outRows.Length) Array.Resize(ref outRows, outIndex);
            var model = new HtmlTableModel {
                Caption = captionRuns.Count > 0 ? captionRuns.ToArray() : null,
                Rows = outRows,
                ColumnCount = maxCols
            };
            if (recordMap) visibleMap = BuildVisibleMap(model);
            return model;
        }

        void AppendUnit(HtmlTableVisibleMap map, StringBuilder text, int unitId, int row, int cell,
            HtmlTableRun[] runs, int spanStart, int spanCount) {
            int at = text.Length;
            map.UnitRows[unitId] = row;
            map.UnitCells[unitId] = cell;
            map.UnitTokenStarts[unitId] = at;
            map.UnitTexts[unitId] = RunsPlainText(runs);
            text.Append(map.UnitTexts[unitId]);
            for (int i = spanStart; i < spanStart + spanCount; i++) {
                SpanToken token = spans[i];
                if (token.PlainLength > 0 && !token.Protected) {
                    for (int k = 0; k < token.PlainLength; k++, at++) {
                        map.SourceStarts[at] = token.Start + k;
                        map.SourceEnds[at] = map.MinCoverEnds[at] = token.Start + k + 1;
                        map.UnitIds[at] = unitId;
                    }
                } else {
                    int length = Math.Max(1, token.PlainLength);
                    for (int k = 0; k < length; k++, at++) {
                        map.SourceStarts[at] = token.Start;
                        map.SourceEnds[at] = token.End;
                        map.MinCoverEnds[at] = token.MinCover;
                        map.Protected[at] = token.Protected;
                        map.UnitIds[at] = unitId;
                    }
                }
            }
        }

        HtmlTableVisibleMap BuildVisibleMap(HtmlTableModel model) {
            int count = Math.Max(0, units - 1);
            for (int i = 0; i < spans.Count; i++) count += Math.Max(1, spans[i].PlainLength);
            var map = new HtmlTableVisibleMap {
                OpenerOffset = baseOffset,
                CloserEndOffset = baseOffset + len,
                Source = src,
                Model = model,
                SourceStarts = new int[count],
                SourceEnds = new int[count],
                MinCoverEnds = new int[count],
                Protected = new bool[count],
                UnitIds = new int[count],
                UnitRows = new int[units],
                UnitCells = new int[units],
                UnitTokenStarts = new int[units],
                UnitTexts = new string[units],
                CaptionSourceStart = hasCaption && captionOpenOffset >= 0 && captionSourceEndOffset >= 0 ? baseOffset + captionOpenOffset : -1,
                CaptionSourceEnd = hasCaption && captionOpenOffset >= 0 && captionSourceEndOffset >= 0 ? baseOffset + captionSourceEndOffset : -1
            };
            var text = buffers.Visible ?? (buffers.Visible = new StringBuilder(count));
            text.EnsureCapacity(count);
            int unitId = 0;
            int pendingSepKind = 0;
            int pendingSepStart = 0;
            int pendingSepEnd = 0;
            bool pendingSepFromCaption = false;
            if (captionSpanCount > 0) {
                AppendUnit(map, text, unitId++, -1, -1, model.Caption, captionSpanStart, captionSpanCount);
                map.CaptionTokenCount = text.Length;
                pendingSepKind = 2;
                pendingSepStart = baseOffset + Math.Max(0, captionCloseOffset);
                pendingSepEnd = baseOffset + Math.Max(1, captionCloseEnd);
            }
            int sourceIndex = 0;
            for (int r = 0; r < model.Rows.Length; r++) {
                RawRow row = rows[r];
                for (int c = 0; c < row.Cells.Length; c++) {
                    CellSource cell = cellSources[sourceIndex++];
                    if (cell.SpanCount == 0) continue;
                    if (pendingSepKind > 0) {
                        int at = text.Length;
                        if (pendingSepFromCaption) map.CaptionImplicitRowSep = at;
                        map.SourceStarts[at] = pendingSepStart;
                        map.SourceEnds[at] = map.MinCoverEnds[at] = pendingSepEnd;
                        map.Protected[at] = true;
                        map.UnitIds[at] = -1;
                        text.Append(pendingSepKind >= 2 ? '\n' : ' ');
                    }
                    AppendUnit(map, text, unitId++, r, c, row.Cells[c].Runs, cell.SpanStart, cell.SpanCount);
                    pendingSepKind = 1;
                    pendingSepStart = baseOffset + Math.Max(0, cell.CloseTagOffset);
                    pendingSepEnd = baseOffset + Math.Max(1, cell.CloseTagEnd);
                    pendingSepFromCaption = false;
                }
                if (text.Length > 0 && pendingSepKind < 2) {
                    pendingSepKind = 2;
                    pendingSepStart = baseOffset + Math.Max(0, row.CloseTagOffset);
                    pendingSepEnd = baseOffset + Math.Max(1, row.CloseTagEnd);
                    pendingSepFromCaption = row.ClosedByCaption;
                }
            }
            map.Text = text.ToString();
            int[] starts = map.SourceStarts;
            for (int i = 1; i < starts.Length; i++) {
                if (starts[i] < starts[i - 1]) { map.OutOfOrder = true; break; }
            }
            if (map.OutOfOrder) {
                int[] sourceOrder = new int[starts.Length];
                for (int i = 0; i < sourceOrder.Length; i++) sourceOrder[i] = i;
                Array.Sort(sourceOrder, delegate(int a, int b) {
                    int cmp = starts[a].CompareTo(starts[b]);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
                map.SourceOrder = sourceOrder;
            }
            return map;
        }
    }
}

internal sealed class HtmlTableLayout {
    internal const double MinimumWidth = 80;
    const double padX = 10.5, padY = 6.5, topMargin = 4, bottomMargin = 4;
    internal const int ActiveLimit = 24;
    internal bool Natural;
    Measurements metrics;
    Grid grid;
    MarkdownLivePreview.Palette colors;
    bool dark;
    internal Drawing Drawing { get { return metrics.Paint(this); } }
    internal double Width, Height;

    internal int RowSourceStart(double y) {
        int r = 0;
        while (r + 2 < grid.RowY.Length && y >= grid.RowY[r + 1]) r++;
        return r < metrics.Model.Rows.Length ? metrics.Model.Rows[r].SourceStart : 0;
    }

    internal bool IsReleased { get { return metrics == null || metrics.Link == null; } }
    internal void Touch() { metrics.Touch(); }
    internal void ReleaseDrawing() { metrics.ReleaseDrawing(); }
    internal void Release() { metrics.Release(); }

    static Pen MakeRulePen(byte r, byte g, byte b) {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        var pen = new Pen(brush, 0.5);
        pen.Freeze();
        return pen;
    }

    static readonly Pen LightRulePen = MakeRulePen(0xAD, 0xB8, 0xC6);
    static readonly Pen DarkRulePen = MakeRulePen(0x70, 0x7C, 0x8E);

    internal struct RunKey : IEquatable<RunKey> {
        internal readonly HtmlTableRun[] Runs;
        internal readonly bool Th, Caption;
        internal readonly TextAlignment Alignment;

        internal RunKey(HtmlTableRun[] runs, HtmlTableCell cell) {
            Runs = runs;
            Th = cell != null && cell.IsTh;
            Caption = cell == null;
            Alignment = Caption || cell.Align == HtmlTableAlign.Center || (cell.Align == HtmlTableAlign.None && Th)
                ? TextAlignment.Center : cell.Align == HtmlTableAlign.Right ? TextAlignment.Right : TextAlignment.Left;
        }

        public bool Equals(RunKey other) {
            if (Th != other.Th || Caption != other.Caption || Alignment != other.Alignment) return false;
            if (Runs == other.Runs) return true;
            if (Runs == null || other.Runs == null || Runs.Length != other.Runs.Length) return false;
            for (int i = 0; i < Runs.Length; i++) {
                HtmlTableRun a = Runs[i], b = other.Runs[i];
                if (a.Text != b.Text || a.Break != b.Break || a.Bold != b.Bold || a.Italic != b.Italic ||
                    a.Code != b.Code || a.Strike != b.Strike || a.Underline != b.Underline) return false;
            }
            return true;
        }

        public override bool Equals(object obj) { return obj is RunKey && Equals((RunKey)obj); }

        public override int GetHashCode() {
            int hash = (int)Alignment | (Th ? 4 : 0) | (Caption ? 8 : 0);
            if (Runs != null) {
                for (int i = 0; i < Runs.Length; i++) {
                    HtmlTableRun run = Runs[i];
                    int style = (run.Bold ? 1 : 0) | (run.Italic ? 2 : 0) | (run.Code ? 4 : 0) |
                        (run.Strike ? 8 : 0) | (run.Underline ? 16 : 0) | (run.Break ? 32 : 0);
                    hash = unchecked(hash * 31 + style + (run.Text == null ? 0 : run.Text.GetHashCode()));
                }
            }
            return hash;
        }
    }

    internal sealed class TextPool {
        readonly Dictionary<RunKey, CellMeasure> texts = new Dictionary<RunKey, CellMeasure>();
        readonly LinkedList<Measurements> active = new LinkedList<Measurements>();
        readonly string family;
        internal readonly CultureInfo Culture;
        internal readonly Typeface Face;
        internal readonly FontFamily CodeFamily;
        internal readonly double Em, Dip, EmptyHeight, DefaultWidth;
        internal readonly TextTrimming DefaultTrimming;

        internal TextPool(string family, double fontSize, double dip) {
            this.family = family;
            Culture = CultureInfo.CurrentCulture;
            Em = Math.Max(6, fontSize);
            Dip = dip;
            CodeFamily = MarkdownLivePreview.InlineCodeFamily;
            Face = new Typeface(new FontFamily(string.IsNullOrEmpty(family) ? "Malgun Gothic" : family),
                FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var empty = CreateText(" ");
            EmptyHeight = Math.Max(Em, empty.Height);
            DefaultWidth = empty.MaxTextWidth;
            DefaultTrimming = empty.Trimming;
        }

        internal bool Matches(string name, double size, double dip) {
            return family == name && Em == Math.Max(6, size) && Dip == dip &&
                Culture.Equals(CultureInfo.CurrentCulture) && CodeFamily == MarkdownLivePreview.InlineCodeFamily;
        }

        internal FormattedText CreateText(string text) {
            return new FormattedText(text, Culture, FlowDirection.LeftToRight, Face, Em, Brushes.Black,
                (NumberSubstitution)null, TextFormattingMode.Display, Dip);
        }

        internal CellMeasure Acquire(RunKey key, ref PlainSource source) {
            CellMeasure measure;
            if (!texts.TryGetValue(key, out measure)) {
                bool plain = !key.Th && !key.Caption && key.Runs != null && key.Runs.Length == 1;
                if (plain) {
                    HtmlTableRun run = key.Runs[0];
                    plain = !run.Break && !run.Bold && !run.Italic && !run.Code && !run.Strike && !run.Underline
                        && !string.IsNullOrEmpty(run.Text);
                }
                if (plain && source == null) source = new PlainSource(this);
                measure = new CellMeasure(this, key, plain ? source : null);
                texts.Add(key, measure);
            }
            measure.Users++;
            return measure;
        }

        internal void Release(CellMeasure measure) {
            if (--measure.Users == 0) texts.Remove(measure.Key);
        }

        internal Measurements Resolve(HtmlTableModel model, Predicate<HtmlTableModel> canEvict = null) {
            Measurements current = model.Intrinsic;
            if (current != null && current.Pool == this) {
                current.Touch();
                return current;
            }
            if (active.Count >= ActiveLimit) {
                for (LinkedListNode<Measurements> node = active.Last; node != null; node = node.Previous) {
                    if (canEvict != null && !canEvict(node.Value.Model)) continue;
                    node.Value.Release();
                    break;
                }
            }
            current = new Measurements(model, this);
            current.Link = active.AddFirst(current);
            try { current.Measure(); }
            catch { current.Release(); throw; }
            model.Intrinsic = current;
            return current;
        }

        internal void Trim(Predicate<HtmlTableModel> canEvict) {
            for (LinkedListNode<Measurements> node = active.Last; node != null && active.Count > ActiveLimit; ) {
                LinkedListNode<Measurements> prev = node.Previous;
                if (canEvict == null || canEvict(node.Value.Model)) node.Value.Release();
                node = prev;
            }
        }

        internal void Clear() {
            while (active.Last != null) active.Last.Value.Release();
        }
    }

    internal sealed class PlainSource : TextSource, IDisposable {
        sealed class Run : TextRunProperties {
            readonly TextPool pool;
            internal Run(TextPool pool) { this.pool = pool; PixelsPerDip = pool.Dip; }
            public override Typeface Typeface { get { return pool.Face; } }
            public override double FontRenderingEmSize { get { return pool.Em; } }
            public override double FontHintingEmSize { get { return pool.Em; } }
            public override Brush ForegroundBrush { get { return Brushes.Black; } }
            public override Brush BackgroundBrush { get { return null; } }
            public override TextDecorationCollection TextDecorations { get { return null; } }
            public override TextEffectCollection TextEffects { get { return null; } }
            public override CultureInfo CultureInfo { get { return pool.Culture; } }
        }
        sealed class Paragraph : TextParagraphProperties {
            readonly Run run;
            internal Paragraph(Run run) { this.run = run; }
            public override FlowDirection FlowDirection { get { return FlowDirection.LeftToRight; } }
            public override TextAlignment TextAlignment { get { return TextAlignment.Left; } }
            public override double LineHeight { get { return 0; } }
            public override bool FirstLineInParagraph { get { return true; } }
            public override TextRunProperties DefaultTextRunProperties { get { return run; } }
            public override TextWrapping TextWrapping { get { return TextWrapping.WrapWithOverflow; } }
            public override TextMarkerProperties TextMarkerProperties { get { return null; } }
            public override double Indent { get { return 0; } }
        }
        readonly Paragraph paragraph;
        readonly TextFormatter formatter;
        readonly TextPool pool;
        GlyphTypeface nominal;
        System.Collections.BitArray substitutions;
        Dictionary<char, double> advances;
        HashSet<int> calibrated;
        Dictionary<string, CellMeasure> patterns;
        double digitAdvance, digitDesign;
        bool checkedFace;
        double commonHeight;
        string text;
        internal PlainSource(TextPool pool) {
            this.pool = pool;
            PixelsPerDip = pool.Dip;
            paragraph = new Paragraph(new Run(pool));
            formatter = TextFormatter.Create(TextFormattingMode.Display);
        }
        public override TextRun GetTextRun(int index) {
            if (index >= text.Length) return new TextEndOfParagraph(1);
            return new TextCharacters(text, index, text.Length - index, paragraph.DefaultTextRunProperties);
        }
        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit) {
            int count = Math.Min(limit, text.Length);
            return new TextSpan<CultureSpecificCharacterBufferRange>(count, new CultureSpecificCharacterBufferRange(
                paragraph.DefaultTextRunProperties.CultureInfo, new CharacterBufferRange(text, 0, count)));
        }
        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) { return index; }
        void CheckFace() {
            checkedFace = true;
            if (pool.Dip != 1 || pool.Culture.TextInfo.IsRightToLeft) return;
            var digits = pool.Culture.NumberFormat.NativeDigits;
            for (int i = 0; i < digits.Length; i++)
                if (digits[i].Length != 1 || digits[i][0] != '0' + i) return;
            GlyphTypeface face;
            if (!pool.Face.TryGetGlyphTypeface(out face)) return;
            substitutions = MarkdownLivePreview.HtmlFontCoverage(face);
            if (substitutions == null) return;
            advances = new Dictionary<char, double>();
            calibrated = new HashSet<int>();
            nominal = face;
        }
        double Advance(char c) {
            ushort glyph;
            if (!nominal.CharacterToGlyphMap.TryGetValue(c, out glyph) || glyph == 0 ||
                glyph >= substitutions.Length || substitutions[glyph]) return 0;
            text = c.ToString();
            using (var line = formatter.FormatLine(this, 0, 0, paragraph, null)) {
                double width = line.WidthIncludingTrailingWhitespace;
                if (!(width > 0) || width != Math.Truncate(width) || commonHeight != 0 && commonHeight != line.Height) return 0;
                var runs = line.GetIndexedGlyphRuns();
                if (runs == null) return 0;
                GlyphRun run = null;
                foreach (var r in runs) {
                    if (run != null) return 0;
                    run = r.GlyphRun;
                }
                if (run == null || run.GlyphTypeface.FontUri != nominal.FontUri ||
                    run.GlyphTypeface.StyleSimulations != nominal.StyleSimulations ||
                    run.GlyphIndices.Count != 1 || run.GlyphIndices[0] != glyph ||
                    run.AdvanceWidths.Count != 1 || run.AdvanceWidths[0] != width) return 0;
                commonHeight = line.Height;
                return width;
            }
        }
        bool NominalWidth(string value, out double width) {
            width = 0;
            if (!checkedFace) CheckFace();
            if (nominal == null) return false;
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                double advance;
                if (!advances.TryGetValue(c, out advance)) {
                    if (!MarkdownLivePreview.HtmlMeasureCharacter(c) || advances.Count >= MarkdownLivePreview.Session.CellCacheLimit) return false;
                    advance = Advance(c);
                    advances.Add(c, advance);
                }
                if (advance <= 0) return false;
                width += advance;
            }
            return true;
        }
        internal CellMeasure WrapPeer(string value, CellMeasure current) {
            if (nominal == null || value.IndexOf(' ') < 0) return null;
            char[] pattern = null;
            int words = 1;
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                if (c == ' ') { words++; continue; }
                if (c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z') continue;
                if (c < '0' || c > '9') return null;
                if (i > 0 && value[i - 1] != ' ' && (value[i - 1] < '0' || value[i - 1] > '9')) return null;
                if (i + 1 < value.Length && value[i + 1] != ' ' && (value[i + 1] < '0' || value[i + 1] > '9')) return null;
                double advance;
                if (!advances.TryGetValue(c, out advance)) {
                    if (advances.Count >= MarkdownLivePreview.Session.CellCacheLimit) return null;
                    advance = Advance(c);
                    advances.Add(c, advance);
                }
                if (advance <= 0) return null;
                double design = nominal.AdvanceWidths[nominal.CharacterToGlyphMap[c]];
                if (digitAdvance == 0) { digitAdvance = advance; digitDesign = design; }
                if (advance != digitAdvance || design != digitDesign) return null;
                if (pattern == null) pattern = value.ToCharArray();
                pattern[i] = '0';
            }
            if (pattern == null) return null;
            if (patterns == null) patterns = new Dictionary<string, CellMeasure>(StringComparer.Ordinal);
            string key = new string(pattern);
            CellMeasure peer;
            if (patterns.TryGetValue(key, out peer)) {
                if (peer.NaturalWidth != current.NaturalWidth || peer.NaturalHeight != current.NaturalHeight) return null;
                peer.WrapMembers++;
                return peer;
            }
            current.WordCount = words;
            current.WrapMembers = 1;
            patterns.Add(key, current);
            return current;
        }
        internal bool Measure(string value, out double width, out double height) {
            double predicted;
            bool simple = NominalWidth(value, out predicted);
            if (simple && calibrated.Contains(value.Length)) {
                width = predicted;
                height = commonHeight;
                return true;
            }
            text = value;
            using (var line = formatter.FormatLine(this, 0, 0, paragraph, null)) {
                width = Math.Ceiling(line.WidthIncludingTrailingWhitespace);
                height = line.Height;
                bool complete = line.Length > value.Length || line.Length == value.Length && line.NewlineLength == 0;
                if (simple) {
                    if (complete && predicted == width && commonHeight == height) calibrated.Add(value.Length);
                    else nominal = null;
                }
                return complete;
            }
        }
        public void Dispose() { formatter.Dispose(); }
    }

    internal sealed class CellMeasure {
        struct WrapRange {
            internal double Min, Max, Height;
        }

        internal readonly RunKey Key;
        internal int Users;
        readonly TextPool pool;
        readonly string plain;
        readonly CellMeasure wrapPeer;
        internal int WordCount, WrapMembers;
        internal double NaturalHeight { get { return naturalHeight; } }
        internal DrawingGroup Ink { get { return ink; } }
        double sampledWidth, canonicalWidth;
        Rect[] wordStarts;
        internal readonly bool HasText;
        FormattedText formatted;
        internal readonly double NaturalWidth;
        int[] codeStarts, codeLengths;
        readonly double naturalHeight;
        double minimum;
        WrapRange lastWrap;
        WrapRange[] wraps;
        int wrapCount;
        Brush foreground = Brushes.Black, inkCodeBg;
        DrawingGroup ink;
        double inkWidth;
        Rect inkBounds;

        internal CellMeasure(TextPool pool, RunKey key, PlainSource source = null) {
            this.pool = pool;
            Key = key;
            plain = HtmlTableModel.RunsPlainText(key.Runs);
            if (plain.Length == 0) return;
            HasText = true;
            if (source != null && source.Measure(plain, out NaturalWidth, out naturalHeight)) {
                if (key.Alignment == TextAlignment.Left) wrapPeer = source.WrapPeer(plain, this);
                return;
            }
            formatted = MakeText(pool, Key.Runs, plain, Key.Th, out codeStarts, out codeLengths);
            NaturalWidth = Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
            naturalHeight = formatted.Height;
        }

        internal FormattedText EnsureFormatted() {
            if (formatted == null && HasText) {
                formatted = MakeText(pool, Key.Runs, plain, Key.Th, out codeStarts, out codeLengths);
                foreground = Brushes.Black;
            }
            return formatted;
        }

        internal void ReleaseHeavy() {
            formatted = null;
            ink = null;
            wordStarts = null;
            sampledWidth = 0;
            if (wrapPeer != null && wrapPeer != this && wrapPeer.Users == 0) wrapPeer.ReleaseHeavy();
        }

        internal double NatWidth { get { return Math.Max(padX * 2 + 8, NaturalWidth + padX * 2); } }

        internal double Minimum(double em) {
            if (wrapPeer != null && wrapPeer != this) return wrapPeer.Minimum(em);
            if (minimum > 0) return minimum;
            if (NaturalWidth <= em) return Math.Min(NatWidth, padX * 2 + em);
            FormattedText ft = EnsureFormatted();
            if (ft.MaxTextWidth != pool.DefaultWidth) ft.MaxTextWidth = pool.DefaultWidth;
            if (ft.Trimming != pool.DefaultTrimming) ft.Trimming = pool.DefaultTrimming;
            if (ft.TextAlignment != TextAlignment.Left) ft.TextAlignment = TextAlignment.Left;
            minimum = Math.Min(NatWidth, Math.Max(Math.Ceiling(ft.MinWidth) + padX * 2, padX * 2 + em));
            return minimum;
        }

        internal void SetForeground(Brush brush) {
            FormattedText ft = EnsureFormatted();
            if (foreground == brush) return;
            ft.SetForegroundBrush(brush);
            foreground = brush;
            ink = null;
        }

        internal void SetWidth(double width) {
            FormattedText ft = EnsureFormatted();
            if (ft.MaxTextWidth != width) ft.MaxTextWidth = width;
            if (!Key.Caption && ft.Trimming != TextTrimming.None) ft.Trimming = TextTrimming.None;
            if (ft.TextAlignment != Key.Alignment) ft.TextAlignment = Key.Alignment;
        }

        internal double HeightAt(double width) {
            if (width >= NaturalWidth) return naturalHeight;
            if (wrapPeer != null && wrapPeer != this) return wrapPeer.HeightAt(width);
            if (width >= lastWrap.Min && width <= lastWrap.Max) return lastWrap.Height;
            for (int i = wrapCount - 1; i >= 0; i--) {
                if (width >= wraps[i].Min && width <= wraps[i].Max) return wraps[i].Height;
            }
            SetWidth(width);
            FormattedText ft = EnsureFormatted();
            double height = ft.Height;
            double actual = ft.WidthIncludingTrailingWhitespace;
            double min = Key.Caption ? width : Math.Min(width, actual + 0.0001);
            double max = width;
            if (lastWrap.Max == 0) {
                lastWrap = new WrapRange { Min = min, Max = max, Height = height };
                return height;
            }
            if (wraps == null) {
                wraps = new WrapRange[12];
                wraps[wrapCount++] = lastWrap;
            }
            int kept = 0;
            for (int i = 0; i < wrapCount; i++) {
                WrapRange item = wraps[i];
                if (item.Height == height && item.Max >= min && item.Min <= max) {
                    min = Math.Min(min, item.Min);
                    max = Math.Max(max, item.Max);
                } else wraps[kept++] = item;
            }
            if (kept == wraps.Length) Array.Copy(wraps, 1, wraps, 0, --kept);
            wraps[kept] = lastWrap = new WrapRange { Min = min, Max = max, Height = height };
            wrapCount = kept + 1;
            return height;
        }

        double CanonicalWidth(double width) {
            if (width == sampledWidth) return canonicalWidth;
            if (WrapMembers < WordCount || width < Minimum(pool.Em) - padX * 2) return width;
            SetWidth(width);
            FormattedText ft = EnsureFormatted();
            bool same = wordStarts != null;
            if (wordStarts == null) wordStarts = new Rect[WordCount];
            for (int i = 0, word = 0; i < plain.Length; i++, word++) {
                int start = i;
                while (i < plain.Length && plain[i] != ' ') i++;
                if (i == start) continue;
                Geometry geometry = ft.BuildHighlightGeometry(new Point(), start, i - start);
                Rect bounds = geometry == null ? Rect.Empty : geometry.Bounds;
                if (bounds.Height != naturalHeight) { wordStarts = null; return canonicalWidth = sampledWidth = width; }
                if (bounds != wordStarts[word]) same = false;
                wordStarts[word] = bounds;
            }
            sampledWidth = width;
            if (!same) canonicalWidth = width;
            return canonicalWidth;
        }
        double PaintWidth(double boxWidth) {
            if (NatWidth <= boxWidth && Key.Alignment == TextAlignment.Left) return pool.DefaultWidth;
            double width = Math.Max(4, boxWidth - padX * 2);
            return wrapPeer == null ? width : wrapPeer.CanonicalWidth(width);
        }
        internal bool CanTranslate(DrawingGroup previous, double oldWidth, double width, double height, Brush fg, Brush codeBg) {
            if (!HasText) return true;
            if (ink == null || previous != ink || foreground != fg || inkCodeBg != codeBg || PaintWidth(width) != inkWidth) return false;
            if (oldWidth == width) return true;
            double inset = Padding(width);
            return Padding(oldWidth) == inset && new Rect(-inset, -padY, Math.Min(width, oldWidth), height).Contains(inkBounds);
        }
        internal void Paint(DrawingContext dc, Rect rect, Brush fg, Brush codeBg) {
            double width = PaintWidth(rect.Width);
            if (ink == null || inkWidth != width || inkCodeBg != codeBg || foreground != fg) {
                SetForeground(fg);
                SetWidth(width);
                FormattedText ft = EnsureFormatted();
                var content = new DrawingGroup();
                using (DrawingContext text = content.Open()) {
                    if (codeStarts != null && codeBg != null) {
                        for (int k = 0; k < codeStarts.Length; k++) {
                            Geometry hi = ft.BuildHighlightGeometry(new Point(), codeStarts[k], codeLengths[k]);
                            if (hi != null) text.DrawGeometry(codeBg, null, hi);
                        }
                    }
                    text.DrawText(ft, new Point());
                }
                content.Freeze();
                ink = content;
                inkBounds = content.Bounds;
                inkWidth = width;
                inkCodeBg = codeBg;
            }
            double inset = Padding(rect.Width);
            var bounds = new Rect(-inset, -padY, rect.Width, rect.Height);
            bool clip = !bounds.Contains(inkBounds);
            dc.PushTransform(new TranslateTransform(rect.X + inset, rect.Y + padY));
            if (clip) dc.PushClip(new RectangleGeometry(bounds));
            dc.DrawDrawing(ink);
            if (clip) dc.Pop();
            dc.Pop();
        }
    }

    static double Padding(double width) {
        return Math.Min(padX, Math.Max(0, (width - 4) / 2));
    }

    static FormattedText MakeText(TextPool pool, HtmlTableRun[] runs, string plainText, bool isTh, out int[] codeStarts, out int[] codeLengths) {
        int codes = 0;
        if (runs != null) {
            for (int i = 0; i < runs.Length; i++) {
                HtmlTableRun r = runs[i];
                if (r.Code && !r.Break && !string.IsNullOrEmpty(r.Text)) codes++;
            }
        }
        codeStarts = codes > 0 ? new int[codes] : null;
        codeLengths = codes > 0 ? new int[codes] : null;
        var ft = pool.CreateText(plainText);
        if (isTh && plainText.Length > 0) ft.SetFontWeight(FontWeights.Bold, 0, plainText.Length);
        if (runs != null && plainText.Length > 0) {
            int offset = 0, code = 0;
            for (int i = 0; i < runs.Length; i++) {
                HtmlTableRun r = runs[i];
                if (r.Break) { offset += 1; continue; }
                if (string.IsNullOrEmpty(r.Text)) continue;
                int len = r.Text.Length;
                if (r.Bold && !isTh) ft.SetFontWeight(FontWeights.Bold, offset, len);
                if (r.Italic) ft.SetFontStyle(FontStyles.Italic, offset, len);
                if (r.Code) {
                    codeStarts[code] = offset;
                    codeLengths[code++] = len;
                    ft.SetFontFamily(pool.CodeFamily, offset, len);
                }
                if (r.Strike && r.Underline) {
                    var decorations = new TextDecorationCollection();
                    decorations.Add(TextDecorations.Strikethrough[0]);
                    decorations.Add(TextDecorations.Underline[0]);
                    ft.SetTextDecorations(decorations, offset, len);
                } else if (r.Strike) ft.SetTextDecorations(TextDecorations.Strikethrough, offset, len);
                else if (r.Underline) ft.SetTextDecorations(TextDecorations.Underline, offset, len);
                offset += len;
            }
        }
        return ft;
    }

    [ThreadStatic] static WeakReference<TextPool> buildPool;

    internal static void ClearBuildPool() {
        TextPool pool;
        if (buildPool != null && buildPool.TryGetTarget(out pool)) pool.Clear();
        buildPool = null;
    }

    internal static HtmlTableLayout Build(HtmlTableModel model, double availableWidth, string family, double fontSize, MarkdownLivePreview.Palette colors, bool dark, double dip) {
        if (model == null || model.Rows == null || model.Rows.Length == 0 || model.ColumnCount <= 0) return null;
        TextPool pool;
        if (buildPool == null || !buildPool.TryGetTarget(out pool) || !pool.Matches(family, fontSize, dip)) {
            ClearBuildPool();
            pool = new TextPool(family, fontSize, dip);
            buildPool = new WeakReference<TextPool>(pool);
        }
        return pool.Resolve(model).Arrange(availableWidth, colors, dark, null);
    }

    internal sealed class Grid {
        internal double[] ColX, RowY;
        internal double Width, Available;
        internal HtmlTableLayout Placement;

        internal bool Matches(double[] edges, double width) {
            if (Width != width || ColX.Length != edges.Length) return false;
            for (int i = 1; i < edges.Length; i++) if (ColX[i] != edges[i]) return false;
            return true;
        }
    }

    internal sealed class Measurements {
        const int GridLimit = 16;
        struct CellSlot {
            internal HtmlTableCell Cell;
            internal CellMeasure Text;
        }

        internal readonly TextPool Pool;
        internal LinkedListNode<Measurements> Link;
        readonly HtmlTableModel model;
        internal HtmlTableModel Model { get { return model; } }
        readonly List<Grid> grids = new List<Grid>();
        CellSlot[] measures;
        readonly double em;
        double captionNatural;
        readonly int rowCount, colCount;
        double[] colNat, colMin, edges;
        CellMeasure caption;
        HtmlTableLayout drawn;
        Drawing drawing;
        DrawingGroup[] columnInk, cellInk;
        bool simpleGrid = true;
        bool checkSpans, hasRowSpans, cacheDrawing = true;
        Brush drawnForeground, drawnHead, drawnCell, drawnCode;
        double totalNat, totalMin;

        internal Measurements(HtmlTableModel model, TextPool pool) {
            this.model = model;
            Pool = pool;
            em = pool.Em;
            colCount = model.ColumnCount;
            rowCount = model.Rows.Length;
            colMin = new double[colCount];
            colNat = new double[colCount];
            edges = new double[colCount + 1];
            int count = 0;
            for (int r = 0; r < rowCount; r++) count += model.Rows[r].Cells.Length;
            measures = new CellSlot[count];
        }

        internal void Measure() {
            PlainSource source = null;
            try { Measure(ref source); }
            finally { if (source != null) source.Dispose(); }
        }

        void Measure(ref PlainSource source) {
            int index = 0;
            for (int r = 0; r < rowCount; r++) {
                HtmlTableCell[] cells = model.Rows[r].Cells;
                if (cells.Length != colCount) simpleGrid = false;
                for (int i = 0; i < cells.Length; i++) {
                    HtmlTableCell cell = cells[i];
                    if (cell.Col != i || cell.Row != r || cell.RowSpan != 1 || cell.ColSpan != 1 || cell.IsHeader) simpleGrid = false;
                    CellMeasure text = Pool.Acquire(new RunKey(cell.Runs, cell), ref source);
                    measures[index++] = new CellSlot { Cell = cell, Text = text };
                    if (cell.RowSpan > 1) hasRowSpans = true;
                    if (cell.ColSpan != 1) checkSpans = true;
                    else if (text.NatWidth > colNat[cell.Col]) colNat[cell.Col] = text.NatWidth;
                }
            }
            NaturalColumns();
            if (model.Caption != null && model.Caption.Length > 0) {
                CellMeasure text = Pool.Acquire(new RunKey(model.Caption, null), ref source);
                if (!text.HasText) Pool.Release(text);
                else { caption = text; captionNatural = text.NaturalWidth; }
            }
        }

        internal void Touch() {
            if (Link == null) return;
            cacheDrawing = true;
            LinkedList<Measurements> active = Link.List;
            if (Link == active.First) return;
            active.Remove(Link);
            active.AddFirst(Link);
        }

        internal void ReleaseDrawing() {
            drawn = null;
            drawing = null;
            columnInk = cellInk = null;
            drawnForeground = drawnHead = drawnCell = drawnCode = null;
            if (measures != null)
                for (int i = 0; i < measures.Length; i++)
                    if (measures[i].Text != null) measures[i].Text.ReleaseHeavy();
            if (caption != null) caption.ReleaseHeavy();
        }

        internal void Release() {
            cacheDrawing = false;
            drawn = null;
            drawing = null;
            columnInk = cellInk = null;
            drawnForeground = drawnHead = drawnCell = drawnCode = null;
            if (Link == null) return;
            Link.List.Remove(Link);
            Link = null;
            if (model.Intrinsic == this) model.Intrinsic = null;
            for (int i = 0; i < measures.Length && measures[i].Text != null; i++) Pool.Release(measures[i].Text);
            if (caption != null) Pool.Release(caption);
            measures = null;
            caption = null;
            colNat = colMin = edges = null;
            grids.Clear();
        }

        static double SpanWidth(double[] widths, HtmlTableCell cell) {
            double sum = 0;
            for (int k = 0; k < cell.ColSpan; k++) sum += widths[cell.Col + k];
            return sum;
        }

        static void Expand(double[] widths, HtmlTableCell cell, double sum, double needed) {
            if (needed <= sum) return;
            double add = (needed - sum) / cell.ColSpan;
            for (int k = 0; k < cell.ColSpan; k++) widths[cell.Col + k] += add;
        }

        void NaturalColumns() {
            for (int c = 0; c < colCount; c++) colMin[c] = Math.Min(colNat[c], padX * 2 + em);
            if (checkSpans) for (int i = 0; i < measures.Length; i++) {
                HtmlTableCell cell = measures[i].Cell;
                if (cell.ColSpan <= 1) continue;
                Expand(colNat, cell, SpanWidth(colNat, cell), measures[i].Text.NatWidth);
            }
            for (int c = 0; c < colCount; c++) {
                colNat[c] = Math.Max(colNat[c], padX * 2 + 8);
                totalNat += colNat[c];
            }
        }

        bool SpansMayGrow() {
            // A spanning minimum can raise a narrow column even when the table fits.
            for (int i = 0; i < measures.Length; i++) {
                HtmlTableCell cell = measures[i].Cell;
                if (cell.ColSpan <= 1) continue;
                CellMeasure cm = measures[i].Text;
                double floor = SpanWidth(colMin, cell);
                if (cm.NatWidth <= floor) continue;
                double limit = double.PositiveInfinity;
                for (int c = cell.Col; c < cell.Col + cell.ColSpan; c++)
                    limit = Math.Min(limit, colNat[c] + (floor - colMin[c]));
                if (cm.NatWidth >= limit && cm.Minimum(em) >= limit) return true;
            }
            return false;
        }

        void MinimumColumns() {
            for (int i = 0; i < measures.Length; i++) {
                HtmlTableCell cell = measures[i].Cell;
                CellMeasure cm = measures[i].Text;
                int c = cell.Col;
                if (cell.ColSpan == 1 && cm.NatWidth > colMin[c])
                    colMin[c] = Math.Max(colMin[c], cm.Minimum(em));
            }
            for (int i = 0; i < measures.Length; i++) {
                HtmlTableCell cell = measures[i].Cell;
                if (cell.ColSpan <= 1) continue;
                CellMeasure cm = measures[i].Text;
                double sum = SpanWidth(colMin, cell);
                if (cm.NatWidth > sum) Expand(colMin, cell, sum, cm.Minimum(em));
            }
            totalNat = 0;
            for (int c = 0; c < colCount; c++) {
                colMin[c] = Math.Max(colMin[c], padX * 2 + 8);
                colNat[c] = Math.Max(colNat[c], colMin[c]);
                totalMin += colMin[c];
                totalNat += colNat[c];
            }
        }

        double[] Columns(double avail) {
            if (totalMin == 0 && (totalNat > avail || (checkSpans && SpansMayGrow()))) MinimumColumns();
            checkSpans = false;
            double extra = avail - totalMin;
            double diff = totalNat - totalMin;
            for (int c = 0; c < colCount; c++) {
                double width;
                if (totalNat <= avail) width = Math.Ceiling(colNat[c]);
                else if (totalMin <= avail) width = Math.Floor(colMin[c] + (diff > 0 ? extra * (colNat[c] - colMin[c]) / diff : 0));
                else width = Math.Max(12, Math.Floor(avail * (colMin[c] / totalMin)));
                edges[c + 1] = edges[c] + width;
            }
            return edges;
        }

        internal HtmlTableLayout Arrange(double availableWidth, MarkdownLivePreview.Palette colors, bool dark, HtmlTableLayout previous) {
            double avail = Math.Max(MinimumWidth, availableWidth);
            Grid found = null;
            for (int i = grids.Count - 1; i >= 0; i--) {
                if (grids[i].Available != avail) continue;
                found = grids[i];
                if (i != grids.Count - 1) grids.RemoveAt(i);
                break;
            }
            if (found == null) {
                double[] colX = Columns(avail);
                double tableWidth = colX[colCount];
                double width = caption == null ? tableWidth : Math.Max(40, Math.Max(tableWidth, Math.Min(avail, captionNatural)));
                if (previous != null && previous.metrics == this && previous.dark == dark && previous.colors == colors && previous.grid.Matches(colX, width)) return previous;
                for (int i = grids.Count - 1; i >= 0; i--) {
                    if (!grids[i].Matches(colX, width)) continue;
                    found = grids[i];
                    grids.RemoveAt(i);
                    break;
                }
                if (found == null) {
                    found = new Grid { ColX = (double[])colX.Clone(), RowY = Rows(colX, width), Width = width };
                    if (grids.Count == GridLimit) grids.RemoveAt(0);
                }
                found.Available = avail;
            }
            if (grids.Count == 0 || grids[grids.Count - 1] != found) grids.Add(found);
            if (previous != null && previous.dark == dark && previous.colors == colors && previous.grid == found) return previous;
            bool natural = totalNat <= avail && captionNatural <= found.Width;
            HtmlTableLayout placed = found.Placement;
            if (placed != null && placed.dark == dark && placed.colors == colors && placed.Natural == natural) return placed;
#if PROBES
            HtmlTableRender.DiagLayouts++;
#endif
            return found.Placement = new HtmlTableLayout {
                metrics = this, colors = colors, dark = dark, grid = found,
                Width = found.Width, Height = found.RowY[rowCount] + bottomMargin,
                Natural = natural
            };
        }

        double[] Rows(double[] colX, double width) {
            var rowY = new double[rowCount + 1];
            for (int r = 1; r <= rowCount; r++) rowY[r] = Pool.EmptyHeight + padY * 2;
            for (int pass = 0; pass < (hasRowSpans ? 2 : 1); pass++) {
                for (int i = 0; i < measures.Length; i++) {
                    HtmlTableCell cell = measures[i].Cell;
                    if ((cell.RowSpan == 1) != (pass == 0)) continue;
                    double boxW = colX[cell.Col + cell.ColSpan] - colX[cell.Col];
                    double height = measures[i].Text.HeightAt(Math.Max(4, boxW - padX * 2));
                    double need = Math.Ceiling(Math.Max(Pool.EmptyHeight, height) + padY * 2);
                    int row = cell.Row + 1;
                    if (cell.RowSpan == 1) {
                        if (need > rowY[row]) rowY[row] = need;
                        continue;
                    }
                    double sum = 0;
                    for (int k = 0; k < cell.RowSpan; k++) sum += rowY[row + k];
                    if (need > sum) {
                        double add = (need - sum) / cell.RowSpan;
                        for (int k = 0; k < cell.RowSpan; k++) rowY[row + k] += add;
                    }
                }
            }
            rowY[0] = topMargin;
            if (caption != null) rowY[0] += Math.Ceiling(caption.HeightAt(width)) + 4;
            for (int r = 1; r <= rowCount; r++) rowY[r] = rowY[r - 1] + Math.Ceiling(rowY[r]);
            return rowY;
        }

        static void Outline(StreamGeometryContext lines, Rect rect) {
            lines.BeginFigure(rect.TopLeft, false, true);
            lines.LineTo(rect.TopRight, true, false);
            lines.LineTo(rect.BottomRight, true, false);
            lines.LineTo(rect.BottomLeft, true, false);
        }

        void PaintColumns(DrawingContext dc, Grid grid, double left, Brush fg, Brush codeBg) {
            bool aligned = columnInk != null && drawn != null;
            if (aligned) {
                for (int r = 0; r <= rowCount; r++)
                    if (drawn.grid.RowY[r] != grid.RowY[r]) { aligned = false; break; }
            }
            if (columnInk == null) {
                columnInk = new DrawingGroup[colCount];
                cellInk = new DrawingGroup[measures.Length];
            }
            for (int c = 0; c < colCount; c++) {
                double width = grid.ColX[c + 1] - grid.ColX[c];
                bool reuse = aligned;
                if (reuse) {
                    double previous = drawn.grid.ColX[c + 1] - drawn.grid.ColX[c];
                    for (int r = 0, i = c; r < rowCount; r++, i += colCount) {
                        if (!measures[i].Text.CanTranslate(cellInk[i], previous, width, grid.RowY[r + 1] - grid.RowY[r], fg, codeBg)) {
                            reuse = false;
                            break;
                        }
                    }
                }
                if (!reuse) {
                    var column = new DrawingGroup();
                    using (DrawingContext cells = column.Open()) {
                        for (int r = 0, i = c; r < rowCount; r++, i += colCount) {
                            CellMeasure text = measures[i].Text;
                            if (!text.HasText) continue;
                            text.Paint(cells, new Rect(0, grid.RowY[r], width, grid.RowY[r + 1] - grid.RowY[r]), fg, codeBg);
                            cellInk[i] = text.Ink;
                        }
                    }
                    column.Freeze();
                    columnInk[c] = column;
                }
                dc.PushTransform(new TranslateTransform(left + grid.ColX[c], 0));
                dc.DrawDrawing(columnInk[c]);
                dc.Pop();
            }
        }
        internal Drawing Paint(HtmlTableLayout layout) {
            Grid grid = layout.grid;
            MarkdownLivePreview.Palette colors = layout.colors;
            Brush fg = colors != null && colors.Foreground != null ? colors.Foreground : (layout.dark ? Brushes.White : Brushes.Black);
            Brush headBg = colors != null ? colors.TableHead : null;
            Brush cellBg = colors != null ? colors.TableCell : null;
            Brush codeBg = colors != null ? colors.InlineCode : null;
            if (drawn != null && drawn.grid == grid && drawn.dark == layout.dark && drawnForeground == fg
                && drawnHead == headBg && drawnCell == cellBg && drawnCode == codeBg) return drawing;
            double[] colX = grid.ColX, rowY = grid.RowY;
            double tableWidth = colX[colCount];
            double tableLeft = Math.Max(0, Math.Floor((grid.Width - tableWidth) / 2));
            var group = new DrawingGroup();
            var rules = new StreamGeometry();
            using (DrawingContext dc = group.Open()) {
                CellMeasure title = caption;
                if (measures == null && model.Caption != null && model.Caption.Length > 0)
                    title = new CellMeasure(Pool, new RunKey(model.Caption, null));
                if (title != null && title.HasText) {
                    title.SetForeground(fg);
                    title.SetWidth(grid.Width);
                    dc.DrawText(title.EnsureFormatted(), new Point(0, topMargin));
                }
                bool columns = simpleGrid && measures != null && cellBg == null && cacheDrawing;
                if (columns) PaintColumns(dc, grid, tableLeft, fg, codeBg);
                else columnInk = cellInk = null;
                using (StreamGeometryContext lines = rules.Open()) {
                    int index = 0;
                    for (int r = 0; r < rowCount; r++) {
                        HtmlTableCell[] cells = model.Rows[r].Cells;
                        for (int i = 0; i < cells.Length; i++, index++) {
                            HtmlTableCell cell = cells[i];
                            CellMeasure cm = measures != null ? measures[index].Text : new CellMeasure(Pool, new RunKey(cell.Runs, cell));
                            double x = tableLeft + colX[cell.Col];
                            double y = rowY[cell.Row];
                            double w = colX[cell.Col + cell.ColSpan] - colX[cell.Col];
                            double h = rowY[cell.Row + cell.RowSpan] - y;
                            var rect = new Rect(x, y, w, h);
                            Brush bg = cell.IsHeader ? headBg : cellBg;
                            if (bg != null) dc.DrawRectangle(bg, null, rect);
                            if (!columns && cm.HasText) cm.Paint(dc, rect, fg, codeBg);
                            Outline(lines, rect);
                        }
                    }
                    Outline(lines, new Rect(tableLeft, rowY[0], tableWidth, rowY[rowCount] - rowY[0]));
                }
                rules.Freeze();
                dc.DrawGeometry(null, layout.dark ? DarkRulePen : LightRulePen, rules);
            }
            group.Freeze();
            if (cacheDrawing) {
                drawn = layout;
                drawing = group;
                drawnForeground = fg;
                drawnHead = headBg;
                drawnCell = cellBg;
                drawnCode = codeBg;
            }
            return group;
        }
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
        if (layout == null) return;
        Drawing drawing = layout.Drawing;
        drawingContext.PushTransform(new TranslateTransform(origin.X, origin.Y - layout.Height));
        drawingContext.DrawDrawing(drawing);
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
    [ThreadStatic] static WeakReference<GlyphTypeface> htmlMeasuredFace;
    [ThreadStatic] static System.Collections.BitArray htmlMeasuredCoverage;
    internal static System.Collections.BitArray HtmlFontCoverage(GlyphTypeface face) {
        GlyphTypeface previous;
        if (htmlMeasuredFace != null && htmlMeasuredFace.TryGetTarget(out previous) && previous == face)
            return htmlMeasuredCoverage;
        htmlMeasuredFace = new WeakReference<GlyphTypeface>(face);
        return htmlMeasuredCoverage = FontCoverage.TryRead(face);
    }
    internal static bool HtmlMeasureCharacter(char c) {
        return c >= ' ' && c <= '~' || NominalRuns.Group(c) >= 4;
    }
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
            internal LinkedListNode<HtmlTableBlock> LayoutNode;
            internal double LayoutWidth;
            internal bool LayoutDark;
            internal Color? LayoutTextColor;
            internal bool Dirty, Folded, Wait;
            internal CollapsedLineSection Section;
        }

        Dictionary<DocumentLine, HtmlTableBlock> htmlTables;
        const int HtmlTableIdleLimit = 12;
        LinkedList<HtmlTableBlock> htmlTableLayouts;
        HtmlTableLayout.TextPool htmlTableTexts;
        DispatcherOperation htmlTableIdleEviction;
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
        bool htmlTableEdited;
        bool htmlTableBoundaryEdit;
        List<int> htmlTableBeforeMasks;
        bool htmlTablePreStateKnown, htmlTableLongPlain;
        BlockState htmlTablePreState;
        bool htmlTableEditSeen;
        long htmlTableEditTick;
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
        internal bool HtmlTableAnchorPending { get { return FoldAnchorPending; } }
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
            List<DocumentLine> rejected = null;
            if (changeRemovalLen > changeInsertLen || Document.LineCount < changeOldLineCount) {
                rejected = new List<DocumentLine>();
                blocks.CollectRejectedHtmlTableOpenersAbove(edited, rejected);
                if (rejected.Count == 0) rejected = null;
            }
            if (opener == null) {
                if (!tag) tag = IsHtmlTableTagRange(Document, edited.LineNumber, lastNumber, HtmlTableBoundaryLines);
                if (!tag && sigValid && HtmlTableRangeSignature(Document, edited.LineNumber, lastNumber) != sigBefore) tag = true;
                if (rejected == null && known && !tag) return null;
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
            if (opener == null && rejected == null) return null;
            DocumentLine topmost = opener;
            if (opener != null) blocks.Invalidate(opener.LineNumber);
            if (rejected != null) {
                for (int i = 0; i < rejected.Count; i++) {
                    DocumentLine r = rejected[i];
                    blocks.Invalidate(r.LineNumber);
                    if (topmost == null || r.LineNumber < topmost.LineNumber) topmost = r;
                }
            }
            var dirty = new HashSet<DocumentLine>();
            for (DocumentLine cur = topmost; cur != null && cur.LineNumber < edited.LineNumber; cur = cur.NextLine) {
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

        static bool EditRecentSince(bool seen, long stamp, int debounceMilliseconds) {
            return seen && System.Diagnostics.Stopwatch.GetTimestamp() - stamp < (long)debounceMilliseconds * System.Diagnostics.Stopwatch.Frequency / 1000L;
        }
        void HtmlTableEditing() { htmlTableEditSeen = true; htmlTableEditTick = System.Diagnostics.Stopwatch.GetTimestamp(); }
        bool HtmlTableEditRecent() {
            return EditRecentSince(htmlTableEditSeen, htmlTableEditTick, HtmlTableRender.DebounceMilliseconds);
        }

        void HtmlTableStart() {
            htmlTables = new Dictionary<DocumentLine, HtmlTableBlock>();
            htmlTableLayouts = new LinkedList<HtmlTableBlock>();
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
            HtmlTableClearLayouts();
            HtmlTableLayout.ClearBuildPool();
            htmlTableLayouts = null;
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
            HtmlTableClearLayouts();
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
            DocumentLine closer;
            string text;
            HtmlTableModel model = ParseHtmlTableRange(block.Opener, true, out closer, out text);
            if (closer != null) block.Closer = closer;
            if (model != null) {
                int first = block.Opener.LineNumber, distance = closer.LineNumber - first;
                BlockState after = blocks.After(first);
                if (distance == 0 ? !after.HtmlTableOne : after.HtmlTable != distance || after.HtmlTableStart != block.Opener) {
                    blocks.Invalidate(first);
                    for (DocumentLine line = block.Opener; line != null; line = line.NextLine) {
                        lines.Remove(line);
                        if (line == closer) break;
                    }
                }
            }
            if (model == null || !string.Equals(block.Source, text, StringComparison.Ordinal)) {
                HtmlTableReleaseLayout(block);
                block.Source = model == null ? null : text;
                block.Model = model;
                if (model != null) model.Opener = block.Opener;
            }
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
            if (show && (HtmlTablePending(block) || IsUserCollapsedLine(opener))) show = false;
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
            HtmlTableReleaseLayout(block);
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
            if ((!info.HtmlTable && block == null) || IsUserCollapsedLine(line)) return;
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

        void HtmlTableDropLayout(HtmlTableBlock block) {
            if (block.LayoutNode != null) {
                htmlTableLayouts.Remove(block.LayoutNode);
                block.LayoutNode = null;
            }
            if (block.Layout != null) block.Layout.ReleaseDrawing();
            block.Layout = null;
            block.Source = null;
        }

        void HtmlTableReleaseLayout(HtmlTableBlock block) {
            if (block.LayoutNode != null) {
                htmlTableLayouts.Remove(block.LayoutNode);
                block.LayoutNode = null;
            }
            if (block.Layout != null) block.Layout.Release();
            block.Layout = null;
            block.Source = null;
        }

        void HtmlTableClearLayouts() {
            if (htmlTableIdleEviction != null) { htmlTableIdleEviction.Abort(); htmlTableIdleEviction = null; }
            if (htmlTableLayouts != null)
                while (htmlTableLayouts.First != null) HtmlTableReleaseLayout(htmlTableLayouts.First.Value);
            if (htmlTableTexts != null) { htmlTableTexts.Clear(); htmlTableTexts = null; }
        }

        void HtmlTableTrimLayouts(bool idle) {
            int keep = idle ? HtmlTableIdleLimit : HtmlTableLayout.ActiveLimit;
            LinkedListNode<HtmlTableBlock> node = htmlTableLayouts.Last;
            while (node != null) {
                if (!idle && (htmlTableLayouts.Count <= keep || node == htmlTableLayouts.First)) break;
                HtmlTableBlock block = node.Value;
                node = node.Previous;
                if (block.Opener.IsDeleted) { HtmlTableReleaseLayout(block); continue; }
                if (HtmlTableInViewport(block.Opener)) { block.Layout.Touch(); continue; }
                if (htmlTableLayouts.Count > keep) HtmlTableDropLayout(block);
                else if (idle) {
                    block.Layout.ReleaseDrawing();
                    block.Source = null;
                }
            }
            if (idle && htmlTableTexts != null) htmlTableTexts.Trim(HtmlTableCanEvictModel);
        }

        bool HtmlTableInViewport(DocumentLine opener) {
            if (opener == null || opener.IsDeleted) return false;
            double height = View.ActualHeight;
            if (!(height > 0)) return View.VisualLinesValid && HtmlTableLineVisible(opener.LineNumber);
            double top = View.VerticalOffset, bottom = top + height;
            double y = View.GetVisualTopByDocumentLine(opener.LineNumber);
            return y >= top - 200 && y <= bottom;
        }

        bool HtmlTableCanEvictModel(HtmlTableModel model) {
            return model == null || !HtmlTableInViewport(model.Opener);
        }

        void HtmlTableTouchLayout(HtmlTableBlock block) {
            block.Layout.Touch();
            if (block.LayoutNode == null) block.LayoutNode = htmlTableLayouts.AddFirst(block);
            else if (block.LayoutNode != htmlTableLayouts.First) {
                htmlTableLayouts.Remove(block.LayoutNode);
                htmlTableLayouts.AddFirst(block.LayoutNode);
            }
        }

        void HtmlTableEvictIdle() {
            htmlTableIdleEviction = null;
            if (!disposed && htmlTableLayouts != null && View.VisualLinesValid) HtmlTableTrimLayouts(true);
        }

        void HtmlTableQueueTrim() {
            if (!disposed && htmlTableIdleEviction == null && htmlTableLayouts != null && htmlTableLayouts.Count > 0)
                htmlTableIdleEviction = View.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(HtmlTableEvictIdle));
        }

        HtmlTableLayout HtmlTableLayoutFor(DocumentLine opener, double availableWidth) {
            if (htmlTables == null || opener == null) return null;
            availableWidth = Math.Max(HtmlTableLayout.MinimumWidth, availableWidth);
            HtmlTableBlock block;
            if (!htmlTables.TryGetValue(opener, out block) || block.Model == null || HtmlTablePending(block)) return null;
            double dip = PixelsPerDip();
            if (htmlTableTexts == null || !htmlTableTexts.Matches(Options.Family, Options.FontSize, dip)) {
                if (htmlTableTexts != null) HtmlTableClearLayouts();
                htmlTableTexts = new HtmlTableLayout.TextPool(Options.Family, Options.FontSize, dip);
            }
            bool compatible = block.Layout != null && !block.Layout.IsReleased &&
                block.LayoutDark == Options.Dark &&
                block.LayoutTextColor == Options.TextColor;
            bool sameConstraint = (block.LayoutWidth == HtmlTableLayout.MinimumWidth) == (availableWidth == HtmlTableLayout.MinimumWidth);
            if (compatible && (block.LayoutWidth == availableWidth ||
                (sameConstraint && block.Layout.Natural && block.Layout.Width <= availableWidth))) {
                block.LayoutWidth = availableWidth;
                HtmlTableTouchLayout(block);
                return block.Layout;
            }
            HtmlTableLayout built = htmlTableTexts.Resolve(block.Model, HtmlTableCanEvictModel).Arrange(availableWidth, Colors,
                Options.Dark, compatible && sameConstraint ? block.Layout : null);
            block.Layout = built;
            block.LayoutWidth = availableWidth;
            block.LayoutDark = Options.Dark;
            block.LayoutTextColor = Options.TextColor;
            HtmlTableTouchLayout(block);
            if (htmlTableLayouts.Count > HtmlTableLayout.ActiveLimit) HtmlTableTrimLayouts(false);
            HtmlTableQueueTrim();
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
            HtmlTableQueueTrim();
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
                    if (IsUserCollapsedLine(cur)) return;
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
                if (IsUserCollapsedLine(block.Opener)) continue;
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
                if (IsUserCollapsedLine(block.Opener)) continue;
                HtmlTableFold(block, shows[i]);
                int start = block.Opener.Offset;
                int end = HtmlTableAlive(block.Closer) ? block.Closer.EndOffset : block.Opener.EndOffset;
                View.Redraw(start, Math.Max(0, end - start));
                if (above && (!snapOpenerTop || block.Opener.LineNumber < postAnchor) &&
                    !disposed && HtmlTableAlive(block.Opener) && View.GetVisualLine(block.Opener.LineNumber) == null)
                    View.GetOrConstructVisualLine(block.Opener);
            }
            if (!above || FoldAnchorPending) return;
            View.EnsureVisualLines();
            double after = View.GetVisualTopByDocumentLine(postAnchor) - View.VerticalOffset;
            if (Math.Abs(after - before) <= 0.5) return;
            scrolling = true;
            try { MainWindow.ScrollVerticalPreservingHold(Editor, View.VerticalOffset + (after - before)); }
            finally { scrolling = false; }
        }

        void HtmlTableRowNow(DocumentLine opener) {
            if (disposed || !HtmlTableAlive(opener)) return;
            VisualLine stale = View.GetVisualLine(opener.LineNumber);
            if (stale != null) View.Redraw(stale);
#if PROBES
            if (HtmlTableRender.CaretAnchorOff) return;
#endif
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
                if (IsUserCollapsedLine(block.Opener)) continue;
#if PROBES
                HtmlTableRender.DiagCaretChecks++;
#endif
                if (HtmlTablePending(block)) {
                    bool wasFolded = block.Folded;
                    if (wasFolded && anchorLine == 0) HtmlTableAnchorTake(out anchorLine, out anchorY);
                    HtmlTableDefer(block);
                    if (wasFolded) HtmlTableRowNow(block.Opener);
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
            bool tall;
            int target = HtmlTablePressTarget(new Point(point.X + View.HorizontalOffset, point.Y + View.VerticalOffset), out openerNumber, out tall);
            if (target < 0) return false;
            Editor.Focus();
            Editor.TextArea.ClearSelection();
            Editor.TextArea.Caret.Offset = target;
            if (tall) {
                if (!FoldAnchorPending) FoldAnchorCaptureSnapshot();
                FoldAnchorSchedule(Editor.TextArea.Caret.Line, point.Y, true);
            } else if (openerNumber <= 0 || openerNumber > Document.LineCount) Editor.TextArea.Caret.BringCaretToView();
            return true;
        }

        internal int HtmlTablePressTarget(Point point) {
            int openerNumber;
            return HtmlTablePressTarget(point, out openerNumber);
        }

        internal int HtmlTablePressTarget(Point point, out int openerNumber) {
            bool tall;
            return HtmlTablePressTarget(point, out openerNumber, out tall);
        }
        int HtmlTablePressTarget(Point point, out int openerNumber, out bool tall) {
            openerNumber = 0;
            tall = false;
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
            openerNumber = block.Opener.LineNumber;
            tall = View.ActualHeight > 0 && elem.Layout.Height > View.ActualHeight;
            if (tall) {
                int start = elem.Layout.RowSourceStart(point.Y - row.VisualTop);
                DocumentLine source = block.Opener;
                while (source != block.Closer && source.NextLine != null && start > source.Length) {
                    start -= source.Length + 1;
                    source = source.NextLine;
                }
                return source.Offset + Math.Max(0, Math.Min(start, source.Length));
            }
            DocumentLine targetLine = block.Closer != block.Opener && block.Opener.NextLine != null ? block.Opener.NextLine : block.Opener;
            return targetLine.Offset;
        }

        void HtmlTableAnchorTake(out int line, out double y) { FoldAnchorTake(out line, out y); }

        void HtmlTableAnchorSchedule(int line, double y) { FoldAnchorSchedule(line, y); }

        void HtmlTableAnchorCancel() { FoldAnchorCancel(); }
    }
}
}
