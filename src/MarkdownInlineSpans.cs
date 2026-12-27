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
        internal string OpenText, CloseText, ReferenceLabel;
    }

    const int MaxStepPasses = 8;

    internal static string CanonicalEmphasisMarker(string marker) {
        return marker == "__" ? "**" : marker == "_" ? "*" : marker;
    }

    struct RunSlot {
        internal int FirstStart, FirstEnd, NextStart, NextEnd, NextTag;
        internal bool Used, Seen;
    }
    [ThreadStatic] static RunSlot[] runSlots;
    [ThreadStatic] static int[] tagHeads;
    static RunSlot[] PrepareSlots(int count) {
        if (count > MarkdownLivePreview.ParseLimit) return new RunSlot[count];
        if (runSlots == null || runSlots.Length < count)
            runSlots = new RunSlot[Math.Max(count, runSlots == null ? 0 : Math.Min(MarkdownLivePreview.ParseLimit, runSlots.Length * 2))];
        else Array.Clear(runSlots, 0, count);
        return runSlots;
    }
    static int Bucket(int at, int count) { return (at & int.MaxValue) % count; }
    static int RunAt(List<Replacement> runs, RunSlot[] slots, int at, bool end) {
        if (runs.Count == 0) return -1;
        int key = Bucket(at, runs.Count);
        int head = end ? slots[key].FirstEnd : slots[key].FirstStart;
        while (head != 0) {
            int i = head - 1;
            Replacement run = runs[i];
            if (at == (end ? run.Start + run.Length : run.Start)) return i;
            head = end ? slots[i].NextEnd : slots[i].NextStart;
        }
        return -1;
    }
    static bool PairedStyle(StyledPart part) {
        return (part.Style & (MarkdownLivePreview.Style.Bold | MarkdownLivePreview.Style.Italic |
            MarkdownLivePreview.Style.Strike | MarkdownLivePreview.Style.Code | MarkdownLivePreview.Style.Highlight)) != 0
            || part.Color != null || part.Size > 0 || part.SizeEm > 0;
    }
    static bool FlatPairs(LineInfo info,string text,List<Span> spans) {
        int end=0, link=0;
        for (int i=0;i<info.Styles.Count;i++) {
            Replacement open=info.Replacements[2*i], close=info.Replacements[2*i+1];
            StyledPart part=info.Styles[i];
            if (open.Kind!=ReplacementKind.Hidden || close.Kind!=ReplacementKind.Hidden || open.Prefix || close.Prefix ||
                open.Start<end || open.Length<=0 || close.Length<=0 || open.Start+open.Length!=part.Start ||
                part.Length<=0 || part.Start+part.Length!=close.Start || close.Start>text.Length-close.Length) return false;
            end=close.Start+close.Length;
            char marker=text[open.Start];
            if (marker=='<' || text[close.Start]=='<') return false;
            SpanKind kind;
            if (marker=='[') {
                if (info.Links==null || link>=info.Links.Count) return false;
                LinkPart item=info.Links[link++];
                if (item==null || item.Start!=open.Start || item.Length!=end-open.Start ||
                    item.IsFootnote) return false;
                kind=SpanKind.Link;
            } else {
                if (!PairedStyle(part) || open.Length!=close.Length || open.Length>4 && marker!='`') return false;
                kind=marker=='`' ? SpanKind.Code : SpanKind.Emphasis;
            }
            if (i==0) spans.Capacity=info.Styles.Count;
            spans.Add(MakeSpan(kind,open,close,text,resolved:info.ReferencesResolved));
        }
        return info.Links==null || link==info.Links.Count;
    }
    internal static List<Span> Build(LineInfo info, string text) {
        if (info!=null && info.Inline!=null && (text==null || Object.ReferenceEquals(text,info.Text))) {
            if (info.Inline.Spans==null) info.Inline.Spans=BuildFresh(info,info.Text);
            return new List<Span>(info.Inline.Spans);
        }
        return BuildFresh(info,text);
    }
    static List<Span> BuildFresh(LineInfo info,string text) {
        var spans = new List<Span>();
        if (info == null) return spans;
        if (text == null) text = info.Text == null ? string.Empty : info.Text;
        var runs = info.Replacements;
        int count = runs.Count;
        if (count == 0 && info.Links == null) return spans;
        if (count!=0 && count==2*info.Styles.Count) {
            if (FlatPairs(info,text,spans)) return spans;
            spans.Clear();
        }
        var slots = PrepareSlots(count);
        bool tags = false, comments = false;
        int hidden = 0, images = 0;
        for (int i = count - 1; i >= 0; i--) {
            Replacement run = runs[i];
            if (run.Length <= 0) continue;
            if (run.Kind == ReplacementKind.Image) { images++; continue; }
            if (run.Prefix || (run.Kind != ReplacementKind.Hidden && run.Kind != ReplacementKind.Glyph)) continue;
            if (run.Length >= 3 && run.Start >= 0 && run.Start < text.Length && text[run.Start] == '<') {
                tags = true;
                if (run.Length >= 4 && run.Start + 1 < text.Length && text[run.Start + 1] == '!') comments = true;
            }
            if (run.Kind != ReplacementKind.Hidden) continue;
            int a = Bucket(run.Start, count), b = Bucket(run.Start + run.Length, count);
            slots[i].NextStart = slots[a].FirstStart;
            slots[i].NextEnd = slots[b].FirstEnd;
            slots[a].FirstStart = slots[b].FirstEnd = i + 1;
            hidden++;
        }
        int expected = images + Math.Min(hidden / 2, info.Styles.Count);
        if (expected > spans.Capacity) spans.Capacity = expected;
        if (images != 0) foreach (Replacement run in runs)
            if (run.Kind == ReplacementKind.Image) AddAtomic(spans, run.Start, run.Length, text);
        if (tags) {
            if (tagHeads == null) tagHeads = new int[InlineHtml.NameCount];
            else Array.Clear(tagHeads, 0, tagHeads.Length);
        }
        if (tags) for (int i = 0; i < count; i++) {
            Replacement run = runs[i];
            if ((run.Kind != ReplacementKind.Hidden && run.Kind != ReplacementKind.Glyph) || run.Prefix || run.Length < 3 ||
                run.Start<0 || run.Start>=text.Length || text[run.Start]!='<') continue;
            int stop; bool closing;
            InlineHtml.NameInfo name = InlineHtml.Header(text, run.Start, false, false, false, out stop, out closing);
            if (name == null || name.Empty || stop != run.Start + run.Length) continue;
            int head = tagHeads[name.Index];
            if (!closing) {
                slots[i].NextTag = head;
                tagHeads[name.Index] = i + 1;
                continue;
            }
            if (head == 0) continue;
            int openIndex = head - 1;
            tagHeads[name.Index] = slots[openIndex].NextTag;
            Span tag = MakeSpan(SpanKind.Tag, runs[openIndex], run, text, name);
            if (tag.OpenLen <= 0 || tag.CloseLen <= 0) continue;
            spans.Add(tag);
            slots[i].Used = slots[openIndex].Used = true;
        }
        if (info.Links != null) {
            for (int i = 0; i < info.Links.Count; i++) {
                LinkPart link = info.Links[i];
                if (link == null || link.Length <= 0) continue;
                bool footnote = link.IsFootnote;
                bool angle = link.Start >= 0 && link.Start < text.Length && text[link.Start] == '<';
                int openIndex = RunAt(runs, slots, link.Start, false);
                if (angle && openIndex >= 0 && slots[openIndex].Used) continue;
                if (footnote || angle) {
                    AddAtomic(spans, link.Start, link.Length, text);
                    continue;
                }
                if (openIndex < 0 || slots[openIndex].Used) continue;
                int closeIndex = RunAt(runs, slots, link.Start + link.Length, true);
                if (closeIndex < 0 || openIndex == closeIndex || slots[closeIndex].Used) continue;
                Replacement open = runs[openIndex], close = runs[closeIndex];
                Span span = MakeSpan(SpanKind.Link, open, close, text, resolved:info.ReferencesResolved);
                if (span.OpenLen <= 0 || span.CloseLen <= 0) continue;
                spans.Add(span);
                slots[openIndex].Used = slots[closeIndex].Used = true;
            }
        }
        if (comments) for (int i = 0; i < count; i++) {
            if (slots[i].Used) continue;
            Replacement run = runs[i];
            if (run.Kind != ReplacementKind.Hidden || run.Prefix || run.Length < 4) continue;
            if (run.Start < 0 || run.Start + 3 >= text.Length) continue;
            if (text[run.Start] == '<' && text[run.Start + 1] == '!' && text[run.Start + 2] == '-' && text[run.Start + 3] == '-') {
                AddAtomic(spans, run.Start, run.Length, text);
                slots[i].Used = true;
            }
        }
        if (hidden >= 2) for (int i = 0; i < info.Styles.Count; i++) {
            StyledPart part = info.Styles[i];
            if (!PairedStyle(part)) continue;
            int openIndex = RunAt(runs, slots, part.Start, true);
            if (openIndex < 0 || slots[openIndex].Used) continue;
            int closeIndex = RunAt(runs, slots, part.Start + part.Length, false);
            if (closeIndex < 0 || openIndex == closeIndex || slots[closeIndex].Used) continue;
            Replacement open = runs[openIndex], close = runs[closeIndex];
            if (open.Start < 0 || open.Start >= text.Length || open.Length <= 0 || open.Length != close.Length || (open.Length > 4 && text[open.Start] != '`')) continue;
            if (text[open.Start] == '<') continue;
            int first = RunAt(runs, slots, open.Start, false);
            if (slots[first].Seen) continue;
            slots[first].Seen = true;
            SpanKind kind = text[open.Start] == '`' ? SpanKind.Code : SpanKind.Emphasis;
            Span span = MakeSpan(kind, open, close, text);
            if (span.OpenLen <= 0 || span.CloseLen <= 0) continue;
            spans.Add(span);
            slots[openIndex].Used = slots[closeIndex].Used = true;
        }
        for (int i = 1; i < spans.Count; i++) {
            if (spans[i - 1].OpenStart < spans[i].OpenStart) continue;
            spans.Sort(spanOrder);
            break;
        }
        return spans;
    }
    static readonly IComparer<Span> spanOrder=Comparer<Span>.Create(delegate(Span a,Span b) {
        int order=a.OpenStart.CompareTo(b.OpenStart);
        return order!=0 ? order : a.CloseStart.CompareTo(b.CloseStart);
    });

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

    static Span MakeSpan(SpanKind kind, Replacement open, Replacement close, string text, InlineHtml.NameInfo name = null, bool resolved = false) {
        Span span = new Span();
        span.Kind = kind;
        span.OpenStart = open.Start;
        span.OpenLen = open.Length;
        span.CloseStart = close.Start;
        span.CloseLen = close.Length;
        span.OpenText = MarkerText(text, open.Start, open.Length, name == null ? null : name.Open);
        span.CloseText = MarkerText(text, close.Start, close.Length, name == null ? null : name.Close);
        if (resolved && kind == SpanKind.Link && span.OpenText == "[" && (span.CloseText == "]" ||
            span.CloseLen >= 3 && span.CloseText.StartsWith("][", StringComparison.Ordinal) &&
            string.IsNullOrWhiteSpace(span.CloseText.Substring(2, span.CloseLen - 3))))
            span.ReferenceLabel = text.Substring(open.Start + open.Length, close.Start - open.Start - open.Length);
        return span;
    }
    internal static string ReferenceCloser(Span span, string label, bool table) {
        string original = span.ReferenceLabel;
        if (original == null || label == original) return null;
        string oldId = ReferenceTable.LinkId(table ? MarkdownLivePreview.UnescapeTablePipes(original) : original);
        string newId = ReferenceTable.LinkId(table ? MarkdownLivePreview.UnescapeTablePipes(label) : label);
        return string.Equals(oldId, newId, StringComparison.OrdinalIgnoreCase) ? null : "][" + original + "]";
    }

    static string MarkerText(string text, int start, int length, string canonical) {
        if (start < 0 || length <= 0 || length > text.Length - start) return string.Empty;
        if (canonical != null && canonical.Length == length && string.CompareOrdinal(text, start, canonical, 0, length) == 0) return canonical;
        char c = text[start];
        if (c=='<') {
            string tag=InlineHtml.CachedStyleOpener(text,start,length);
            if (tag!=null) return tag;
        }
        if (length == 1) {
            switch (c) {
                case '*': return "*";
                case '_': return "_";
                case '`': return "`";
                case '[': return "[";
                case ']': return "]";
            }
        } else if (length == 2 && text[start + 1] == c) {
            switch (c) {
                case '*': return "**";
                case '_': return "__";
                case '`': return "``";
                case '~': return "~~";
                case '=': return "==";
            }
        } else if (length == 3 && c == '`' && text[start + 1] == '`' && text[start + 2] == '`') return "```";
        return text.Substring(start, length);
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
    static string SplitReferenceCloser(List<Span> enclosing, string source, int from, int to, string body, bool first, bool last, out Span link) {
        link = enclosing.Find(s => s.ReferenceLabel != null);
        if (link.ReferenceLabel == null) return null;
        int open = link.OpenStart, close = link.CloseStart;
        string innerClose, innerOpen;
        SplitMarkers(enclosing.FindAll(s => s.OpenStart > open && s.CloseStart < close), out innerClose, out innerOpen);
        int start = link.OpenStart + link.OpenLen;
        string left = first ? source.Substring(start, from - start) : innerOpen;
        string right = last ? source.Substring(to, link.CloseStart - to) : innerClose;
        return ReferenceCloser(link, left + body + right, false);
    }
    static string SplitClosing(List<Span> enclosing, string closing, string source, int from, string body, bool first) {
        Span link;
        string explicitId = SplitReferenceCloser(enclosing, source, from, 0, body, first, false, out link);
        if (explicitId == null || closing.Length == 0) return closing;
        int index = closing.Length - link.CloseLen;
        foreach (Span span in enclosing) if (span.CloseStart > link.CloseStart) index -= span.CloseLen;
        return closing.Remove(index, link.CloseLen).Insert(index, explicitId);
    }
    static void SplitReferenceTail(List<Span> enclosing, string source, int from, int to, string body, bool first,
        ref int editEnd, ref string after) {
        Span link;
        string closer = SplitReferenceCloser(enclosing, source, from, to, body, first, true, out link);
        if (closer == null || editEnd > link.CloseStart) return;
        after += source.Substring(editEnd, link.CloseStart - editEnd) + closer;
        editEnd = link.CloseStart + link.CloseLen;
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
        if (!spans.Exists(s => s.ReferenceLabel != null)) {
            spans = Build(MarkdownLivePreview.ParseInlineText(source, false, conservativeReferences: true), source);
            return;
        }
        var labels = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (Span span in spans) {
            if (span.Kind != SpanKind.Link) continue;
            string label = span.ReferenceLabel;
            if (label == null && span.CloseLen > 3 && span.CloseText.StartsWith("][", StringComparison.Ordinal))
                label = span.CloseText.Substring(2, span.CloseLen - 3);
            if (label != null) labels[ReferenceTable.LinkId(label)] = label;
        }
        spans = Build(MarkdownLivePreview.ParseInlineTextCore(source, false, false, delegate { return labels; }), source);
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
        if (lines.Length > 1) firstClosing = SplitClosing(firstSpans, firstClosing, source, from, lines[0], true);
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
            if (!last) built.Append(first ? firstClosing : SplitClosing(enclosing, closing, source, from, body, false));
            else if (end < line.Length) { built.Append(source, to, closeRun - to); editEnd = closeRun; }
            built.Append(line, end, line.Length - end);
        }
        string encoded = null;
        if (code) {
            bool dropFirst = dropOpen.Exists(p => p.Kind == SpanKind.Code);
            bool dropLast = dropClose.Exists(p => p.Kind == SpanKind.Code);
            encoded = BalancePastedCode(originalEnclosing, source, from, to, lines, newline, dropFirst, dropLast, firstClosing, lastOpening,
                ref editStart, ref editEnd, ref before, ref after);
        }
        SplitReferenceTail(lastSpans, source, from, to, lastLine, lines.Length == 1, ref editEnd, ref after);
        return encoded ?? built.ToString();
    }

    static bool HasLiteralBody(Span span) {
        if (span.Kind == SpanKind.Code) return true;
        if (span.Kind != SpanKind.Tag) return false;
        int end; bool closing;
        InlineHtml.NameInfo tag = InlineHtml.Header(span.OpenText, 0, false, false, false, out end, out closing);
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

    internal static bool IsDelimiterChar(char c) { return c == '*' || c == '_' || c == '~' || c == '='; }

    internal static List<int> DelimiterRuns(string markers, bool closing, bool includeStrikeHighlight = true) {
        var runs = new List<int>();
        for (int i = 0; i < markers.Length; ) {
            char ch = markers[i];
            if (ch == '<') {
                int stop; bool isClose;
                if (InlineHtml.Header(markers, i, false, false, false, out stop, out isClose) == null) break;
                i = stop;
                continue;
            }
            bool pairsOnly = ch == '~' || ch == '=';
            if (!IsDelimiterChar(ch) || (pairsOnly && !includeStrikeHighlight)) { i++; continue; }
            int end = i + 1;
            while (end < markers.Length && markers[end] == ch) end++;
            if (!pairsOnly && !closing && ((end - i) & 1) != 0) { runs.Add(i++); runs.Add(1); }
            for (; i + 1 < end; i += 2) { runs.Add(i); runs.Add(2); }
            if (!pairsOnly && i < end) { runs.Add(i); runs.Add(1); }
            i = end;
        }
        return runs;
    }

    internal static IEnumerable<Span> TypedPairs(string open, int openAt, string close, int closeAt, bool includeStrikeHighlight) {
        List<int> opens = DelimiterRuns(open, false, includeStrikeHighlight), closes = DelimiterRuns(close, true, includeStrikeHighlight);
        for (int c = 0, o = opens.Count - 2; c < closes.Count && o >= 0; c += 2, o -= 2) {
            int width = opens[o + 1];
            if (width != closes[c + 1] || open[opens[o]] != close[closes[c]]) yield break;
            string marker = open.Substring(opens[o], width);
            yield return new Span { Kind=SpanKind.Emphasis, OpenStart=openAt+opens[o], CloseStart=closeAt+closes[c],
                OpenLen=width, CloseLen=width, OpenText=marker, CloseText=marker };
        }
    }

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
            string lineClosing = final ? string.Empty : SplitClosing(outer, closing, source, code.OpenStart, open + content + close, first);
            string lineText = (first ? source.Substring(0, code.OpenStart) : opening) + open + content + close +
                (final ? source.Substring(closeEnd) : lineClosing);
            if (!CodeSpanAt(lineText, openAt, openAt + open.Length + content.Length + close.Length)) return null;
            if (first) firstOpen = open;
            else built.Append(opening).Append(open);
            built.Append(line);
            if (final) lastClose = close;
            else built.Append(close).Append(lineClosing);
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
        closing = SplitClosing(enclosing, closing, text, editStart, string.Empty, true);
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
        string suffix = string.Empty;
        SplitReferenceTail(enclosing, text, editStart, editEnd, string.Empty, false, ref editEnd, ref suffix);
        opening += suffix;
        openingSuffixLen += suffix.Length;
        return true;
    }

    static string CodeEdge(string text, Span span, int at, bool opener) {
        int inner = span.OpenStart + span.OpenLen;
        bool padded = CodePadding(text, inner, span.CloseStart) > 0;
        if (opener) return at > inner && (padded || text[at] == '`') ? span.OpenText + " " : span.OpenText;
        return at < span.CloseStart && (padded || text[at - 1] == '`') ? " " + span.CloseText : span.CloseText;
    }

    static readonly List<Restored> NoRestored = new List<Restored>();
    static readonly bool[] NoKeep = new bool[0];
    [ThreadStatic] static BalanceBuffer balanceBuffer;
    sealed class RepairBuffer {
        internal readonly List<InlineToken> Tokens=new List<InlineToken>();
        internal readonly List<int> Active=new List<int>();
        internal readonly List<Span> Trials=new List<Span>();
        internal readonly Dictionary<int,SourceEdit> Edits=new Dictionary<int,SourceEdit>();
        internal int[] Positions, Ordinals;
        internal bool[] Opaque, Excluded, Escaped;
        internal void Clear() {
            Tokens.Clear(); Trials.Clear(); Active.Clear(); Edits.Clear();
        }
    }
    sealed class BalanceBuffer {
        internal readonly List<Edit> Edits = new List<Edit>();
        internal readonly List<Edit> Combined = new List<Edit>();
        internal readonly List<Restore> Restores = new List<Restore>();
        internal readonly List<Restored> Tracked = new List<Restored>();
        internal readonly List<Span> Retained = new List<Span>();
        internal readonly List<InlineToken> Tokens = new List<InlineToken>();
        internal bool[] Removed, Keep, Markers, Surviving;
        internal int[] Stack;
        internal RepairBuffer Repairs;
        internal static bool[] Flags(ref bool[] storage, int length, bool reset) {
            if (length>MarkdownLivePreview.ParseLimit) return new bool[length];
            if (storage==null || storage.Length<length) storage=new bool[length];
            else if (reset) Array.Clear(storage,0,length);
            return storage;
        }
        internal static int[] Indices(ref int[] storage, int length) {
            if (length>MarkdownLivePreview.ParseLimit) return new int[length];
            if (storage==null || storage.Length<length) storage=new int[length];
            return storage;
        }
        readonly StringBuilder text = new StringBuilder();
        internal StringBuilder Builder(int length) {
            text.Clear();
            text.EnsureCapacity(length);
            return text;
        }
        internal int[] Ordinals;
        int[] positions;
        internal int Mapped;
        internal int[] Positions(int length) {
            Mapped = length;
            if (length > MarkdownLivePreview.ParseLimit) return new int[length];
            if (positions == null || positions.Length < length) positions = new int[length];
            return positions;
        }
        internal void Release() {
            if (Edits.Capacity > MarkdownLivePreview.ParseLimit || Restores.Capacity > MarkdownLivePreview.ParseLimit ||
                Tokens.Capacity > MarkdownLivePreview.ParseLimit || Retained.Capacity > MarkdownLivePreview.ParseLimit ||
                Combined.Capacity > MarkdownLivePreview.ParseLimit || text.Capacity > MarkdownLivePreview.ParseLimit) return;
            text.Clear();
            if (Mapped != 0 && Mapped <= MarkdownLivePreview.ParseLimit) Array.Clear(positions, 0, Mapped);
            Mapped = 0;
            Edits.Clear();
            Combined.Clear();
            Restores.Clear();
            Tracked.Clear();
            Tokens.Clear();
            Retained.Clear();
            if (Repairs!=null) {
                if (Repairs.Tokens.Capacity>MarkdownLivePreview.ParseLimit || Repairs.Active.Capacity>MarkdownLivePreview.ParseLimit) Repairs=null;
                else Repairs.Clear();
            }
            balanceBuffer = this;
        }
    }
    static string Splice(string text, int start, int end, string inserted, BalanceBuffer work = null) {
        if (start == end) return text.Insert(start, inserted);
        if (inserted.Length == 0) return text.Remove(start, end - start);
        if (start == 0 && end == text.Length) return inserted;
        int length = text.Length - (end - start) + inserted.Length;
        var builder = work == null ? new StringBuilder(length) : work.Builder(length);
        return builder.Append(text, 0, start).Append(inserted).Append(text, end, text.Length - end).ToString();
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
        if (spans == null || spans.Count == 0) {
            if (allowSeamGuard && NeedsBackslashSeamGuard(text, start, end, inserted, table)) { inserted = "\\"; caret++; }
            return Splice(text, start, end, inserted);
        }
        BalanceBuffer work = balanceBuffer ?? new BalanceBuffer();
        balanceBuffer = null;
        try {
            return RebalanceCore(spans, text, start, end, inserted, out caret, joined, table, breakOutsideCode, allowSeamGuard, work);
        } finally { work.Release(); }
    }
    static string RebalanceCore(List<Span> spans, string text, int start, int end, string inserted, out int caret,
        bool joined, bool table, bool breakOutsideCode, bool allowSeamGuard, BalanceBuffer work) {
        caret = start + inserted.Length;
        bool project = false, touchesPair = false;
        bool solid = inserted.Length > 0 && !MarkdownLivePreview.IsInlineFlankingWhitespace(inserted[0]) &&
            !MarkdownLivePreview.IsInlineFlankingWhitespace(inserted[inserted.Length - 1]);
        foreach (Span span in spans) {
            if (!project && HasEscapableCloser(span)) project = true;
            if ((end > start || joined) && span.Kind != SpanKind.Atomic && span.CloseLen > 0 &&
                span.OpenStart <= end && span.CloseStart + span.CloseLen >= start &&
                !(solid && span.Kind != SpanKind.Code && start >= span.OpenStart + span.OpenLen && end <= span.CloseStart)) touchesPair = true;
            if (project && touchesPair) break;
        }
        if (!touchesPair) {
            if (allowSeamGuard && NeedsBackslashSeamGuard(text, start, end, inserted, table)) { inserted = "\\"; caret++; }
            string edited = Splice(text, start, end, inserted, work);
            if (!project) return edited;
            Dictionary<int, SourceEdit> repairs;
            if (edited.IndexOf('\\') < 0 && !spans.Exists(s => s.Kind == SpanKind.Link)) {
                int shift = caret - end;
                foreach (Span span in spans) {
                    if (!IsDelimiter(span)) continue;
                    Span mappedSpan=span;
                    mappedSpan.OpenStart=SplicedMarker(span.OpenStart,span.OpenLen,text.Length,start,end,shift);
                    mappedSpan.CloseStart=SplicedMarker(span.CloseStart,span.CloseLen,text.Length,start,end,shift);
                    if (mappedSpan.OpenStart>=0 && mappedSpan.CloseStart>mappedSpan.OpenStart+span.OpenLen) work.Retained.Add(mappedSpan);
                }
                return SettleDelimiters(work.Retained,edited,table,start,caret,ref caret,out repairs,work);
            }
            int[] mapped = work.Positions(text.Length);
            MapCopiedRange(mapped, 0, start, 0);
            MapCopiedRange(mapped, end, text.Length - end, caret);
            return SettleRetained(spans, ref edited, table, mapped, NoRestored, ref start, ref caret, out repairs, work);
        }
        var edits = work.Edits;
        var restores = work.Restores;
        int seq = 0;
        bool[] mask = BalanceBuffer.Flags(ref work.Markers,text.Length,true);
        FillMarkerMask(spans,mask,text.Length);
        Edit main = new Edit();
        main.Start = start;
        main.Length = end - start;
        main.Kind = 0;
        main.Seq = 0;
        main.Text = inserted;
        edits.Add(main);
        bool[] removed = BalanceBuffer.Flags(ref work.Removed,spans.Count,true);
        bool[] liveMask = null;
        bool hasContent = HasContent(inserted);
        for (int phase = 0; phase < 2; phase++) {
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
                bool code = span.Kind == SpanKind.Code;
                int pad = code ? CodePadding(text, openEnd, span.CloseStart) : 0;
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
                    if (!outside && place && hasContent && !AnyChar(mask, start, span.OpenStart) &&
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
                    bool left = code ? start > openEnd + pad : openEnd <= start && AnyContent(mask, text, openEnd, start);
                    if (!left && (pre || !hasContent)) {
                        AddRemove(edits, span.OpenStart, code ? start - span.OpenStart : span.OpenLen, seq++);
                        removed[i] = true;
                        continue;
                    }
                    string edge = outside ? CodeEdge(text, span, start, false) : span.CloseText;
                    if (outside && edge.Length > span.CloseLen && pad == 0)
                        AddInsert(edits, openEnd, " ", seq++);
                    restores.Add(MakeRestore(span.Kind, pre ? start : end, span.CloseStart, edge,
                        seq++, false, pre, span.OpenStart, span.OpenLen));
                } else if (openIn) {
                    bool pre = !outside && place && !AnyChar(mask, start, span.OpenStart) &&
                        AnyChar(mask, Math.Max(start, openEnd), end);
                    bool right = code ? end < span.CloseStart - pad : end <= span.CloseStart && AnyContent(mask, text, end, span.CloseStart);
                    if (!right && !(pre && hasContent)) {
                        AddRemove(edits, code ? end : span.CloseStart, code ? closeEnd - end : span.CloseLen, seq++);
                        removed[i] = true;
                        continue;
                    }
                    string edge = outside ? CodeEdge(text, span, end, true) : span.OpenText;
                    if (outside && edge.Length > span.OpenLen && pad == 0)
                        AddInsert(edits, span.CloseStart, " ", seq++);
                    restores.Add(MakeRestore(span.Kind, pre ? start : end, span.OpenStart, edge,
                        seq++, true, pre, span.CloseStart, span.CloseLen));
                } else if (cut && openEnd <= start && end <= span.CloseStart) {
                    if (code ? !place && start <= openEnd + pad && end >= span.CloseStart - pad :
                        !hasContent && !AnyContent(mask, text, openEnd, start) && !AnyContent(mask, text, end, span.CloseStart)) {
                        AddRemove(edits, span.OpenStart, code ? start - span.OpenStart : span.OpenLen, seq++);
                        AddRemove(edits, code ? end : span.CloseStart, code ? closeEnd - end : span.CloseLen, seq++);
                        removed[i] = true;
                    } else if (span.Kind == SpanKind.Emphasis) {
                        if (liveMask == null) liveMask = SurvivingMarkerMask(spans, removed, mask, start, end, text.Length, work);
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
        if (restores.Count > 1) restores.Sort(delegate(Restore a, Restore b) {
            int order = a.Pos.CompareTo(b.Pos);
            if (order != 0) return order;
            order = (a.Opener ? 1 : 0).CompareTo(b.Opener ? 1 : 0);
            if (order != 0) return order;
            order = a.Anchor.CompareTo(b.Anchor);
            return order != 0 ? order : a.Seq.CompareTo(b.Seq);
        });
        var keep = restores.Count == 0 ? NoKeep : BalanceBuffer.Flags(ref work.Keep,restores.Count,false);
        int[] stack = restores.Count > 1 ? BalanceBuffer.Indices(ref work.Stack,restores.Count) : null;
        int depth = 0;
        List<int> codePairs = null;
        for (int i = 0; i < restores.Count; i++) {
            keep[i] = true;
            if (depth > 0) {
                int top = stack[depth - 1];
                Restore closer = restores[top], opener = restores[i];
                bool code = closer.Kind == SpanKind.Code && opener.Kind == SpanKind.Code &&
                    closer.PartnerStart >= 0 && closer.PartnerLen > 0 && opener.PartnerStart >= 0 && opener.PartnerLen > 0;
                if (closer.Pos == opener.Pos && !closer.Opener && opener.Opener && (code || closer.Text == opener.Text)) {
                    keep[top] = false;
                    keep[i] = false;
                    depth--;
                    if (code) {
                        if (codePairs == null) codePairs = new List<int>();
                        codePairs.Add(top); codePairs.Add(i);
                    }
                    continue;
                }
            }
            if (stack != null) stack[depth++] = i;
        }
        if (codePairs != null) for (int k = 0; k < codePairs.Count; k += 2) {
            int closerIndex = codePairs[k], openerIndex = codePairs[k + 1];
            int editCount = edits.Count;
            if (FusePairedCode(text, inserted, start, end, restores[closerIndex], restores[openerIndex], edits, restores, keep, table, ref seq)) continue;
            edits.RemoveRange(editCount, edits.Count - editCount);
            if (restores[closerIndex].Text != restores[openerIndex].Text) { keep[closerIndex] = true; keep[openerIndex] = true; }
        }
        bool anyKept = false;
        for (int i = 0; i < restores.Count; i++) if (keep[i]) { anyKept = true; break; }
        if (!anyKept) {
            if (inserted.Length == 0) FuseAdjacentEmphasis(spans, removed, mask, text, start, end, edits, ref seq);
        } else FuseRestoredNeighbors(spans, removed, text, start, end, inserted, edits, restores, keep, table, ref seq);
        if (allowSeamGuard && inserted.Length == 0 && start > 0) {
            int effStart = start, effEnd = end;
            if (edits.Count > 1) {
                Array.Clear(mask, 0, text.Length);
                for (int i = 1; i < edits.Count; i++)
                    if (string.IsNullOrEmpty(edits[i].Text)) MarkRun(mask, edits[i].Start, edits[i].Length);
                ExpandRemovedSeam(mask, ref effStart, ref effEnd, text.Length);
            }
            bool keptAtSeam = false;
            for (int i = 0; i < restores.Count; i++)
                if (keep[i] && restores[i].Pos >= effStart && restores[i].Pos <= effEnd && !string.IsNullOrEmpty(restores[i].Text)) { keptAtSeam = true; break; }
            if (!keptAtSeam && NeedsBackslashSeamGuard(text, effStart, effEnd, inserted, table)) {
                main.Text = inserted = "\\";
                edits[0] = main;
            }
        }
        if (end > start && !breakOutsideCode) {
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
        int[] positions = project ? work.Positions(text.Length) : null;
        for (int pass = 0; pass <= restores.Count; pass++) {
            List<Restored> tracked;
            if (pass > 0 && positions != null) Array.Clear(positions, 0, text.Length);
            string guarded = AssembleRebalanced(text, inserted, edits, restores, keep, out caret, out tracked, positions, work);
            int left = caret - inserted.Length;
            Dictionary<int, SourceEdit> fixes;
            result = SettleRetained(spans, ref guarded, table, positions, tracked, ref left, ref caret, out fixes, work);
            int dropIdx = FindInvalidAdjacentOpener(guarded, tracked, restores, table, fixes);
            if (dropIdx < 0) break;
            keep[dropIdx] = false;
            if (restores[dropIdx].PartnerStart >= 0 && restores[dropIdx].PartnerLen > 0)
                AddRemove(edits, restores[dropIdx].PartnerStart, restores[dropIdx].PartnerLen, seq++);
        }
        return result;
    }

    static int SplicedMarker(int at,int length,int limit,int start,int end,int shift) {
        if (at<0 || length<=0 || length>limit-at) return -1;
        if (at>=end) return at+shift;
        if (at>=start) return -1;
        int last=at+length-1;
        return last<start || last>=end && shift==0 ? at : -1;
    }
    static string SettleRetained(List<Span> spans, ref string result, bool table, int[] positions, List<Restored> tracked,
        ref int left, ref int caret, out Dictionary<int, SourceEdit> fixes, BalanceBuffer work = null) {
        fixes = null;
        if (positions == null) return result;
        result = GuardRebalancedClosers(spans, result, table, positions, work == null ? positions.Length : work.Mapped, tracked, ref left, ref caret);
        var retained = work == null ? new List<Span>() : work.Retained;
        retained.Clear();
        ProjectDelimiters(spans, null, positions, retained);
        return SettleDelimiters(retained,result,table,left,tracked==null ? left : caret,ref caret,out fixes,work);
    }
    static string SettleDelimiters(List<Span> retained,string result,bool table,int left,int right,ref int caret,
        out Dictionary<int,SourceEdit> fixes,BalanceBuffer work) {
        fixes=null;
        if (retained.Count == 0) return result;
        List<InlineToken> tokens = null;
        if (work != null) {
            tokens = work.Tokens;
            MarkdownLivePreview.ReadRawInlineTokens(result, table, tokens);
        }
        fixes = DelimiterRepairs(retained, result, table, left, right, tokens, work: work);
        if (fixes == null) return result;
        return ApplyDelimiterRepairs(result, fixes, ref caret, work:work);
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
    internal static bool EndsWithOpenEscape(string text) {
        return !string.IsNullOrEmpty(text) && MarkdownPlainText.PipeEscaped(text, text.Length);
    }
    internal static string GuardTypedClose(string text, string closing, List<Span> spans = null, int at = -1) {
        if (!EndsWithOpenEscape(text)) return text;
        if (closing.Length > 0) return CodeClosePrefixLength(closing) == 0 ? text + "\\" : text;
        if (spans != null) foreach (Span span in spans)
            if (span.CloseStart == at && HasEscapableCloser(span)) return text + "\\";
        return text;
    }

    static int ProjectedMarkerPosition(int[] positions, int at, int length) {
        if (at < 0 || length <= 0 || at + length > positions.Length || positions[at] == 0 ||
            positions[at + length - 1] != positions[at] + length - 1) return -1;
        return positions[at] - 1;
    }

    static Dictionary<int, SourceEdit> ProjectedMarkerGuards(List<Span> spans, string result, bool table, Func<int, int, int> project) {
        Dictionary<int, SourceEdit> guards = null;
        Dictionary<int, int> referenceTargets = null;
        int shortcutEnd = -1, imageEnd = -1;
        bool[] opaque = null;
        foreach (Span span in spans) {
            if (span.Kind == SpanKind.Atomic && span.OpenText.StartsWith("![", StringComparison.Ordinal)) {
                int image = project(span.OpenStart, span.OpenLen);
                if (image >= 0) imageEnd = image + span.OpenLen;
                continue;
            }
            if (!HasEscapableCloser(span)) continue;
            int open = project(span.OpenStart, span.OpenLen), close = project(span.CloseStart, span.CloseLen);
            if (span.Kind == SpanKind.Link && open >= 0 && close > open && result[open] == '[') {
                if (MarkdownLivePreview.IsImageBang(result, open)) {
                    if (guards == null) guards = new Dictionary<int, SourceEdit>();
                    guards[open - 1] = new SourceEdit(open - 1, 1, "\\!");
                }
                if (open > 0 && open != shortcutEnd && result[open - 1] == ']') {
                    if (referenceTargets == null) {
                        referenceTargets = new Dictionary<int, int>();
                        foreach (InlineToken token in MarkdownLivePreview.RawInlineTokens(result, table)) {
                            if (token.Kind == InlineTokenKind.Reference && token.TargetStart > 0)
                                referenceTargets[token.TargetStart - 1] = token.Start;
                            else if (token.Kind == InlineTokenKind.Image && token.TargetStart < 0 &&
                                token.BodyEnd + 1 < token.End && result[token.BodyEnd + 1] == '[')
                                referenceTargets[token.BodyEnd + 1] = token.BodyStart - 1;
                        }
                    }
                    int literal;
                    if (referenceTargets.TryGetValue(open, out literal)) {
                        if (guards == null) guards = new Dictionary<int, SourceEdit>();
                        if (open == imageEnd) guards[open - 1] = new SourceEdit(open - 1, 1, "][]");
                        else guards[literal] = new SourceEdit(literal, 1, "\\[");
                    }
                }
                if (span.ReferenceLabel != null && span.CloseText == "]") shortcutEnd = close + 1;
            }
            for (int edge = 0; edge < 2; edge++) {
                int at = edge == 0 ? open : close;
                if (at <= 0 || result[at - 1] != '\\') continue;
                if (opaque == null) opaque = OpaqueMask(MarkdownLivePreview.RawInlineTokens(result, table), result.Length);
                if (!IsEscapedAt(result, opaque, at)) continue;
                if (guards == null) guards = new Dictionary<int, SourceEdit>();
                guards[at - 1] = new SourceEdit(at - 1, 1, "\\\\");
            }
        }
        return guards;
    }

    internal static string ProjectedReferenceCloser(Span span, string result, int open, int close, bool table, bool newNeighbor) {
        if (span.ReferenceLabel == null || open < 0 || close <= open + span.OpenLen) return null;
        string label = result.Substring(open + span.OpenLen, close - open - span.OpenLen);
        string explicitId = ReferenceCloser(span, label, table);
        if (explicitId != null) return explicitId;
        return newNeighbor && span.CloseText == "]" && close + 1 < result.Length && (result[close + 1] == '[' || result[close + 1] == '(') ? "][]" : null;
    }

    internal static string GuardVisibleClosers(List<Span> spans, string text, bool table, Func<int, int, int> project, List<SourceEdit> repairs) {
        var guards = ProjectedMarkerGuards(spans, text, table, project);
        int unused = -1;
        return guards == null ? text : ApplyDelimiterRepairs(text, guards, ref unused, record: repairs);
    }

    static string GuardRebalancedClosers(List<Span> spans, string result, bool table, int[] positions, int sourceLength,
        List<Restored> tracked, ref int left, ref int caret) {
        var guards = result.IndexOf('\\') < 0 && result.IndexOf("![", StringComparison.Ordinal) < 0 && result.IndexOf("][", StringComparison.Ordinal) < 0 ? null :
            ProjectedMarkerGuards(spans, result, table, delegate(int at, int length) {
                return ProjectedMarkerPosition(positions, at, length);
            });
        foreach (Span span in spans) {
            if (span.ReferenceLabel == null) continue;
            int open = ProjectedMarkerPosition(positions, span.OpenStart, span.OpenLen);
            int close = ProjectedMarkerPosition(positions, span.CloseStart, span.CloseLen);
            int next = span.CloseStart + span.CloseLen;
            bool newNeighbor = close + span.CloseLen == left || next >= sourceLength || positions[next] != close + span.CloseLen + 1;
            string closer = ProjectedReferenceCloser(span, result, open, close, table, newNeighbor);
            if (closer == null) continue;
            if (guards == null) guards = new Dictionary<int, SourceEdit>();
            guards[close] = new SourceEdit(close, span.CloseLen, closer);
        }
        if (guards == null) return result;
        var mapped = new int[result.Length];
        int[] offsets = { left };
        result = ApplyDelimiterRepairs(result, guards, ref caret, mapped, trackOffsets: offsets);
        left = offsets[0];
        for (int i = 0; i < sourceLength; i++)
            if (positions[i] > 0) positions[i] = mapped[positions[i] - 1] + 1;
        for (int i = 0; tracked != null && i < tracked.Count; i++) {
            Restored item = tracked[i];
            SourceEdit guard;
            if (guards.TryGetValue(item.Pos, out guard)) item.Len = guard.Text.Length;
            item.Pos = mapped[item.Pos];
            tracked[i] = item;
        }
        return result;
    }

    internal static void MapCopiedRange(int[] positions, int source, int length, int target) {
        if (positions == null) return;
        for (int i = 0; i < length; i++) positions[source + i] = target + i + 1;
    }

    static string AssembleRebalanced(string text, string inserted, List<Edit> baseEdits, List<Restore> restores, bool[] keep, out int caret, out List<Restored> tracked, int[] positions = null, BalanceBuffer work = null) {
        if (baseEdits.Count == 1 && restores.Count == 0) {
            Edit only = baseEdits[0];
            int stop = only.Start + only.Length;
            caret = only.Start + only.Text.Length;
            MapCopiedRange(positions, 0, only.Start, 0);
            MapCopiedRange(positions, stop, text.Length - stop, caret);
            tracked = NoRestored;
            return Splice(text, only.Start, stop, only.Text, work);
        }
        var edits = baseEdits;
        if (restores.Count != 0) {
            edits = work == null ? new List<Edit>(baseEdits.Count + restores.Count) : work.Combined;
            edits.Clear();
            edits.AddRange(baseEdits);
        }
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
        int capacity = text.Length + inserted.Length + 16;
        var built = work == null ? new StringBuilder(capacity) : work.Builder(capacity);
        int pos = 0;
        int rawCaret = 0;
        var output = restores.Count == 0 ? NoRestored : work == null ? new List<Restored>(restores.Count) : work.Tracked;
        if (output.Count != 0) output.Clear();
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
        tracked = output;
        caret = rawCaret;
        if (output.Count == 0) return result;
        return PlaceRestored(result, inserted, restores, output, positions, ref caret);
    }

    static string PlaceRestored(string result, string inserted, List<Restore> restores, List<Restored> output, int[] positions, ref int caret) {
        bool typedBlank = inserted.Length > 0 && !HasContent(inserted);
        int placed = caret;
        result = MoveEdgeWhitespace(result, output, delegate(int source, int length, int target) {
            if (target < source) {
                if (placed > target && placed <= source) placed += typedBlank ? length : target - source;
            } else {
                int to = target + length;
                if (placed >= source + length && placed <= to) placed = typedBlank ? placed - length : to;
            }
        });
        foreach (Restored item in output) {
            Restore restore = restores[item.RestoreIndex];
            if (restore.Kind == SpanKind.Emphasis || restore.Kind == SpanKind.Link || restore.Kind == SpanKind.Tag)
                MapCopiedRange(positions, restore.Anchor, item.Len, item.Pos);
        }
        caret = Math.Max(0, Math.Min(placed, result.Length));
        return result;
    }

    static int FindInvalidAdjacentOpener(string result, List<Restored> tracked, List<Restore> restores, bool table, Dictionary<int, SourceEdit> fixes) {
        if (tracked == null || tracked.Count < 2) return -1;
        List<Span> parsed = null;
        bool afterCloser = false;
        for (int k = 0; k + 1 < tracked.Count; k++) {
            Restored item = tracked[k + 1];
            afterCloser = item.Opener && (!tracked[k].Opener || afterCloser) && tracked[k].Pos + tracked[k].Len == item.Pos;
            if (!afterCloser) continue;
            if (parsed == null) parsed = ParsedSpans(result, table);
            if (!TrackedMarkerParses(parsed, item, fixes) && item.RestoreIndex >= 0 && item.RestoreIndex < restores.Count &&
                restores[item.RestoreIndex].Opener) return item.RestoreIndex;
        }
        return -1;
    }

    static List<Span> ParsedSpans(string result, bool table) {
        return Build(MarkdownLivePreview.ParseInlineText(result, table, conservativeReferences: true), result);
    }

    static bool TrackedMarkerParses(List<Span> parsedSpans, Restored item, Dictionary<int, SourceEdit> fixes) {
        SourceEdit fix;
        if (fixes != null && fixes.TryGetValue(item.Pos, out fix) && fix.Length == item.Len) return true;
        foreach (Span span in parsedSpans) {
            if (item.Opener ? (span.OpenStart == item.Pos && span.OpenLen == item.Len)
                : (span.CloseStart == item.Pos && span.CloseLen == item.Len)) return true;
        }
        return false;
    }
    static bool TrackedMarkersParse(List<Span> parsedSpans, List<Restored> tracked) {
        foreach (Restored item in tracked) if (!TrackedMarkerParses(parsedSpans, item, null)) return false;
        return true;
    }

    internal static string RepairEdgeWhitespace(string result, List<Restored> output, Action<int,int,int> move) {
        return MoveEdgeWhitespace(result, new List<Restored>(output), move);
    }
    static string MoveEdgeWhitespace(string result, List<Restored> entries, Action<int,int,int> move) {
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
            result = new StringBuilder(result.Length).Append(result, 0, from).Append(result, groupStart, total)
                .Append(result, from, run).Append(result, groupEnd, result.Length - groupEnd).ToString();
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
            result = new StringBuilder(result.Length).Append(result, 0, groupStart).Append(result, groupEnd, run)
                .Append(result, groupStart, total).Append(result, to, result.Length - to).ToString();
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
        bool[] merged = removed;
        while (true) {
            int leftIndex = -1, rightIndex = -1;
            Span leftSpan = new Span(), rightSpan = new Span();
            for (int i = 0; i < spans.Count; i++) {
                Span s = spans[i];
                if ((s.Kind != SpanKind.Emphasis && s.Kind != SpanKind.Code) || merged[i] || s.CloseLen <= 0 || s.OpenLen <= 0 || s.OpenText == null || s.CloseText == null || s.OpenText.Length == 0 || s.CloseText.Length == 0) continue;
                if (s.CloseStart + s.CloseLen != start && s.OpenStart != end) continue;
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
            if (merged == removed) merged = (bool[])removed.Clone();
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

    internal static string BacktickFence(string value, int longest) {
        int run = 0;
        foreach (char c in value) {
            if (c == '`') longest = Math.Max(longest, ++run);
            else run = 0;
        }
        return longest == 0 ? "`" : longest == 2 ? "```" : new string('`', longest + 1);
    }

    internal static int CodeFence(string content, out string open, out string close) {
        string fence = BacktickFence(content, 0);
        bool pad = content.Length > 0 && (content[0] == '`' || content[content.Length - 1] == '`' ||
            CodePadding(content, 0, content.Length) > 0);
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

    internal static bool CodeFenceFits(string raw, int ticks) {
        if (ticks <= 0 || raw == null) return false;
        if (raw.Length > 0 && (raw[0] == '`' || raw[raw.Length - 1] == '`')) return false;
        for (int p = 0; p < raw.Length;) {
            if (raw[p] != '`') { p++; continue; }
            int first = p++;
            while (p < raw.Length && raw[p] == '`') p++;
            if (p - first == ticks) return false;
        }
        return true;
    }

    internal static bool CodeFenceHolds(string raw, int ticks, string body) {
        if (body == null || !CodeFenceFits(raw, ticks)) return false;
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

    static bool[] SurvivingMarkerMask(List<Span> spans, bool[] removed, bool[] mask, int start, int end, int length, BalanceBuffer work) {
        var live = mask;
        for (int i = 0; i < spans.Count; i++) {
            Span s = spans[i];
            if (s.Kind == SpanKind.Emphasis || s.Kind == SpanKind.Atomic || s.CloseLen <= 0 || removed[i]) continue;
            if (live == mask) {
                live=BalanceBuffer.Flags(ref work.Surviving,length,false);
                Array.Copy(mask,live,length);
            }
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
        if (spans!=null) FillMarkerMask(spans,mask,length);
        return mask;
    }
    static void FillMarkerMask(List<Span> spans, bool[] mask, int length) {
        for (int i = 0; i < spans.Count; i++) {
            Span span = spans[i];
            if (span.Kind == SpanKind.Atomic || span.CloseLen <= 0) continue;
            MarkRun(mask, span.OpenStart, Math.Min(span.OpenLen,length-span.OpenStart));
            MarkRun(mask, span.CloseStart, Math.Min(span.CloseLen,length-span.CloseStart));
        }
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
        if (end > text.Length) end = text.Length;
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
        ProjectDelimiters(spans, project, null, retained);
        return retained;
    }
    static void ProjectDelimiters(List<Span> spans, Func<int, int, int> project, int[] positions, List<Span> retained) {
        if (spans == null) return;
        foreach (Span original in spans) {
            if (!IsDelimiter(original)) continue;
            Span span = original;
            span.OpenStart = positions == null ? project(original.OpenStart, original.OpenLen)
                : ProjectedMarkerPosition(positions, original.OpenStart, original.OpenLen);
            span.CloseStart = positions == null ? project(original.CloseStart, original.CloseLen)
                : ProjectedMarkerPosition(positions, original.CloseStart, original.CloseLen);
            if (span.OpenStart >= 0 && span.CloseStart > span.OpenStart + span.OpenLen) retained.Add(span);
        }
    }

    struct EmphasisMap {
        internal List<InlineToken> Tokens;
        internal int[] Ordinals;
        internal int Length;
        internal Dictionary<int,int> Sparse;
        internal void Put(int key, int value) {
            if (Ordinals != null) Ordinals[key] = value + 1;
            else Sparse[key] = value;
        }
        internal bool ContainsKey(int key) {
            return Ordinals != null ? key >= 0 && key < Length && Ordinals[key] != 0 : Sparse.ContainsKey(key);
        }
        internal bool TryGetValue(int key, out InlineToken token) {
            int index;
            if (Ordinals != null) index = key < 0 || key >= Length ? -1 : Ordinals[key] - 1;
            else if (!Sparse.TryGetValue(key, out index)) index = -1;
            if (index < 0) { token = new InlineToken(); return false; }
            token = Tokens[index];
            return true;
        }
    }
    static EmphasisMap EmphasisIndex(List<InlineToken> tokens, BalanceBuffer work = null, int length = 0, RepairBuffer candidate = null) {
        var index = new EmphasisMap { Tokens=tokens, Length=length };
        if ((work != null || candidate != null) && length <= MarkdownLivePreview.ParseLimit) {
            index.Ordinals = candidate==null ? BalanceBuffer.Indices(ref work.Ordinals,length) : BalanceBuffer.Indices(ref candidate.Ordinals,length);
            Array.Clear(index.Ordinals, 0, length);
        } else index.Sparse = new Dictionary<int,int>();
        for (int n = 0; n < tokens.Count; n++) {
            InlineToken token = tokens[n];
            if (token.Kind != InlineTokenKind.Emphasis && token.Kind != InlineTokenKind.Strong &&
                token.Kind != InlineTokenKind.Strike && token.Kind != InlineTokenKind.Highlight) continue;
            for (int i = token.Start; i < token.BodyStart; i++) index.Put(i, n);
            for (int i = token.BodyEnd; i < token.End; i++) index.Put(i, n);
        }
        return index;
    }

    internal static bool IsDelimiterPromotion(List<Span> spans, string text, int at, string inserted, bool table, out List<Span> promoted) {
        promoted = null;
        if (String.IsNullOrEmpty(inserted) || text == null || at < 0 || at > text.Length) return false;
        char ch = inserted[0];
        if (ch != '*' && ch != '_') return false;
        for (int i = 1; i < inserted.Length; i++) if (inserted[i] != ch) return false;
        EmphasisMap index = new EmphasisMap();
        foreach (Span span in spans) {
            if (!IsDelimiter(span) || span.OpenText[0] != ch || span.CloseStart + span.CloseLen != at) continue;
            int first = span.OpenStart - inserted.Length, body = span.OpenStart + span.OpenLen;
            if (first < 0) continue;
            int p = first;
            while (p < span.OpenStart && text[p] == ch) p++;
            if (p != span.OpenStart) continue;
            if (index.Tokens == null) index = EmphasisIndex(MarkdownLivePreview.RawInlineTokens(text.Insert(at, inserted), table));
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

    static bool JoinsLiteral(string text, EmphasisMap index, int at, int length, int left, int right) {
        int end = at + length;
        return (at == right && at > 0 && text[at - 1] == text[at] && !index.ContainsKey(at - 1)) ||
            (end == left && end < text.Length && text[end] == text[at] && !index.ContainsKey(end));
    }

    static bool ExactPair(EmphasisMap index, int open, int close, int width) {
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

    static bool[] OpaqueMask(List<InlineToken> tokens, int length, RepairBuffer work = null) {
        var mask = work==null ? new bool[length] : BalanceBuffer.Flags(ref work.Opaque,length,true);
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

    static Dictionary<int, SourceEdit> DelimiterRepairs(List<Span> retained, string text, bool table, int left, int right, List<InlineToken> tokens = null, bool allowPromotion = false, string original = null, string inserted = null, BalanceBuffer work = null) {
        if (retained.Count == 0) return new Dictionary<int, SourceEdit>();
        var rawTokens = tokens ?? MarkdownLivePreview.RawInlineTokens(text, table);
        var baseIndex = EmphasisIndex(rawTokens, work, text.Length);
        if (!allowPromotion) {
            int i = 0;
            for (; i < retained.Count; i++) {
                Span span = retained[i];
                if (!ExactPair(baseIndex, span.OpenStart, span.CloseStart, span.OpenLen) ||
                    JoinsLiteral(text, baseIndex, span.OpenStart, span.OpenLen, left, right) ||
                    JoinsLiteral(text, baseIndex, span.CloseStart, span.CloseLen, left, right)) break;
            }
            if (i == retained.Count) return work == null ? new Dictionary<int, SourceEdit>() : null;
        }
        var buffer=work==null ? new RepairBuffer() : work.Repairs ?? (work.Repairs=new RepairBuffer());
        var opaque = OpaqueMask(rawTokens, text.Length,buffer);
        var excluded = BalanceBuffer.Flags(ref buffer.Excluded,retained.Count,true);
        List<Span> promoted;
        if (allowPromotion && IsDelimiterPromotion(retained, original, left, inserted, table, out promoted))
            foreach (Span span in promoted) excluded[retained.IndexOf(span)] = true;
        var escaped = BalanceBuffer.Flags(ref buffer.Escaped,retained.Count,true);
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
        var activeIdx = buffer.Active;
        for (int attempt = 0; attempt <= retained.Count; attempt++) {
            activeIdx.Clear();
            for (int i = 0; i < retained.Count; i++) if (!excluded[i]) activeIdx.Add(i);
            var edits = buffer.Edits;
            edits.Clear();
            if (activeIdx.Count == 0) return edits;
            var trials = buffer.Trials;
            trials.Clear();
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
            var positions = BalanceBuffer.Indices(ref buffer.Positions,text.Length);
            Array.Clear(positions,0,text.Length);
            string candidate = ApplyDelimiterRepairs(text, edits, ref unused, positions, work:work);
            var candTokens = buffer.Tokens;
            MarkdownLivePreview.ReadRawInlineTokens(candidate,table,candTokens);
            var index = EmphasisIndex(candTokens,null,candidate.Length,buffer);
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
                candidate = ApplyDelimiterRepairs(text, edits, ref unused, positions, work:work);
                MarkdownLivePreview.ReadRawInlineTokens(candidate,table,candTokens);
                index = EmphasisIndex(candTokens,null,candidate.Length,buffer);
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
                candidate = ApplyDelimiterRepairs(text, edits, ref unused, positions, work:work);
                MarkdownLivePreview.ReadRawInlineTokens(candidate,table,candTokens);
                index = EmphasisIndex(candTokens,null,candidate.Length,buffer);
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

    static string ApplyDelimiterRepairs(string text, Dictionary<int, SourceEdit> edits, ref int caret, int[] positions = null, List<SourceEdit> record = null, int[] trackOffsets = null, BalanceBuffer work = null) {
        if (edits.Count == 0) return text;
        var built = work==null ? new StringBuilder(text.Length) : work.Builder(text.Length);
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
        if (retained.Count > 0) edited = Splice(text, start, end, inserted);
        var fixes = DelimiterRepairs(retained, edited, table, start, start + inserted.Length, allowPromotion: allowPromotion, original: text, inserted: inserted);
        if (spans != null && end > start) {
            foreach (Span span in spans) {
                SourceEdit open, close;
                if (!CutCodeFences(span, text, start, end, inserted, out open, out close)) continue;
                if (retained.Count == 0) edited = Splice(text, start, end, inserted);
                close.Offset += shift;
                fixes[open.Offset] = open;
                fixes[close.Offset] = close;
            }
        }
        return fixes;
    }

    internal static void ExpandRemovedSeam(bool[] removed, ref int start, ref int end) {
        ExpandRemovedSeam(removed,ref start,ref end,removed.Length);
    }
    static void ExpandRemovedSeam(bool[] removed, ref int start, ref int end,int length) {
        while (start > 0 && removed[start - 1]) start--;
        while (end < length && removed[end]) end++;
    }

    internal static bool NeedsBackslashSeamGuard(string text, int start, int end, string inserted, bool table, List<Span> spans = null) {
        if (text == null || start <= 0 || end <= start || end > text.Length || !string.IsNullOrEmpty(inserted) ||
            text[start - 1] != '\\' || MarkdownLivePreview.IsEscapableAsciiPunctuation(text[start]) ||
            (end == text.Length ? table : !MarkdownLivePreview.IsEscapableAsciiPunctuation(text[end]) || table && text[end] == '|')) return false;
        if (spans != null) {
            foreach (Span span in spans) {
                if (span.CloseStart == end) return false;
            }
        }
        string math;
        if (!table && MathRender.OneLineDisplay(text, out math)) return false;
        return EscapesNext(text, start, table);
    }

    internal static CommandResult PlanDelimiterEdit(List<Span> spans, string text, int start, int end, string inserted, bool table, bool allowPromotion = false, bool allowSeamGuard = true) {
        bool guardSeam = allowSeamGuard && NeedsBackslashSeamGuard(text, start, end, inserted, table, spans);
        if (guardSeam) inserted = "\\";
        else if (spans != null && spans.Count == 0) return null;
        bool deleting = text != null && end > start && start > 0 && end < text.Length && inserted == string.Empty;
        if (spans != null && spans.Exists(s => s.ReferenceLabel != null && start >= s.OpenStart + s.OpenLen && end <= s.CloseStart ||
            deleting && s.Kind == SpanKind.Link && (s.OpenStart == end && (text[start - 1] == '!' || text[start - 1] == ']') ||
            s.ReferenceLabel != null && s.CloseText == "]" && s.CloseStart + s.CloseLen == start && (text[end] == '[' || text[end] == '(')))) {
            int guardedCaret;
            string guarded = Rebalance(spans, text, start, end, inserted, out guardedCaret, table: table, allowSeamGuard: allowSeamGuard);
            return PlanMinimalRepair(text, text, text.Length, guarded, guardedCaret);
        }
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
        string edited = Splice(text, start, end, inserted);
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
        internal Tag Copy() { return (Tag)MemberwiseClone(); }
    }
    internal sealed class NameInfo {
        internal string Name, Open, Close;
        internal int Index;
        internal bool Block, Empty;
        internal NameInfo Next;
    }
    static class Names {
        static readonly Dictionary<int,NameInfo> byKey = new Dictionary<int,NameInfo>();
        internal static readonly int Count;
        static Names() {
            const string block = "div p details summary blockquote ul ol dl figure picture center hr li dt dd figcaption pre h1 h2 h3 h4 h5 h6";
            const string inline = "b strong i em s del strike code tt samp var mark a sup sub ins u small kbd abbr dfn time q cite wbr br img span font source";
            int index = 0;
            foreach (string name in block.Split(' ')) Add(name, true, index++);
            foreach (string name in inline.Split(' ')) Add(name, false, index++);
            Count = index;
        }
        static void Add(string name, bool block, int index) {
            int key = Key(name, 0, name.Length);
            NameInfo next;
            byKey.TryGetValue(key, out next);
            byKey[key] = new NameInfo { Name=name, Open="<"+name+">", Close="</"+name+">", Index=index, Block=block,
                Empty=name=="br" || name=="wbr" || name=="img" || name=="hr" || name=="source", Next=next };
        }
        static int Key(string text, int start, int length) {
            return (length << 16) | ((text[start] | 32) << 8) | (text[start + length - 1] | 32);
        }
        internal static NameInfo Find(string text, int start, int length) {
            NameInfo match;
            if (length == 0 || !byKey.TryGetValue(Key(text, start, length), out match)) return null;
            for (; match != null; match = match.Next) {
                if (length != match.Name.Length) continue;
                int i = 0;
                while (i < length && (text[start + i] | 32) == (match.Name[i] | 32)) i++;
                if (i == length) return match;
            }
            return null;
        }
    }
    internal static int NameCount { get { return Names.Count; } }
    internal static bool BlockName(string name) {
        NameInfo match = name == null ? null : Names.Find(name, 0, name.Length);
        return match != null && match.Block && name == match.Name;
    }
    internal static bool Allowed(string name) {
        NameInfo match = name == null ? null : Names.Find(name, 0, name.Length);
        return match != null && name == match.Name && name != "source";
    }
    internal static bool Code(string name) { return name == "code" || name == "tt" || name == "samp" || name == "var"; }
    internal static string FormatIdentity(string name) {
        switch (name) {
        case "b": case "strong": return "**";
        case "i": case "em": return "*";
        case "s": case "del": case "strike": return "~~";
        case "mark": return "==";
        case "u": return "ins";
        case "code": return "`";
        default: return name;
        }
    }
    internal static bool OpaqueBody(string name) { return Code(name) || name == "pre" || name == "picture"; }
    static bool RawBody(string name) { return Code(name) || name == "pre"; }
    internal static Tag Read(string text, int start) { return ReadCore(text, start, false); }
    internal static Tag ReadBlock(string text, int start) { return ReadCore(text, start, true); }
    static Tag ReadCore(string text, int start, bool blocks) {
        int end; bool closing;
        NameInfo name = Header(text, start, blocks, false, false, out end, out closing);
        return name == null ? null : MakeTag(name, start, end, closing);
    }
    static Tag MakeTag(NameInfo name, int start, int end, bool closing, TagIndex index = null) {
        Tag tag = index == null ? new Tag() : index.Create();
        tag.Start=start; tag.End=tag.CloseStart=tag.CloseEnd=end; tag.Name=name.Name;
        tag.Closing=closing; tag.Void=name.Empty; tag.Invalid=false;
        return tag;
    }
    internal static NameInfo Header(string text, int start, bool blocks, bool external, bool sources, out int end, out bool closing) {
        end = -1; closing = false;
        if (start < 0 || start + 2 >= text.Length || text[start] != '<') return null;
        int p = start + 1; closing = text[p] == '/';
        if (closing) p++;
        int first = p, limit = Math.Min(text.Length, start + 4096);
        if (external && (p >= limit || !char.IsLetter(text[p]))) return null;
        bool ascii = true;
        while (p < limit && (char.IsLetterOrDigit(text[p]) || text[p] == '-' || external && text[p] == ':')) {
            if (text[p] > 127) ascii = false;
            p++;
        }
        if (p == first || p >= limit) return null;
        if (text[p] != '>' && text[p] != '/' && text[p] != ' ' && text[p] != '\t' && !(external && char.IsWhiteSpace(text[p]))) return null;
        NameInfo name = null;
        if (!external) {
            if (ascii) name = Names.Find(text, first, p - first);
            else {
                string lower = text.Substring(first, p - first).ToLowerInvariant();
                name = Names.Find(lower, 0, lower.Length);
                if (name != null && lower != name.Name) return null;
            }
            if (name == null || blocks && !name.Block || !sources && name.Name == "source") return null;
        }
        int afterName = p;
        char quote = '\0';
        for (; p < limit; p++) {
            char c = text[p];
            if (!external && (c == '\r' || c == '\n')) return null;
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c == '\'' || c == '"') { quote = c; continue; }
            if (c == '<') return null;
            if (c != '>') continue;
            if (closing) for (int i = afterName; i < p; i++) if (!char.IsWhiteSpace(text[i])) return null;
            if (!external && !name.Empty && p > start && text[p - 1] == '/') return null;
            end = p + 1;
            return name;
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
                bool closing;
                Header(text, start, false, true, false, out end, out closing);
                if (end < 0) { at = start + 1; continue; }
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
    internal sealed class TagIndex {
        [ThreadStatic] static TagIndex spare;
        readonly List<Tag> pool = new List<Tag>();
        readonly List<Tag> pairs = new List<Tag>();
        readonly WeakReference source = new WeakReference(null);
        Tag[] at;
        int count, length;
        bool retain;
        internal static TagIndex Read(string text, bool retainTags) {
            TagIndex index=spare ?? new TagIndex();
            spare=null;
            index.length=text.Length;
            if (index.at==null || index.at.Length<text.Length) index.at=new Tag[text.Length];
            index.retain=retainTags;
            if (retainTags && Object.ReferenceEquals(index.source.Target,text)) {
                foreach (Tag tag in index.pairs) index.at[tag.Start]=tag;
                return index;
            }
            index.pairs.Clear();
            index.source.Target=retainTags ? text : null;
            Scan(text,null,false,null,index);
            return index;
        }
        internal void Record(Tag tag) {
            at[tag.Start]=tag;
            if (retain) pairs.Add(tag);
        }
        internal static Tag[] Snapshot(string text) {
            var index=spare;
            if (index==null || !Object.ReferenceEquals(index.source.Target,text)) return null;
            var result=new Tag[index.pairs.Count];
            for (int i=0;i<result.Length;i++) result[i]=index.pairs[i].Copy();
            return result;
        }
        internal static bool CopyPairs(string text,Dictionary<int,Tag> target) {
            var index=spare;
            if (index!=null && Object.ReferenceEquals(index.source.Target,text)) {
                foreach (Tag tag in index.pairs) target.Add(tag.Start,tag.Copy());
                return true;
            }
            var cached=MarkdownLivePreview.InlineSnapshotFor(text);
            if (cached==null || cached.Tags==null) return false;
            foreach (Tag tag in cached.Tags) target.Add(tag.Start,tag.Copy());
            return true;
        }
        internal Tag Create() {
            if (!retain) return new Tag();
            if (count==pool.Count) pool.Add(new Tag());
            return pool[count++];
        }
        internal Tag this[int offset] {
            get { return at[offset]; }
            set { at[offset]=value; }
        }
        internal void Release() {
            Array.Clear(at,0,length);
            count=0;
            if (at.Length<=MarkdownLivePreview.ParseLimit) spare=this;
        }
    }
    [ThreadStatic] static List<Tag> parentBuffer;
    internal static Dictionary<int, Tag> Parse(string text, int[] nextPipe = null, bool sources = false) {
        var result = new Dictionary<int, Tag>();
        if (!string.IsNullOrEmpty(text) && text.IndexOf('<') >= 0 &&
            (nextPipe!=null || sources || !TagIndex.CopyPairs(text,result))) Scan(text,nextPipe,sources,result,null);
        return result;
    }
    static void Scan(string text, int[] nextPipe, bool sources, Dictionary<int,Tag> result, TagIndex index) {
        List<Tag> parents = null;
        Tag top = null;
        int budget = text.Length * 4;
        var mathScan = new MathRender.InlineMathScan();
        for (int p = 0; p < text.Length;) {
            char c = text[p];
            if (c == '\r' || c == '\n' || nextPipe != null && nextPipe[p] == p) {
                if (parents != null) parents.Clear();
                top = null; p++; continue;
            }
            if (c != '<' && c != '\\' && c != '`' && c != '$' && c != ']') {
                while (++p < text.Length) {
                    c = text[p];
                    if (c == '<' || c == '\\' || c == '`' || c == '$' || c == ']' || c == '\r' || c == '\n' ||
                        nextPipe != null && nextPipe[p] == p) break;
                }
                continue;
            }
            int cellEnd = nextPipe != null ? nextPipe[p] : text.Length;
            bool raw = top != null && RawBody(top.Name);
            if (!raw && c == '\\') { p += Math.Min(2, text.Length - p); continue; }
            if (!raw && c == '`') {
                int run = 1; while (p + run < text.Length && text[p + run] == '`') run++;
                int close = MarkdownPlainText.CodeClose(text, p + run, run, ref budget, cellEnd);
                if (close >= 0 && close + run <= cellEnd) { p = close + run; continue; }
                p += run; continue;
            }
            if (!raw && c == '$') {
                if (p + 1 < text.Length && text[p + 1] == '$') { p += 2; continue; }
                int mathClose = MathRender.InlineEnd(text, p, ref budget, ref mathScan);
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
            int stop; bool closing;
            NameInfo name = Header(text, p, false, false, sources, out stop, out closing);
            if (name == null || stop > cellEnd || raw && (!closing || name.Name != top.Name)) { p++; continue; }
            int start = p;
            p = stop;
            if (name.Empty) {
                if (!closing) {
                    Tag item=MakeTag(name,start,stop,false,index);
                    if (index==null) result[start]=item; else index.Record(item);
                }
                continue;
            }
            if (!closing) {
                if (top != null) {
                    if (parents == null) {
                        parents = parentBuffer ?? new List<Tag>();
                        parentBuffer = null;
                    }
                    parents.Add(top);
                }
                top = MakeTag(name, start, stop, false, index);
                continue;
            }
            if (top == null) continue;
            if (top.Name != name.Name) { top.Invalid = true; continue; }
            Tag open = top;
            top = null;
            if (parents != null && parents.Count != 0) {
                top = parents[parents.Count - 1];
                parents.RemoveAt(parents.Count - 1);
            }
            if (open.Invalid) { if (top != null) top.Invalid = true; continue; }
            open.CloseStart = start; open.CloseEnd = stop;
            if (index==null) result[open.Start]=open; else index.Record(open);
        }
        if (parents != null && parents.Capacity <= MarkdownLivePreview.ParseLimit) {
            parents.Clear();
            parentBuffer = parents;
        }
    }
    internal static string Attribute(string text, Tag tag, string name) {
        int p = tag.Start + 1 + tag.Name.Length;
        while (p < tag.End - 1) {
            while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            int first = p;
            while (p < tag.End - 1 && (char.IsLetterOrDigit(text[p]) || text[p] == '-' || text[p] == '_' || text[p] == ':')) p++;
            if (p == first) { p++; continue; }
            int keyLength = p - first;
            while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            if (p >= tag.End - 1 || text[p] != '=') continue;
            p++; while (p < tag.End - 1 && char.IsWhiteSpace(text[p])) p++;
            if (p >= tag.End - 1) break;
            char quote = text[p] == '\'' || text[p] == '"' ? text[p++] : '\0';
            int start = p;
            while (p < tag.End - 1 && (quote != '\0' ? text[p] != quote : !char.IsWhiteSpace(text[p]))) p++;
            int end = p;
            if (quote != '\0' && p < tag.End - 1) p++;
            if (name != null && keyLength == name.Length && string.Compare(text, first, name, 0, keyLength, StringComparison.OrdinalIgnoreCase) == 0)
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
        int length=p-unitStart;
        if (length==1 && style[unitStart]=='%') { em = value / 100; return true; }
        if (length==2 && string.Compare(style,unitStart,"em",0,2,StringComparison.OrdinalIgnoreCase)==0 ||
            length==3 && string.Compare(style,unitStart,"rem",0,3,StringComparison.OrdinalIgnoreCase)==0) { em = value; return true; }
        bool points=length==2 && string.Compare(style,unitStart,"pt",0,2,StringComparison.OrdinalIgnoreCase)==0;
        if (length!=0 && !points && (length!=2 || string.Compare(style,unitStart,"px",0,2,StringComparison.OrdinalIgnoreCase)!=0)) return false;
        px = SpanFontPixels(points ? value * 96.0 / 72.0 : value);
        return true;
    }
    static bool NextDeclaration(string style, ref int cursor, out int start, out int end) {
        int depth = 0; char quote = '\0';
        for (int p = cursor; p <= style.Length; p++) {
            if (p < style.Length) {
                char c = style[p];
                if (c == '\\' && p + 1 < style.Length) { p++; continue; }
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '\'' || c == '"') { quote = c; continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')' && depth > 0) { depth--; continue; }
                if (c != ';' || depth > 0) continue;
            }
            start = cursor; end = p; cursor = p + 1;
            while (start < end && char.IsWhiteSpace(style[start])) start++;
            while (end > start && char.IsWhiteSpace(style[end - 1])) end--;
            if (start < end) return true;
        }
        start = end = cursor;
        return false;
    }
    internal static List<string> StyleDeclarations(string style) {
        var declarations = new List<string>();
        int p = 0, start, end;
        while (NextDeclaration(style, ref p, out start, out end)) declarations.Add(style.Substring(start, end - start));
        return declarations;
    }
    static bool PropertyIs(string style, int start, int colon, string name) {
        while (colon > start && char.IsWhiteSpace(style[colon - 1])) colon--;
        return name != null && colon - start == name.Length && string.Compare(style, start, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0;
    }
    internal static bool HasStyleProperty(string style, string property) {
        int p = 0, start, end;
        while (NextDeclaration(style, ref p, out start, out end)) {
            int colon = style.IndexOf(':', start, end - start);
            if (colon > start && colon + 1 < end && PropertyIs(style, start, colon, property)) return true;
        }
        return false;
    }
    [ThreadStatic] static StringBuilder styleScratch;
    static StringBuilder StyleBuffer() {
        StringBuilder builder=styleScratch ?? new StringBuilder();
        styleScratch=null;
        return builder;
    }
    static void AppendStyleColor(ref StringBuilder result, string value, int start, int limit) {
        while (start < limit && char.IsWhiteSpace(value[start])) start++;
        int first = start;
        if (start < limit && (value[start] == '\'' || value[start] == '"')) start++;
        int end = start;
        if (end < limit && value[end] == '#') end++;
        int digitsOrName = end;
        while (end < limit && char.IsLetterOrDigit(value[end])) end++;
        if (end == digitsOrName || end - start > 64) return;
        if (end < limit && !char.IsWhiteSpace(value[end]) && value[end] != '!' &&
            !(start > first && value[end] == value[first])) return;
        if (result == null) result = StyleBuffer();
        result.Append("color:").Append(value, start, end - start).Append(';');
    }
    [ThreadStatic] static string styleOpener, styleName, styleResult;
    internal static string CachedStyleOpener(string text,int start,int length) {
        string open=styleOpener;
        return open!=null && open.Length==length && String.CompareOrdinal(text,start,open,0,length)==0 ? open : null;
    }
    internal static string StyleSource(string text, Tag tag) {
        int length=tag.End-tag.Start;
        if (tag.Name==styleName && CachedStyleOpener(text,tag.Start,length)!=null) return styleResult;
        string value=ReadStyleSource(text,tag);
        styleOpener=text.Substring(tag.Start,length);
        styleName=tag.Name;
        styleResult=value;
        return value;
    }
    static string ReadStyleSource(string text, Tag tag) {
        StringBuilder result = null;
        string style = Attribute(text, tag, "style");
        int size = -1, stop = 0, p = 0, start, end;
        while (NextDeclaration(style, ref p, out start, out end)) {
            int colon = style.IndexOf(':', start, end - start);
            if (colon <= start) continue;
            if (PropertyIs(style, start, colon, "color")) AppendStyleColor(ref result, style, colon + 1, end);
            else if (size < 0 && PropertyIs(style, start, colon, "font-size")) {
                size = colon + 1;
                while (size < end && char.IsWhiteSpace(style[size])) size++;
                stop = size;
                while (stop < end && style[stop] != ':' && style[stop] != '=') stop++;
            }
        }
        if (tag.Name == "font") {
            string color = Attribute(text, tag, "color");
            AppendStyleColor(ref result, color, 0, color.Length);
        }
        if (size >= 0) {
            if (result == null) result = StyleBuffer();
            result.Append("font-size:").Append(style, size, stop - size).Append(';');
        }
        if (result == null) return string.Empty;
        string normalized=result.ToString();
        if (result.Capacity<=MarkdownLivePreview.ParseLimit) styleScratch=result.Clear();
        return normalized;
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
