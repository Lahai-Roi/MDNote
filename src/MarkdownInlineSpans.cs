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
            if (open.Length <= 0 || close.Length <= 0 || open.Length > 4 || open.Length != close.Length) continue;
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
        var intended = MarkdownLivePreview.InlineTokens(pasted, 0, table, conservativeReferences: true);
        if (!intended.Exists(t => t.Kind == InlineTokenKind.Emphasis || t.Kind == InlineTokenKind.Strong)) return pasted;
        var actual = MarkdownLivePreview.InlineTokens(line.Substring(0, from) + pasted + line.Substring(to), 0, table, conservativeReferences: true);
        var intact = new Dictionary<int, InlineToken>();
        foreach (var token in actual)
            if (token.Kind == InlineTokenKind.Emphasis || token.Kind == InlineTokenKind.Strong) intact[token.Start] = token;
        var markers = new SortedDictionary<int, KeyValuePair<int, string>>();
        foreach (var token in intended) {
            if (token.Kind != InlineTokenKind.Emphasis && token.Kind != InlineTokenKind.Strong) continue;
            InlineToken match;
            if (intact.TryGetValue(from + token.Start, out match) && match.Kind == token.Kind && match.BodyStart == from + token.BodyStart &&
                match.BodyEnd == from + token.BodyEnd && match.End == from + token.End) continue;
            string tag = token.Kind == InlineTokenKind.Strong ? "strong" : "em";
            markers[token.Start] = new KeyValuePair<int, string>(token.BodyStart - token.Start, "<" + tag + ">");
            markers[token.BodyEnd] = new KeyValuePair<int, string>(token.End - token.BodyEnd, "</" + tag + ">");
        }
        if (markers.Count == 0) return pasted;
        var built = new StringBuilder(pasted.Length);
        int at = 0;
        foreach (var marker in markers) {
            if (marker.Key < at) return pasted;
            built.Append(pasted, at, marker.Key - at).Append(marker.Value.Value);
            at = marker.Key + marker.Value.Key;
        }
        return built.Append(pasted, at, pasted.Length - at).ToString();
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
                var protect = new bool[line.Length];
                foreach (var token in tokens) {
                    switch (token.Kind) {
                        case InlineTokenKind.Code:
                        case InlineTokenKind.Math:
                        case InlineTokenKind.Image:
                        case InlineTokenKind.Footnote:
                        case InlineTokenKind.Autolink:
                        case InlineTokenKind.HtmlLiteral:
                        case InlineTokenKind.HtmlComment:
                            MarkRun(protect, token.Start, token.End - token.Start);
                            break;
                        case InlineTokenKind.Html:
                        case InlineTokenKind.Highlight:
                        case InlineTokenKind.Link:
                        case InlineTokenKind.Reference:
                            if (token.Tag != null && InlineHtml.Code(token.Tag.Name)) {
                                MarkRun(protect, token.Start, token.End - token.Start);
                            } else {
                                MarkRun(protect, token.Start, token.BodyStart - token.Start);
                                MarkRun(protect, token.BodyEnd, token.End - token.BodyEnd);
                            }
                            break;
                    }
                }
                line = start == edge ? EscapeEquals(line, protect) : EscapeEquals(line.Substring(0, start), protect) + line.Substring(edge);
            } else if (start != edge) line = line.Remove(start, edge - start);
            lines[i] = line;
        }
    }

    internal static string BalancePastedLines(List<Span> spans, List<Span> enclosing, string source, int from, int to,
        string[] lines, bool[] blocks, string newline, bool code, out int editStart, out int editEnd, out string before, out string after, out bool trailingEmptyLine) {
        editStart = from; editEnd = to;
        before = after = string.Empty;
        if (blocks != null) NormalizePastedInlineLines(lines, blocks, enclosing);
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
        if (!firstHasText && !code && firstSpans.Exists(p => p.Kind == SpanKind.Emphasis) && !HasContent(before)) {
            int begin = editStart;
            while (begin > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(source[begin - 1])) begin--;
            if (before.Length != 0 || begin < editStart) {
                before = firstClosing + source.Substring(begin, editStart - begin) + before;
                editStart = begin;
                firstClosing = string.Empty;
            }
        }
        if (!lastHasText && !code && lastSpans.Exists(p => p.Kind == SpanKind.Emphasis) && !HasContent(after)) {
            int stop = editEnd;
            while (stop < source.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(source[stop])) stop++;
            if (after.Length != 0 || stop > editEnd) {
                after += source.Substring(editEnd, stop - editEnd) + lastOpening;
                editEnd = stop;
                lastOpening = string.Empty;
            }
        }
        for (int i = 0; i < lines.Length; i++) {
            string line = lines[i];
            bool first = i == 0, last = i + 1 == lines.Length;
            if (!first) built.Append(newline);
            if (blocks != null && blocks[i] || !first && !last && (line.Length == 0 || !code && !HasContent(line))) {
                built.Append(line); continue;
            }
            int start = 0, end = line.Length;
            if (flanking && !first)
                while (start < end && MarkdownLivePreview.IsInlineFlankingWhitespace(line[start])) start++;
            if (flanking && !last)
                while (end > start && MarkdownLivePreview.IsInlineFlankingWhitespace(line[end - 1])) end--;
            built.Append(line, 0, start);
            if (!first) built.Append(last ? lastOpening : opening);
            built.Append(line, start, end - start);
            if (!last) built.Append(first ? firstClosing : closing);
            built.Append(line, end, line.Length - end);
        }
        return built.ToString();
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
        closing = string.Empty;
        opening = string.Empty;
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
        return true;
    }

    internal static string Rebalance(List<Span> spans, string text, int start, int end, string inserted, out int caret) {
        if (text == null) text = string.Empty;
        if (inserted == null) inserted = string.Empty;
        List<Span> marked;
        string markedText;
        if (!MarkUnderscores(spans, text, inserted, out marked, out markedText))
            return RebalanceCore(spans, text, start, end, inserted, out caret);
        string result = RebalanceCore(marked, markedText, start, end, inserted, out caret);
        return ResolveUnderscores(result);
    }

    static string RebalanceCore(List<Span> spans, string text, int start, int end, string inserted, out int caret) {
        if (text == null) text = string.Empty;
        if (inserted == null) inserted = string.Empty;
        if (start < 0) start = 0;
        if (start > text.Length) start = text.Length;
        if (end < start) end = start;
        if (end > text.Length) end = text.Length;
        caret = start + inserted.Length;
        if (start == end && inserted.Length == 0) return text;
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
        if (spans != null) {
            for (int i = 0; i < spans.Count; i++) {
                Span span = spans[i];
                if (span.Kind == SpanKind.Atomic || span.CloseLen <= 0) continue;
                int openEnd = span.OpenStart + span.OpenLen;
                bool cut = end > start;
                bool openIn = cut && span.OpenStart < end && openEnd > start;
                bool closeIn = cut && span.CloseStart < end && span.CloseStart + span.CloseLen > start;
                int closeEnd = span.CloseStart + span.CloseLen;
                bool place = inserted.Length > 0;
                if (openIn && closeIn) {
                    if (place && HasContent(inserted) && !AnyChar(mask, start, span.OpenStart) &&
                        !AnyChar(mask, closeEnd, end) &&
                        AnyChar(mask, Math.Max(start, openEnd), Math.Min(end, span.CloseStart))) {
                        restores.Add(MakeRestore(start, span.OpenStart, span.OpenText, seq++, true, true, -1, 0));
                        restores.Add(MakeRestore(end, span.CloseStart, span.CloseText, seq++, false, false, -1, 0));
                    }
                    continue;
                }
                if (closeIn) {
                    bool pre = place && !AnyChar(mask, start, span.CloseStart) &&
                        AnyChar(mask, Math.Max(start, closeEnd), end);
                    bool left = openEnd <= start && AnyContent(mask, text, openEnd, start);
                    if (!left && (pre || !HasContent(inserted))) {
                        AddRemove(edits, span.OpenStart, span.OpenLen, seq++);
                        continue;
                    }
                    restores.Add(MakeRestore(pre ? start : end, span.CloseStart, span.CloseText, seq++, false, pre, span.OpenStart, span.OpenLen));
                } else if (openIn) {
                    bool pre = place && !AnyChar(mask, start, span.OpenStart) &&
                        AnyChar(mask, Math.Max(start, openEnd), end);
                    bool right = end <= span.CloseStart && AnyContent(mask, text, end, span.CloseStart);
                    if (!right && !(pre && HasContent(inserted))) {
                        AddRemove(edits, span.CloseStart, span.CloseLen, seq++);
                        continue;
                    }
                    restores.Add(MakeRestore(pre ? start : end, span.OpenStart, span.OpenText, seq++, true, pre, span.CloseStart, span.CloseLen));
                } else if (cut && openEnd <= start && end <= span.CloseStart) {
                    if (!AnyContent(mask, text, openEnd, start) && !HasContent(inserted) &&
                        !AnyContent(mask, text, end, span.CloseStart)) {
                        AddRemove(edits, span.OpenStart, span.OpenLen, seq++);
                        AddRemove(edits, span.CloseStart, span.CloseLen, seq++);
                    } else {
                        char leftLast = inserted.Length > 0 ? inserted[inserted.Length - 1] : (start > 0 ? text[start - 1] : 'x');
                        char rightFirst = inserted.Length > 0 ? inserted[0] : (end < text.Length ? text[end] : 'x');
                        if (end == span.CloseStart && MarkdownLivePreview.IsInlineFlankingWhitespace(leftLast)) {
                            AddRemove(edits, span.CloseStart, span.CloseLen, seq++);
                            restores.Add(MakeRestore(end, span.CloseStart, span.CloseText, seq++, false, false, span.OpenStart, span.OpenLen));
                        }
                        if (start == openEnd && MarkdownLivePreview.IsInlineFlankingWhitespace(rightFirst)) {
                            AddRemove(edits, span.OpenStart, span.OpenLen, seq++);
                            restores.Add(MakeRestore(start, span.OpenStart, span.OpenText, seq++, true, true, span.CloseStart, span.CloseLen));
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
        for (int i = 0; i < restores.Count; i++) {
            keep[i] = true;
            if (stack.Count > 0) {
                int top = stack[stack.Count - 1];
                if (restores[top].Pos == restores[i].Pos && !restores[top].Opener && restores[i].Opener &&
                    SameDelimiter(restores[top].Text, restores[i].Text)) {
                    keep[top] = false;
                    keep[i] = false;
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }
            }
            stack.Add(i);
        }
        string result = null;
        int finalCaret = caret;
        for (int pass = 0; pass <= restores.Count; pass++) {
            List<Restored> tracked;
            result = AssembleRebalanced(text, inserted, edits, restores, keep, out finalCaret, out tracked);
            int dropIdx = FindInvalidAdjacentOpener(result, tracked, restores);
            if (dropIdx < 0) break;
            keep[dropIdx] = false;
            if (restores[dropIdx].PartnerStart >= 0 && restores[dropIdx].PartnerLen > 0)
                AddRemove(edits, restores[dropIdx].PartnerStart, restores[dropIdx].PartnerLen, seq++);
        }
        caret = finalCaret;
        return result;
    }

    static string AssembleRebalanced(string text, string inserted, List<Edit> baseEdits, List<Restore> restores, bool[] keep, out int caret, out List<Restored> tracked) {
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
            built.Append(text, pos, edit.Start - pos);
            if (edit.Kind == 0) rawCaret = built.Length + (edit.Text == null ? 0 : edit.Text.Length);
            if (edit.Kind != 0 && edit.Kind != 5) {
                Restored item = new Restored();
                item.Pos = built.Length;
                item.Len = edit.Text == null ? 0 : edit.Text.Length;
                item.Opener = edit.Kind == 4 || edit.Kind == -1;
                item.RestoreIndex = edit.Seq;
                output.Add(item);
            }
            if (edit.Text != null) built.Append(edit.Text);
            pos = edit.Start + edit.Length;
        }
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
                if (inserted.Length == 0 && placed >= source + length && placed <= to) placed = to;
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
        caret = Math.Max(0, Math.Min(placed, result.Length));
        tracked = moved;
        return result;
    }

    static int FindInvalidAdjacentOpener(string result, List<Restored> tracked, List<Restore> restores) {
        if (tracked == null || tracked.Count < 2) return -1;
        int adjacentOpener = -1;
        for (int k = 0; k + 1 < tracked.Count; k++) {
            if (!tracked[k].Opener && tracked[k + 1].Opener && tracked[k].Pos + tracked[k].Len == tracked[k + 1].Pos) {
                adjacentOpener = tracked[k + 1].RestoreIndex;
                break;
            }
        }
        if (adjacentOpener < 0) return -1;
        string resolved = ResolveUnderscores(result);
        MarkdownLivePreview.LineInfo parsed = MarkdownLivePreview.ParseInlineText(resolved, false, conservativeReferences: true);
        List<Span> parsedSpans = Build(parsed, resolved);
        bool allValid = true;
        for (int k = 0; k < tracked.Count; k++) {
            Restored item = tracked[k];
            bool matched = false;
            for (int s = 0; s < parsedSpans.Count; s++) {
                Span span = parsedSpans[s];
                if (item.Opener ? (span.OpenStart == item.Pos && span.OpenLen == item.Len)
                    : (span.CloseStart == item.Pos && span.CloseLen == item.Len)) {
                    matched = true;
                    break;
                }
            }
            if (!matched) { allValid = false; break; }
        }
        if (allValid) return -1;
        if (adjacentOpener >= 0 && adjacentOpener < restores.Count && restores[adjacentOpener].Opener) return adjacentOpener;
        return -1;
    }

    internal static string RepairEdgeWhitespace(string result, List<Restored> output, Action<int,int,int> move) {
        int idx = 0;
        while (idx < output.Count) {
            Restored item = output[idx];
            int groupStart = item.Pos;
            int groupEnd = item.Pos + item.Len;
            int last = idx;
            while (last + 1 < output.Count && output[last + 1].Opener == item.Opener && output[last + 1].Pos == groupEnd) {
                last++;
                groupEnd += output[last].Len;
            }
            int total = groupEnd - groupStart;
            idx = last + 1;
            if (groupStart < 0 || groupEnd > result.Length) continue;
            if (!item.Opener) {
                int from = groupStart;
                while (from > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(result[from - 1])) from--;
                int run = groupStart - from;
                if (run <= 0) continue;
                string markers = result.Substring(groupStart, total);
                string spaces = result.Substring(from, run);
                result = result.Substring(0, from) + markers + spaces + result.Substring(groupEnd);
                move(groupStart, total, from);
            } else {
                int to = groupEnd;
                while (to < result.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(result[to])) to++;
                int run = to - groupEnd;
                if (run <= 0) continue;
                string markers = result.Substring(groupStart, total);
                string spaces = result.Substring(groupEnd, run);
                result = result.Substring(0, groupStart) + spaces + markers + result.Substring(to);
                move(groupStart, total, to - total);
            }
        }
        return result;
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

    static Restore MakeRestore(int pos, int anchor, string text, int seq, bool opener, bool pre, int partnerStart, int partnerLen) {
        Restore restore = new Restore();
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

    const char SentinelBase = '\uE000';
    const int MaxSentinels = 256;

    static bool AllChar(string value, char c) {
        if (string.IsNullOrEmpty(value)) return false;
        for (int i = 0; i < value.Length; i++)
            if (value[i] != c) return false;
        return true;
    }

    internal static bool IsUnderscorePair(Span span) {
        if (span.Kind != SpanKind.Emphasis || span.CloseLen <= 0) return false;
        if (span.OpenText == null || span.CloseText == null) return false;
        if (span.OpenText.Length != span.OpenLen || span.CloseText.Length != span.CloseLen) return false;
        return AllChar(span.OpenText, '_') && AllChar(span.CloseText, '_');
    }

    internal static bool UnderscoreIntraword(string text, int start, int length, bool opener) {
        if (text == null) return false;
        int outer = opener ? start - 1 : start + length;
        if (outer < 0 || outer >= text.Length) return false;
        return char.IsLetterOrDigit(text[outer]);
    }

    static bool MarkUnderscores(List<Span> spans, string text, string inserted, out List<Span> marked, out string markedText) {
        marked = null;
        markedText = text;
        if (spans == null || spans.Count == 0) return false;
        bool any = false;
        for (int i = 0; i < spans.Count; i++)
            if (IsUnderscorePair(spans[i])) { any = true; break; }
        if (!any) return false;
        if (HasSentinel(text) || HasSentinel(inserted)) return false;
        char[] chars = text.ToCharArray();
        marked = new List<Span>(spans.Count);
        int pair = 0;
        for (int i = 0; i < spans.Count; i++) {
            Span span = spans[i];
            if (IsUnderscorePair(span) && pair < MaxSentinels &&
                span.OpenStart >= 0 && span.OpenStart + span.OpenLen <= chars.Length &&
                span.CloseStart >= 0 && span.CloseStart + span.CloseLen <= chars.Length) {
                char sentinel = (char)(SentinelBase + pair);
                pair++;
                for (int p = 0; p < span.OpenLen; p++) chars[span.OpenStart + p] = sentinel;
                for (int p = 0; p < span.CloseLen; p++) chars[span.CloseStart + p] = sentinel;
                span.OpenText = new string(sentinel, span.OpenLen);
                span.CloseText = new string(sentinel, span.CloseLen);
            }
            marked.Add(span);
        }
        markedText = new string(chars);
        return true;
    }

    static string UnmarkUnderscores(string value) {
        if (!HasSentinel(value)) return value;
        char[] chars = value.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (chars[i] >= SentinelBase && chars[i] < SentinelBase + MaxSentinels) chars[i] = '_';
        return new string(chars);
    }

    static bool HasSentinel(string value) {
        if (value == null) return false;
        for (int i = 0; i < value.Length; i++)
            if (value[i] >= SentinelBase && value[i] < SentinelBase + MaxSentinels) return true;
        return false;
    }

    static string ResolveUnderscores(string result) {
        if (string.IsNullOrEmpty(result) || !HasSentinel(result)) return result;
        var firstRun = new Dictionary<int, int[]>();
        var lastRun = new Dictionary<int, int[]>();
        int p = 0;
        while (p < result.Length) {
            char c = result[p];
            if (c < SentinelBase || c >= SentinelBase + MaxSentinels) { p++; continue; }
            int run = 1;
            while (p + run < result.Length && result[p + run] == c) run++;
            int pair = c - SentinelBase;
            int[] found = new int[] { p, run };
            if (!firstRun.ContainsKey(pair)) firstRun[pair] = found;
            lastRun[pair] = found;
            p += run;
        }
        char[] chars = result.ToCharArray();
        for (int i = 0; i < chars.Length; i++) {
            char c = chars[i];
            if (c < SentinelBase || c >= SentinelBase + MaxSentinels) continue;
            int pair = c - SentinelBase;
            int[] open = firstRun[pair], close = lastRun[pair];
            bool broken = !object.ReferenceEquals(open, close) &&
                (UnderscoreIntraword(result, open[0], open[1], true) || UnderscoreIntraword(result, close[0], close[1], false));
            chars[i] = broken ? '*' : '_';
        }
        return new string(chars);
    }

    internal static CommandResult PlanUnderscoreInsertion(List<Span> spans, string text, int at, string inserted) {
        var fixes = UnderscoreRepairs(spans, text, at, at, inserted);
        if (fixes.Count == 0) return null;
        return PlanMinimalRepair(text, text, text.Length, ReplaceWithRepairs(text, at, at, inserted, fixes), at + inserted.Length);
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

    internal static List<int> UnderscoreRepairs(List<Span> spans, string text, int start, int end, string inserted) {
        var fixes = new List<int>();
        if (spans == null || text == null) return fixes;
        if (inserted == null) inserted = string.Empty;
        for (int i = 0; i < spans.Count; i++) {
            Span span = spans[i];
            if (!IsUnderscorePair(span)) continue;
            int openEnd = span.OpenStart + span.OpenLen, closeEnd = span.CloseStart + span.CloseLen;
            if (openEnd > text.Length || closeEnd > text.Length) continue;
            if (span.OpenStart < end && openEnd > start) continue;
            if (span.CloseStart < end && closeEnd > start) continue;
            char left = '\0', right = '\0';
            if (span.OpenStart == end) {
                if (inserted.Length > 0) left = inserted[inserted.Length - 1];
                else if (start > 0) left = text[start - 1];
            } else if (span.OpenStart > 0) left = text[span.OpenStart - 1];
            if (closeEnd == start) {
                if (inserted.Length > 0) right = inserted[0];
                else if (end < text.Length) right = text[end];
            } else if (closeEnd < text.Length) right = text[closeEnd];
            if (!char.IsLetterOrDigit(left) && !char.IsLetterOrDigit(right)) continue;
            for (int p = 0; p < span.OpenLen; p++) fixes.Add(span.OpenStart + p);
            for (int p = 0; p < span.CloseLen; p++) fixes.Add(span.CloseStart + p);
        }
        fixes.Sort();
        return fixes;
    }

    internal static string ReplaceWithRepairs(string text, int start, int end, string inserted, List<int> fixes) {
        if (text == null) text = string.Empty;
        if (inserted == null) inserted = string.Empty;
        char[] chars = text.ToCharArray();
        if (fixes != null)
            for (int i = 0; i < fixes.Count; i++)
                if (fixes[i] >= 0 && fixes[i] < chars.Length) chars[fixes[i]] = '*';
        string fixedText = new string(chars);
        if (start < 0) start = 0;
        if (start > fixedText.Length) start = fixedText.Length;
        if (end < start) end = start;
        if (end > fixedText.Length) end = fixedText.Length;
        return fixedText.Substring(0, start) + inserted + fixedText.Substring(end);
    }

    static bool SameDelimiter(string left, string right) {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return false;
        return String.Equals(UnmarkUnderscores(left), UnmarkUnderscores(right), StringComparison.Ordinal);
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
        internal int Pos, Anchor, Seq, PartnerStart, PartnerLen;
        internal string Text;
        internal bool Opener, Pre;
    }

    internal struct Restored {
        internal int Pos, Len, RestoreIndex;
        internal bool Opener;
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
    internal static Tag Read(string text, int start) { return ReadCore(text, start, false); }
    internal static Tag ReadBlock(string text, int start) { return ReadCore(text, start, true); }
    static Tag ReadCore(string text, int start, bool blocks, bool external = false) {
        if (start < 0 || start + 2 >= text.Length || text[start] != '<') return null;
        int p = start + 1; bool closing = text[p] == '/';
        if (closing) p++;
        int first = p, limit = Math.Min(text.Length, start + 4096);
        if (external && (p >= limit || !char.IsLetter(text[p]))) return null;
        while (p < limit && (char.IsLetterOrDigit(text[p]) || text[p] == '-' || external && text[p] == ':')) p++;
        if (p == first || p >= limit) return null;
        string name = text.Substring(first, p - first).ToLowerInvariant();
        if (!external && (blocks ? !BlockName(name) : !Allowed(name))) return null;
        if (text[p] != '>' && text[p] != '/' && text[p] != ' ' && text[p] != '\t' && !(external && char.IsWhiteSpace(text[p]))) return null;
        char quote = '\0';
        for (; p < limit; p++) {
            char c = text[p];
            if (!external && (c == '\r' || c == '\n')) return null;
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c == '\'' || c == '"') { quote = c; continue; }
            if (c == '<') return null;
            if (c != '>') continue;
            bool empty = name == "br" || name == "wbr" || name == "img" || name == "hr";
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
    internal static Dictionary<int, Tag> Parse(string text) {
        var result = new Dictionary<int, Tag>();
        if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0) return result;
        var stack = new List<Tag>(); int budget = text.Length * 4;
        for (int p = 0; p < text.Length;) {
            char c = text[p];
            if (c == '\r' || c == '\n') { stack.Clear(); p++; continue; }
            bool raw = stack.Count > 0 && Code(stack[stack.Count - 1].Name);
            if (!raw && c == '\\') { p += Math.Min(2, text.Length - p); continue; }
            if (!raw && c == '`') {
                int run = 1; while (p + run < text.Length && text[p + run] == '`') run++;
                int close = MarkdownPlainText.CodeClose(text, p + run, run, ref budget);
                if (close >= 0) { p = close + run; continue; }
                p += run; continue;
            }
            if (!raw && c == ']' && p + 1 < text.Length && text[p + 1] == '(') {
                int end = MarkdownPlainText.TargetEnd(text, p + 2);
                if (end >= 0) { p = end + 1; continue; }
            }
            if (c != '<') { p++; continue; }
            if (!raw) {
                int comment = MarkdownPlainText.CommentEnd(text, p);
                if (comment > p) { p = comment; continue; }
            }
            Tag tag = Read(text, p);
            if (tag == null) { p++; continue; }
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
    internal static double Dimension(string text, Tag tag, string name) {
        int value;
        return int.TryParse(Attribute(text, tag, name), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out value) && value > 0 ? value : 0;
    }
    internal static Tag PictureImage(Dictionary<int, Tag> tags, Tag picture) {
        Tag first = null;
        foreach (Tag tag in tags.Values)
            if (tag.Name == "img" && tag.Start >= picture.End && tag.End <= picture.CloseStart && (first == null || tag.Start < first.Start)) first = tag;
        return first;
    }
    internal static void ImageSize(double naturalWidth, double naturalHeight, double requestedWidth, double requestedHeight,
        double maximum, out double width, out double height) {
        width = requestedWidth > 0 ? requestedWidth : requestedHeight > 0 ? naturalWidth * requestedHeight / naturalHeight : naturalWidth;
        height = requestedHeight > 0 ? requestedHeight : requestedWidth > 0 ? naturalHeight * requestedWidth / naturalWidth : naturalHeight;
        double scale = Math.Min(1, Math.Min(Math.Min(700, maximum) / width, 700 / height));
        width *= scale; height *= scale;
    }
}
}
