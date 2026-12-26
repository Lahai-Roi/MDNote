using System;
using System.Collections.Generic;
using System.Text;
using LineInfo = MDNote.MarkdownLivePreview.LineInfo;
using Replacement = MDNote.MarkdownLivePreview.Replacement;
using ReplacementKind = MDNote.MarkdownLivePreview.ReplacementKind;
using StyledPart = MDNote.MarkdownLivePreview.StyledPart;
using LinkPart = MDNote.MarkdownLivePreview.LinkPart;
using InlineTokenKind = MDNote.MarkdownLivePreview.InlineTokenKind;
using InlineToken = MDNote.MarkdownLivePreview.InlineToken;

namespace MDNote {
internal static class MarkdownInlineSpans {
    internal enum SpanKind { Emphasis, Code, Link, Tag, Atomic }

    internal struct Span {
        internal SpanKind Kind;
        internal int OpenStart, OpenLen, CloseStart, CloseLen;
        internal string OpenText, CloseText;
    }

    const int MaxStepPasses = 8;

    internal static string CanonicalEmphasisMarker(string marker) {
        return marker == "__" ? "**" : marker == "_" ? "*" : marker;
    }

    internal static List<Span> Build(LineInfo info, string text) {
        var spans = new List<Span>();
        if (info == null) return spans;
        if (text == null) text = info.Text == null ? string.Empty : info.Text;
        var byStart = new Dictionary<int, int>();
        var byEnd = new Dictionary<int, int>();
        for (int i = 0; i < info.Replacements.Count; i++) {
            Replacement run = info.Replacements[i];
            if (run.Length <= 0) continue;
            if (run.Kind == ReplacementKind.Image) {
                AddAtomic(spans, run.Start, run.Length, text);
                continue;
            }
            if (run.Kind != ReplacementKind.Hidden || run.Prefix) continue;
            if (!byStart.ContainsKey(run.Start)) byStart.Add(run.Start, i);
            int end = run.Start + run.Length;
            if (!byEnd.ContainsKey(end)) byEnd.Add(end, i);
        }
        var used = new bool[info.Replacements.Count];
        var openers = new Dictionary<string, Stack<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < info.Replacements.Count; i++) {
            Replacement run = info.Replacements[i];
            if ((run.Kind != ReplacementKind.Hidden && run.Kind != ReplacementKind.Glyph) || run.Prefix || run.Length <= 0) continue;
            if (used[i]) continue;
            string name;
            bool closing;
            if (!TagRun(text, run.Start, run.Length, out name, out closing)) continue;
            if (!closing) {
                Stack<int> stack;
                if (!openers.TryGetValue(name, out stack)) {
                    stack = new Stack<int>();
                    openers.Add(name, stack);
                }
                stack.Push(i);
                continue;
            }
            Stack<int> found;
            if (!openers.TryGetValue(name, out found) || found.Count == 0) continue;
            int openIndex = found.Pop();
            Span tag = MakeSpan(SpanKind.Tag, info.Replacements[openIndex], run, text);
            if (tag.OpenLen <= 0 || tag.CloseLen <= 0) continue;
            spans.Add(tag);
            used[i] = true;
            used[openIndex] = true;
        }
        if (info.Links != null) {
            for (int i = 0; i < info.Links.Count; i++) {
                LinkPart link = info.Links[i];
                if (link == null || link.Length <= 0) continue;
                bool footnote = link.Url != null && link.Url.StartsWith("#^", StringComparison.Ordinal);
                bool angle = link.Start >= 0 && link.Start < text.Length && text[link.Start] == '<';
                int tagIndex;
                if (angle && byStart.TryGetValue(link.Start, out tagIndex) && used[tagIndex]) continue;
                if (footnote || angle) {
                    AddAtomic(spans, link.Start, link.Length, text);
                    continue;
                }
                int openIndex, closeIndex;
                if (!byStart.TryGetValue(link.Start, out openIndex)) continue;
                if (!byEnd.TryGetValue(link.Start + link.Length, out closeIndex)) continue;
                if (openIndex == closeIndex || used[openIndex] || used[closeIndex]) continue;
                Replacement open = info.Replacements[openIndex];
                Replacement close = info.Replacements[closeIndex];
                if (open.Kind != ReplacementKind.Hidden || close.Kind != ReplacementKind.Hidden) continue;
                Span span = MakeSpan(SpanKind.Link, open, close, text);
                if (span.OpenLen <= 0 || span.CloseLen <= 0) continue;
                spans.Add(span);
                used[openIndex] = true;
                used[closeIndex] = true;
            }
        }
        for (int i = 0; i < info.Replacements.Count; i++) {
            if (used[i]) continue;
            Replacement run = info.Replacements[i];
            if (run.Kind != ReplacementKind.Hidden || run.Prefix || run.Length < 4) continue;
            if (run.Start < 0 || run.Start + 3 >= text.Length) continue;
            if (text[run.Start] == '<' && text[run.Start + 1] == '!' && text[run.Start + 2] == '-' && text[run.Start + 3] == '-') {
                AddAtomic(spans, run.Start, run.Length, text);
                used[i] = true;
            }
        }
        var seen = new HashSet<int>();
        for (int i = 0; i < info.Styles.Count; i++) {
            StyledPart part = info.Styles[i];
            bool styled = (part.Style & (MarkdownLivePreview.Style.Bold | MarkdownLivePreview.Style.Italic |
                MarkdownLivePreview.Style.Strike | MarkdownLivePreview.Style.Code | MarkdownLivePreview.Style.Highlight)) != 0
                || part.Color != null || part.Size > 0 || part.SizeEm > 0;
            if (!styled) continue;
            int openIndex, closeIndex;
            if (!byEnd.TryGetValue(part.Start, out openIndex)) continue;
            if (!byStart.TryGetValue(part.Start + part.Length, out closeIndex)) continue;
            if (openIndex == closeIndex || used[openIndex] || used[closeIndex]) continue;
            Replacement open = info.Replacements[openIndex];
            Replacement close = info.Replacements[closeIndex];
            if (open.Kind != ReplacementKind.Hidden || close.Kind != ReplacementKind.Hidden) continue;
            if (open.Start < 0 || open.Start >= text.Length || open.Length <= 0 || open.Length != close.Length || (open.Length > 4 && text[open.Start] != '`')) continue;
            if (open.Start >= 0 && open.Start < text.Length && text[open.Start] == '<') continue;
            if (!seen.Add(open.Start)) continue;
            SpanKind kind = open.Start >= 0 && open.Start < text.Length && text[open.Start] == '`'
                ? SpanKind.Code : SpanKind.Emphasis;
            Span span = MakeSpan(kind, open, close, text);
            if (span.OpenLen <= 0 || span.CloseLen <= 0) continue;
            spans.Add(span);
            used[openIndex] = true;
            used[closeIndex] = true;
        }
        spans.Sort(delegate(Span a, Span b) {
            int order = a.OpenStart.CompareTo(b.OpenStart);
            return order != 0 ? order : a.CloseStart.CompareTo(b.CloseStart);
        });
        return spans;
    }

    internal static int StepOut(List<Span> spans, int relative) {
        if (spans == null) return relative;
        int direction = 0;
        for (int pass = 0; pass < MaxStepPasses; pass++) {
            int moved = -1;
            for (int i = 0; i < spans.Count; i++) {
                Span span = spans[i];
                if (span.Kind == SpanKind.Atomic) {
                    int end = span.OpenStart + span.OpenLen;
                    if (span.OpenStart < relative && relative < end) {
                        moved = relative - span.OpenStart <= end - relative ? span.OpenStart : end;
                        direction = moved < relative ? -1 : 1;
                        break;
                    }
                    continue;
                }
                if (span.CloseLen <= 0) continue;
                if (span.CloseStart < relative && relative < span.CloseStart + span.CloseLen && direction >= 0) {
                    moved = span.CloseStart + span.CloseLen;
                    direction = 1;
                    break;
                }
                if (span.OpenStart < relative && relative < span.OpenStart + span.OpenLen && direction <= 0) {
                    moved = span.OpenStart;
                    direction = -1;
                    break;
                }
                if (span.CloseStart == relative && direction >= 0) {
                    moved = span.CloseStart + span.CloseLen;
                    direction = 1;
                    break;
                }
                if (span.OpenStart + span.OpenLen == relative && direction <= 0) {
                    moved = span.OpenStart;
                    direction = -1;
                    break;
                }
            }
            if (moved < 0 || moved == relative) break;
            relative = moved;
        }
        return relative;
    }

    internal static int StepOut(List<Span> spans, string text, int relative) {
        if (spans == null || string.IsNullOrEmpty(text)) return StepOut(spans, relative);
        bool[] mask = MarkerMask(spans, text.Length);
        int direction = 0;
        for (int pass = 0; pass < MaxStepPasses; pass++) {
            int moved = -1;
            for (int i = 0; i < spans.Count; i++) {
                Span span = spans[i];
                if (span.Kind == SpanKind.Atomic) {
                    int end = span.OpenStart + span.OpenLen;
                    if (span.OpenStart < relative && relative < end) {
                        moved = relative - span.OpenStart <= end - relative ? span.OpenStart : end;
                        direction = moved < relative ? -1 : 1;
                        break;
                    }
                    continue;
                }
                if (span.CloseLen <= 0) continue;
                if (span.CloseStart < relative && relative < span.CloseStart + span.CloseLen && direction >= 0) {
                    moved = span.CloseStart + span.CloseLen;
                    direction = 1;
                    break;
                }
                if (span.OpenStart < relative && relative < span.OpenStart + span.OpenLen && direction <= 0) {
                    moved = span.OpenStart;
                    direction = -1;
                    break;
                }
                if (span.CloseStart == relative && direction >= 0) {
                    moved = span.CloseStart + span.CloseLen;
                    direction = 1;
                    break;
                }
                if (span.OpenStart + span.OpenLen == relative && direction <= 0) {
                    moved = span.OpenStart;
                    direction = -1;
                    break;
                }
                if (IsSplittable(span) && span.OpenStart + span.OpenLen < relative && relative < span.CloseStart) {
                    if (direction <= 0 && !AnyContent(mask, text, span.OpenStart + span.OpenLen, relative)) {
                        moved = span.OpenStart;
                        direction = -1;
                        break;
                    }
                    if (direction >= 0 && !AnyContent(mask, text, relative, span.CloseStart)) {
                        moved = span.CloseStart + span.CloseLen;
                        direction = 1;
                        break;
                    }
                }
            }
            if (moved < 0 || moved == relative) break;
            relative = moved;
        }
        return relative;
    }

    internal static Span? SpanOf(List<Span> spans, Replacement marker, out bool isOpener) {
        isOpener = false;
        if (spans == null) return null;
        for (int i = 0; i < spans.Count; i++) {
            Span span = spans[i];
            if (span.Kind == SpanKind.Atomic) {
                if (marker.Start == span.OpenStart) {
                    isOpener = true;
                    return span;
                }
                continue;
            }
            if (span.OpenLen > 0 && marker.Start == span.OpenStart && marker.Length == span.OpenLen) {
                isOpener = true;
                return span;
            }
            if (span.CloseLen > 0 && marker.Start == span.CloseStart && marker.Length == span.CloseLen) {
                isOpener = false;
                return span;
            }
        }
        return null;
    }

    internal static bool TouchesMarker(List<Span> spans, int relative) {
        if (spans == null) return false;
        for (int i = 0; i < spans.Count; i++) {
            Span span = spans[i];
            if (span.Kind == SpanKind.Atomic) {
                if (relative >= span.OpenStart && relative <= span.OpenStart + span.OpenLen) return true;
                continue;
            }
            if (relative >= span.OpenStart && relative <= span.OpenStart + span.OpenLen) return true;
            if (span.CloseLen > 0 && relative >= span.CloseStart && relative <= span.CloseStart + span.CloseLen) return true;
        }
        return false;
    }

    static void AddAtomic(List<Span> spans, int start, int length, string text) {
        if (start < 0 || length <= 0 || start + length > text.Length) return;
        Span span = new Span();
        span.Kind = SpanKind.Atomic;
        span.OpenStart = start;
        span.OpenLen = length;
        span.CloseStart = -1;
        span.CloseLen = 0;
        span.OpenText = text.Substring(start, length);
        span.CloseText = string.Empty;
        spans.Add(span);
    }

    static Span MakeSpan(SpanKind kind, Replacement open, Replacement close, string text) {
        Span span = new Span();
        span.Kind = kind;
        span.OpenStart = open.Start;
        span.OpenLen = open.Length;
        span.CloseStart = close.Start;
        span.CloseLen = close.Length;
        span.OpenText = open.Start >= 0 && open.Start + open.Length <= text.Length
            ? text.Substring(open.Start, open.Length) : string.Empty;
        span.CloseText = close.Start >= 0 && close.Start + close.Length <= text.Length
            ? text.Substring(close.Start, close.Length) : string.Empty;
        return span;
    }

    static bool TagRun(string text, int start, int length, out string name, out bool closing) {
        name = null;
        closing = false;
        if (text == null || start < 0 || length < 3 || start + length > text.Length || text[start] != '<') return false;
        InlineHtml.Tag tag = InlineHtml.Read(text, start);
        if (tag == null || tag.Void || tag.End != start + length) return false;
        name = tag.Name;
        closing = tag.Closing;
        return true;
    }

    static bool IsSplittable(Span span) {
        return span.Kind != SpanKind.Atomic && span.CloseLen > 0;
    }

    internal static List<Span> PasteSplitSpans(List<Span> spans, int start, int end) {
        var enclosing = new List<Span>();
        foreach (Span span in spans) {
            if (IsSplittable(span) && span.OpenStart + span.OpenLen <= start && end <= span.CloseStart)
                enclosing.Add(span);
        }
        return enclosing;
    }

    internal static void SplitMarkers(List<Span> enclosing, out string closing, out string opening) {
        var open = new StringBuilder();
        var close = new StringBuilder();
        var ordered = new List<Span>(enclosing);
        ordered.Sort(delegate(Span a, Span b) { return a.OpenStart.CompareTo(b.OpenStart); });
        foreach (Span span in ordered) open.Append(span.OpenText);
        ordered.Sort(delegate(Span a, Span b) { return a.CloseStart.CompareTo(b.CloseStart); });
        foreach (Span span in ordered) close.Append(span.CloseText);
        opening = open.ToString();
        closing = close.ToString();
    }

    internal static bool CrossesPasteMarker(Span span, int start, int end) {
        if (!IsSplittable(span)) return false;
        return start < span.CloseStart + span.CloseLen && end > span.OpenStart &&
            (start < span.OpenStart + span.OpenLen || end > span.CloseStart) &&
            !(start <= span.OpenStart && end >= span.CloseStart + span.CloseLen);
    }

    internal static void ProjectPasteSelection(ref List<Span> spans, ref string source, ref int from, ref int to) {
        foreach (Span span in spans) {
            if (!IsSplittable(span)) continue;
            if (span.OpenStart < from && from < span.OpenStart + span.OpenLen) from = span.OpenStart;
            if (span.CloseStart < from && from < span.CloseStart + span.CloseLen) from = span.CloseStart;
            if (span.OpenStart < to && to < span.OpenStart + span.OpenLen) to = span.OpenStart + span.OpenLen;
            if (span.CloseStart < to && to < span.CloseStart + span.CloseLen) to = span.CloseStart + span.CloseLen;
        }
        const string placeholder = "x";
        int caret;
        source = Rebalance(spans, source, from, to, placeholder, out caret);
        from = caret - placeholder.Length;
        to = caret;
        spans = Build(MarkdownLivePreview.ParseInlineText(source, false, conservativeReferences: true), source);
    }

    internal static string[] PasteLines(string text) {
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    }

    internal static bool[] PastedBlockLines(string[] lines) {
        var blocks = new bool[lines.Length];
        var state = new MarkdownLivePreview.BlockState();
        for (int i = 0; i < lines.Length; i++) {
            string line = lines[i];
            MarkdownLivePreview.LineBlockInfo block;
            state = MarkdownLivePreview.StepBlock(lines, i, 0, state, out block);
            var quote = MarkdownLivePreview.QuoteMarkers(line);
            MarkdownLivePreview.ListPrefix list;
            int heading;
            string body;
            bool setext = i > 0 && block.Before.Setext && MarkdownLivePreview.ReadSetextUnderlineLevel(line) > 0;
            if (setext) blocks[i - 1] = true;
            blocks[i] = block.IsVerbatim || block.InTable || block.IsThematicBreak || setext || quote.Depth > 0 ||
                MarkdownLivePreview.ReadList(line, quote.BodyStart, out list) ||
                MarkdownLivePreview.TryAtxHeading(line, out heading, out body) || PastedPipeRow(line);
        }
        return blocks;
    }

    static bool PastedPipeRow(string line) {
        string trimmed = line.Trim();
        return trimmed.Length > 2 && trimmed[0] == '|' && trimmed[trimmed.Length - 1] == '|' &&
            !MarkdownPlainText.PipeEscaped(trimmed, trimmed.Length - 1) && MarkdownLivePreview.TableRowColumnCount(trimmed) > 0;
    }

    internal static string EscapeEquals(string value, bool[] protect = null) {
        if (value == null || value.IndexOf('=') < 0) return value;
        var built = new StringBuilder(value.Length);
        bool escaped = false;
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            if (c == '=' && !escaped && (protect == null || !protect[i])) built.Append('\\');
            built.Append(c);
            escaped = !escaped && c == '\\';
        }
        return built.ToString();
    }

    internal static string RepairPastedEmphasis(string line, int from, int to, string pasted, bool table) {
        if (pasted.IndexOfAny(new[] { '*', '_' }) < 0 || from < 0 || from > to || to > line.Length ||
            (long)line.Length - (to - from) + pasted.Length > MarkdownLivePreview.ParseLimit) return pasted;
        var intended = new List<Span>();
        foreach (InlineToken token in MarkdownLivePreview.RawInlineTokens(pasted, table)) {
            if (token.Kind != InlineTokenKind.Emphasis && token.Kind != InlineTokenKind.Strong) continue;
            intended.Add(new Span { Kind = SpanKind.Emphasis, OpenStart = from + token.Start, OpenLen = token.BodyStart - token.Start,
                CloseStart = from + token.BodyEnd, CloseLen = token.End - token.BodyEnd });
        }
        if (intended.Count == 0) return pasted;
        string edited = line.Substring(0, from) + pasted + line.Substring(to);
        var actual = MarkdownLivePreview.RawInlineTokens(edited, table);
        int caret = from + pasted.Length;
        if (InsideOpaqueInline(actual, from, caret)) return pasted;
        var fixes = DelimiterRepairs(intended, edited, table, from, caret, actual);
        if (fixes.Count == 0) return pasted;
        string repaired = ApplyDelimiterRepairs(edited, fixes, ref caret);
        return repaired.Substring(from, caret - from);
    }

    static bool InsideOpaqueInline(List<InlineToken> tokens, int from, int to) {
        foreach (var token in tokens) {
            int start, end;
            switch (token.Kind) {
                case InlineTokenKind.Code:
                case InlineTokenKind.Math:
                case InlineTokenKind.HtmlComment:
                    start = token.Start; end = token.End; break;
                case InlineTokenKind.Html:
                    if (token.Tag == null || token.Tag.Name != "code") continue;
                    start = token.Start; end = token.End; break;
                case InlineTokenKind.Link:
                case InlineTokenKind.Image:
                    if (token.TargetStart < 0) continue;
                    start = token.TargetStart; end = token.TargetEnd; break;
                default:
                    continue;
            }
            if (start <= from && to <= end) return true;
        }
        return false;
    }

    internal static string NormalizePastedInlineLine(string line, List<Span> enclosing) {
        var lines = new[] { line };
        NormalizePastedInlineLines(lines, null, enclosing);
        return lines[0];
    }

    static void NormalizePastedInlineLines(string[] lines, bool[] blocks, List<Span> enclosing) {
        bool highlight = enclosing.Exists(p => p.Kind == SpanKind.Emphasis && p.OpenText == "==");
        var tags = enclosing.FindAll(p => p.Kind == SpanKind.Tag);
        if (!highlight && tags.Count == 0) return;
        tags.Sort(delegate(Span a, Span b) { return a.CloseStart.CompareTo(b.CloseStart); });
        var names = new List<string>(tags.Count);
        foreach (Span span in tags) {
            InlineHtml.Tag tag = InlineHtml.Read(span.CloseText, 0);
            if (tag != null) names.Add(tag.Name);
        }
        for (int i = 0; i < lines.Length; i++) {
            string line = lines[i];
            if ((blocks != null && blocks[i]) || line.Length > MarkdownLivePreview.ParseLimit) continue;
            bool escape = highlight && line.IndexOf('=') >= 0;
            bool trim = names.Count != 0 && line.IndexOf("</", StringComparison.Ordinal) >= 0;
            if (!escape && !trim) continue;
            var tokens = MarkdownLivePreview.InlineTokens(line, conservativeReferences: true);
            int edge = line.Length;
            while (edge > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(line[edge - 1])) edge--;
            int start = edge;
            if (trim) {
                int name = names.Count - 1;
                for (int j = tokens.Count - 1; j >= 0 && name >= 0; j--) {
                    var token = tokens[j];
                    if (token.End != start || token.Kind != InlineTokenKind.HtmlLiteral ||
                        token.Tag == null || !token.Tag.Closing) break;
                    while (name >= 0 && names[name] != token.Tag.Name) name--;
                    if (name < 0) break;
                    name--;
                    start = token.Start;
                }
            }
            if (escape) {
                var protect = OpaqueMask(tokens, line.Length);
                line = start == edge ? EscapeEquals(line, protect) : EscapeEquals(line.Substring(0, start), protect) + line.Substring(edge);
            } else if (start != edge) line = line.Remove(start, edge - start);
            lines[i] = line;
        }
    }

    internal static string BalancePastedLines(List<Span> spans, List<Span> enclosing, string source, int from, int to,
        string[] lines, bool[] blocks, string newline, bool code, out int editStart, out int editEnd, out string before, out string after, out bool trailingEmptyLine) {
        int trailingSuffixLen;
        return BalancePastedLines(spans, enclosing, source, from, to, lines, blocks, newline, code,
            out editStart, out editEnd, out before, out after, out trailingEmptyLine, out trailingSuffixLen);
    }

    internal static string BalancePastedLines(List<Span> spans, List<Span> enclosing, string source, int from, int to,
        string[] lines, bool[] blocks, string newline, bool code, out int editStart, out int editEnd, out string before, out string after,
        out bool trailingEmptyLine, out int trailingSuffixLen) {
        editStart = from; editEnd = to;
        before = after = string.Empty;
        trailingSuffixLen = 0;
        if (blocks != null) NormalizePastedInlineLines(lines, blocks, enclosing);
        List<Span> originalEnclosing = enclosing;
        spans = WidenPaddedCode(spans, source, from, to);
        enclosing = WidenPaddedCode(enclosing, source, from, to);
        bool[] mask = MarkerMask(spans, source.Length);
        int padFirst = blocks != null && blocks[0] && AnyChar(mask, 0, from) ? 1 : 0;
        int padLast = blocks != null && blocks[lines.Length - 1] && AnyChar(mask, to, source.Length) ? 1 : 0;
        if (padFirst + padLast != 0) {
            var padded = new string[lines.Length + padFirst + padLast];
            var paddedBlocks = new bool[padded.Length];
            Array.Copy(lines, 0, padded, padFirst, lines.Length);
            Array.Copy(blocks, 0, paddedBlocks, padFirst, blocks.Length);
            if (padFirst != 0) padded[0] = string.Empty;
            if (padLast != 0) padded[padded.Length - 1] = string.Empty;
            lines = padded;
            blocks = paddedBlocks;
        }
        trailingEmptyLine = (blocks == null || !blocks[lines.Length - 1]) && lines[lines.Length - 1].Length == 0;
        var dropOpen = new List<Span>();
        var dropClose = new List<Span>();
        var firstSpans = new List<Span>();
        var lastSpans = new List<Span>();
        bool firstHasText = (blocks == null || !blocks[0]) && (code ? lines[0].Length != 0 : HasContent(lines[0]));
        string lastLine = lines[lines.Length - 1];
        bool lastHasText = (blocks == null || !blocks[lines.Length - 1]) && (code ? lastLine.Length != 0 : HasContent(lastLine));
        int left = from - 1, right = to;
        if (!firstHasText)
            while (left >= 0 && (mask[left] || !code && MarkdownLivePreview.IsInlineFlankingWhitespace(source[left]))) left--;
        if (!lastHasText)
            while (right < source.Length && (mask[right] || !code && MarkdownLivePreview.IsInlineFlankingWhitespace(source[right]))) right++;
        foreach (Span span in enclosing) {
            if (firstHasText || left >= span.OpenStart + span.OpenLen) firstSpans.Add(span);
            else { dropOpen.Add(span); editStart = Math.Min(editStart, span.OpenStart); }
            if (lastHasText || right < span.CloseStart) lastSpans.Add(span);
            else { dropClose.Add(span); editEnd = Math.Max(editEnd, span.CloseStart + span.CloseLen); }
        }
        before = PasteEdgeText(source, editStart, from, dropOpen, true);
        after = PasteEdgeText(source, to, editEnd, dropClose, false);
        string closing, opening, firstClosing, lastOpening, unused;
        SplitMarkers(enclosing, out closing, out opening);
        SplitMarkers(firstSpans, out firstClosing, out unused);
        SplitMarkers(lastSpans, out unused, out lastOpening);
        var built = new StringBuilder();
        bool flanking = !code && enclosing.Exists(delegate(Span span) { return span.Kind == SpanKind.Emphasis; });
        bool literal = code || enclosing.Exists(HasLiteralBody);
        bool firstLiteral = firstSpans.Exists(HasLiteralBody);
        bool lastLiteral = lastSpans.Exists(HasLiteralBody);
        if (!firstHasText && !firstLiteral && firstSpans.Exists(p => p.Kind == SpanKind.Emphasis) && !HasContent(before)) {
            int begin = editStart;
            while (begin > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(source[begin - 1])) begin--;
            int runStart;
            string escaped = EscapeClosingEdge(source, begin, firstClosing, out runStart);
            if (before.Length != 0 || begin < editStart) {
                before = escaped + GuardCloser(source.Substring(0, begin), firstClosing)
                    + source.Substring(begin, editStart - begin) + before;
                firstClosing = string.Empty;
            } else {
                before = escaped;
                if (literal) firstClosing = GuardCloser(source.Substring(0, begin), firstClosing);
            }
            editStart = runStart;
        }
        if (!lastHasText && !lastLiteral && lastSpans.Exists(p => p.Kind == SpanKind.Emphasis) && !HasContent(after)) {
            int stop = editEnd;
            while (stop < source.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(source[stop])) stop++;
            bool shifted = after.Length != 0 || stop > editEnd;
            if (shifted || literal) {
                int consumed;
                string escaped = EscapeOpeningEdge(lastOpening, source.Substring(stop), out consumed);
                if (shifted) {
                    after += source.Substring(editEnd, stop - editEnd) + lastOpening + escaped;
                    lastOpening = string.Empty;
                } else {
                    lastOpening += escaped;
                    trailingSuffixLen = escaped.Length;
                }
                editEnd = stop + consumed;
            }
        }
        int openRun = flanking && firstHasText ? EmphasisRunEdge(firstSpans, from, true) : from;
        int closeRun = flanking && lastHasText ? EmphasisRunEdge(lastSpans, to, false) : to;
        for (int i = 0; i < lines.Length; i++) {
            string line = lines[i];
            bool first = i == 0, last = i + 1 == lines.Length;
            if (!first) built.Append(newline);
            if (blocks != null && blocks[i] || !first && !last && (line.Length == 0 || !code && !HasContent(line))) {
                built.Append(line); continue;
            }
            int start = 0, end = line.Length;
            if (first ? openRun < from : flanking)
                while (start < end && MarkdownLivePreview.IsInlineFlankingWhitespace(line[start])) start++;
            if (last ? closeRun > to : flanking)
                while (end > start && MarkdownLivePreview.IsInlineFlankingWhitespace(line[end - 1])) end--;
            string body = line.Substring(start, end - start);
            if (!literal) {
                string open = first ? string.Empty : last ? lastOpening : opening;
                string head = !first ? open : start == 0 ? source.Substring(0, editStart) + before
                    : source.Substring(0, openRun) + line.Substring(0, start) + source.Substring(openRun, from - openRun);
                bool afterMarker = !first ? open.Length > 0 : start > 0 ? openRun < from
                    : !HasContent(before) && firstSpans.Exists(delegate(Span span) { return span.Kind == SpanKind.Emphasis && span.OpenStart + span.OpenLen == from; });
                bool beforeMarker = last && (end < line.Length ? closeRun > to
                    : after.Length > 0 ? false : editEnd < source.Length && mask[editEnd]);
                string tail = !last ? string.Empty : end < line.Length
                    ? source.Substring(to, closeRun - to) + line.Substring(end) + source.Substring(closeRun)
                    : after + source.Substring(editEnd);
                int tailConsumed;
                body = SettlePastedBody(head, body, open, last ? string.Empty : first ? firstClosing : closing,
                    tail, afterMarker, beforeMarker, out tailConsumed);
                if (tailConsumed > 0 && last && end == line.Length && closeRun == to) {
                    trailingSuffixLen = body.Length;
                    if (tailConsumed <= after.Length) after = after.Substring(tailConsumed);
                    else { editEnd += tailConsumed - after.Length; after = string.Empty; }
                }
            }
            built.Append(line, 0, start);
            if (!first) built.Append(last ? lastOpening : opening);
            else if (start > 0) { built.Append(source, openRun, from - openRun); editStart = openRun; }
            built.Append(body);
            if (!last) built.Append(first ? firstClosing : closing);
            else if (end < line.Length) { built.Append(source, to, closeRun - to); editEnd = closeRun; }
            built.Append(line, end, line.Length - end);
        }
        if (!code) return built.ToString();
        bool dropFirst = dropOpen.Exists(p => p.Kind == SpanKind.Code);
        bool dropLast = dropClose.Exists(p => p.Kind == SpanKind.Code);
        int codeStart = editStart, codeEnd = editEnd;
        string codeBefore = before, codeAfter = after;
        string encoded = BalancePastedCode(originalEnclosing, source, from, to, lines, newline, dropFirst, dropLast, firstClosing, lastOpening,
            ref codeStart, ref codeEnd, ref codeBefore, ref codeAfter);
        if (encoded == null) return built.ToString();
        editStart = codeStart; editEnd = codeEnd;
        before = codeBefore; after = codeAfter;
        return encoded;
    }

    static bool HasLiteralBody(Span span) {
        if (span.Kind == SpanKind.Code) return true;
        InlineHtml.Tag tag = span.Kind == SpanKind.Tag ? InlineHtml.Read(span.OpenText, 0) : null;
        return tag != null && InlineHtml.OpaqueBody(tag.Name);
    }

    static string GuardCloser(string left, string closing) {
        return closing.Length > 0 && EscapesNext(left, left.Length, false) ? "\\" + closing : closing;
    }

    static string SettlePastedBody(string head, string body, string opening, string closing, string tail, bool afterMarker, bool beforeMarker, out int tailConsumed) {
        tailConsumed = 0;
        if (body.Length == 0 && opening.Length > 0 && closing.Length == 0) {
            string prefix = EscapeOpeningEdge(head, tail, out tailConsumed);
            if (tailConsumed > 0) return prefix;
        }
        string right = closing + tail;
        if (body.Length > 0 && afterMarker && head.Length > 0 && IsDelimiterChar(body[0]) && head[head.Length - 1] == body[0]
            && !EdgeReads(head, body, right, true)) {
            int run = 1;
            while (run < body.Length && body[run] == body[0]) run++;
            string escaped = EscapeRun(body, 0, run);
            if (EdgeReads(head, escaped, right, true)) body = escaped;
        }
        if (body.Length > 0 && (closing.Length > 0 || beforeMarker) && right.Length > 0 && IsDelimiterChar(right[0]) && right[0] == body[body.Length - 1]
            && !EdgeReads(head, body, right, false)) {
            int run = body.Length - 1;
            while (run > 0 && body[run - 1] == right[0]) run--;
            string escaped = EscapeRun(body, run, body.Length);
            if (EdgeReads(head, escaped, right, false)) body = escaped;
        }
        string left = head + body;
        return (beforeMarker || closing.Length > 0) && EscapesNext(left, left.Length, false) ? body + "\\" : body;
    }

    static bool IsDelimiterChar(char c) { return c == '*' || c == '_' || c == '~' || c == '='; }

    static string EscapeClosingEdge(string text, int end, string closing, out int start) {
        start = end;
        if (closing.Length == 0 || !IsDelimiterChar(closing[0]) || end == 0 || text[end - 1] != closing[0]) return string.Empty;
        int run = end;
        while (run > 0 && text[run - 1] == closing[0] && !EscapesNext(text, run - 1, false)) run--;
        if (run == end) return string.Empty;
        string head = text.Substring(0, run), body = text.Substring(run, end - run);
        if (EdgeReads(head, body, closing, false)) return string.Empty;
        string escaped = EscapeRun(body, 0, body.Length);
        if (!EdgeReads(head, escaped, closing, false)) return string.Empty;
        start = run;
        return escaped;
    }

    static string EscapeOpeningEdge(string head, string tail, out int consumed) {
        consumed = 0;
        if (head.Length == 0 || tail.Length == 0 || !IsDelimiterChar(tail[0]) || head[head.Length - 1] != tail[0] ||
            EdgeReads(head, string.Empty, tail, true)) return string.Empty;
        int run = 1;
        while (run < tail.Length && tail[run] == tail[0]) run++;
        string escaped = EscapeRun(tail.Substring(0, run), 0, run);
        if (!EdgeReads(head, escaped, tail.Substring(run), true)) return string.Empty;
        consumed = run;
        return escaped;
    }

    static bool EdgeReads(string head, string body, string tail, bool opener) {
        string line = head + body + tail;
        char fence;
        int length;
        bool blank;
        if (opener && MarkdownLivePreview.TryReadFence(line, out fence, out length, out blank)) return false;
        int edge = opener ? head.Length : head.Length + body.Length;
        if (opener ? edge <= 0 : edge >= line.Length) return false;
        char c = opener ? line[edge - 1] : line[edge];
        if (!IsDelimiterChar(c)) return false;
        var tokens = MarkdownLivePreview.RawInlineTokens(line);
        var opaque = OpaqueMask(tokens, line.Length);
        int anchor = opener ? edge - 1 : edge;
        if (opaque[anchor] || IsEscapedAt(line, opaque, anchor)) return false;
        int runStart = edge;
        while (runStart > 0 && line[runStart - 1] == c && !opaque[runStart - 1] && !IsEscapedAt(line, opaque, runStart - 1)) runStart--;
        int runEnd = edge;
        while (runEnd < line.Length && line[runEnd] == c && !opaque[runEnd] && !IsEscapedAt(line, opaque, runEnd)) runEnd++;
        if (runEnd <= runStart) return false;
        var covered = new bool[runEnd - runStart];
        foreach (InlineToken token in tokens) {
            if (token.Kind != InlineTokenKind.Emphasis && token.Kind != InlineTokenKind.Strong &&
                token.Kind != InlineTokenKind.Strike && token.Kind != InlineTokenKind.Highlight) continue;
            int lo = Math.Max(runStart, token.Start), hi = Math.Min(runEnd, token.BodyStart);
            for (int i = lo; i < hi; i++) covered[i - runStart] = true;
            lo = Math.Max(runStart, token.BodyEnd); hi = Math.Min(runEnd, token.End);
            for (int i = lo; i < hi; i++) covered[i - runStart] = true;
        }
        for (int i = 0; i < covered.Length; i++) if (!covered[i]) return false;
        return true;
    }

    static string EscapeRun(string text, int from, int to) {
        var built = new StringBuilder(text.Substring(0, from));
        for (int i = from; i < to; i++) {
            if (i > from || !EscapesNext(text, from, false)) built.Append('\\');
            built.Append(text[i]);
        }
        return built.Append(text, to, text.Length - to).ToString();
    }

    static int EmphasisRunEdge(List<Span> spans, int at, bool opening) {
        for (int next = at; ; at = next) {
            foreach (Span span in spans) {
                if (span.Kind != SpanKind.Emphasis || span.CloseLen <= 0) continue;
                if (opening && span.OpenStart + span.OpenLen == at) next = span.OpenStart;
                else if (!opening && span.CloseStart == at) next = span.CloseStart + span.CloseLen;
            }
            if (next == at) return at;
        }
    }

    static List<Span> WidenPaddedCode(List<Span> list, string source, int from, int to) {
        if (list == null) return list;
        List<Span> widened = null;
        for (int i = 0; i < list.Count; i++) {
            Span span = list[i];
            if (span.Kind != SpanKind.Code || span.CloseLen <= 0) continue;
            int inner = span.OpenStart + span.OpenLen;
            if (CodePadding(source, inner, span.CloseStart) != 1 || from < inner + 1 || to > span.CloseStart - 1) continue;
            if (widened == null) widened = new List<Span>(list);
            span.OpenLen += 1;
            span.OpenText = source.Substring(span.OpenStart, span.OpenLen);
            span.CloseStart -= 1;
            span.CloseLen += 1;
            span.CloseText = source.Substring(span.CloseStart, span.CloseLen);
            widened[i] = span;
        }
        return widened ?? list;
    }

    static string BalancePastedCode(List<Span> enclosing, string source, int from, int to, string[] lines, string newline,
        bool dropFirst, bool dropLast, string firstClosing, string lastOpening,
        ref int editStart, ref int editEnd, ref string before, ref string after) {
        int index = enclosing.FindIndex(p => p.Kind == SpanKind.Code);
        if (index < 0 || lines.Length < 2) return null;
        Span code = enclosing[index];
        var outer = new List<Span>(enclosing);
        outer.RemoveAt(index);
        string closing, opening;
        SplitMarkers(outer, out closing, out opening);
        int inner = code.OpenStart + code.OpenLen, closeEnd = code.CloseStart + code.CloseLen;
        int pad = CodePadding(source, inner, code.CloseStart);
        int headStart = inner + (pad > 0 && from > inner ? pad : 0), headEnd = from - (pad > 0 && from == code.CloseStart ? pad : 0);
        int tailStart = to + (pad > 0 && to == inner ? pad : 0), tailEnd = code.CloseStart - (pad > 0 && to < code.CloseStart ? pad : 0);
        if (headEnd < headStart || tailEnd < tailStart) return null;
        string head = source.Substring(headStart, headEnd - headStart), tail = source.Substring(tailStart, tailEnd - tailStart);
        int last = lines.Length - 1;
        if ((!dropFirst && head.Length + lines[0].Length == 0) || (!dropLast && lines[last].Length + tail.Length == 0)) return null;
        var built = new StringBuilder();
        string firstOpen = string.Empty, lastClose = string.Empty;
        for (int i = 0; i <= last; i++) {
            string line = lines[i];
            bool first = i == 0, final = i == last;
            if (!first) built.Append(newline);
            if (first && dropFirst) { built.Append(firstClosing); continue; }
            if (final && dropLast) { built.Append(lastOpening); continue; }
            if (!first && !final && line.Length == 0) continue;
            string content = (first ? head : string.Empty) + line + (final ? tail : string.Empty);
            string open, close;
            CodeFence(content, out open, out close);
            int openAt = first ? code.OpenStart : opening.Length;
            string lineText = (first ? source.Substring(0, code.OpenStart) : opening) + open + content + close +
                (final ? source.Substring(closeEnd) : closing);
            if (!CodeSpanAt(lineText, openAt, openAt + open.Length + content.Length + close.Length)) return null;
            if (first) firstOpen = open;
            else built.Append(opening).Append(open);
            built.Append(line);
            if (final) lastClose = close;
            else built.Append(close).Append(closing);
        }
        if (!dropFirst) { editStart = code.OpenStart; before = firstOpen + head; }
        if (!dropLast) { editEnd = closeEnd; after = tail + lastClose; }
        return built.ToString();
    }

    static bool CodeSpanAt(string line, int openStart, int closeEnd) {
        foreach (Span span in ParsedSpans(line, false))
            if (span.Kind == SpanKind.Code && span.OpenStart == openStart && span.CloseStart + span.CloseLen == closeEnd) return true;
        return false;
    }

    static string PasteEdgeText(string text, int start, int end, List<Span> dropped, bool opening) {
        if (start == end) return string.Empty;
        dropped.Sort(delegate(Span a, Span b) {
            return opening ? a.OpenStart.CompareTo(b.OpenStart) : a.CloseStart.CompareTo(b.CloseStart);
        });
        var kept = new StringBuilder();
        foreach (Span span in dropped) {
            int at = opening ? span.OpenStart : span.CloseStart;
            kept.Append(text, start, at - start);
            start = at + (opening ? span.OpenLen : span.CloseLen);
        }
        return kept.Append(text, start, end - start).ToString();
    }

    internal static bool Split(List<Span> spans, string text, int relative, out int editStart, out int editEnd, out string closing, out string opening) {
        int openingSuffixLen;
        return Split(spans, text, relative, out editStart, out editEnd, out closing, out opening, out openingSuffixLen);
    }

    internal static bool Split(List<Span> spans, string text, int relative, out int editStart, out int editEnd, out string closing,
        out string opening, out int openingSuffixLen) {
        closing = string.Empty;
        opening = string.Empty;
        openingSuffixLen = 0;
        if (text == null) text = string.Empty;
        if (relative < 0) relative = 0;
        if (relative > text.Length) relative = text.Length;
        editStart = relative;
        editEnd = relative;
        if (spans == null) return false;
        var enclosing = new List<Span>();
        bool[] mask = MarkerMask(spans, text.Length);
        for (int i = 0; i < spans.Count; i++) {
            Span span = spans[i];
            if (!IsSplittable(span)) continue;
            if (!(span.OpenStart < relative && span.CloseStart > relative)) continue;
            bool leftVisible = AnyContent(mask, text, span.OpenStart + span.OpenLen, relative);
            bool rightVisible = AnyContent(mask, text, relative, span.CloseStart);
            if (leftVisible && rightVisible) enclosing.Add(span);
            else if (leftVisible != rightVisible) return false;
        }
        if (enclosing.Count == 0) return false;
        SplitMarkers(enclosing, out closing, out opening);
        while (editStart > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(text[editStart - 1])) editStart--;
        while (editEnd < text.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(text[editEnd])) editEnd++;
        if (!enclosing.Exists(HasLiteralBody)) {
            closing = GuardCloser(text.Substring(0, editStart), closing);
            int runStart;
            closing = EscapeClosingEdge(text, editStart, closing, out runStart) + closing;
            editStart = runStart;
            if (opening.Length > 0 && editEnd < text.Length && text[editEnd] == opening[opening.Length - 1]) {
                int consumed;
                string escaped = EscapeOpeningEdge(opening, text.Substring(editEnd), out consumed);
                openingSuffixLen = escaped.Length;
                opening += escaped;
                editEnd += consumed;
            }
        }
        return true;
    }

    static string CodeEdge(string text, Span span, int at, bool opener) {
        int inner = span.OpenStart + span.OpenLen;
        bool padded = CodePadding(text, inner, span.CloseStart) > 0;
        if (opener) return at > inner && (padded || text[at] == '`') ? span.OpenText + " " : span.OpenText;
        return at < span.CloseStart && (padded || text[at - 1] == '`') ? " " + span.CloseText : span.CloseText;
    }

    internal static string Rebalance(List<Span> spans, string text, int start, int end, string inserted, out int caret, bool joined = false, bool table = false, bool breakOutsideCode = false, bool allowSeamGuard = true) {
        if (text == null) text = string.Empty;
        if (inserted == null) inserted = string.Empty;
        if (start < 0) start = 0;
        if (start > text.Length) start = text.Length;
        if (end < start) end = start;
        if (end > text.Length) end = text.Length;
        caret = start + inserted.Length;
        if (!joined && start == end && inserted.Length == 0) return text;
        var edits = new List<Edit>();
        var restores = new List<Restore>();
        int seq = 0;
        bool[] mask = MarkerMask(spans, text.Length);
        Edit main = new Edit();
        main.Start = start;
        main.Length = end - start;
        main.Kind = 0;
        main.Seq = 0;
        main.Text = inserted;
        edits.Add(main);
        bool[] removed = new bool[spans == null ? 0 : spans.Count];
        bool[] liveMask = null;
        if (spans != null) {
            for (int phase = 0; phase < 2; phase++)
            for (int i = 0; i < spans.Count; i++) {
                Span span = spans[i];
                if (span.Kind == SpanKind.Atomic || span.CloseLen <= 0) continue;
                if ((span.Kind == SpanKind.Emphasis) != (phase == 1)) continue;
                int openEnd = span.OpenStart + span.OpenLen;
                bool cut = end > start;
                bool openIn = cut && span.OpenStart < end && openEnd > start;
                bool closeIn = cut && span.CloseStart < end && span.CloseStart + span.CloseLen > start;
                int closeEnd = span.CloseStart + span.CloseLen;
                bool place = inserted.Length > 0;
                bool outside = breakOutsideCode && span.Kind == SpanKind.Code;
                if (openIn) {
                    if (span.OpenStart < start) AddRemove(edits, span.OpenStart, start - span.OpenStart, seq++);
                    if (openEnd > end) AddRemove(edits, end, openEnd - end, seq++);
                }
                if (closeIn) {
                    if (span.CloseStart < start) AddRemove(edits, span.CloseStart, start - span.CloseStart, seq++);
                    if (closeEnd > end) AddRemove(edits, end, closeEnd - end, seq++);
                }
                if (openIn && closeIn) {
                    removed[i] = true;
                    if (!outside && place && HasContent(inserted) && !AnyChar(mask, start, span.OpenStart) &&
                        !AnyChar(mask, closeEnd, end) &&
                        AnyChar(mask, Math.Max(start, openEnd), Math.Min(end, span.CloseStart))) {
                        string openText = span.OpenText, closeText = span.CloseText;
                        if (span.Kind == SpanKind.Code && !string.IsNullOrEmpty(openText) && openText[0] == '`' &&
                            !CodeFenceHolds(inserted, span.OpenLen, inserted))
                            CodeFence(inserted, out openText, out closeText);
                        restores.Add(MakeRestore(span.Kind, start, span.OpenStart, openText, seq++, true, true, -1, 0));
                        restores.Add(MakeRestore(span.Kind, end, span.CloseStart, closeText, seq++, false, false, -1, 0));
                    }
                    continue;
                }
                if (closeIn) {
                    bool pre = outside || place && !AnyChar(mask, start, span.CloseStart) &&
                        AnyChar(mask, Math.Max(start, closeEnd), end);
                    bool left = openEnd <= start && AnyContent(mask, text, openEnd, start);
                    if (!left && (pre || !HasContent(inserted))) {
                        AddRemove(edits, span.OpenStart, span.OpenLen, seq++);
                        removed[i] = true;
                        continue;
                    }
                    string edge = outside ? CodeEdge(text, span, start, false) : span.CloseText;
                    if (outside && edge.Length > span.CloseLen && CodePadding(text, openEnd, span.CloseStart) == 0)
                        AddInsert(edits, openEnd, " ", seq++);
                    restores.Add(MakeRestore(span.Kind, pre ? start : end, span.CloseStart, edge,
                        seq++, false, pre, span.OpenStart, span.OpenLen));
                } else if (openIn) {
                    bool pre = !outside && place && !AnyChar(mask, start, span.OpenStart) &&
                        AnyChar(mask, Math.Max(start, openEnd), end);
                    bool right = end <= span.CloseStart && AnyContent(mask, text, end, span.CloseStart);
                    if (!right && !(pre && HasContent(inserted))) {
                        AddRemove(edits, span.CloseStart, span.CloseLen, seq++);
                        removed[i] = true;
                        continue;
                    }
                    string edge = outside ? CodeEdge(text, span, end, true) : span.OpenText;
                    if (outside && edge.Length > span.OpenLen && CodePadding(text, openEnd, span.CloseStart) == 0)
                        AddInsert(edits, span.CloseStart, " ", seq++);
                    restores.Add(MakeRestore(span.Kind, pre ? start : end, span.OpenStart, edge,
                        seq++, true, pre, span.CloseStart, span.CloseLen));
                } else if (cut && openEnd <= start && end <= span.CloseStart) {
                    if (!AnyContent(mask, text, openEnd, start) && !HasContent(inserted) &&
                        !AnyContent(mask, text, end, span.CloseStart)) {
                        AddRemove(edits, span.OpenStart, span.OpenLen, seq++);
                        AddRemove(edits, span.CloseStart, span.CloseLen, seq++);
                        removed[i] = true;
                    } else if (span.Kind == SpanKind.Emphasis) {
                        if (liveMask == null) liveMask = SurvivingMarkerMask(spans, removed, mask, start, end);
                        bool rightEmpty = !AnyContent(liveMask, text, end, span.CloseStart);
                        bool leftEmpty = !AnyContent(liveMask, text, openEnd, start);
                        char leftLast = 'x';
                        char rightFirst = 'x';
                        if (inserted.Length > 0) {
                            leftLast = inserted[inserted.Length - 1];
                            rightFirst = inserted[0];
                        } else {
                            for (int p = start - 1; p >= openEnd; p--)
                                if (!liveMask[p]) { leftLast = text[p]; break; }
                            for (int p = end; p < span.CloseStart; p++)
                                if (!liveMask[p]) { rightFirst = text[p]; break; }
                        }
                        if (rightEmpty && MarkdownLivePreview.IsInlineFlankingWhitespace(leftLast)) {
                            AddRemove(edits, span.CloseStart, span.CloseLen, seq++);
                            restores.Add(MakeRestore(span.Kind, end, span.CloseStart, span.CloseText, seq++, false, false, span.OpenStart, span.OpenLen));
                        }
                        if (leftEmpty && MarkdownLivePreview.IsInlineFlankingWhitespace(rightFirst)) {
                            AddRemove(edits, span.OpenStart, span.OpenLen, seq++);
                            restores.Add(MakeRestore(span.Kind, start, span.OpenStart, span.OpenText, seq++, true, true, span.CloseStart, span.CloseLen));
                        }
                    }
                }
            }
        }
        restores.Sort(delegate(Restore a, Restore b) {
            int order = a.Pos.CompareTo(b.Pos);
            if (order != 0) return order;
            order = (a.Opener ? 1 : 0).CompareTo(b.Opener ? 1 : 0);
            if (order != 0) return order;
            order = a.Anchor.CompareTo(b.Anchor);
            return order != 0 ? order : a.Seq.CompareTo(b.Seq);
        });
        var keep = new bool[restores.Count];
        var stack = new List<int>(restores.Count);
        var codePairs = new List<int>();
        for (int i = 0; i < restores.Count; i++) {
            keep[i] = true;
            if (stack.Count > 0) {
                int top = stack[stack.Count - 1];
                Restore closer = restores[top], opener = restores[i];
                bool code = closer.Kind == SpanKind.Code && opener.Kind == SpanKind.Code &&
                    closer.PartnerStart >= 0 && closer.PartnerLen > 0 && opener.PartnerStart >= 0 && opener.PartnerLen > 0;
                if (closer.Pos == opener.Pos && !closer.Opener && opener.Opener && (code || closer.Text == opener.Text)) {
                    keep[top] = false;
                    keep[i] = false;
                    stack.RemoveAt(stack.Count - 1);
                    if (code) { codePairs.Add(top); codePairs.Add(i); }
                    continue;
                }
            }
            stack.Add(i);
        }
        for (int k = 0; k < codePairs.Count; k += 2) {
            int closerIndex = codePairs[k], openerIndex = codePairs[k + 1];
            int editCount = edits.Count;
            if (FusePairedCode(text, inserted, start, end, restores[closerIndex], restores[openerIndex], edits, restores, keep, table, ref seq)) continue;
            edits.RemoveRange(editCount, edits.Count - editCount);
            if (restores[closerIndex].Text != restores[openerIndex].Text) { keep[closerIndex] = true; keep[openerIndex] = true; }
        }
        if (spans != null && (end > start || joined)) {
            bool anyKept = false;
            for (int i = 0; i < keep.Length; i++) if (keep[i]) { anyKept = true; break; }
            if (!anyKept) {
                if (inserted.Length == 0) FuseAdjacentEmphasis(spans, removed, mask, text, start, end, edits, ref seq);
            } else FuseRestoredNeighbors(spans, removed, text, start, end, inserted, edits, restores, keep, table, ref seq);
        }
        if (allowSeamGuard && inserted.Length == 0 && start > 0 && end < text.Length) {
            int effStart = start, effEnd = end;
            if (edits.Count > 1) {
                Array.Clear(mask, 0, mask.Length);
                for (int i = 1; i < edits.Count; i++)
                    if (string.IsNullOrEmpty(edits[i].Text)) MarkRun(mask, edits[i].Start, edits[i].Length);
                ExpandRemovedSeam(mask, ref effStart, ref effEnd);
            }
            bool keptAtSeam = false;
            for (int i = 0; i < restores.Count; i++)
                if (keep[i] && restores[i].Pos >= effStart && restores[i].Pos <= effEnd && !string.IsNullOrEmpty(restores[i].Text)) { keptAtSeam = true; break; }
            if (!keptAtSeam && NeedsBackslashSeamGuard(text, effStart, effEnd, inserted, table)) {
                main.Text = inserted = "\\";
                edits[0] = main;
            }
        }
        if (spans != null && end > start && !breakOutsideCode) {
            List<CodeRepair> crossingRepairs = null;
            for (int i = 0; i < spans.Count; i++) {
                Span span = spans[i];
                if (removed[i] || span.Kind != SpanKind.Code || end <= span.OpenStart || start >= span.CloseStart + span.CloseLen) continue;
                int inner = span.OpenStart + span.OpenLen;
                bool opener = start < inner;
                bool crossing = opener || end > span.CloseStart;
                int r = 0;
                if (crossing) {
                    for (; r < restores.Count; r++)
                        if (keep[r] && restores[r].Kind == SpanKind.Code && restores[r].Opener == opener &&
                            restores[r].Anchor == (opener ? span.OpenStart : span.CloseStart)) break;
                    if (r == restores.Count) continue;
                }
                SourceEdit open, close;
                if (!CutCodeFences(span, text, Math.Max(inner, start), Math.Min(span.CloseStart, end),
                    !crossing || restores[r].InsertInside ? inserted : string.Empty, out open, out close)) continue;
                if (!crossing) {
                    AddReplaceEdit(edits, open.Offset, open.Length, open.Text, seq++);
                    AddReplaceEdit(edits, close.Offset, close.Length, close.Text, seq++);
                    continue;
                }
                if (crossingRepairs == null) crossingRepairs = new List<CodeRepair>();
                crossingRepairs.Add(new CodeRepair { Index = r, Original = restores[r],
                    Marker = opener ? open.Text : close.Text, Partner = opener ? close : open });
            }
            if (crossingRepairs != null && !RepairRestoredCode(text, inserted, crossingRepairs, edits, restores, keep, table, ref seq)
                && crossingRepairs.Count > 1)
                foreach (CodeRepair repair in crossingRepairs)
                    RepairRestoredCode(text, inserted, new[] { repair }, edits, restores, keep, table, ref seq);
        }
        string result = null;
        int[] positions = spans != null && spans.Exists(HasEscapableCloser) ? new int[text.Length] : null;
        for (int pass = 0; pass <= restores.Count; pass++) {
            List<Restored> tracked;
            if (pass > 0 && positions != null) Array.Clear(positions, 0, positions.Length);
            string guarded = AssembleRebalanced(text, inserted, edits, restores, keep, out caret, out tracked, positions);
            int left = caret - inserted.Length;
            Dictionary<int, SourceEdit> fixes;
            result = SettleRetained(spans, ref guarded, table, positions, tracked, ref left, ref caret, out fixes);
            int dropIdx = FindInvalidAdjacentOpener(guarded, tracked, restores, table, fixes);
            if (dropIdx < 0) break;
            keep[dropIdx] = false;
            if (restores[dropIdx].PartnerStart >= 0 && restores[dropIdx].PartnerLen > 0)
                AddRemove(edits, restores[dropIdx].PartnerStart, restores[dropIdx].PartnerLen, seq++);
        }
        return result;
    }

    static string SettleRetained(List<Span> spans, ref string result, bool table, int[] positions, List<Restored> tracked,
        ref int left, ref int caret, out Dictionary<int, SourceEdit> fixes) {
        fixes = null;
        if (positions == null) return result;
        result = GuardRebalancedClosers(spans, result, table, positions, tracked, ref left, ref caret);
        var retained = ProjectDelimiters(spans, delegate(int at, int length) {
            return ProjectedMarkerPosition(positions, at, length);
        });
        fixes = DelimiterRepairs(retained, result, table, left, tracked == null ? left : caret);
        return ApplyDelimiterRepairs(result, fixes, ref caret);
    }

    internal static CommandResult PlanMovedMarkers(List<Span> spans, string text, string edited, int[] positions, int seam, int caret, bool table) {
        Dictionary<int, SourceEdit> fixes;
        string result = SettleRetained(spans, ref edited, table, positions, null, ref seam, ref caret, out fixes);
        return PlanMinimalRepair(text, text, text.Length, result, caret);
    }

    static bool HasEscapableCloser(Span span) {
        return IsDelimiter(span) || (span.Kind == SpanKind.Link && !string.IsNullOrEmpty(span.CloseText) && span.CloseText[0] == ']') ||
            (span.Kind == SpanKind.Tag && !HasLiteralBody(span) && span.CloseText != null && span.CloseText.StartsWith("</", StringComparison.Ordinal));
    }

    static int ProjectedMarkerPosition(int[] positions, int at, int length) {
        if (at < 0 || length <= 0 || at + length > positions.Length || positions[at] == 0 ||
            positions[at + length - 1] != positions[at] + length - 1) return -1;
        return positions[at] - 1;
    }

    static Dictionary<int, SourceEdit> CloserGuards(List<Span> spans, string result, bool table, Func<Span, int> closeAt) {
        Dictionary<int, SourceEdit> guards = null;
        bool[] opaque = null;
        foreach (Span span in spans) {
            if (!HasEscapableCloser(span)) continue;
            int at = closeAt(span);
            if (at <= 0 || result[at - 1] != '\\') continue;
            if (opaque == null) opaque = OpaqueMask(MarkdownLivePreview.RawInlineTokens(result, table), result.Length);
            if (!IsEscapedAt(result, opaque, at)) continue;
            if (guards == null) guards = new Dictionary<int, SourceEdit>();
            guards[at - 1] = new SourceEdit(at - 1, 1, "\\\\");
        }
        return guards;
    }

    internal static string GuardVisibleClosers(List<Span> spans, string text, bool table, Func<int, int, int> project, List<SourceEdit> repairs) {
        var guards = CloserGuards(spans, text, table, delegate(Span span) { return project(span.CloseStart, span.CloseLen); });
        int unused = -1;
        return guards == null ? text : ApplyDelimiterRepairs(text, guards, ref unused, record: repairs);
    }

    static string GuardRebalancedClosers(List<Span> spans, string result, bool table, int[] positions,
        List<Restored> tracked, ref int left, ref int caret) {
        var guards = CloserGuards(spans, result, table, delegate(Span span) {
            return ProjectedMarkerPosition(positions, span.CloseStart, span.CloseLen);
        });
        if (guards == null) return result;
        var mapped = new int[result.Length];
        int[] offsets = { left };
        result = ApplyDelimiterRepairs(result, guards, ref caret, mapped, trackOffsets: offsets);
        left = offsets[0];
        for (int i = 0; i < positions.Length; i++)
            if (positions[i] > 0) positions[i] = mapped[positions[i] - 1] + 1;
        for (int i = 0; tracked != null && i < tracked.Count; i++) {
            Restored item = tracked[i];
            item.Pos = mapped[item.Pos];
            tracked[i] = item;
        }
        return result;
    }

    internal static void MapCopiedRange(int[] positions, int source, int length, int target) {
        if (positions == null) return;
        for (int i = 0; i < length; i++) positions[source + i] = target + i + 1;
    }

    static string AssembleRebalanced(string text, string inserted, List<Edit> baseEdits, List<Restore> restores, bool[] keep, out int caret, out List<Restored> tracked, int[] positions = null) {
        var edits = new List<Edit>(baseEdits.Count + restores.Count);
        edits.AddRange(baseEdits);
        for (int i = 0; i < restores.Count; i++) {
            if (!keep[i]) continue;
            Edit insert = new Edit();
            insert.Start = restores[i].Pos;
            insert.Length = 0;
            insert.Kind = restores[i].Pre ? (restores[i].Opener ? -1 : -2) : (restores[i].Opener ? 4 : 2);
            insert.Seq = i;
            insert.Text = restores[i].Text;
            edits.Add(insert);
        }
        edits.Sort(delegate(Edit a, Edit b) {
            int order = a.Start.CompareTo(b.Start);
            if (order != 0) return order;
            order = a.Kind.CompareTo(b.Kind);
            return order != 0 ? order : a.Seq.CompareTo(b.Seq);
        });
        var built = new StringBuilder(text.Length + inserted.Length + 16);
        int pos = 0;
        int rawCaret = 0;
        var output = new List<Restored>();
        for (int i = 0; i < edits.Count; i++) {
            Edit edit = edits[i];
            if (edit.Start < pos || edit.Start > text.Length) continue;
            MapCopiedRange(positions, pos, edit.Start - pos, built.Length);
            built.Append(text, pos, edit.Start - pos);
            if (edit.Kind == 0) rawCaret = built.Length + (edit.Text == null ? 0 : edit.Text.Length);
            if (edit.Kind != 0 && edit.Kind != 5) {
                Restored item = new Restored();
                item.Pos = built.Length;
                item.Len = edit.Text == null ? 0 : edit.Text.Length;
                item.Opener = edit.Kind == 4 || edit.Kind == -1;
                if (restores[edit.Seq].Kind == SpanKind.Code && item.Len > 0 && edit.Text[item.Opener ? item.Len - 1 : 0] == ' ') {
                    item.Len--;
                    if (!item.Opener) item.Pos++;
                }
                item.EdgeFlanking = restores[edit.Seq].EdgeFlanking;
                item.RestoreIndex = edit.Seq;
                output.Add(item);
            }
            if (edit.Text != null) built.Append(edit.Text);
            pos = edit.Start + edit.Length;
        }
        MapCopiedRange(positions, pos, text.Length - pos, built.Length);
        if (pos < text.Length) built.Append(text, pos, text.Length - pos);
        string result = built.ToString();
        if (rawCaret < 0) rawCaret = 0;
        if (rawCaret > result.Length) rawCaret = result.Length;
        bool typedBlank = inserted.Length > 0 && !HasContent(inserted);
        int placed = rawCaret;
        var moved = new List<Restored>(output);
        result = RepairEdgeWhitespace(result, output, delegate(int source, int length, int target) {
            if (target < source) {
                if (placed > target && placed <= source) placed += typedBlank ? length : target - source;
            } else {
                int to = target + length;
                if (placed >= source + length && placed <= to) placed = typedBlank ? placed - length : to;
            }
            for (int k = 0; k < moved.Count; k++) {
                Restored entry = moved[k];
                if (target < source) {
                    if (entry.Pos >= source && entry.Pos < source + length) entry.Pos += target - source;
                    else if (entry.Pos >= target && entry.Pos < source) entry.Pos += length;
                } else {
                    if (entry.Pos >= source && entry.Pos < source + length) entry.Pos += target - source;
                    else if (entry.Pos >= source + length && entry.Pos < target + length) entry.Pos -= length;
                }
                moved[k] = entry;
            }
        });
        foreach (Restored item in moved) {
            Restore restore = restores[item.RestoreIndex];
            if (restore.Kind == SpanKind.Emphasis || restore.Kind == SpanKind.Link || restore.Kind == SpanKind.Tag)
                MapCopiedRange(positions, restore.Anchor, item.Len, item.Pos);
        }
        caret = Math.Max(0, Math.Min(placed, result.Length));
        tracked = moved;
        return result;
    }

    static int FindInvalidAdjacentOpener(string result, List<Restored> tracked, List<Restore> restores, bool table, Dictionary<int, SourceEdit> fixes) {
        if (tracked == null || tracked.Count < 2) return -1;
        int adjacentOpener = -1;
        for (int k = 0; k + 1 < tracked.Count; k++) {
            if (!tracked[k].Opener && tracked[k + 1].Opener && tracked[k].Pos + tracked[k].Len == tracked[k + 1].Pos) {
                adjacentOpener = tracked[k + 1].RestoreIndex;
                break;
            }
        }
        if (adjacentOpener < 0) return -1;
        if (TrackedMarkersParse(ParsedSpans(result, table), tracked, fixes)) return -1;
        if (adjacentOpener >= 0 && adjacentOpener < restores.Count && restores[adjacentOpener].Opener) return adjacentOpener;
        return -1;
    }

    static List<Span> ParsedSpans(string result, bool table) {
        return Build(MarkdownLivePreview.ParseInlineText(result, table, conservativeReferences: true), result);
    }

    static bool TrackedMarkersParse(List<Span> parsedSpans, List<Restored> tracked, Dictionary<int, SourceEdit> fixes = null) {
        for (int k = 0; k < tracked.Count; k++) {
            Restored item = tracked[k];
            SourceEdit fix;
            if (fixes != null && fixes.TryGetValue(item.Pos, out fix) && fix.Length == item.Len) continue;
            bool matched = false;
            for (int s = 0; s < parsedSpans.Count; s++) {
                Span span = parsedSpans[s];
                if (item.Opener ? (span.OpenStart == item.Pos && span.OpenLen == item.Len)
                    : (span.CloseStart == item.Pos && span.CloseLen == item.Len)) {
                    matched = true;
                    break;
                }
            }
            if (!matched) return false;
        }
        return true;
    }

    internal static string RepairEdgeWhitespace(string result, List<Restored> output, Action<int,int,int> move) {
        var entries = new List<Restored>(output);
        int idx = 0;
        while (idx < entries.Count) {
            Restored item = entries[idx];
            int groupStart = item.Pos;
            int groupEnd = item.Pos + item.Len;
            int last = idx;
            while (last + 1 < entries.Count && entries[last + 1].Opener == item.Opener && entries[last + 1].EdgeFlanking == item.EdgeFlanking &&
                entries[last + 1].Pos == groupEnd) {
                last++;
                groupEnd += entries[last].Len;
            }
            int total = groupEnd - groupStart;
            idx = last + 1;
            if (item.Opener || !item.EdgeFlanking || groupStart < 0 || groupEnd > result.Length) continue;
            int from = groupStart;
            while (from > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(result[from - 1])) from--;
            int run = groupStart - from;
            if (run <= 0) continue;
            string markers = result.Substring(groupStart, total);
            string spaces = result.Substring(from, run);
            result = result.Substring(0, from) + markers + spaces + result.Substring(groupEnd);
            move(groupStart, total, from);
            ShiftRestored(entries, groupStart, total, from);
        }
        idx = entries.Count - 1;
        while (idx >= 0) {
            Restored item = entries[idx];
            int groupStart = item.Pos;
            int groupEnd = item.Pos + item.Len;
            int first = idx;
            while (first > 0 && entries[first - 1].Opener == item.Opener && entries[first - 1].EdgeFlanking == item.EdgeFlanking &&
                entries[first - 1].Pos + entries[first - 1].Len == groupStart) {
                first--;
                groupStart = entries[first].Pos;
            }
            int total = groupEnd - groupStart;
            idx = first - 1;
            if (!item.Opener || !item.EdgeFlanking || groupStart < 0 || groupEnd > result.Length) continue;
            int to = groupEnd;
            while (to < result.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(result[to])) to++;
            int run = to - groupEnd;
            if (run <= 0) continue;
            string markers = result.Substring(groupStart, total);
            string spaces = result.Substring(groupEnd, run);
            result = result.Substring(0, groupStart) + spaces + markers + result.Substring(to);
            int target = to - total;
            move(groupStart, total, target);
            ShiftRestored(entries, groupStart, total, target);
        }
        return result;
    }

    static void ShiftRestored(List<Restored> entries, int source, int length, int target) {
        for (int k = 0; k < entries.Count; k++) {
            Restored entry = entries[k];
            if (target < source) {
                if (entry.Pos >= source && entry.Pos < source + length) entry.Pos += target - source;
                else if (entry.Pos >= target && entry.Pos < source) entry.Pos += length;
            } else {
                if (entry.Pos >= source && entry.Pos < source + length) entry.Pos += target - source;
                else if (entry.Pos >= source + length && entry.Pos < target + length) entry.Pos -= length;
            }
            entries[k] = entry;
        }
    }

    static void AddReplaceEdit(List<Edit> edits, int pos, int len, string rep, int seq) {
        if (len <= 0) return;
        Edit edit = new Edit();
        edit.Start = pos;
        edit.Length = len;
        edit.Kind = 5;
        edit.Seq = seq;
        edit.Text = rep;
        edits.Add(edit);
    }

    static void FuseAdjacentEmphasis(List<Span> spans, bool[] removed, bool[] mask, string text, int start, int end, List<Edit> edits, ref int seq) {
        bool[] merged = (bool[])removed.Clone();
        while (true) {
            int leftIndex = -1, rightIndex = -1;
            Span leftSpan = new Span(), rightSpan = new Span();
            for (int i = 0; i < spans.Count; i++) {
                Span s = spans[i];
                if ((s.Kind != SpanKind.Emphasis && s.Kind != SpanKind.Code) || merged[i] || s.CloseLen <= 0 || s.OpenLen <= 0 || s.OpenText == null || s.CloseText == null || s.OpenText.Length == 0 || s.CloseText.Length == 0) continue;
                bool content = s.Kind == SpanKind.Code ? s.CloseStart > s.OpenStart + s.OpenLen : AnyContent(mask, text, s.OpenStart + s.OpenLen, s.CloseStart);
                if (!content) continue;
                if (leftIndex < 0 && s.CloseStart + s.CloseLen == start && s.OpenStart + s.OpenLen <= start) { leftSpan = s; leftIndex = i; }
                if (rightIndex < 0 && s.OpenStart == end && end <= s.CloseStart) { rightSpan = s; rightIndex = i; }
            }
            if (leftIndex < 0 || rightIndex < 0) return;
            if (leftSpan.Kind != rightSpan.Kind || !SameEnclosingSpans(spans, merged, leftSpan, rightSpan)) return;
            if (leftSpan.Kind == SpanKind.Code) {
                FuseAdjacentCode(text, leftSpan, rightSpan, edits, ref seq);
                return;
            }
            if (leftSpan.CloseText != rightSpan.OpenText) return;
            AddRemove(edits, leftSpan.CloseStart, leftSpan.CloseLen, seq++);
            AddRemove(edits, rightSpan.OpenStart, rightSpan.OpenLen, seq++);
            merged[leftIndex] = true;
            merged[rightIndex] = true;
            start = leftSpan.CloseStart;
            end = rightSpan.OpenStart + rightSpan.OpenLen;
        }
    }

    static void FuseAdjacentCode(string text, Span left, Span right, List<Edit> edits, ref int seq) {
        int leftInner = left.OpenStart + left.OpenLen, rightInner = right.OpenStart + right.OpenLen;
        int leftPad = CodePadding(text, leftInner, left.CloseStart), rightPad = CodePadding(text, rightInner, right.CloseStart);
        string content = text.Substring(leftInner + leftPad, left.CloseStart - leftPad - leftInner - leftPad) +
            text.Substring(rightInner + rightPad, right.CloseStart - rightPad - rightInner - rightPad);
        AddRemove(edits, left.CloseStart - leftPad, left.CloseLen + leftPad, seq++);
        AddRemove(edits, right.OpenStart, right.OpenLen + rightPad, seq++);
        FuseCodeBoundary(edits, left.OpenStart, left.OpenLen + leftPad, right.CloseStart - rightPad, right.CloseLen + rightPad, content, ref seq);
    }

    internal static int CodePadding(string text, int innerStart, int innerEnd) {
        if (innerEnd - innerStart < 2 || text[innerStart] != ' ' || text[innerEnd - 1] != ' ') return 0;
        for (int p = innerStart + 1; p < innerEnd - 1; p++) if (text[p] != ' ') return 1;
        return 0;
    }

    static int FuseCodeBoundary(List<Edit> edits, int openStart, int openLength, int closeStart, int closeLength, string content, ref int seq) {
        string open, close;
        int fence = CodeFence(content, out open, out close);
        AddReplaceEdit(edits, openStart, openLength, open, seq++);
        AddReplaceEdit(edits, closeStart, closeLength, close, seq++);
        return fence;
    }

    internal static int CodeFence(string content, out string open, out string close) {
        int longest = 0;
        for (int p = 0; p < content.Length; ) {
            if (content[p] != '`') { p++; continue; }
            int run = 1;
            while (p + run < content.Length && content[p + run] == '`') run++;
            if (run > longest) longest = run;
            p += run;
        }
        string fence = new string('`', longest + 1);
        bool pad = content.Length > 0 && (content[0] == '`' || content[content.Length - 1] == '`' ||
            (content[0] == ' ' && content[content.Length - 1] == ' ' && content.Trim(' ').Length > 0));
        open = pad ? fence + " " : fence;
        close = pad ? " " + fence : fence;
        return fence.Length;
    }

    internal static int CodeClosePrefixLength(string markers) {
        if (string.IsNullOrEmpty(markers)) return 0;
        int p = markers.Length > 1 && markers[0] == ' ' && markers[1] == '`' ? 1 : 0;
        int q = p;
        while (q < markers.Length && markers[q] == '`') q++;
        if (q > p) return q;
        InlineHtml.Tag tag = InlineHtml.Read(markers, 0);
        return tag != null && tag.Closing && InlineHtml.Code(tag.Name) ? tag.End : 0;
    }

    internal static bool ContainsCodeOpen(string open) {
        if (string.IsNullOrEmpty(open)) return false;
        for (int i = 0; i < open.Length; i++) {
            if (open[i] == '`') return true;
            if (open[i] != '<') continue;
            InlineHtml.Tag tag = InlineHtml.Read(open, i);
            if (tag != null && !tag.Closing && InlineHtml.Code(tag.Name)) return true;
        }
        return false;
    }

    internal static bool CodeFenceHolds(string raw, int ticks, string body) {
        if (ticks <= 0 || raw == null || body == null) return false;
        if (raw.Length > 0 && (raw[0] == '`' || raw[raw.Length - 1] == '`')) return false;
        for (int p = 0; p < raw.Length;) {
            if (raw[p] != '`') { p++; continue; }
            int first = p++;
            while (p < raw.Length && raw[p] == '`') p++;
            if (p - first == ticks) return false;
        }
        int pad = CodePadding(raw, 0, raw.Length);
        return raw.Length - 2 * pad == body.Length && string.CompareOrdinal(raw, pad, body, 0, body.Length) == 0;
    }

    static bool CutCodeFences(Span span, string text, int start, int end, string inserted, out SourceEdit open, out SourceEdit close) {
        open = close = new SourceEdit();
        int inner = span.OpenStart + span.OpenLen;
        if (end < start || (end == start && string.IsNullOrEmpty(inserted)) || start < inner || end > span.CloseStart || span.Kind != SpanKind.Code ||
            string.IsNullOrEmpty(span.OpenText) || span.OpenText[0] != '`') return false;
        int pad = CodePadding(text, inner, span.CloseStart);
        int lead = start > inner ? pad : 0, trail = end < span.CloseStart ? pad : 0;
        string mid = inserted ?? string.Empty;
        string raw = text.Substring(inner, start - inner) + mid + text.Substring(end, span.CloseStart - end);
        if (raw.Length <= lead + trail) return false;
        string body = raw.Substring(lead, raw.Length - lead - trail);
        if (CodeFenceHolds(raw, span.OpenLen, body)) return false;
        string newOpen, newClose;
        CodeFence(body, out newOpen, out newClose);
        open = new SourceEdit(span.OpenStart, span.OpenLen + lead, newOpen);
        close = new SourceEdit(span.CloseStart - trail, span.CloseLen + trail, newClose);
        return true;
    }

    struct CodeRepair {
        internal int Index;
        internal Restore Original;
        internal string Marker;
        internal SourceEdit Partner;
    }

    static bool RepairRestoredCode(string text, string inserted, IList<CodeRepair> repairs,
        List<Edit> edits, List<Restore> restores, bool[] keep, bool table, ref int seq) {
        int count = edits.Count;
        foreach (CodeRepair repair in repairs) {
            Restore moved = repair.Original;
            moved.Text = repair.Marker;
            restores[repair.Index] = moved;
            SourceEdit partner = repair.Partner;
            AddReplaceEdit(edits, partner.Offset, partner.Length, partner.Text, seq++);
        }
        int assembledCaret;
        List<Restored> tracked;
        var positions = new int[text.Length];
        string candidate = AssembleRebalanced(text, inserted, edits, restores, keep, out assembledCaret, out tracked, positions);
        List<Span> parsed = ParsedSpans(candidate, table);
        bool valid = TrackedMarkersParse(parsed, tracked);
        foreach (CodeRepair repair in repairs) {
            if (!valid) break;
            bool opener = repair.Original.Opener;
            SourceEdit partner = repair.Partner;
            int bodyEdge = ProjectedMarkerPosition(positions, opener ? partner.Offset - 1 : partner.Offset + partner.Length, 1);
            if (bodyEdge < 0 && repair.Original.InsertInside && inserted.Length > 0)
                bodyEdge = opener ? assembledCaret - 1 : assembledCaret - inserted.Length;
            int index = tracked.FindIndex(t => t.RestoreIndex == repair.Index);
            if (bodyEdge < 0 || index < 0) { valid = false; break; }
            Restored item = tracked[index];
            int first = opener ? item.Pos : bodyEdge - partner.Text.Length;
            int last = opener ? bodyEdge + 1 + partner.Text.Length : item.Pos + item.Len;
            valid = parsed.Exists(p => p.Kind == SpanKind.Code && p.OpenStart == first && p.CloseStart + p.CloseLen == last);
        }
        if (valid) return true;
        foreach (CodeRepair repair in repairs) restores[repair.Index] = repair.Original;
        seq -= edits.Count - count;
        edits.RemoveRange(count, edits.Count - count);
        return false;
    }

    static bool Encloses(Span outer, Span inner) {
        return outer.OpenStart < inner.OpenStart && inner.CloseStart + inner.CloseLen <= outer.CloseStart;
    }

    static bool SameEnclosingSpans(List<Span> spans, bool[] removed, Span a, Span b) {
        for (int i = 0; i < spans.Count; i++) {
            Span s = spans[i];
            if (s.Kind == SpanKind.Atomic || s.CloseLen <= 0 || removed[i]) continue;
            if (Encloses(s, a) != Encloses(s, b)) return false;
        }
        return true;
    }

    static bool[] SurvivingMarkerMask(List<Span> spans, bool[] removed, bool[] mask, int start, int end) {
        var live = (bool[])mask.Clone();
        for (int i = 0; i < spans.Count; i++) {
            Span s = spans[i];
            if (s.Kind == SpanKind.Emphasis || s.Kind == SpanKind.Atomic || s.CloseLen <= 0 || removed[i]) continue;
            UnmarkOutside(live, s.OpenStart, s.OpenLen, start, end);
            UnmarkOutside(live, s.CloseStart, s.CloseLen, start, end);
        }
        return live;
    }

    static void UnmarkOutside(bool[] mask, int at, int length, int start, int end) {
        if (at < end && at + length > start) return;
        int last = Math.Min(mask.Length, at + length);
        for (int p = Math.Max(0, at); p < last; p++) mask[p] = false;
    }

    static void FuseRestoredNeighbors(List<Span> spans, bool[] removed, string text, int start, int end, string inserted, List<Edit> edits, List<Restore> restores, bool[] keep, bool table, ref int seq) {
        for (int side = 0; side < 2; side++) {
            bool after = side == 1;
            int r = -1;
            if (after) { for (int i = restores.Count - 1; i >= 0; i--) if (keep[i]) { r = i; break; } }
            else { for (int i = 0; i < restores.Count; i++) if (keep[i]) { r = i; break; } }
            if (r < 0) return;
            Restore restore = restores[r];
            if (restore.Opener == after || restore.PartnerStart < 0 || restore.PartnerLen <= 0 || string.IsNullOrEmpty(restore.Text)) continue;
            if (inserted.Length > 0 && restore.Pre == after) continue;
            int partner = -1, neighbor = -1;
            for (int i = 0; i < spans.Count; i++) {
                Span s = spans[i];
                if ((s.Kind != SpanKind.Emphasis && s.Kind != SpanKind.Code) || s.OpenLen <= 0 || s.CloseLen <= 0) continue;
                if (partner < 0 && (restore.Opener ? s.CloseStart : s.OpenStart) == restore.PartnerStart) partner = i;
                if (neighbor < 0 && !removed[i] && (after ? s.OpenStart == end : s.CloseStart + s.CloseLen == start)) neighbor = i;
            }
            if (partner < 0 || neighbor < 0 || partner == neighbor) continue;
            Span moved = spans[partner];
            Span other = spans[neighbor];
            if (moved.Kind != other.Kind) continue;
            if (restore.Opener) { moved.OpenStart = restore.Pos; moved.OpenLen = 0; }
            else { moved.CloseStart = restore.Pos; moved.CloseLen = 0; }
            if (!SameEnclosingSpans(spans, removed, moved, other)) continue;
            int editCount = edits.Count;
            if (other.Kind == SpanKind.Code) {
                keep[r] = false;
                int fence = FuseRestoredCode(text, inserted, spans[partner], other, after, start, end, edits, ref seq);
                if (NeighborFusionParses(text, inserted, edits, restores, keep, other, after, fence, table)) continue;
                edits.RemoveRange(editCount, edits.Count - editCount);
                keep[r] = true;
                continue;
            }
            string touching = after ? other.OpenText : other.CloseText;
            if (restore.Text != touching) continue;
            keep[r] = false;
            if (after) AddRemove(edits, other.OpenStart, other.OpenLen, seq++);
            else AddRemove(edits, other.CloseStart, other.CloseLen, seq++);
            if (NeighborFusionParses(text, inserted, edits, restores, keep, other, after, after ? other.CloseLen : other.OpenLen, table)) continue;
            edits.RemoveRange(editCount, edits.Count - editCount);
            keep[r] = true;
        }
    }

    static int FuseRestoredCode(string text, string inserted, Span moved, Span other, bool after, int start, int end, List<Edit> edits, ref int seq) {
        int otherInner = other.OpenStart + other.OpenLen;
        int otherPad = CodePadding(text, otherInner, other.CloseStart);
        string otherContent = text.Substring(otherInner + otherPad, other.CloseStart - otherPad - otherInner - otherPad);
        int movedInner = moved.OpenStart + moved.OpenLen;
        int origPad = CodePadding(text, movedInner, moved.CloseStart);
        if (after) {
            int movedEnd = Math.Min(start, moved.CloseStart);
            int leftPad = origPad > 0 && movedEnd > movedInner ? origPad : 0;
            int tailPad = origPad > 0 && movedEnd == moved.CloseStart ? origPad : 0;
            string content = text.Substring(movedInner + leftPad, movedEnd - tailPad - (movedInner + leftPad)) + inserted + otherContent;
            AddRemove(edits, movedEnd - tailPad, tailPad, seq++);
            AddRemove(edits, other.OpenStart, other.OpenLen + otherPad, seq++);
            return FuseCodeBoundary(edits, moved.OpenStart, moved.OpenLen + leftPad, other.CloseStart - otherPad, other.CloseLen + otherPad, content, ref seq);
        }
        int movedStart = Math.Max(end, movedInner);
        int rightPad = origPad > 0 && movedStart < moved.CloseStart ? origPad : 0;
        int headPad = origPad > 0 && movedStart == movedInner ? origPad : 0;
        string fused = otherContent + inserted + text.Substring(movedStart + headPad, moved.CloseStart - rightPad - (movedStart + headPad));
        AddRemove(edits, other.CloseStart - otherPad, other.CloseLen + otherPad, seq++);
        AddRemove(edits, movedStart, headPad, seq++);
        return FuseCodeBoundary(edits, other.OpenStart, other.OpenLen + otherPad, moved.CloseStart - rightPad, moved.CloseLen + rightPad, fused, ref seq);
    }

    static bool FusePairedCode(string text, string inserted, int start, int end, Restore closer, Restore opener, List<Edit> edits, List<Restore> restores, bool[] keep, bool table, ref int seq) {
        int leftOpen = closer.PartnerStart, leftOpenLen = closer.PartnerLen, leftClose = closer.Anchor;
        int rightClose = opener.PartnerStart, rightCloseLen = opener.PartnerLen;
        int leftInner = leftOpen + leftOpenLen, rightInner = opener.Anchor + opener.Text.Length;
        if (leftInner > leftClose || rightInner > rightClose || rightClose + rightCloseLen > text.Length) return false;
        int leftEnd = Math.Min(start, leftClose), rightStart = Math.Max(end, rightInner);
        if (leftEnd < leftInner || rightStart > rightClose) return false;
        int leftPad = CodePadding(text, leftInner, leftClose), rightPad = CodePadding(text, rightInner, rightClose);
        int leadPad = leftPad > 0 && leftEnd > leftInner ? leftPad : 0;
        int tailPad = leftPad > 0 && leftEnd == leftClose ? leftPad : 0;
        int headPad = rightPad > 0 && rightStart == rightInner ? rightPad : 0;
        int trailPad = rightPad > 0 && rightStart < rightClose ? rightPad : 0;
        string content = text.Substring(leftInner + leadPad, leftEnd - tailPad - (leftInner + leadPad)) + inserted +
            text.Substring(rightStart + headPad, rightClose - trailPad - (rightStart + headPad));
        AddRemove(edits, leftEnd - tailPad, tailPad, seq++);
        AddRemove(edits, rightStart, headPad, seq++);
        FuseCodeBoundary(edits, leftOpen, leftOpenLen + leadPad, rightClose - trailPad, rightCloseLen + trailPad, content, ref seq);
        int unusedCaret;
        List<Restored> tracked;
        string candidate = AssembleRebalanced(text, inserted, edits, restores, keep, out unusedCaret, out tracked);
        int closeEnd = candidate.Length - (text.Length - (rightClose + rightCloseLen));
        foreach (Span span in ParsedSpans(candidate, table))
            if (span.Kind == SpanKind.Code && span.OpenStart == leftOpen && span.CloseStart + span.CloseLen == closeEnd) return true;
        return false;
    }

    static bool NeighborFusionParses(string text, string inserted, List<Edit> edits, List<Restore> restores, bool[] keep, Span other, bool after, int markerLen, bool table) {
        int unusedCaret;
        List<Restored> tracked;
        string candidate = AssembleRebalanced(text, inserted, edits, restores, keep, out unusedCaret, out tracked);
        List<Span> parsed = ParsedSpans(candidate, table);
        if (!TrackedMarkersParse(parsed, tracked)) return false;
        int outerEnd = candidate.Length - (text.Length - (other.CloseStart + other.CloseLen));
        for (int s = 0; s < parsed.Count; s++) {
            Span span = parsed[s];
            if (after ? (span.CloseLen == markerLen && span.CloseStart + span.CloseLen == outerEnd)
                : (span.OpenStart == other.OpenStart && span.OpenLen == markerLen)) return true;
        }
        return false;
    }

    static void AddRemove(List<Edit> edits, int start, int length, int seq) {
        if (length <= 0) return;
        Edit edit = new Edit();
        edit.Start = start;
        edit.Length = length;
        edit.Kind = 5;
        edit.Seq = seq;
        edit.Text = string.Empty;
        edits.Add(edit);
    }

    static void AddInsert(List<Edit> edits, int start, string value, int seq) {
        if (string.IsNullOrEmpty(value)) return;
        Edit edit = new Edit();
        edit.Start = start;
        edit.Length = 0;
        edit.Kind = 5;
        edit.Seq = seq;
        edit.Text = value;
        edits.Add(edit);
    }

    static Restore MakeRestore(SpanKind kind, int pos, int anchor, string text, int seq, bool opener, bool pre, int partnerStart, int partnerLen) {
        Restore restore = new Restore();
        restore.EdgeFlanking = kind == SpanKind.Emphasis || kind == SpanKind.Tag;
        restore.Kind = kind;
        restore.Pos = pos;
        restore.Anchor = anchor;
        restore.Text = text;
        restore.Seq = seq;
        restore.Opener = opener;
        restore.Pre = pre;
        restore.PartnerStart = partnerStart;
        restore.PartnerLen = partnerLen;
        return restore;
    }

    internal static bool[] MarkerMask(List<Span> spans, int length) {
        var mask = new bool[length];
        if (spans == null) return mask;
        for (int i = 0; i < spans.Count; i++) {
            Span span = spans[i];
            if (span.Kind == SpanKind.Atomic || span.CloseLen <= 0) continue;
            MarkRun(mask, span.OpenStart, span.OpenLen);
            MarkRun(mask, span.CloseStart, span.CloseLen);
        }
        return mask;
    }

    internal static void MarkRun(bool[] mask, int start, int length) {
        int last = Math.Min(mask.Length, start + length);
        for (int p = Math.Max(0, start); p < last; p++) mask[p] = true;
    }

    static bool AnyChar(bool[] mask, int start, int end) {
        if (start < 0) start = 0;
        if (end > mask.Length) end = mask.Length;
        for (int i = start; i < end; i++)
            if (!mask[i]) return true;
        return false;
    }

    static bool AnyContent(bool[] mask, string text, int start, int end) {
        if (start < 0) start = 0;
        if (end > mask.Length) end = mask.Length;
        for (int i = start; i < end; i++)
            if (!mask[i] && !MarkdownLivePreview.IsInlineFlankingWhitespace(text[i])) return true;
        return false;
    }

    internal static List<Span> Join(List<Span> first, List<Span> last, int lastDelta) {
        var joined = new List<Span>();
        if (first != null) joined.AddRange(first);
        if (last == null) return joined;
        for (int i = 0; i < last.Count; i++) {
            Span span = last[i];
            span.OpenStart += lastDelta;
            if (span.CloseStart >= 0) span.CloseStart += lastDelta;
            joined.Add(span);
        }
        return joined;
    }

    internal static bool UnderscoreIntraword(string text, int start, int length, bool opener) {
        if (text == null) return false;
        int index = opener ? start - 1 : start + length;
        if (index < 0 || index >= text.Length) return false;
        char c = text[index];
        if (c == '`') {
            foreach (InlineToken token in MarkdownLivePreview.RawInlineTokens(text))
                if (token.Kind == InlineTokenKind.Code && (opener ? token.End == index + 1 : token.Start == index)) return true;
            return false;
        }
        if (char.IsLowSurrogate(c) && index > 0 && char.IsHighSurrogate(text[index - 1])) index--;
        return char.IsLetterOrDigit(text, index);
    }

    static bool IsDelimiter(Span span) {
        if (span.Kind != SpanKind.Emphasis || span.OpenLen <= 0 || span.OpenLen != span.CloseLen ||
            string.IsNullOrEmpty(span.OpenText)) return false;
        char ch = span.OpenText[0];
        return ch == '*' || ch == '_' || (span.OpenLen == 2 && (ch == '~' || ch == '='));
    }

    internal static List<Span> ProjectDelimiters(List<Span> spans, Func<int, int, int> project) {
        var retained = new List<Span>();
        if (spans == null) return retained;
        foreach (Span original in spans) {
            if (!IsDelimiter(original)) continue;
            Span span = original;
            span.OpenStart = project(original.OpenStart, original.OpenLen);
            span.CloseStart = project(original.CloseStart, original.CloseLen);
            if (span.OpenStart >= 0 && span.CloseStart > span.OpenStart + span.OpenLen) retained.Add(span);
        }
        return retained;
    }

    static Dictionary<int, InlineToken> EmphasisIndex(List<InlineToken> tokens) {
        var index = new Dictionary<int, InlineToken>();
        foreach (InlineToken token in tokens) {
            if (token.Kind != InlineTokenKind.Emphasis && token.Kind != InlineTokenKind.Strong &&
                token.Kind != InlineTokenKind.Strike && token.Kind != InlineTokenKind.Highlight) continue;
            for (int i = token.Start; i < token.BodyStart; i++) index[i] = token;
            for (int i = token.BodyEnd; i < token.End; i++) index[i] = token;
        }
        return index;
    }

    internal static bool IsDelimiterPromotion(List<Span> spans, string text, int at, string inserted, bool table, out List<Span> promoted) {
        promoted = null;
        if (String.IsNullOrEmpty(inserted) || text == null || at < 0 || at > text.Length) return false;
        char ch = inserted[0];
        if (ch != '*' && ch != '_') return false;
        for (int i = 1; i < inserted.Length; i++) if (inserted[i] != ch) return false;
        Dictionary<int, InlineToken> index = null;
        foreach (Span span in spans) {
            if (!IsDelimiter(span) || span.OpenText[0] != ch || span.CloseStart + span.CloseLen != at) continue;
            int first = span.OpenStart - inserted.Length, body = span.OpenStart + span.OpenLen;
            if (first < 0) continue;
            int p = first;
            while (p < span.OpenStart && text[p] == ch) p++;
            if (p != span.OpenStart) continue;
            if (index == null) index = EmphasisIndex(MarkdownLivePreview.RawInlineTokens(text.Insert(at, inserted), table));
            int last = at + inserted.Length;
            // A triple run can consist of nested strong/emphasis tokens around the same body.
            int left = first, right = last;
            while (left < body) {
                InlineToken token;
                if (!index.TryGetValue(left, out token) || token.Start != left || token.End != right ||
                    token.BodyStart <= left || token.BodyStart > body || token.BodyEnd < span.CloseStart) break;
                left = token.BodyStart; right = token.BodyEnd;
            }
            if (left != body || right != span.CloseStart) continue;
            if (promoted == null) promoted = new List<Span>();
            promoted.Add(span);
        }
        return promoted != null;
    }

    static bool JoinsLiteral(string text, Dictionary<int, InlineToken> index, int at, int length, int left, int right) {
        int end = at + length;
        return (at == right && at > 0 && text[at - 1] == text[at] && !index.ContainsKey(at - 1)) ||
            (end == left && end < text.Length && text[end] == text[at] && !index.ContainsKey(end));
    }

    static bool ExactPair(Dictionary<int, InlineToken> index, int open, int close, int width) {
        InlineToken token;
        return index.TryGetValue(open, out token) && token.Start == open && token.BodyStart == open + width &&
            token.BodyEnd == close && token.End == close + width;
    }

    static string FallbackTag(Span span) {
        char marker = string.IsNullOrEmpty(span.OpenText) ? '*' : span.OpenText[0];
        return marker == '~' ? "del" : marker == '=' ? "mark" : span.OpenLen == 1 ? "em" : "strong";
    }

    static void ReplacePair(Dictionary<int, SourceEdit> edits, Span span, bool stars) {
        string marker = stars ? new string('*', span.OpenLen) : null;
        string tag = FallbackTag(span);
        edits[span.OpenStart] = new SourceEdit(span.OpenStart, span.OpenLen, marker ?? "<" + tag + ">");
        edits[span.CloseStart] = new SourceEdit(span.CloseStart, span.CloseLen, marker ?? "</" + tag + ">");
    }

    static bool[] OpaqueMask(List<InlineToken> tokens, int length) {
        var mask = new bool[length];
        foreach (var token in tokens) {
            switch (token.Kind) {
                case InlineTokenKind.Code:
                case InlineTokenKind.Math:
                case InlineTokenKind.Image:
                case InlineTokenKind.Footnote:
                case InlineTokenKind.Autolink:
                case InlineTokenKind.HtmlLiteral:
                case InlineTokenKind.HtmlComment:
                    MarkRun(mask, token.Start, token.End - token.Start);
                    break;
                case InlineTokenKind.Html:
                case InlineTokenKind.Link:
                case InlineTokenKind.Reference:
                    if (token.Tag != null && (InlineHtml.OpaqueBody(token.Tag.Name) || token.Tag.Name == "img")) {
                        MarkRun(mask, token.Start, token.End - token.Start);
                    } else {
                        MarkRun(mask, token.Start, token.BodyStart - token.Start);
                        MarkRun(mask, token.BodyEnd, token.End - token.BodyEnd);
                    }
                    break;
            }
        }
        return mask;
    }

    static bool AnyMasked(bool[] mask, int start, int length) {
        int end = Math.Min(mask.Length, start + length);
        for (int i = Math.Max(0, start); i < end; i++) if (mask[i]) return true;
        return false;
    }

    static bool IsEscapedAt(string text, bool[] opaque, int index) {
        int count = 0;
        for (int p = index - 1; p >= 0 && text[p] == '\\' && !opaque[p]; p--) count++;
        return (count & 1) != 0;
    }

    internal static bool EscapesNext(string text, int at, bool table) {
        if (text == null || at <= 0 || at > text.Length || text[at - 1] != '\\') return false;
        return IsEscapedAt(text, OpaqueMask(MarkdownLivePreview.RawInlineTokens(text, table), text.Length), at);
    }

    static bool SameDelimiterRun(string text, int aStart, int aLen, int bStart, int bLen) {
        if (aLen <= 0 || bLen <= 0 || aStart < 0 || bStart < 0 || aStart >= text.Length || bStart >= text.Length) return false;
        char ch = text[aStart];
        if (ch != text[bStart]) return false;
        int lo = Math.Min(aStart, bStart), hi = Math.Max(aStart + aLen, bStart + bLen);
        if (hi > text.Length) return false;
        for (int i = lo; i < hi; i++) if (text[i] != ch) return false;
        return true;
    }

    static bool ExactHtmlPair(List<InlineToken> tokens, int open, int close, string tag) {
        int openLen = tag.Length + 2, closeLen = tag.Length + 3;
        foreach (InlineToken token in tokens) {
            if (token.Kind == InlineTokenKind.Html && token.Tag != null && token.Tag.Name == tag &&
                token.Start == open && token.BodyStart == open + openLen &&
                token.BodyEnd == close && token.End == close + closeLen) return true;
        }
        return false;
    }

    static Dictionary<int, SourceEdit> DelimiterRepairs(List<Span> retained, string text, bool table, int left, int right, List<InlineToken> tokens = null, bool allowPromotion = false, string original = null, string inserted = null) {
        if (retained.Count == 0) return new Dictionary<int, SourceEdit>();
        var rawTokens = tokens ?? MarkdownLivePreview.RawInlineTokens(text, table);
        var opaque = OpaqueMask(rawTokens, text.Length);
        var baseIndex = EmphasisIndex(rawTokens);
        var excluded = new bool[retained.Count];
        List<Span> promoted;
        if (allowPromotion && IsDelimiterPromotion(retained, original, left, inserted, table, out promoted))
            foreach (Span span in promoted) excluded[retained.IndexOf(span)] = true;
        var escaped = new bool[retained.Count];
        bool anyEscaped = false;
        for (int i = 0; i < retained.Count; i++) {
            Span span = retained[i];
            if (AnyMasked(opaque, span.OpenStart, span.OpenLen) || AnyMasked(opaque, span.CloseStart, span.CloseLen)) {
                excluded[i] = true;
            } else if (IsEscapedAt(text, opaque, span.OpenStart) || IsEscapedAt(text, opaque, span.CloseStart)) {
                excluded[i] = escaped[i] = anyEscaped = true;
            }
        }
        while (anyEscaped) {
            anyEscaped = false;
            for (int i = 0; i < retained.Count; i++) {
                if (excluded[i]) continue;
                Span span = retained[i];
                for (int j = 0; j < retained.Count; j++) {
                    if (!escaped[j]) continue;
                    Span other = retained[j];
                    if (SameDelimiterRun(text, span.OpenStart, span.OpenLen, other.OpenStart, other.OpenLen) ||
                        SameDelimiterRun(text, span.OpenStart, span.OpenLen, other.CloseStart, other.CloseLen) ||
                        SameDelimiterRun(text, span.CloseStart, span.CloseLen, other.OpenStart, other.OpenLen) ||
                        SameDelimiterRun(text, span.CloseStart, span.CloseLen, other.CloseStart, other.CloseLen)) {
                        excluded[i] = escaped[i] = anyEscaped = true;
                        break;
                    }
                }
            }
        }
        var activeIdx = new List<int>(retained.Count);
        for (int attempt = 0; attempt <= retained.Count; attempt++) {
            activeIdx.Clear();
            for (int i = 0; i < retained.Count; i++) if (!excluded[i]) activeIdx.Add(i);
            if (activeIdx.Count == 0) return new Dictionary<int, SourceEdit>();
            var edits = new Dictionary<int, SourceEdit>();
            var trials = new List<Span>();
            foreach (int i in activeIdx) {
                Span span = retained[i];
                if (ExactPair(baseIndex, span.OpenStart, span.CloseStart, span.OpenLen) &&
                    !JoinsLiteral(text, baseIndex, span.OpenStart, span.OpenLen, left, right) &&
                    !JoinsLiteral(text, baseIndex, span.CloseStart, span.CloseLen, left, right)) continue;
                bool stars = text[span.OpenStart] == '_';
                if (stars) trials.Add(span);
                ReplacePair(edits, span, stars);
            }
            if (edits.Count == 0) return edits;
            int unused = -1;
            var positions = new int[text.Length];
            string candidate = ApplyDelimiterRepairs(text, edits, ref unused, positions);
            var candTokens = MarkdownLivePreview.RawInlineTokens(candidate, table);
            var index = EmphasisIndex(candTokens);
            bool retagged = false;
            foreach (Span span in trials) {
                int open = positions[span.OpenStart], close = positions[span.CloseStart];
                if (!ExactPair(index, open, close, span.OpenLen) ||
                    JoinsLiteral(candidate, index, open, span.OpenLen, open + span.OpenLen, open) ||
                    JoinsLiteral(candidate, index, close, span.CloseLen, close + span.CloseLen, close)) {
                    ReplacePair(edits, span, false);
                    retagged = true;
                }
            }
            if (retagged) {
                candidate = ApplyDelimiterRepairs(text, edits, ref unused, positions);
                candTokens = MarkdownLivePreview.RawInlineTokens(candidate, table);
                index = EmphasisIndex(candTokens);
            }
            for (int pass = 0; pass < activeIdx.Count; pass++) {
                bool added = false;
                foreach (int i in activeIdx) {
                    Span span = retained[i];
                    SourceEdit fix;
                    if (edits.TryGetValue(span.OpenStart, out fix) && fix.Text.Length != span.OpenLen) continue;
                    if (!ExactPair(index, positions[span.OpenStart], positions[span.CloseStart], span.OpenLen)) {
                        ReplacePair(edits, span, false);
                        added = true;
                    }
                }
                if (!added) break;
                candidate = ApplyDelimiterRepairs(text, edits, ref unused, positions);
                candTokens = MarkdownLivePreview.RawInlineTokens(candidate, table);
                index = EmphasisIndex(candTokens);
            }
            bool failed = false;
            foreach (int i in activeIdx) {
                Span span = retained[i];
                SourceEdit fix;
                if (!edits.TryGetValue(span.OpenStart, out fix) || fix.Text.Length == span.OpenLen) continue;
                if (!ExactHtmlPair(candTokens, positions[span.OpenStart], positions[span.CloseStart], FallbackTag(span))) {
                    excluded[i] = true;
                    failed = true;
                }
            }
            if (!failed) return edits;
        }
        return new Dictionary<int, SourceEdit>();
    }

    internal static string RepairVisibleDelimiters(List<Span> retained, string text, bool table, List<SourceEdit> repairs) {
        int unused = -1;
        var fixes = DelimiterRepairs(retained, text, table, -1, -1);
        return ApplyDelimiterRepairs(text, fixes, ref unused, record: repairs);
    }

    internal static string RepairPlannedDelimiters(List<Span> retained, string edited, bool table, int editStart, int editEnd, int[] trackOffsets = null) {
        if (retained == null || retained.Count == 0 || string.IsNullOrEmpty(edited)) return null;
        var fixes = DelimiterRepairs(retained, edited, table, editStart, editEnd);
        if (fixes.Count == 0) return null;
        int unused = -1;
        return ApplyDelimiterRepairs(edited, fixes, ref unused, trackOffsets: trackOffsets);
    }

    internal static string RepairPlannedDelimiters(List<Span> planned, string edited, bool table, List<SourceEdit> fixes) {
        var repairs = DelimiterRepairs(planned, edited, table, -1, -1);
        if (repairs.Count == 0) return null;
        fixes.AddRange(repairs.Values);
        int unused = -1;
        return ApplyDelimiterRepairs(edited, repairs, ref unused);
    }

    static string ApplyDelimiterRepairs(string text, Dictionary<int, SourceEdit> edits, ref int caret, int[] positions = null, List<SourceEdit> record = null, int[] trackOffsets = null) {
        if (edits.Count == 0) return text;
        var built = new StringBuilder(text.Length);
        int original = caret;
        int[] originals = trackOffsets == null ? null : (int[])trackOffsets.Clone();
        for (int p = 0; p < text.Length; ) {
            if (positions != null) positions[p] = built.Length;
            SourceEdit edit;
            if (!edits.TryGetValue(p, out edit)) { built.Append(text[p++]); continue; }
            if (record != null) record.Add(new SourceEdit(built.Length, edit.Length, edit.Text));
            built.Append(edit.Text);
            if (original > p) caret += edit.Text.Length - Math.Min(edit.Length, original - p);
            if (originals != null)
                for (int k = 0; k < originals.Length; k++)
                    if (originals[k] > p) trackOffsets[k] += edit.Text.Length - Math.Min(edit.Length, originals[k] - p);
            p += edit.Length;
        }
        return built.ToString();
    }

    static Dictionary<int, SourceEdit> EditRepairs(List<Span> spans, string text, int start, int end, string inserted, bool table, out string edited, bool allowPromotion = false) {
        edited = text;
        if (text == null || start < 0 || end < start || end > text.Length) return new Dictionary<int, SourceEdit>();
        int shift = inserted.Length - (end - start);
        var retained = ProjectDelimiters(spans, delegate(int at, int length) {
            if (at < 0 || at + length > text.Length || (at < end && at + length > start)) return -1;
            return at < start ? at : at + shift;
        });
        if (retained.Count > 0) edited = text.Substring(0, start) + inserted + text.Substring(end);
        var fixes = DelimiterRepairs(retained, edited, table, start, start + inserted.Length, allowPromotion: allowPromotion, original: text, inserted: inserted);
        if (spans != null && end > start) {
            foreach (Span span in spans) {
                SourceEdit open, close;
                if (!CutCodeFences(span, text, start, end, inserted, out open, out close)) continue;
                if (retained.Count == 0) edited = text.Substring(0, start) + inserted + text.Substring(end);
                close.Offset += shift;
                fixes[open.Offset] = open;
                fixes[close.Offset] = close;
            }
        }
        return fixes;
    }

    internal static void ExpandRemovedSeam(bool[] removed, ref int start, ref int end) {
        while (start > 0 && removed[start - 1]) start--;
        while (end < removed.Length && removed[end]) end++;
    }

    internal static bool NeedsBackslashSeamGuard(string text, int start, int end, string inserted, bool table) {
        if (text == null || start <= 0 || end <= start || end >= text.Length || !string.IsNullOrEmpty(inserted) ||
            text[start - 1] != '\\' || text[end] != '\\') return false;
        string math;
        if (!table && MathRender.OneLineDisplay(text, out math)) return false;
        bool[] opaque = OpaqueMask(MarkdownLivePreview.RawInlineTokens(text, table), text.Length);
        return !opaque[end] && IsEscapedAt(text, opaque, start);
    }

    internal static CommandResult PlanDelimiterEdit(List<Span> spans, string text, int start, int end, string inserted, bool table, bool allowPromotion = false, bool allowSeamGuard = true) {
        bool guardSeam = allowSeamGuard && NeedsBackslashSeamGuard(text, start, end, inserted, table);
        if (guardSeam) inserted = "\\";
        if (text != null && start > 0 && end > start && end < text.Length && inserted == string.Empty) {
            int right = end;
            while (right < text.Length && text[right] == '\\') right++;
            int left = start;
            if (right == end)
                while (left > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(text[left - 1])) left--;
            if (spans != null && (right != end || (left > 0 && text[left - 1] == '\\'))) {
                foreach (Span span in spans) {
                    if (!HasEscapableCloser(span) || span.CloseStart != right || start < span.OpenStart + span.OpenLen) continue;
                    int guardedCaret;
                    string guarded = Rebalance(spans, text, start, end, inserted, out guardedCaret, table: table, allowSeamGuard: allowSeamGuard);
                    return PlanMinimalRepair(text, text, text.Length, guarded, guardedCaret);
                }
            }
        }
        string edited;
        var fixes = EditRepairs(spans, text, start, end, inserted, table, out edited, allowPromotion);
        int caret = start + inserted.Length;
        if (fixes.Count == 0) {
            if (!guardSeam) return null;
            var plan = new CommandResult { SelectionStart = caret };
            plan.Add(start, end - start, inserted);
            return plan;
        }
        string updated = ApplyDelimiterRepairs(edited, fixes, ref caret);
        return PlanMinimalRepair(text, text, text.Length, updated, caret);
    }

    internal static CommandResult PlanUnderscoreInsertion(List<Span> spans, string text, int at, string inserted) {
        return PlanDelimiterEdit(spans, text, at, at, inserted ?? string.Empty, false);
    }

    internal static CommandResult PlanMinimalRepair(string first, string last, int originalLength, string updated, int caret) {
        int head = 0, headMax = Math.Min(first.Length, updated.Length);
        while (head < headMax && updated[head] == first[head]) head++;
        int tail = 0;
        if (last != null) {
            int tailMax = Math.Min(last.Length, Math.Min(originalLength, updated.Length) - head);
            while (tail < tailMax && updated[updated.Length - 1 - tail] == last[last.Length - 1 - tail]) tail++;
        }
        var plan = new CommandResult { SelectionStart = caret };
        plan.Add(head, originalLength - head - tail, updated.Substring(head, updated.Length - head - tail));
        return plan;
    }

    internal static Dictionary<int, SourceEdit> UnderscoreRepairs(List<Span> spans, string text, int start, int end, string inserted) {
        string edited;
        return EditRepairs(spans, text, start, end, inserted ?? string.Empty, false, out edited);
    }

    internal static string ReplaceWithRepairs(string text, int start, int end, string inserted, Dictionary<int, SourceEdit> fixes, out int caret) {
        if (text == null) text = string.Empty;
        if (inserted == null) inserted = string.Empty;
        if (start < 0) start = 0;
        if (start > text.Length) start = text.Length;
        if (end < start) end = start;
        if (end > text.Length) end = text.Length;
        caret = start + inserted.Length;
        string edited = text.Substring(0, start) + inserted + text.Substring(end);
        return fixes == null ? edited : ApplyDelimiterRepairs(edited, fixes, ref caret);
    }

    internal static bool IsEdgeWhitespaceOnly(string value) { return !HasContent(value); }

    static bool HasContent(string value) {
        return value != null && HasContent(value, 0, value.Length);
    }

    static bool HasContent(string text, int start, int end) {
        if (text == null) return false;
        if (start < 0) start = 0;
        if (end > text.Length) end = text.Length;
        for (int i = start; i < end; i++)
            if (!MarkdownLivePreview.IsInlineFlankingWhitespace(text[i])) return true;
        return false;
    }

    struct Restore {
        internal SpanKind Kind;
        internal int Pos, Anchor, Seq, PartnerStart, PartnerLen;
        internal string Text;
        internal bool Opener, Pre, EdgeFlanking;
        internal bool InsertInside { get { return Opener ? Pre : !Pre; } }
    }

    internal struct Restored {
        internal int Pos, Len, RestoreIndex;
        internal bool Opener, EdgeFlanking;
    }

    struct Edit {
        internal int Start, Length, Kind, Seq;
        internal string Text;
    }
}

internal static class InlineHtml {
    internal sealed class Tag {
        internal int Start, End, CloseStart, CloseEnd;
        internal string Name;
        internal bool Closing, Void, Invalid;
    }
    internal static bool BlockName(string name) {
        switch (name) {
            case "div": case "p": case "details": case "summary": case "blockquote":
            case "ul": case "ol": case "dl": case "figure": case "picture":
            case "center": case "hr": case "li": case "dt": case "dd":
            case "figcaption": case "pre":
            case "h1": case "h2": case "h3": case "h4": case "h5": case "h6": return true;
            default: return false;
        }
    }
    internal static bool Allowed(string name) {
        switch (name) {
            case "b": case "strong": case "i": case "em": case "s": case "del": case "strike":
            case "code": case "tt": case "samp": case "var": case "mark": case "a":
            case "sup": case "sub": case "ins": case "u": case "small": case "kbd":
            case "abbr": case "dfn": case "time": case "q": case "cite": case "wbr":
            case "br": case "img": case "picture": case "span": case "font": return true;
            default: return BlockName(name);
        }
    }
    internal static bool Code(string name) { return name == "code" || name == "tt" || name == "samp" || name == "var"; }
    internal static bool OpaqueBody(string name) { return Code(name) || name == "pre" || name == "picture"; }
    static bool RawBody(string name) { return Code(name) || name == "pre"; }
    internal static Tag Read(string text, int start) { return ReadCore(text, start, false); }
    internal static Tag ReadBlock(string text, int start) { return ReadCore(text, start, true); }
    static Tag ReadCore(string text, int start, bool blocks, bool external = false, bool sources = false) {
        if (start < 0 || start + 2 >= text.Length || text[start] != '<') return null;
        int p = start + 1; bool closing = text[p] == '/';
        if (closing) p++;
        int first = p, limit = Math.Min(text.Length, start + 4096);
        if (external && (p >= limit || !char.IsLetter(text[p]))) return null;
        while (p < limit && (char.IsLetterOrDigit(text[p]) || text[p] == '-' || external && text[p] == ':')) p++;
        if (p == first || p >= limit) return null;
        string name = text.Substring(first, p - first).ToLowerInvariant();
        bool source = sources && name == "source";
        if (!external && !source && (blocks ? !BlockName(name) : !Allowed(name))) return null;
        if (text[p] != '>' && text[p] != '/' && text[p] != ' ' && text[p] != '\t' && !(external && char.IsWhiteSpace(text[p]))) return null;
        char quote = '\0';
        for (; p < limit; p++) {
            char c = text[p];
            if (!external && (c == '\r' || c == '\n')) return null;
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c == '\'' || c == '"') { quote = c; continue; }
            if (c == '<') return null;
            if (c != '>') continue;
            bool empty = name == "br" || name == "wbr" || name == "img" || name == "hr" || source;
            if (closing && text.Substring(first + name.Length, p - first - name.Length).Trim().Length != 0) return null;
            if (!external && !empty && p > start && text[p - 1] == '/') return null;
            return new Tag { Start=start, End=p + 1, CloseStart=p + 1, CloseEnd=p + 1, Name=name, Closing=closing, Void=empty };
        }
        return null;
    }
    internal static string StripTags(string text) {
        var result = new System.Text.StringBuilder(text.Length);
        int copied = 0;
        bool noCommentEnd = false;
        for (int at = 0; at < text.Length;) {
            int start = text.IndexOf('<', at);
            if (start < 0) break;
            int end = -1;
            if (!noCommentEnd && start + 4 <= text.Length && string.CompareOrdinal(text, start, "<!--", 0, 4) == 0) {
                int close = text.IndexOf("-->", start + 4, StringComparison.Ordinal);
                if (close >= 0) end = close + 3;
                else noCommentEnd = true;
            }
            if (end < 0) {
                Tag tag = ReadCore(text, start, false, true);
                if (tag == null) { at = start + 1; continue; }
                end = tag.End;
            }
            result.Append(text, copied, start - copied);
            copied = at = end;
        }
        return copied == 0 ? text : result.Append(text, copied, text.Length - copied).ToString();
    }
    internal static Tag BlockTagLine(string text, out int start) {
        start = 0;
        if (text == null) return null;
        int p = 0;
        while (p < text.Length && p < 4 && (text[p] == ' ' || text[p] == '\t')) p++;
        if (p > 3 || p >= text.Length || text[p] != '<') return null;
        Tag tag = ReadBlock(text, p);
        if (tag == null) return null;
        for (int i = tag.End; i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return null;
        start = p;
        return tag;
    }
    internal static Tag LeadingBlockTag(string text, out int start) {
        start = 0;
        if (text == null) return null;
        int p = 0;
        while (p < text.Length && p < 4 && (text[p] == ' ' || text[p] == '\t')) p++;
        if (p > 3 || p >= text.Length || text[p] != '<') return null;
        Tag tag = ReadBlock(text, p);
        if (tag == null) return null;
        start = p;
        return tag;
    }
    internal static Tag RawClose(string text, Tag open, int limit, ref int budget) {
        for (int p = open.End; p < limit && budget > 0; p++, budget--) {
            if (text[p] == '\r' || text[p] == '\n') break;
            if (text[p] != '<' || p + 1 >= limit || text[p + 1] != '/') continue;
            Tag close = Read(text, p);
            if (close != null && close.End <= limit && close.Name == open.Name) return close;
        }
        return null;
    }
    internal static bool SingleLineBlock(string text, out Tag open) {
        open = null;
        if (text == null) return false;
        int start;
        Tag first = LeadingBlockTag(text, out start);
        if (first == null || first.Closing || first.Name == "hr") return false;
        Tag pair;
        if (first.Name == "pre") {
            int budget = text.Length;
            Tag close = RawClose(text, first, text.Length, ref budget);
            if (close == null) return false;
            first.CloseStart = close.Start; first.CloseEnd = close.End;
            pair = first;
        } else {
            Dictionary<int, Tag> tags = Parse(text);
            if (!tags.TryGetValue(start, out pair)) return false;
            if (pair.Closing || pair.Void) return false;
        }
        for (int i = pair.CloseEnd; i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return false;
        open = pair;
        return true;
    }
    internal static bool DetailsSummaryLine(string text, out Tag details, out Tag summary) {
        details = null; summary = null;
        if (text == null) return false;
        int start;
        Tag open = LeadingBlockTag(text, out start);
        if (open == null || open.Closing || open.Name != "details") return false;
        int p = open.End;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
        if (p >= text.Length || text[p] != '<') return false;
        Tag pair;
        if (!SingleLineBlock(text.Substring(p), out pair) || pair.Name != "summary") return false;
        pair.Start += p; pair.End += p; pair.CloseStart += p; pair.CloseEnd += p;
        details = open;
        summary = pair;
        return true;
    }
    internal static Dictionary<int, Tag> Parse(string text, int[] nextPipe = null, bool sources = false) {
        var result = new Dictionary<int, Tag>();
        if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0) return result;
        var stack = new List<Tag>(); int budget = text.Length * 4;
        for (int p = 0; p < text.Length;) {
            char c = text[p];
            if (c == '\r' || c == '\n') { stack.Clear(); p++; continue; }
            int cellEnd = nextPipe != null ? nextPipe[p] : text.Length;
            if (nextPipe != null && cellEnd == p) { stack.Clear(); p++; continue; }
            bool raw = stack.Count > 0 && RawBody(stack[stack.Count - 1].Name);
            if (!raw && c == '\\') { p += Math.Min(2, text.Length - p); continue; }
            if (!raw && c == '`') {
                int run = 1; while (p + run < text.Length && text[p + run] == '`') run++;
                int close = MarkdownPlainText.CodeClose(text, p + run, run, ref budget, cellEnd);
                if (close >= 0 && close + run <= cellEnd) { p = close + run; continue; }
                p += run; continue;
            }
            if (!raw && c == '$') {
                if (p + 1 < text.Length && text[p + 1] == '$') { p += 2; continue; }
                int mathClose = MathRender.InlineEnd(text, p, ref budget);
                if (mathClose > p + 1 && mathClose < cellEnd) { p = mathClose + 1; continue; }
                p++; continue;
            }
            if (!raw && c == ']' && p + 1 < text.Length && text[p + 1] == '(') {
                int end = MarkdownPlainText.TargetEnd(text, p + 2);
                if (end >= 0 && end < cellEnd) { p = end + 1; continue; }
            }
            if (c != '<') { p++; continue; }
            if (!raw) {
                int comment = MarkdownPlainText.CommentEnd(text, p);
                if (comment > p && comment <= cellEnd) { p = comment; continue; }
            }
            Tag tag = ReadCore(text, p, false, false, sources);
            if (tag == null || tag.End > cellEnd) { p++; continue; }
            if (raw && (!tag.Closing || tag.Name != stack[stack.Count - 1].Name)) { p++; continue; }
            p = tag.End;
            if (tag.Void) { if (!tag.Closing) result[tag.Start] = tag; continue; }
            if (!tag.Closing) { stack.Add(tag); continue; }
            if (stack.Count == 0) continue;
            Tag open = stack[stack.Count - 1];
            if (open.Name != tag.Name) {
                foreach (Tag parent in stack) parent.Invalid = true;
                continue;
            }
            stack.RemoveAt(stack.Count - 1);
            if (open.Invalid) { foreach (Tag parent in stack) parent.Invalid = true; continue; }
            open.CloseStart = tag.Start; open.CloseEnd = tag.End;
            result[open.Start] = open;
        }
        return result;
    }
    internal static string Attribute(string text, Tag tag, string name) {
        int p = tag.Start + 1 + tag.Name.Length;
        while (p < tag.End - 1) {
            while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            int first = p;
            while (p < tag.End - 1 && (char.IsLetterOrDigit(text[p]) || text[p] == '-' || text[p] == '_' || text[p] == ':')) p++;
            if (p == first) { p++; continue; }
            string key = text.Substring(first, p - first);
            while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            if (p >= tag.End - 1 || text[p] != '=') continue;
            p++; while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            if (p >= tag.End - 1) break;
            char quote = text[p] == '\'' || text[p] == '"' ? text[p++] : '\0';
            int start = p;
            while (p < tag.End - 1 && (quote != '\0' ? text[p] != quote : !char.IsWhiteSpace(text[p]))) p++;
            int end = p;
            if (quote != '\0' && p < tag.End - 1) p++;
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                return MarkdownPlainText.DecodeEntities(text.Substring(start, end - start));
        }
        return string.Empty;
    }
    internal static double SpanFontPixels(double px) { return px < 6 ? 6 : px > 120 ? 120 : px; }
    internal static bool TryFontSize(string style, out double px, out double em) {
        px = 0; em = 0;
        int p = style.IndexOf("font-size", StringComparison.OrdinalIgnoreCase);
        if (p < 0) return false;
        p += 9;
        while (p < style.Length && char.IsWhiteSpace(style[p])) p++;
        if (p >= style.Length || style[p] != ':') return false;
        p++;
        while (p < style.Length && char.IsWhiteSpace(style[p])) p++;
        int start = p;
        while (p < style.Length && (char.IsDigit(style[p]) || style[p] == '.')) p++;
        if (p == start || p - start > 12) return false;
        double value;
        if (!double.TryParse(style.Substring(start, p - start), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out value) || value <= 0) return false;
        while (p < style.Length && char.IsWhiteSpace(style[p])) p++;
        int unitStart = p;
        if (p < style.Length && style[p] == '%') p++;
        else while (p < style.Length && p - unitStart < 4 && char.IsLetter(style[p])) p++;
        string unit = style.Substring(unitStart, p - unitStart).ToLowerInvariant();
        if (unit == "%") { em = value / 100; return true; }
        if (unit == "em" || unit == "rem") { em = value; return true; }
        if (unit != "" && unit != "px" && unit != "pt") return false;
        px = SpanFontPixels(unit == "pt" ? value * 96.0 / 72.0 : value);
        return true;
    }
    internal static List<string> StyleDeclarations(string style) {
        var declarations = new List<string>();
        int start = 0, depth = 0; char quote = '\0';
        for (int p = 0; p <= style.Length; p++) {
            if (p < style.Length) {
                char c = style[p];
                if (c == '\\' && p + 1 < style.Length) { p++; continue; }
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"') { quote = c; continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')' && depth > 0) { depth--; continue; }
                if (c != ';' || depth > 0) continue;
            }
            string raw = style.Substring(start, p - start).Trim();
            if (raw.Length > 0) declarations.Add(raw);
            start = p + 1;
        }
        return declarations;
    }
    internal static bool HasStyleProperty(string style, string property) {
        foreach (string raw in StyleDeclarations(style)) {
            int colon = raw.IndexOf(':');
            if (colon <= 0 || colon + 1 >= raw.Length) continue;
            if (raw.Substring(0, colon).Trim().Equals(property, StringComparison.OrdinalIgnoreCase) &&
                raw.Substring(colon + 1).Trim().Length > 0) return true;
        }
        return false;
    }
    static void AppendStyleColor(StringBuilder result, string value) {
        int start = 0, end;
        if (value.Length != 0 && (value[0] == '\'' || value[0] == '"')) start++;
        end = start;
        if (end < value.Length && value[end] == '#') end++;
        int digitsOrName = end;
        while (end < value.Length && char.IsLetterOrDigit(value[end])) end++;
        if (end == digitsOrName || end - start > 64) return;
        if (end < value.Length && !char.IsWhiteSpace(value[end]) && value[end] != '!' &&
            !(start > 0 && value[end] == value[0])) return;
        result.Append("color:").Append(value, start, end - start).Append(';');
    }
    static readonly char[] StyleValueSeparators = { ':', '=' };
    internal static string StyleSource(string text, Tag tag) {
        var result = new StringBuilder();
        string size = null;
        foreach (string part in StyleDeclarations(Attribute(text, tag, "style"))) {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            string key = part.Substring(0, colon).Trim();
            if (string.Equals(key, "color", StringComparison.OrdinalIgnoreCase)) AppendStyleColor(result, part.Substring(colon + 1).Trim());
            else if (size == null && string.Equals(key, "font-size", StringComparison.OrdinalIgnoreCase)) size = part.Substring(colon + 1).Trim();
        }
        if (tag.Name == "font") AppendStyleColor(result, Attribute(text, tag, "color").Trim());
        if (size != null) {
            int stop = size.IndexOfAny(StyleValueSeparators);
            result.Append("font-size:").Append(size, 0, stop < 0 ? size.Length : stop).Append(';');
        }
        return result.ToString();
    }
    internal static List<KeyValuePair<string,string>> Attributes(string text, Tag tag) {
        var list = new List<KeyValuePair<string,string>>();
        int p = tag.Start + 1 + (tag.Closing ? 1 : 0) + tag.Name.Length;
        while (p < tag.End - 1) {
            while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            int first = p;
            while (p < tag.End - 1 && (char.IsLetterOrDigit(text[p]) || text[p] == '-' || text[p] == '_' || text[p] == ':')) p++;
            if (p == first) { p++; continue; }
            string key = text.Substring(first, p - first);
            while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            string value = null;
            if (p < tag.End - 1 && text[p] == '=') {
                p++; while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
                if (p >= tag.End - 1) break;
                char quote = text[p] == '\'' || text[p] == '"' ? text[p++] : '\0';
                int start = p;
                while (p < tag.End - 1 && (quote != '\0' ? text[p] != quote : !char.IsWhiteSpace(text[p]))) p++;
                value = text.Substring(start, p - start);
                if (quote != '\0' && p < tag.End - 1) p++;
            }
            list.Add(new KeyValuePair<string,string>(key, value));
        }
        return list;
    }
    internal static double Dimension(string raw) {
        int value;
        return int.TryParse(raw, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out value) && value > 0 ? value : 0;
    }
    internal static double Dimension(string text, Tag tag, string name) {
        return Dimension(Attribute(text, tag, name));
    }
    internal static Tag PictureImage(Dictionary<int, Tag> tags, Tag picture) {
        Tag first = null;
        foreach (Tag tag in tags.Values)
            if (tag.Name == "img" && tag.Start >= picture.End && tag.End <= picture.CloseStart && (first == null || tag.Start < first.Start)) first = tag;
        return first;
    }
    internal static void ImageSize(double naturalWidth, double naturalHeight, double requestedWidth, double requestedHeight,
        double maximum, out double width, out double height) {
        double nw = IsFinitePositive(naturalWidth) ? naturalWidth : 0;
        double nh = IsFinitePositive(naturalHeight) ? naturalHeight : 0;
        double rw = IsFinitePositive(requestedWidth) ? requestedWidth : 0;
        double rh = IsFinitePositive(requestedHeight) ? requestedHeight : 0;
        double maxW = IsFinitePositive(maximum) ? Math.Min(700, maximum) : 700;
        width = rw > 0 ? rw : rh > 0 && nh > 0 ? nw * rh / nh : nw;
        height = rh > 0 ? rh : rw > 0 && nw > 0 ? nh * rw / nw : nh;
        if (!IsFinitePositive(width)) width = IsFinitePositive(height) ? height : 1;
        if (!IsFinitePositive(height)) height = width;
        double scale = Math.Min(1, Math.Min(maxW / width, 700.0 / height));
        if (!IsFinitePositive(scale)) scale = 1;
        width = Math.Max(1, width * scale);
        height = Math.Max(1, height * scale);
    }
    static bool IsFinitePositive(double v) { return !Double.IsNaN(v) && !Double.IsInfinity(v) && v > 0; }
}
}
