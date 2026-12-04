using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal enum ListKind {
    Bullet,
    Number,
    Task
}

internal struct SourceEdit {
    internal int Offset;
    internal int Length;
    internal string Text;

    internal SourceEdit(int offset, int length, string text) {
        Offset = offset;
        Length = length;
        Text = text ?? string.Empty;
    }
}

internal sealed class CommandResult {
    internal readonly List<SourceEdit> Edits = new List<SourceEdit>();
    internal int SelectionStart;
    internal int SelectionLength;
    internal string TypingOpen;
    internal string TypingClose;
    internal string TypingMarker;
    internal string SteppedPast;
    internal string DisarmedProperty;
    internal int SpanWordContentStart = -1;

    internal void Add(int offset, int length, string text) {
        Edits.Add(new SourceEdit(offset, length, text));
    }

    internal void SortEdits() {
        Edits.Sort(CompareEdits);
    }

    static int CompareEdits(SourceEdit a, SourceEdit b) {
        int order = b.Offset.CompareTo(a.Offset);
        if (order != 0) return order;
        return b.Length.CompareTo(a.Length);
    }
}

internal static class MarkdownCommands {
    sealed class LinePrefix {
        internal int IndentEnd;
        internal int QuoteEnd;
        internal int FirstQuoteEnd;
        internal int ListStart;
        internal int ListEnd;
        internal bool HasList;
        internal ListKind Kind;
        internal int TaskBoxStart;
        internal int HeadingStart;
        internal int HeadingEnd;
        internal MarkdownLivePreview.HeadingRange Heading;
        internal int HeadingLevel;
        internal int BodyStart;
    }

    sealed class InlinePlan {
        internal int S;
        internal int E;
        internal bool Wrapped;
        internal int ContentStart;
        internal int ContentEnd;
        internal int LeftStart;
        internal int LeftEnd;
        internal int RightStart;
        internal int RightEnd;
    }

    sealed class HtmlTogglePart {
        internal int Offset, Start, End;
        internal string Text;
        internal List<InlineHtml.Tag> Tags;
        internal List<MarkdownInlineSpans.Span> Spans;
        internal int[] Content;
        internal bool AllCovered;
    }

    const string UnderlineTag = "ins", UnderlineAlias = "u";
    const string UnderlineOpen = "<ins>", UnderlineClose = "</ins>";

    internal static CommandResult ToggleScript(TextDocument document, int selectionStart, int selectionLength, bool superscript, bool trackClosedEdge = true) {
        return ToggleHtmlInlineTag(document, selectionStart, selectionLength, superscript ? "sup" : "sub", null, trackClosedEdge);
    }

    internal static CommandResult ToggleUnderline(TextDocument document, int selectionStart, int selectionLength) {
        return ToggleUnderline(document, selectionStart, selectionLength, true);
    }

    internal static CommandResult ToggleUnderline(TextDocument document, int selectionStart, int selectionLength, bool trackClosedEdge) {
        return ToggleHtmlInlineTag(document, selectionStart, selectionLength, UnderlineTag, UnderlineAlias, trackClosedEdge);
    }

    static CommandResult ToggleHtmlInlineTag(TextDocument document, int selectionStart, int selectionLength, string name, string alias, bool trackClosedEdge = true) {
        if (!Validate(document, selectionStart, selectionLength) || TouchesCode(document, selectionStart, selectionLength)) return null;
        string opening = "<" + name + ">", closing = "</" + name + ">";
        int caret = selectionStart;
        bool caretOnly = selectionLength == 0;
        if (caretOnly) {
            if (!CaretInEditableText(document, ref caret)) return null;
            int offset; string text;
            if (InlinePieceSlice(document, caret, out offset, out text)) {
                CommandResult edge = ToggleHtmlAtEdge(document, text, offset, caret, name, alias, trackClosedEdge);
                if (edge != null) return edge;
            }
            int end;
            LinkSpan link;
            if (IsStrictlyInsideWord(document, caret) && ExpandWord(document, caret, out selectionStart, out end)) {
                selectionLength = end - selectionStart;
            } else if (LinkAtCaret(document, caret, out link)) {
                selectionStart = link.Start;
                selectionLength = link.End - link.Start;
            } else {
                if (CaretInsideInlineCode(document, caret)) return null;
                return new CommandResult { TypingOpen=opening, TypingClose=closing, TypingMarker=opening, SelectionStart=caret };
            }
        }
        WidenSelectionToLinks(document, ref selectionStart, ref selectionLength);
        var parts = new List<HtmlTogglePart>();
        bool allCovered = true;
        foreach (LineSegment segment in InlineSegments(document, selectionStart, selectionLength)) {
            HtmlTogglePart part = PlanHtmlTogglePart(document, segment, name, alias);
            if (part == null) continue;
            parts.Add(part);
            if (!part.AllCovered) allCovered = false;
        }
        if (parts.Count == 0) return null;
        var result = new CommandResult();
        foreach (HtmlTogglePart part in parts) ToggleHtmlPiece(result, part, allCovered, opening, closing);
        int first = parts[0].Offset + parts[0].Start;
        HtmlTogglePart tail = parts[parts.Count - 1];
        int last = tail.Offset + tail.End;
        if (result.Edits.Count == 0) return null;
        result.Edits.Sort(delegate(SourceEdit a, SourceEdit b) {
            int order = a.Offset.CompareTo(b.Offset);
            return order != 0 ? order : a.Length.CompareTo(b.Length);
        });
        FinishSelection(result, caretOnly ? caret : first, caretOnly ? caret : last);
        return result;
    }

    static List<InlineHtml.Tag> MatchingHtmlTags(string text, string primary, string alias) {
        var tags = new List<InlineHtml.Tag>();
        foreach (InlineHtml.Tag tag in InlineHtml.Parse(text).Values)
            if (tag.Name == primary || tag.Name == alias) tags.Add(tag);
        tags.Sort(delegate(InlineHtml.Tag a, InlineHtml.Tag b) { return a.Start.CompareTo(b.Start); });
        return tags;
    }

    static CommandResult ToggleHtmlAtEdge(TextDocument document, string text, int offset, int caret, string name, string alias, bool trackClosedEdge) {
        int point = caret - offset;
        List<InlineHtml.Tag> tags = MatchingHtmlTags(text, name, alias);
        foreach (InlineHtml.Tag tag in tags) {
            if (tag.End == point && tag.CloseStart == point) {
                var remove = new CommandResult { SelectionStart=offset + tag.Start };
                remove.Add(offset + tag.Start, tag.CloseEnd - tag.Start, string.Empty);
                return remove;
            }
        }
        var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, text), text);
        int runStart, runEnd;
        if (ContiguousCloseRun(spans, point, out runStart, out runEnd) && (trackClosedEdge || point < runEnd)) {
            foreach (InlineHtml.Tag tag in tags) {
                if (tag.CloseStart >= runStart && tag.CloseEnd <= runEnd)
                    return new CommandResult { SelectionStart=offset + runEnd, SteppedPast="</" + tag.Name + ">" };
            }
        }
        foreach (InlineHtml.Tag tag in tags)
            if (tag.Start < point && point <= tag.End)
                return new CommandResult { SelectionStart=offset + tag.Start };
        return null;
    }

    static void NormalizeHtmlToggleEdges(List<MarkdownInlineSpans.Span> spans, List<InlineHtml.Tag> tags, ref int start, ref int end) {
        for (int pass = 0; pass < 8; pass++) {
            int a = start, b = end;
            foreach (InlineHtml.Tag tag in tags) {
                if (tag.Start < a && a < tag.End) start = Math.Min(start, tag.Start);
                if (tag.CloseStart < a && a < tag.CloseEnd) start = Math.Min(start, tag.CloseStart);
                if (tag.Start < b && b < tag.End) end = Math.Max(end, tag.End);
                if (tag.CloseStart < b && b < tag.CloseEnd) end = Math.Max(end, tag.CloseEnd);
            }
            int target = 0;
            foreach (MarkdownInlineSpans.Span span in spans) {
                int openEnd = span.OpenStart + span.OpenLen;
                int closeEnd = span.CloseLen == 0 ? openEnd : span.CloseStart + span.CloseLen;
                while (target < tags.Count && tags[target].Start < span.OpenStart) target++;
                if (target < tags.Count && tags[target].Start == span.OpenStart) continue;
                if (a >= closeEnd || b <= span.OpenStart) continue;
                bool whole = span.Kind == MarkdownInlineSpans.SpanKind.Link || span.Kind == MarkdownInlineSpans.SpanKind.Code
                    || span.Kind == MarkdownInlineSpans.SpanKind.Atomic;
                if (whole || a < openEnd || b > span.CloseStart) {
                    start = Math.Min(start, span.OpenStart);
                    end = Math.Max(end, closeEnd);
                }
            }
            if (start == a && end == b) break;
        }
    }

    static HtmlTogglePart PlanHtmlTogglePart(TextDocument document, LineSegment segment, string name, string alias) {
        int offset = segment.PieceStart;
        string text = document.GetText(offset, segment.PieceEnd - offset);
        int a = segment.Start - offset, b = segment.End - offset;
        while (a < b && char.IsWhiteSpace(text[a])) a++;
        while (b > a && char.IsWhiteSpace(text[b - 1])) b--;
        if (a >= b) return null;
        List<InlineHtml.Tag> tags = MatchingHtmlTags(text, name, alias);
        var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, text), text);
        NormalizeHtmlToggleEdges(spans, tags, ref a, ref b);
        bool[] markers = MarkdownInlineSpans.MarkerMask(spans, text.Length);
        int[] coverage = new int[text.Length + 1], content = new int[text.Length + 1];
        foreach (InlineHtml.Tag tag in tags) {
            MarkdownInlineSpans.MarkRun(markers, tag.Start, tag.End - tag.Start);
            MarkdownInlineSpans.MarkRun(markers, tag.CloseStart, tag.CloseEnd - tag.CloseStart);
            coverage[tag.End]++; coverage[tag.CloseStart]--;
        }
        bool all = true;
        int covered = 0;
        for (int p = 0; p < text.Length; p++) {
            covered += coverage[p];
            bool visible = !markers[p] && !char.IsWhiteSpace(text[p]);
            content[p + 1] = content[p] + (visible ? 1 : 0);
            if (visible && a <= p && p < b && covered == 0) all = false;
        }
        if (content[b] == content[a]) return null;
        return new HtmlTogglePart { Offset=offset, Start=a, End=b, Tags=tags, AllCovered=all,
            Text=tags.Count == 0 ? null : text, Content=tags.Count == 0 ? null : content,
            Spans=tags.Count == 0 ? null : spans };
    }

    sealed class HtmlToggleBoundary {
        internal readonly Stack<string> Close = new Stack<string>();
        internal readonly StringBuilder Open = new StringBuilder();
    }

    static HtmlToggleBoundary HtmlBoundary(Dictionary<int, HtmlToggleBoundary> edits, int at) {
        HtmlToggleBoundary boundary;
        if (!edits.TryGetValue(at, out boundary)) edits.Add(at, boundary = new HtmlToggleBoundary());
        return boundary;
    }

    static void ToggleHtmlPiece(CommandResult result, HtmlTogglePart part, bool remove, string opening, string closing) {
        if (!remove && part.AllCovered) return;
        int offset = part.Offset, a = part.Start, b = part.End;
        if (part.Tags.Count == 0) {
            result.Add(offset + a, 0, opening);
            result.Add(offset + b, 0, closing);
            return;
        }
        var boundaries = new Dictionary<int, HtmlToggleBoundary>();
        var left = new List<MarkdownInlineSpans.Span>();
        var right = new List<MarkdownInlineSpans.Span>();
        var targetStarts = new HashSet<int>();
        foreach (InlineHtml.Tag tag in part.Tags) targetStarts.Add(tag.Start);
        foreach (MarkdownInlineSpans.Span span in part.Spans) {
            if (span.CloseLen <= 0 || targetStarts.Contains(span.OpenStart)) continue;
            int openEnd = span.OpenStart + span.OpenLen;
            if (openEnd <= a && a <= span.CloseStart) left.Add(span);
            if (openEnd <= b && b <= span.CloseStart) right.Add(span);
        }
        if (!remove) HtmlBoundary(boundaries, b).Close.Push(closing);
        foreach (InlineHtml.Tag tag in part.Tags) {
            if (tag.CloseEnd <= a || tag.Start >= b) continue;
            string open = part.Text.Substring(tag.Start, tag.End - tag.Start);
            string close = part.Text.Substring(tag.CloseStart, tag.CloseEnd - tag.CloseStart);
            bool keepOpen = false, keepClose = false;
            int from = tag.End, to = Math.Min(a, tag.CloseStart);
            foreach (MarkdownInlineSpans.Span span in left) {
                if (span.OpenStart < from || span.CloseStart + span.CloseLen > tag.CloseStart) continue;
                RetainHtmlFragment(part, tag, from, span.OpenStart, open, close, boundaries, ref keepOpen, ref keepClose);
                from = span.OpenStart + span.OpenLen;
            }
            RetainHtmlFragment(part, tag, from, to, open, close, boundaries, ref keepOpen, ref keepClose);
            from = Math.Max(b, tag.End);
            to = tag.CloseStart;
            for (int i = right.Count - 1; i >= 0; i--) {
                MarkdownInlineSpans.Span span = right[i];
                int closeEnd = span.CloseStart + span.CloseLen;
                if (span.OpenStart < tag.End || closeEnd > to) continue;
                RetainHtmlFragment(part, tag, from, span.CloseStart, open, close, boundaries, ref keepOpen, ref keepClose);
                from = closeEnd;
            }
            RetainHtmlFragment(part, tag, from, to, open, close, boundaries, ref keepOpen, ref keepClose);
            if (!keepOpen) result.Add(offset + tag.Start, tag.End - tag.Start, string.Empty);
            if (!keepClose) result.Add(offset + tag.CloseStart, tag.CloseEnd - tag.CloseStart, string.Empty);
        }
        if (!remove) HtmlBoundary(boundaries, a).Open.Append(opening);
        foreach (var entry in boundaries) {
            var text = new StringBuilder();
            foreach (string marker in entry.Value.Close) text.Append(marker);
            text.Append(entry.Value.Open);
            result.Add(offset + entry.Key, 0, text.ToString());
        }
    }

    static void RetainHtmlFragment(HtmlTogglePart part, InlineHtml.Tag tag, int from, int to,
        string open, string close, Dictionary<int, HtmlToggleBoundary> boundaries, ref bool keepOpen, ref bool keepClose) {
        if (from >= to || part.Content[from] == part.Content[to]) return;
        if (from == tag.End) keepOpen = true;
        else HtmlBoundary(boundaries, from).Open.Append(open);
        if (to == tag.CloseStart) keepClose = true;
        else HtmlBoundary(boundaries, to).Close.Push(close);
    }

    #region ToggleInline
    internal static CommandResult ToggleInline(TextDocument document, int selectionStart, int selectionLength, string marker, bool trackClosedEdge = true) {
        return ToggleInlineCore(document, selectionStart, selectionLength, marker, trackClosedEdge, null, false);
    }

    static CommandResult ToggleInlineCore(TextDocument document, int selectionStart, int selectionLength, string marker, bool trackClosedEdge, List<LineSegment> codeLiterals, bool table) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (!IsKnownMarker(marker)) return null;
        if (TouchesCode(document, selectionStart, selectionLength)) return null;
        if (selectionLength == 0 && !CaretInEditableText(document, ref selectionStart)) return null;
        if (selectionLength == 0 && marker != "`" && marker != "==" && CaretInsideInlineCode(document, selectionStart)
            && !IsStrictlyInsideWord(document, selectionStart)) return null;

        int caret = selectionStart;
        bool caretOnly = selectionLength == 0;
        int wordStart = 0, wordEnd = 0;
        bool insideWord = false;
        if (caretOnly && IsStrictlyInsideWord(document, selectionStart)) {
            if ((marker == "**" || marker == "*") &&
                (document.GetCharAt(caret - 1) == '_' || document.GetCharAt(caret) == '_')) {
                int offset;
                string slice;
                var spans = LineSpansAtCaret(document, caret, out offset, out slice);
                if (spans != null) {
                    CommandResult edge = ToggleEmphasisAtEdge(spans, offset, caret - offset, marker, trackClosedEdge);
                    if (edge != null) return edge;
                }
            }
            insideWord = ExpandWord(document, selectionStart, out wordStart, out wordEnd);
        }
        if (caretOnly) {
            LinkSpan caretLink;
            if (insideWord) {
                selectionStart = wordStart;
                selectionLength = wordEnd - wordStart;
            } else if (LinkAtCaret(document, selectionStart, out caretLink)) {
                selectionStart = caretLink.Start;
                selectionLength = caretLink.End - caretLink.Start;
            } else {
                return ToggleInlineAtEdge(document, selectionStart, marker, trackClosedEdge);
            }
        }
        if (marker == "==") SnapHighlightEdges(document, ref selectionStart, ref selectionLength);
        int preStart = caretOnly ? caret : selectionStart;
        int preEnd = caretOnly ? caret : selectionStart + selectionLength;
        WidenSelectionToLinks(document, ref selectionStart, ref selectionLength);
        bool replacedOpposite;
        CommandResult exclusive = ReplaceOppositeInline(document, selectionStart, selectionLength, marker, insideWord ? caret : -1, out replacedOpposite);
        if (replacedOpposite) return exclusive;
        bool labelHandled;
        CommandResult labelResult = ToggleLinkLabelStyle(document, selectionStart, selectionLength, preStart, preEnd, marker, caretOnly, insideWord, caret, out labelHandled);
        if (labelHandled) return labelResult;
        bool wholeSelection;
        CommandResult emphasis = ToggleEmphasisSelection(document, selectionStart, selectionLength, marker, out wholeSelection);
        if (wholeSelection) {
            if (emphasis == null) return null;
            if (insideWord) {
                emphasis.SelectionStart = MapCaretThroughEdits(emphasis.Edits, caret);
                emphasis.SelectionLength = 0;
            }
            emphasis.SortEdits();
            return emphasis;
        }

        List<InlinePlan> plans = marker == "`" ? CodePlansAroundMarkup(document, selectionStart, selectionLength) : null;
        if (plans == null) plans = BuildInlinePlans(document, selectionStart, selectionLength, marker);
        bool any = false;
        bool allWrapped = true;
        for (int i = 0; i < plans.Count; i++) {
            InlinePlan plan = plans[i];
            if (plan.S >= plan.E) continue;
            any = true;
            if (!plan.Wrapped) allWrapped = false;
        }
        if (!any) return null;

        CommandResult result = new CommandResult();
        int delta = 0;
        int firstStart = -1;
        int lastEnd = 0;
        for (int i = 0; i < plans.Count; i++) {
            InlinePlan plan = plans[i];
            if (plan.S >= plan.E) continue;
            if (allWrapped) {
                if (marker == "`" && RemovalOpensFence(document, plan)) return null;
                int leftLength = plan.LeftEnd - plan.LeftStart;
                int rightLength = plan.RightEnd - plan.RightStart;
                result.Add(plan.LeftStart, leftLength, string.Empty);
                delta -= leftLength;
                int contentStart = plan.ContentStart + delta;
                int contentEnd = contentStart + (plan.ContentEnd - plan.ContentStart);
                if (firstStart < 0) firstStart = contentStart;
                lastEnd = contentEnd;
                result.Add(plan.RightStart, rightLength, string.Empty);
                delta -= rightLength;
            } else if (!plan.Wrapped) {
                string lead, trail;
                var literalEdits = codeLiterals == null ? null : new List<SourceEdit>();
                if (marker == "`") {
                    string body = document.GetText(plan.S, plan.E - plan.S);
                    if (codeLiterals != null) body = DecodeHighlightedCode(body, plan.S, codeLiterals, table, literalEdits);
                    CodeDelimiters(body, out lead, out trail, literalEdits != null && literalEdits.Count > 0);
                } else {
                    lead = marker;
                    trail = marker;
                }
                if (EditCreatesFence(document, plan.S, plan.E, lead, trail, true)) {
                    if (marker == "~~" && StartsWithText(document, plan.S, plan.E, marker)
                        && !EditCreatesFence(document, plan.S, plan.E, string.Empty, trail, true)) {
                        lead = string.Empty;
                    } else {
                        return null;
                    }
                }
                if (lead.Length > 0) {
                    result.Add(plan.S, 0, lead);
                    delta += lead.Length;
                }
                int contentStart = plan.S + delta;
                if (literalEdits != null) foreach (SourceEdit edit in literalEdits) {
                    result.Edits.Add(edit);
                    delta += edit.Text.Length - edit.Length;
                }
                int contentEnd = plan.E + delta;
                if (firstStart < 0) firstStart = contentStart;
                lastEnd = contentEnd;
                result.Add(plan.E, 0, trail);
                delta += trail.Length;
            } else {
                int contentStart = plan.ContentStart + delta;
                int contentEnd = contentStart + (plan.ContentEnd - plan.ContentStart);
                if (firstStart < 0) firstStart = contentStart;
                lastEnd = contentEnd;
            }
        }

        result.SortEdits();
        if (insideWord) {
            result.SelectionStart = MapCaretThroughEdits(result.Edits, caret);
            result.SelectionLength = 0;
        } else {
            result.SelectionStart = firstStart;
            result.SelectionLength = lastEnd - firstStart;
        }
        return result;
    }

    internal static bool CaretAfterClosedHighlight(TextDocument document, int caret) {
        if (document == null || caret <= 0 || caret > document.TextLength) return false;
        DocumentLine line = document.GetLineByOffset(caret);
        string text = LineText(document, line);
        int point = caret - line.Offset;
        foreach (InlineRun run in InlineRuns(text)) {
            if (run.Code || !IsStyleRun(text, run, "==")) continue;
            if (point == run.CloseEnd) return true;
        }
        return false;
    }

    static void SnapHighlightEdges(TextDocument document, ref int start, ref int length) {
        if (length <= 0) return;
        int end = start + length;
        foreach (DocumentLine line in TouchedLines(document, start, length)) {
            string text = LineText(document, line);
            foreach (InlineRun run in InlineRuns(text)) {
                if (run.Code || !IsStyleRun(text, run, "==")) continue;
                int a = line.Offset + run.OpenStart, b = line.Offset + run.OpenEnd;
                int c = line.Offset + run.CloseStart, d = line.Offset + run.CloseEnd;
                if (start > a && start < b) start = a;
                if (end > c && end < d) end = d;
            }
        }
        length = end - start;
    }

    internal static bool SelectionHasInlineStyle(MarkdownLivePreview.LineInfo info, int start, int end, MarkdownLivePreview.Style style) {
        if (info == null || info.Text == null || start < 0 || end > info.Text.Length || start >= end) return false;
        int[] covered = new int[info.Text.Length + 1], hidden = new int[info.Text.Length + 1];
        foreach (MarkdownLivePreview.StyledPart part in info.Styles) {
            if ((part.Style & style) == 0) continue;
            int a = Math.Max(0, part.Start), b = Math.Min(info.Text.Length, part.Start + part.Length);
            if (a < b) { covered[a]++; covered[b]--; }
        }
        foreach (MarkdownLivePreview.Replacement part in info.Replacements) {
            if (part.Kind != MarkdownLivePreview.ReplacementKind.Hidden) continue;
            int a = Math.Max(0, part.Start), b = Math.Min(info.Text.Length, part.Start + part.Length);
            if (a < b) { hidden[a]++; hidden[b]--; }
        }
        int active = 0, invisible = 0; bool any = false;
        for (int p = 0; p < end; p++) {
            active += covered[p]; invisible += hidden[p];
            if (p < start || invisible > 0) continue;
            any = true;
            if (active <= 0) return false;
        }
        return any;
    }

    static CommandResult ReplaceOppositeInline(TextDocument document, int start, int length, string marker, int caret, out bool handled) {
        handled = false;
        if (length <= 0 || (marker != "==" && marker != "`")) return null;
        List<LineSegment> segments = InlineSegments(document, start, length);
        foreach (LineSegment segment in segments) {
            DocumentLine line = document.GetLineByOffset(segment.Start);
            string text = LineText(document, line);
            foreach (InlineRun run in InlineRuns(text)) {
                bool opposite = marker == "==" ? run.Code : !run.Code && IsStyleRun(text, run, "==");
                if (opposite && segment.Start < line.Offset + run.CloseStart && segment.End > line.Offset + run.OpenEnd) handled = true;
            }
        }
        if (!handled) return null;
        var result = new CommandResult();
        int delta = 0, first = -1, last = 0, keptCaret = -1;
        foreach (LineSegment segment in segments) {
            DocumentLine line = document.GetLineByOffset(segment.Start);
            int pieceStart, pieceEnd;
            bool table = PieceBounds(document, line, segment.Start, out pieceStart, out pieceEnd);
            string original = document.GetText(pieceStart, pieceEnd - pieceStart);
            var projected = new TextDocument("x " + original);
            int a = 2 + segment.Start - pieceStart, b = 2 + segment.End - pieceStart;
            if (marker == "==") WidenToCodeRun(projected.Text, 0, ref a, ref b);
            else { int n = b - a; SnapHighlightEdges(projected, ref a, ref n); b = a + n; }
            string before = projected.Text;
            var part = new EmphasisPart { Start=a, End=b, LineOffset=0, Text=before, Runs=new List<InlineRun>() };
            var codeLiterals = marker == "`" ? new List<LineSegment>() : null;
            var remove = new CommandResult();
            foreach (InlineRun run in InlineRuns(before)) {
                bool opposite = marker == "==" ? run.Code : !run.Code && IsStyleRun(before, run, "==");
                if (!opposite || a >= run.CloseStart || b <= run.OpenEnd) continue;
                if (run.Code) {
                    var plan = new InlinePlan();
                    DescribeParsedCode(before, 0, run, plan);
                    int innerStart = plan.ContentStart;
                    int innerEnd = plan.ContentEnd;
                    remove.Add(run.OpenStart, innerStart - run.OpenStart, "");
                    remove.Add(innerEnd, run.CloseEnd - innerEnd, "");
                    for (int p = innerStart; p < innerEnd; p++) {
                        char c = before[p];
                        if (table && c == '\\' && p + 1 < innerEnd && before[p + 1] == '|') { p++; continue; }
                        string literal = c == '&' ? "&amp;" : c == '<' ? "&lt;" : c == '>' ? "&gt;"
                            : ("\\`*_~[]=^$:".IndexOf(c) >= 0 || (table && c == '|')) ? "\\" + c : null;
                        if (literal != null) remove.Add(p, 1, literal);
                    }
                } else {
                    part.Runs.Add(run);
                    codeLiterals.Add(new LineSegment { Start=Math.Max(a, run.OpenEnd), End=Math.Min(b, run.CloseStart) });
                }
            }
            RemoveEmphasisPart(part, remove);
            remove.Edits.Sort(delegate(SourceEdit x, SourceEdit y) { return x.Offset.CompareTo(y.Offset); });
            if (codeLiterals != null && codeLiterals.Count > 0) {
                SourceEdit[] ordered = remove.Edits.ToArray();
                foreach (LineSegment range in codeLiterals) {
                    range.Start = MapPosition(ordered, range.Start, true);
                    range.End = MapPosition(ordered, range.End, false);
                }
            }
            FinishSelection(remove, a, b);
            int mappedCaret = caret >= pieceStart && caret <= pieceEnd ? MapCaretThroughEdits(remove.Edits, 2 + caret - pieceStart) : -1;
            foreach (SourceEdit edit in remove.Edits) projected.Replace(edit.Offset, edit.Length, edit.Text);
            a = remove.SelectionStart; b = a + remove.SelectionLength;
            MarkdownLivePreview.LineInfo parsed = MarkdownLivePreview.ParseInlineText(projected.Text, false);
            MarkdownLivePreview.Style wanted = marker == "==" ? MarkdownLivePreview.Style.Highlight : MarkdownLivePreview.Style.Code;
            bool already = SelectionHasInlineStyle(parsed, a, b, wanted);
            CommandResult apply = already ? null : ToggleInlineCore(projected, a, b - a, marker, true, codeLiterals, table);
            if (!already && apply == null) return null;
            if (apply != null) {
                if (mappedCaret >= 0) mappedCaret = codeLiterals == null ? MapCaretThroughEdits(apply.Edits, mappedCaret)
                    : MapPosition(apply.Edits.OrderBy(edit => edit.Offset).ThenBy(edit => edit.Length).ToArray(), mappedCaret, true);
                foreach (SourceEdit edit in apply.Edits) projected.Replace(edit.Offset, edit.Length, edit.Text);
                a = apply.SelectionStart; b = a + apply.SelectionLength;
            }
            string changed = projected.GetText(2, projected.TextLength - 2);
            char fenceChar;
            int fenceLength;
            bool fenceTailBlank;
            if (pieceStart == line.Offset && MarkdownLivePreview.TryReadFence(changed, out fenceChar, out fenceLength, out fenceTailBlank)) return null;
            if (changed != original) result.Add(pieceStart, original.Length, changed);
            if (first < 0) first = pieceStart + delta + a - 2;
            last = pieceStart + delta + b - 2;
            if (mappedCaret >= 0) keptCaret = pieceStart + delta + mappedCaret - 2;
            delta += changed.Length - original.Length;
        }
        if (result.Edits.Count == 0) return null;
        result.SelectionStart = keptCaret >= 0 ? keptCaret : first;
        result.SelectionLength = keptCaret >= 0 ? 0 : Math.Max(0, last - first);
        result.SortEdits();
        return result;
    }

    static string DecodeHighlightedCode(string body, int offset, List<LineSegment> ranges, bool table, List<SourceEdit> edits) {
        int covered = 0, last = 0, backslashes = 0;
        var literal = new StringBuilder(body.Length);
        foreach (LineSegment range in ranges) {
            int start = Math.Max(covered, range.Start - offset), end = Math.Min(body.Length, range.End - offset);
            if (start >= end) continue;
            if (start > covered) backslashes = 0;
            for (int p = start; p < end;) {
                char c = body[p];
                int length = 1;
                string decoded = null;
                if (c == '\\' && p + 1 < end && MarkdownPlainText.EscapablePunctuation.IndexOf(body[p + 1]) >= 0) {
                    length = 2;
                    decoded = body[p + 1].ToString();
                } else if (c == '&') {
                    int semicolon = body.IndexOf(';', p + 1, Math.Min(10, end - p - 1));
                    if (semicolon > p + 1) {
                        decoded = MarkdownPlainText.DecodeEntity(body.Substring(p, semicolon + 1 - p));
                        if (decoded != null && decoded.IndexOf('\r') < 0 && decoded.IndexOf('\n') < 0) length = semicolon + 1 - p;
                        else decoded = null;
                    }
                }
                if (table && (decoded == "|" || (decoded == null && c == '|')))
                    decoded = (backslashes & 1) == 0 ? "\\|" : "\\\\|";
                if (decoded != null && (decoded.Length != length || String.CompareOrdinal(body, p, decoded, 0, length) != 0)) {
                    edits.Add(new SourceEdit(offset + p, length, decoded));
                    literal.Append(body, last, p - last).Append(decoded);
                    last = p + length;
                }
                backslashes = (decoded == "\\" || (decoded == null && c == '\\')) ? backslashes + 1 : 0;
                p += length;
            }
            covered = end;
        }
        return last == 0 ? body : literal.Append(body, last, body.Length - last).ToString();
    }

    static CommandResult ToggleLinkLabelStyle(TextDocument document, int start, int length, int preStart, int preEnd, string marker, bool caretOnly, bool insideWord, int caret, out bool handled) {
        handled = false;
        if (marker == "`" || length <= 0) return null;
        DocumentLine line = document.GetLineByOffset(start);
        if (start + length > line.EndOffset) return null;
        string text = LineText(document, line);
        int labelClose = -1;
        foreach (LinkSpan candidate in LineLinksForLine(document, line, text)) {
            if (candidate.Start == start && candidate.End == start + length && candidate.LabelEnd >= 0) {
                labelClose = candidate.LabelEnd - line.Offset;
                break;
            }
        }
        int open = start - line.Offset;
        if (labelClose < 0) return null;
        string label = text.Substring(open + 1, labelClose - open - 1);
        int labelAt = start + 1;
        List<InlineRun> styled = new List<InlineRun>();
        foreach (InlineRun run in InlineRuns(document, label)) {
            if (!run.Code && IsStyleRun(label, run, marker)) styled.Add(run);
        }
        if (styled.Count == 0) return null;
        InlinePlan outer = new InlinePlan();
        outer.S = start;
        outer.E = start + length;
        DescribeWrap(text, line.Offset, LineInlineRuns(document, line, text), start, start + length, marker, outer);
        int m = marker.Length;
        bool keepCaret = caretOnly && (insideWord || !CaretTouchesWord(document, caret));
        CommandResult result = new CommandResult();
        if (outer.Wrapped) {
            result.Add(outer.LeftStart, outer.LeftEnd - outer.LeftStart, string.Empty);
            int innerRemoved = 0;
            for (int i = 0; i < styled.Count; i++) {
                result.Add(labelAt + styled[i].OpenStart, styled[i].OpenEnd - styled[i].OpenStart, string.Empty);
                result.Add(labelAt + styled[i].CloseStart, styled[i].CloseEnd - styled[i].CloseStart, string.Empty);
                innerRemoved += (styled[i].OpenEnd - styled[i].OpenStart) + (styled[i].CloseEnd - styled[i].CloseStart);
            }
            result.Add(outer.RightStart, outer.RightEnd - outer.RightStart, string.Empty);
            handled = true;
            result.SortEdits();
            if (keepCaret) {
                result.SelectionStart = MapCaretThroughEdits(result.Edits, caret);
                result.SelectionLength = 0;
            } else {
                result.SelectionStart = outer.LeftStart;
                result.SelectionLength = length - innerRemoved;
            }
            return result;
        }
        List<InlineRun> active = new List<InlineRun>();
        for (int i = 0; i < styled.Count; i++) {
            bool inside = caretOnly
                ? (labelAt + styled[i].OpenEnd <= preStart && preEnd <= labelAt + styled[i].CloseStart)
                : (labelAt + styled[i].OpenStart <= preStart && preEnd <= labelAt + styled[i].CloseEnd);
            if (inside) active.Add(styled[i]);
        }
        if (active.Count > 0) {
            for (int i = 0; i < active.Count; i++) {
                result.Add(labelAt + active[i].OpenStart, active[i].OpenEnd - active[i].OpenStart, string.Empty);
                result.Add(labelAt + active[i].CloseStart, active[i].CloseEnd - active[i].CloseStart, string.Empty);
            }
            handled = true;
            if (caretOnly) {
                result.SortEdits();
                result.SelectionStart = MapCaretThroughEdits(result.Edits, caret);
                result.SelectionLength = 0;
            } else {
                result.Edits.Sort(delegate(SourceEdit x, SourceEdit y) { return x.Offset.CompareTo(y.Offset); });
                FinishSelection(result, preStart, preEnd);
            }
            return result;
        }
        if (!CanWriteEmphasisMarkers(document, marker, start)) { handled = true; return null; }
        result.Add(start, 0, marker);
        int removed = 0;
        for (int i = 0; i < styled.Count; i++) {
            result.Add(labelAt + styled[i].OpenStart, styled[i].OpenEnd - styled[i].OpenStart, string.Empty);
            result.Add(labelAt + styled[i].CloseStart, styled[i].CloseEnd - styled[i].CloseStart, string.Empty);
            removed += (styled[i].OpenEnd - styled[i].OpenStart) + (styled[i].CloseEnd - styled[i].CloseStart);
        }
        result.Add(start + length, 0, marker);
        handled = true;
        result.SortEdits();
        if (keepCaret) {
            result.SelectionStart = MapCaretThroughEdits(result.Edits, caret);
            result.SelectionLength = 0;
        } else {
            result.SelectionStart = start + m;
            result.SelectionLength = length - removed;
        }
        return result;
    }

    static bool IsKnownMarker(string marker) {
        return marker == "**" || marker == "*" || marker == "~~" || marker == "==" || marker == "`";
    }

    static List<InlinePlan> BuildInlinePlans(TextDocument document, int start, int length, string marker) {
        List<DocumentLine> lines = TouchedLines(document, start, length);
        int end = start + length;
        List<InlinePlan> plans = new List<InlinePlan>();
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            LinePrefix prefix = ParsePrefix(text);
            int role = LineRole(document, line);
            if (role == 2) continue;
            if (role == 1) {
                foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
                    int offset = line.Offset + cell.Start;
                    AddInlinePlan(plans, document, text, cell.Start, cell.End, offset, start, end, marker);
                }
                continue;
            }
            AddInlinePlan(plans, document, text, prefix.BodyStart, text.Length, line.Offset + prefix.BodyStart, start, end, marker);
        }
        return plans;
    }

    static void AddInlinePlan(List<InlinePlan> plans, TextDocument document, string text, int from, int to, int offset, int start, int end, string marker) {
        int a = Math.Max(start, offset), b = Math.Min(end, offset + to - from);
        if (a >= b) return;
        string piece = from == 0 && to == text.Length ? text : text.Substring(from, to - from);
        List<InlineRun> runs = InlineRuns(piece);
        WidenToCodeRun(runs, offset, ref a, ref b);
        while (a < b && char.IsWhiteSpace(piece[a - offset])) a++;
        while (b > a && char.IsWhiteSpace(piece[b - offset - 1])) b--;
        if (a >= b) return;
        var plan = new InlinePlan { S=a, E=b };
        if (marker == "`") {
            foreach (InlineRun run in runs) {
                if (!run.Code || a != offset + run.OpenStart || b != offset + run.CloseEnd) continue;
                DescribeParsedCode(piece, offset, run, plan);
                break;
            }
        } else DescribeWrap(piece, offset, runs, a, b, marker, plan);
        plans.Add(plan);
    }

    static void DescribeWrap(string text, int offset, List<InlineRun> runs, int s, int e, string marker, InlinePlan plan) {
        int a = s - offset, b = e - offset;
        foreach (InlineRun run in runs) {
            if (run.Code || !IsStyleRun(text, run, marker)) continue;
            if ((a != run.OpenStart && a != run.OpenEnd) || (b != run.CloseStart && b != run.CloseEnd)) continue;
            plan.Wrapped = true;
            plan.LeftStart = offset + run.OpenStart;
            plan.LeftEnd = plan.ContentStart = offset + run.OpenEnd;
            plan.RightStart = plan.ContentEnd = offset + run.CloseStart;
            plan.RightEnd = offset + run.CloseEnd;
            return;
        }
    }

    static void DescribeParsedCode(string text, int offset, InlineRun run, InlinePlan plan) {
        bool padded = IsPaddedCodeSpan(text, run.OpenEnd, run.CloseStart);
        plan.Wrapped = true;
        plan.LeftStart = offset + run.OpenStart;
        plan.LeftEnd = plan.ContentStart = offset + run.OpenEnd + (padded ? 1 : 0);
        plan.RightStart = plan.ContentEnd = offset + run.CloseStart - (padded ? 1 : 0);
        plan.RightEnd = offset + run.CloseEnd;
    }

    static void CodeDelimiters(string body, out string lead, out string trail, bool preservePadding = false) {
        List<int> runs = new List<int>();
        int longest = 0;
        int run = 0;
        for (int i = 0; i < body.Length; i++) {
            if (body[i] == '`') {
                run++;
            } else if (run > 0) {
                runs.Add(run);
                if (run > longest) longest = run;
                run = 0;
            }
        }
        if (run > 0) {
            runs.Add(run);
            if (run > longest) longest = run;
        }
        int fence = 1;
        while (fence <= longest && runs.Contains(fence)) fence++;
        string ticks = new string('`', fence);
        bool pad = fence > 1
            || (body.Length > 0 && (body[0] == '`' || body[body.Length - 1] == '`'
                || (preservePadding && IsPaddedCodeSpan(body, 0, body.Length))));
        if (pad) {
            lead = ticks + " ";
            trail = " " + ticks;
        } else {
            lead = ticks;
            trail = ticks;
        }
    }

    static bool EditCreatesFence(TextDocument document, int s, int e, string lead, string trail, bool wrap = false) {
        DocumentLine line = document.GetLineByOffset(s);
        int column = s - line.Offset;
        if (column > 3 || e > line.EndOffset) return false;
        for (int i = 0; i < column; i++) if (document.GetCharAt(line.Offset + i) != ' ') return false;
        if (lead.Length > 0 && lead[0] != '`' && lead[0] != '~' && lead[0] != ' ') return false;
        char fence;
        int length;
        bool blank;
        if (wrap && MarkdownLivePreview.TryReadFence(lead, out fence, out length, out blank)) return true;
        string inserted = lead + (wrap ? document.GetText(s, e - s) : string.Empty) + trail;
        string projected = document.GetText(line.Offset, column) + inserted + document.GetText(e, line.EndOffset - e);
        int newline = projected.IndexOfAny(new[] { '\r', '\n' });
        if (newline >= 0) projected = projected.Substring(0, newline);
        return MarkdownLivePreview.TryReadFence(projected, out fence, out length, out blank);
    }

    static bool RemovalOpensFence(TextDocument document, InlinePlan plan) {
        DocumentLine line = document.GetLineByOffset(plan.LeftStart);
        string text = LineText(document, line);
        return RemovalStartsFence(text, plan.LeftStart - line.Offset, plan.LeftEnd - line.Offset,
            plan.RightStart - line.Offset, plan.RightEnd - line.Offset);
    }

    static bool StartsWithText(TextDocument document, int s, int e, string text) {
        if (s + text.Length > e) return false;
        if (s < 0 || s + text.Length > document.TextLength) return false;
        return string.CompareOrdinal(document.GetText(s, text.Length), text) == 0;
    }

    static bool ExpandWord(TextDocument document, int caret, out int start, out int end) {
        DocumentLine line = document.GetLineByOffset(caret);
        int left = caret;
        int right = caret;
        while (left > line.Offset && IsWordChar(document.GetCharAt(left - 1))) left--;
        while (right < line.EndOffset && IsWordChar(document.GetCharAt(right))) right++;
        start = left;
        end = right;
        return left < right;
    }

    static bool CaretTouchesWord(TextDocument document, int caret) {
        DocumentLine line = document.GetLineByOffset(caret);
        if (caret > line.Offset && IsWordChar(document.GetCharAt(caret - 1))) return true;
        return caret < line.EndOffset && IsWordChar(document.GetCharAt(caret));
    }

    static bool IsWordChar(char c) {
        return char.IsLetterOrDigit(c) || c == '_'
            || (c >= '가' && c <= '힣')
            || (c >= 'ㄱ' && c <= '㆏');
    }

    static bool IsStrictlyInsideWord(TextDocument document, int caret) {
        if (caret <= 0 || caret >= document.TextLength) return false;
        DocumentLine line = document.GetLineByOffset(caret);
        if (caret <= line.Offset || caret >= line.EndOffset) return false;
        return IsWordChar(document.GetCharAt(caret - 1)) && IsWordChar(document.GetCharAt(caret));
    }

    static CommandResult ToggleInlineAtEdge(TextDocument document, int caret, string marker, bool trackClosedEdge) {
        int m = marker.Length;
        int sliceOffset;
        string slice;
        List<MarkdownInlineSpans.Span> spans = LineSpansAtCaret(document, caret, out sliceOffset, out slice);
        int point = caret - sliceOffset, emptyStart = point - m, emptyEnd = point + m;
        if (marker != "`" && emptyStart >= 0 && emptyEnd <= slice.Length
            && string.CompareOrdinal(slice, emptyStart, marker + marker, 0, 2 * m) == 0
            && !MarkdownPlainText.PipeEscaped(slice, emptyStart)
            && (emptyStart == 0 || slice[emptyStart - 1] != marker[0])
            && (emptyEnd == slice.Length || slice[emptyEnd] != marker[0])
            && !MarkdownLivePreview.IsInCodeSpan(slice, emptyStart)) {
            CommandResult remove = new CommandResult { SelectionStart=caret - m };
            remove.Add(caret - m, 2 * m, string.Empty);
            return remove;
        }
        if (spans != null && spans.Count > 0) {
            int rel = caret - sliceOffset;
            if (marker == "`") {
                CommandResult codeEdge = ToggleCodeAtEdge(spans, slice, sliceOffset, rel);
                if (codeEdge != null) return codeEdge;
            } else {
                CommandResult emphasisEdge = ToggleEmphasisAtEdge(spans, sliceOffset, rel, marker, trackClosedEdge);
                if (emphasisEdge != null) return emphasisEdge;
            }
        }
        CommandResult result = new CommandResult();
        result.TypingOpen = marker;
        result.TypingClose = marker;
        result.TypingMarker = marker;
        result.SelectionStart = caret;
        result.SelectionLength = 0;
        return result;
    }

    static bool InlinePieceSlice(TextDocument document, int caret, out int sliceOffset, out string slice) {
        sliceOffset = caret;
        slice = string.Empty;
        DocumentLine line = document.GetLineByOffset(caret);
        string text = LineText(document, line);
        int role = LineRole(document, line);
        if (role == 2) return false;
        if (role == 1) {
            int relative = caret - line.Offset;
            foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
                if (relative >= cell.Start && relative <= cell.End) {
                    sliceOffset = line.Offset + cell.Start;
                    slice = text.Substring(cell.Start, cell.End - cell.Start);
                    return true;
                }
            }
            return false;
        }
        int bodyStart = InlineBodyStart(line, text);
        if (caret < bodyStart) return false;
        sliceOffset = bodyStart;
        slice = text.Substring(bodyStart - line.Offset);
        return true;
    }

    static List<MarkdownInlineSpans.Span> LineSpansAtCaret(TextDocument document, int caret, out int sliceOffset, out string slice) {
        if (!InlinePieceSlice(document, caret, out sliceOffset, out slice) || slice.Length == 0) {
            return null;
        }
        return MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, slice), slice);
    }

    static bool MatchesEmphasisMarker(string spanMarker, string marker) {
        if (string.IsNullOrEmpty(spanMarker) || string.IsNullOrEmpty(marker)) return false;
        return MarkdownInlineSpans.CanonicalEmphasisMarker(spanMarker) == MarkdownInlineSpans.CanonicalEmphasisMarker(marker);
    }

    static bool IsPaddedCodeSpan(string slice, MarkdownInlineSpans.Span span) {
        return IsPaddedCodeSpan(slice, span.OpenStart + span.OpenLen, span.CloseStart);
    }

    static bool IsPaddedCodeSpan(string slice, int openEnd, int closeStart) {
        if (closeStart - openEnd < 2) return false;
        if (slice[openEnd] != ' ' || slice[closeStart - 1] != ' ') return false;
        for (int i = openEnd; i < closeStart; i++) {
            if (slice[i] != ' ') return true;
        }
        return false;
    }

    static CommandResult ToggleCodeAtEdge(List<MarkdownInlineSpans.Span> spans, string slice, int sliceOffset, int rel) {
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.Kind != MarkdownInlineSpans.SpanKind.Code || span.CloseLen <= 0) continue;
            bool padded = IsPaddedCodeSpan(slice, span);
            if (rel == span.CloseStart || (padded && rel == span.CloseStart - 1)) {
                CommandResult move = new CommandResult();
                move.SelectionStart = sliceOffset + span.CloseStart + span.CloseLen;
                move.SelectionLength = 0;
                move.SteppedPast = "`";
                return move;
            }
        }
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.Kind != MarkdownInlineSpans.SpanKind.Code || span.CloseLen <= 0) continue;
            int openEnd = span.OpenStart + span.OpenLen;
            bool padded = IsPaddedCodeSpan(slice, span);
            if (rel == openEnd || (padded && rel == openEnd + 1)) {
                CommandResult outside = new CommandResult();
                outside.SelectionStart = sliceOffset + span.OpenStart;
                outside.SelectionLength = 0;
                return outside;
            }
        }
        return null;
    }

    static CommandResult ToggleEmphasisAtEdge(List<MarkdownInlineSpans.Span> spans, int sliceOffset, int rel, string marker, bool trackClosedEdge) {
        int closeRunStart, closeRunEnd;
        if (ContiguousCloseRun(spans, rel, out closeRunStart, out closeRunEnd) && (trackClosedEdge || rel < closeRunEnd)
            && CloseRunContainsMarker(spans, closeRunStart, closeRunEnd, marker))
            return new CommandResult { SelectionStart=sliceOffset + closeRunEnd, SteppedPast=marker };

        int openRunStart, openRunEnd;
        if (ContiguousEmphasisOpenRun(spans, rel, out openRunStart, out openRunEnd)
            && rel == openRunEnd
            && OpenRunContainsMarker(spans, openRunStart, openRunEnd, marker)) {
            CommandResult outside = new CommandResult();
            outside.SelectionStart = sliceOffset + openRunStart;
            outside.SelectionLength = 0;
            return outside;
        }
        return null;
    }

    static bool ContiguousCloseRun(List<MarkdownInlineSpans.Span> spans, int rel, out int runStart, out int runEnd) {
        runStart = -1;
        runEnd = -1;
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (!IsFormatCloser(span)) continue;
            int closeEnd = span.CloseStart + span.CloseLen;
            if (span.CloseStart > rel || closeEnd < rel) continue;
            if (runStart < 0 || span.CloseStart < runStart) runStart = span.CloseStart;
            if (closeEnd > runEnd) runEnd = closeEnd;
        }
        if (runStart < 0) return false;
        var byStart = new Dictionary<int, int>();
        var byEnd = new Dictionary<int, int>();
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (!IsFormatCloser(span)) continue;
            int closeEnd = span.CloseStart + span.CloseLen;
            if (closeEnd <= runStart) byEnd[closeEnd] = span.CloseStart;
            if (span.CloseStart >= runEnd) byStart[span.CloseStart] = closeEnd;
        }
        int next;
        while (byEnd.TryGetValue(runStart, out next)) runStart = next;
        while (byStart.TryGetValue(runEnd, out next)) runEnd = next;
        return true;
    }

    static bool IsFormatCloser(MarkdownInlineSpans.Span span) {
        return span.CloseLen > 0 && (span.Kind == MarkdownInlineSpans.SpanKind.Emphasis || span.Kind == MarkdownInlineSpans.SpanKind.Tag);
    }

    static string HtmlEmphasisAlias(string name) {
        var style = MarkdownLivePreview.HtmlStyle(name);
        return style == MarkdownLivePreview.Style.Bold ? "**" : style == MarkdownLivePreview.Style.Italic ? "*" : null;
    }

    static string SpanEmphasisMarker(MarkdownInlineSpans.Span span) {
        if (span.Kind == MarkdownInlineSpans.SpanKind.Emphasis) return span.OpenText;
        if (span.Kind != MarkdownInlineSpans.SpanKind.Tag || String.IsNullOrEmpty(span.OpenText)) return null;
        InlineHtml.Tag tag = InlineHtml.Read(span.OpenText, 0);
        return tag == null ? null : HtmlEmphasisAlias(tag.Name);
    }

    static bool CloseRunContainsMarker(List<MarkdownInlineSpans.Span> spans, int runStart, int runEnd, string marker) {
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.CloseLen > 0 && span.CloseStart >= runStart && span.CloseStart + span.CloseLen <= runEnd
                && MatchesEmphasisMarker(SpanEmphasisMarker(span), marker)) return true;
        }
        return false;
    }

    static bool ContiguousEmphasisOpenRun(List<MarkdownInlineSpans.Span> spans, int rel, out int runStart, out int runEnd) {
        runStart = -1;
        runEnd = -1;
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.CloseLen <= 0 || SpanEmphasisMarker(span) == null) continue;
            int openEnd = span.OpenStart + span.OpenLen;
            if (span.OpenStart > rel || openEnd < rel) continue;
            if (runStart < 0 || span.OpenStart < runStart) runStart = span.OpenStart;
            if (openEnd > runEnd) runEnd = openEnd;
        }
        if (runStart < 0) return false;
        for (int pass = 0; pass < spans.Count; pass++) {
            bool grew = false;
            for (int i = 0; i < spans.Count; i++) {
                MarkdownInlineSpans.Span span = spans[i];
                if (span.CloseLen <= 0 || SpanEmphasisMarker(span) == null) continue;
                int openEnd = span.OpenStart + span.OpenLen;
                if (span.OpenStart <= runEnd && openEnd >= runStart) {
                    if (span.OpenStart < runStart) { runStart = span.OpenStart; grew = true; }
                    if (openEnd > runEnd) { runEnd = openEnd; grew = true; }
                }
            }
            if (!grew) break;
        }
        return true;
    }

    static bool OpenRunContainsMarker(List<MarkdownInlineSpans.Span> spans, int runStart, int runEnd, string marker) {
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.CloseLen > 0 && span.OpenStart >= runStart && span.OpenStart + span.OpenLen <= runEnd
                && MatchesEmphasisMarker(SpanEmphasisMarker(span), marker)) return true;
        }
        return false;
    }

    internal static CommandResult WrapTyped(TextDocument document, int caret, string open, string close, string text) {
        return WrapTyped(document, caret, open, close, text, null);
    }
    internal static CommandResult WrapTyped(TextDocument document, int caret, string open, string close, string text, string exclusiveMarker) {
        if (!Validate(document, caret, 0)) return null;
        if (open == null || close == null || string.IsNullOrEmpty(text)) return null;
        if (exclusiveMarker == "==" || exclusiveMarker == "`") {
            DocumentLine line = document.GetLineByOffset(caret);
            string value = LineText(document, line);
            foreach (InlineRun run in InlineRuns(value)) {
                bool opposite = exclusiveMarker == "==" ? run.Code : !run.Code && IsStyleRun(value, run, "==");
                int point = caret - line.Offset;
                if (!opposite || point < run.OpenEnd || point > run.CloseEnd || (run.Code && point == run.CloseEnd)) continue;
                int contentStart = run.OpenEnd, contentEnd = run.CloseStart;
                if (run.Code) {
                    var plan = new InlinePlan();
                    DescribeParsedCode(value, 0, run, plan);
                    contentStart = plan.ContentStart; contentEnd = plan.ContentEnd;
                }
                point = Math.Max(contentStart, Math.Min(point, contentEnd));
                string other = run.Code ? "`" : "==";
                string left = TypingFragment(document, line.Offset + contentStart, line.Offset + point, other);
                string right = TypingFragment(document, line.Offset + point, line.Offset + contentEnd, other);
                string inserted = left + open + text + close + right;
                if (EditCreatesFence(document, line.Offset + run.OpenStart, line.Offset + run.CloseEnd, inserted, "")) return null;
                var split = new CommandResult();
                split.Add(line.Offset + run.OpenStart, run.CloseEnd - run.OpenStart, inserted);
                split.SelectionStart = line.Offset + run.OpenStart + left.Length + open.Length + text.Length;
                return split;
            }
        }
        if (EditCreatesFence(document, caret, caret, open + text + close, string.Empty)) return null;
        CommandResult result = new CommandResult();
        result.Add(caret, 0, open + text + close);
        result.SelectionStart = caret + open.Length + text.Length;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static string TypingFragment(TextDocument document, int start, int end, string marker) {
        if (start >= end) return "";
        if (marker == "`") {
            string lead, trail;
            string body = document.GetText(start, end - start);
            CodeDelimiters(body, out lead, out trail);
            return lead + body + trail;
        }
        int a = start, b = end;
        while (a < b && Char.IsWhiteSpace(document.GetCharAt(a))) a++;
        while (b > a && Char.IsWhiteSpace(document.GetCharAt(b - 1))) b--;
        if (a == b) return document.GetText(start, end - start);
        return document.GetText(start, a - start) + marker + document.GetText(a, b - a) + marker + document.GetText(b, end - b);
    }

    static int MapCaretThroughEdits(List<SourceEdit> edits, int caret) {
        int delta = 0;
        for (int i = 0; i < edits.Count; i++) {
            SourceEdit edit = edits[i];
            if (edit.Offset + edit.Length <= caret) {
                delta += edit.Text.Length - edit.Length;
            } else if (edit.Offset < caret) {
                return edit.Offset + delta + edit.Text.Length;
            }
        }
        return caret + delta;
    }
    #endregion

    #region Shared line helpers
    static bool Validate(TextDocument document, int start, int length) {
        if (document == null || start < 0 || length < 0) return false;
        int total = document.TextLength;
        return start <= total && length <= total - start;
    }

    static string LineText(TextDocument document, DocumentLine line) {
        return document.GetText(line.Offset, line.Length);
    }

    static List<DocumentLine> TouchedLines(TextDocument document, int start, int length) {
        List<DocumentLine> lines = new List<DocumentLine>();
        DocumentLine first = document.GetLineByOffset(start);
        DocumentLine last;
        if (length == 0) {
            last = first;
        } else {
            last = document.GetLineByOffset(start + length - 1);
        }
        DocumentLine current = first;
        while (current != null) {
            lines.Add(current);
            if (current == last) break;
            current = current.NextLine;
        }
        return lines;
    }

    static LinePrefix ParsePrefix(string text) {
        LinePrefix prefix = new LinePrefix();
        MarkdownLivePreview.QuotePrefix quote = MarkdownLivePreview.QuoteMarkers(text);
        int i = quote.BodyStart;
        prefix.IndentEnd = quote.IndentEnd;
        prefix.QuoteEnd = i;
        prefix.FirstQuoteEnd = quote.FirstBodyStart;
        MarkdownLivePreview.ListPrefix list;
        prefix.HasList = MarkdownLivePreview.ReadList(text, i, out list);
        prefix.ListStart = list.Start;
        prefix.ListEnd = prefix.HasList ? list.Body : list.Start;
        prefix.HeadingStart = i;
        prefix.HeadingEnd = i;

        if (prefix.HasList) {
            prefix.Kind = list.Ordered ? ListKind.Number : list.Task ? ListKind.Task : ListKind.Bullet;
            if (list.Task) prefix.TaskBoxStart = list.End;
        }

        MarkdownLivePreview.HeadingRange heading;
        if (MarkdownLivePreview.TryHeadingLine(text, out heading) ||
            (quote.Depth == 0 && !prefix.HasList && prefix.IndentEnd > 3 &&
             MarkdownLivePreview.TryAtxHeadingAt(text, prefix.IndentEnd, out heading))) {
            prefix.Heading = heading;
            prefix.HeadingLevel = heading.Level;
            prefix.HeadingStart = heading.OpenStart;
            prefix.HeadingEnd = heading.BodyStart;
        }

        if (prefix.HeadingLevel > 0) prefix.BodyStart = prefix.HeadingEnd;
        else if (prefix.HasList) prefix.BodyStart = prefix.ListEnd;
        else prefix.BodyStart = prefix.QuoteEnd;
        return prefix;
    }

    static bool IsFenceLine(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit).IsFenceLine;
    }

    static bool IsInsideCode(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.IsVerbatimLine(document, line);
    }

    static List<DocumentLine> EditableLines(TextDocument document, int start, int length) {
        List<DocumentLine> lines = MarkdownLivePreview.NonVerbatimLines(document, TouchedLines(document, start, length));
        lines.RemoveAll(line => TableLineKind(document, line) != 0);
        return lines;
    }

    static bool RemovalStartsFence(string text, int firstStart, int firstEnd, int secondStart, int secondEnd) {
        var builder = new StringBuilder(text.Length);
        int at = 0;
        if (firstStart >= 0) {
            builder.Append(text, at, firstStart - at);
            at = firstEnd;
        }
        if (secondStart >= 0 && secondStart >= at) {
            builder.Append(text, at, secondStart - at);
            at = secondEnd;
        }
        builder.Append(text, at, text.Length - at);
        char fenceChar;
        int fenceLength;
        bool fenceTailBlank;
        return MarkdownLivePreview.TryReadFence(builder.ToString(), out fenceChar, out fenceLength, out fenceTailBlank);
    }

    static bool TouchesCode(TextDocument document, int start, int length) {
        return MarkdownLivePreview.TouchesVerbatim(document, TouchedLines(document, start, length));
    }

    static bool TouchesFence(TextDocument document, int start, int length) {
        List<DocumentLine> lines = TouchedLines(document, start, length);
        if (lines.Count == 0) return false;
        MarkdownLivePreview.LineBlockInfo firstInfo = MarkdownLivePreview.BlockAt(document, lines[0], false, MarkdownLivePreview.CommandBlockScanLimit);
        if (!firstInfo.StateKnown || firstInfo.InFence) return true;
        MarkdownLivePreview.BlockState cur = firstInfo.After;
        for (int i = 1; i < lines.Count; i++) {
            MarkdownLivePreview.BlockState before = cur;
            cur = MarkdownLivePreview.Step(document, lines[i], before);
            if (before.Fence != '\0' || cur.Fence != '\0') return true;
        }
        return false;
    }

    static int BelowCodeBlock(TextDocument document, int caret, out string prefix) {
        prefix = string.Empty;
        if (caret < 0 || caret > document.TextLength) return -1;
        DocumentLine line = document.GetLineByOffset(caret);
        DocumentLine opener;
        char fenceChar;
        int fenceLength;
        DocumentLine closer;
        if (MarkdownLivePreview.TryFencePair(document, line, MarkdownLivePreview.CommandBlockScanLimit, out opener, out fenceChar, out fenceLength, out closer)
            != MarkdownLivePreview.FenceStatus.Closed) return -1;
        prefix = NewlineConverter.ForLine(document, closer);
        return closer.EndOffset;
    }

    #region InlineSegments
    sealed class LineSegment {
        internal int Start;
        internal int End;
        internal int PieceStart;
        internal int PieceEnd;
    }

    static int TableLineKind(TextDocument document, DocumentLine line) {
        string text = LineText(document, line);
        if (text.IndexOf('|') < 0) return 0;
        var pipes = new List<int>();
        MarkdownLivePreview.SplitCells(text, pipes, null);
        if (pipes.Count == 0) return 0;
        MarkdownLivePreview.LineBlockInfo info = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
        if (!info.StateKnown) return 1;
        if (!info.InTable) return 0;
        return info.Before.TableHeader ? 2 : 1;
    }

    static bool IsSetextUnderlineLine(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.IsSetextUnderline(document, line, MarkdownLivePreview.CommandBlockScanLimit);
    }

    static int LineRole(TextDocument document, DocumentLine line) {
        int kind = TableLineKind(document, line);
        if (kind != 0) return kind;
        return IsDrawnRuleLine(document, line) || IsSetextUnderlineLine(document, line) ? 2 : 0;
    }

    static List<LineSegment> InlineSegments(TextDocument document, int start, int length) {
        List<LineSegment> segments = new List<LineSegment>();
        int end = start + length;
        List<DocumentLine> lines = TouchedLines(document, start, length);
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            int role = LineRole(document, line);
            if (role == 2) continue;
            int lineEnd = line.Offset + line.Length;
            if (role == 1) {
                foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
                    int a = Math.Max(start, line.Offset + cell.Start);
                    int b = Math.Min(end, line.Offset + cell.End);
                    if (b > a) AddSegment(segments, a, b, line.Offset + cell.Start, line.Offset + cell.End);
                }
                continue;
            }
            int body = InlineBodyStart(line, text);
            int from = Math.Max(start, body);
            int to = Math.Min(end, lineEnd);
            if (to > from) AddSegment(segments, from, to, body, lineEnd);
        }
        return segments;
    }

    static void AddSegment(List<LineSegment> segments, int start, int end, int pieceStart, int pieceEnd) {
        segments.Add(new LineSegment { Start=start, End=end, PieceStart=pieceStart, PieceEnd=pieceEnd });
    }

    static void WidenToCodeRun(string text, int lineOffset, ref int a, ref int b) {
        if (a >= b) return;
        WidenToCodeRun(InlineRuns(text), lineOffset, ref a, ref b);
    }

    static void WidenToCodeRun(List<InlineRun> runs, int lineOffset, ref int a, ref int b) {
        if (a >= b) return;
        foreach (InlineRun run in runs) {
            if (!run.Code) continue;
            int open = lineOffset + run.OpenStart;
            int close = lineOffset + run.CloseEnd;
            if (b <= open || a >= close) continue;
            if (a <= open && b >= close) continue;
            if (open < a) a = open;
            if (close > b) b = close;
        }
    }

    struct LinkSpan {
        internal int Start;
        internal int End;
        internal int LabelEnd;
        internal int TargetStart, TargetEnd;
        internal bool Reference, UnresolvedReference;
    }

    static List<LinkSpan> LineLinks(TextDocument document, string text, int lineOffset, bool table = false, bool linkEdit = false) {
        List<LinkSpan> links = new List<LinkSpan>();
        int covered = 0;
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.CommandInlineTokens(document, text, table, linkEdit)) {
            if (token.Start < covered) continue;
            switch (token.Kind) {
            case MarkdownLivePreview.InlineTokenKind.Link:
            case MarkdownLivePreview.InlineTokenKind.Reference:
            case MarkdownLivePreview.InlineTokenKind.Image:
            case MarkdownLivePreview.InlineTokenKind.Footnote:
            case MarkdownLivePreview.InlineTokenKind.Autolink:
                links.Add(new LinkSpan { Start=lineOffset + token.Start, End=lineOffset + token.End,
                    LabelEnd=token.Kind == MarkdownLivePreview.InlineTokenKind.Link || token.Kind == MarkdownLivePreview.InlineTokenKind.Reference ? lineOffset + token.BodyEnd : -1,
                    Reference=token.Kind == MarkdownLivePreview.InlineTokenKind.Reference,
                    UnresolvedReference=token.Kind == MarkdownLivePreview.InlineTokenKind.Reference && token.Destination == null,
                    TargetStart=lineOffset+token.TargetStart, TargetEnd=lineOffset+token.TargetEnd });
                covered = token.End;
                break;
            }
        }
        return links;
    }

    static void AddLink(List<LinkSpan> links, int lineOffset, int start, int end) {
        LinkSpan span = new LinkSpan();
        span.Start = lineOffset + start;
        span.End = lineOffset + end;
        links.Add(span);
    }

    static void WidenSelectionToLinks(TextDocument document, ref int start, ref int length) {
        if (length <= 0) return;
        int linkStart, linkEnd;
        if (TryLinkAt(document, start, out linkStart, out linkEnd)) {
            length += start - linkStart;
            start = linkStart;
        }
        int end = start + length;
        if (end > start && TryLinkAt(document, end, out linkStart, out linkEnd)) length = linkEnd - start;
    }

    static bool TryLinkAt(TextDocument document, int offset, out int linkStart, out int linkEnd) {
        linkStart = 0;
        linkEnd = 0;
        DocumentLine line = document.GetLineByOffset(offset);
        string text = LineText(document, line);
        int relative = offset - line.Offset;
        List<LinkSpan> links = LineLinksForLine(document, line, text);
        for (int i = 0; i < links.Count; i++) {
            if (relative > links[i].Start - line.Offset && relative < links[i].End - line.Offset) {
                linkStart = links[i].Start;
                linkEnd = links[i].End;
                return true;
            }
        }
        return false;
    }

    static bool LinkAtCaret(TextDocument document, int caret, out LinkSpan link) {
        link = new LinkSpan();
        int start, end;
        if (!TryLinkAt(document, caret, out start, out end)) return false;
        link.Start = start;
        link.End = end;
        return true;
    }

    static List<InlinePlan> CodePlansAroundMarkup(TextDocument document, int start, int length) {
        if (length <= 0) return null;
        int end = start + length;
        List<LinkSpan> cuts = new List<LinkSpan>();
        foreach (DocumentLine line in TouchedLines(document, start, length)) {
            string text = LineText(document, line);
            foreach (LinkSpan link in LineLinksForLine(document, line, text)) {
                int labelEnd = link.LabelEnd < 0 ? -1 : link.LabelEnd - line.Offset;
                if (labelEnd < 0) {
                    AddLink(cuts, 0, link.Start, link.End);
                    continue;
                }
                AddLink(cuts, 0, link.Start, link.Start + 1);
                AddLink(cuts, 0, line.Offset + labelEnd, link.End);
                string label = text.Substring(link.Start - line.Offset + 1, line.Offset + labelEnd - link.Start - 1);
                foreach (InlineRun run in InlineRuns(document, label)) {
                    if (run.Code) continue;
                    AddLink(cuts, link.Start + 1, run.OpenStart, run.OpenEnd);
                    AddLink(cuts, link.Start + 1, run.CloseStart, run.CloseEnd);
                }
                foreach (LinkSpan inner in LineLinks(document, label, link.Start + 1)) cuts.Add(inner);
            }
            foreach (InlineRun run in LineInlineRuns(document, line, text)) {
                if (run.Code) continue;
                AddLink(cuts, line.Offset, run.OpenStart, run.OpenEnd);
                AddLink(cuts, line.Offset, run.CloseStart, run.CloseEnd);
            }
        }
        cuts.RemoveAll(cut => cut.End <= start || cut.Start >= end);
        if (cuts.Count == 0) return null;
        cuts.Sort((x, y) => x.Start.CompareTo(y.Start));
        List<InlinePlan> plans = new List<InlinePlan>();
        int from = start;
        foreach (LinkSpan cut in cuts) {
            if (cut.Start > from) plans.AddRange(BuildInlinePlans(document, from, Math.Min(cut.Start, end) - from, "`"));
            if (cut.End > from) from = cut.End;
        }
        if (from < end) plans.AddRange(BuildInlinePlans(document, from, end - from, "`"));
        return plans;
    }

    static bool PieceBounds(TextDocument document, DocumentLine line, int offset, out int start, out int end) {
        string text = LineText(document, line);
        LinePrefix prefix = ParsePrefix(text);
        if (LineRole(document, line) == 1) {
            int relative = offset - line.Offset;
            foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
                if (relative >= cell.Start && relative <= cell.End) {
                    start = line.Offset + cell.Start;
                    end = line.Offset + cell.End;
                    return true;
                }
            }
        }
        start = line.Offset + prefix.BodyStart;
        end = line.Offset + line.Length;
        return false;
    }

    sealed class EmphasisPart {
        internal int Start;
        internal int End;
        internal int LineOffset;
        internal string Text;
        internal List<InlineRun> Runs;
        internal List<InlineRun> AllRuns;
    }

    static CommandResult ToggleEmphasisSelection(TextDocument document, int selectionStart, int selectionLength, string marker, out bool handled) {
        handled = false;
        if (marker == "`" || selectionLength <= 0) return null;
        List<LineSegment> segments = InlineSegments(document, selectionStart, selectionLength);
        if (segments.Count == 0) return null;
        List<EmphasisPart> parts = new List<EmphasisPart>();
        bool touches = false, mixed = false, partial = false, adjacent = false, hasHtmlAlias = false, allCovered = true;
        for (int i = 0; i < segments.Count; i++) {
            EmphasisPart part = new EmphasisPart();
            part.Start = segments[i].Start;
            part.End = segments[i].End;
            DocumentLine line = document.GetLineByOffset(part.Start);
            part.LineOffset = line.Offset;
            part.Text = LineText(document, line);
            int pieceStart, pieceEnd;
            PieceBounds(document, line, part.Start, out pieceStart, out pieceEnd);
            List<InlineRun> lineRuns = LineInlineRuns(document, line, part.Text, marker == "**" || marker == "*");
            if (marker != "`") WidenToCodeRun(lineRuns, line.Offset, ref part.Start, ref part.End);
            if (part.Start < pieceStart) part.Start = pieceStart;
            if (part.End > pieceEnd) part.End = pieceEnd;
            part.Runs = new List<InlineRun>();
            part.AllRuns = lineRuns;
            int covered = 0, coveredUntil = part.Start;
            foreach (InlineRun run in lineRuns) {
                if (run.Code || !IsStyleRun(part.Text, run, marker)) continue;
                int open = line.Offset + run.OpenStart;
                int close = line.Offset + run.CloseEnd;
                bool overlaps = close > part.Start && open < part.End;
                bool joins = close == part.Start || open == part.End;
                if (!overlaps && !joins) continue;
                if (open < pieceStart || close > pieceEnd) { handled = true; return null; }
                part.Runs.Add(run);
                if (run.HtmlAlias != null) hasHtmlAlias = true;
                if (joins) adjacent = true;
                if (!overlaps) continue;
                int a = Math.Max(part.Start, open);
                int b = Math.Min(part.End, close);
                if (b > a) {
                    covered += Math.Max(0, b - Math.Max(a, coveredUntil));
                    coveredUntil = Math.Max(coveredUntil, b);
                }
                int contentStart = line.Offset + run.OpenEnd;
                int contentEnd = line.Offset + run.CloseStart;
                int u0 = Math.Max(part.Start, contentStart);
                int u1 = Math.Min(part.End, contentEnd);
                if (u1 > u0 && (u0 > contentStart || u1 < contentEnd)) partial = true;
            }
            parts.Add(part);
            if (part.Runs.Count == 0) { allCovered = false; continue; }
            touches = true;
            int total = part.End - part.Start;
            if (covered < total) allCovered = false;
            if (covered > 0 && covered < total) mixed = true;
        }
        if (!touches) return null;
        if (!mixed && !partial && !adjacent && !hasHtmlAlias) return null;
        handled = true;
        CommandResult result = new CommandResult();
        for (int i = 0; i < parts.Count; i++) {
            bool ok = allCovered
                ? RemoveEmphasisPart(parts[i], result)
                : ApplyEmphasisPart(document, parts[i], marker, result);
            if (!ok) return null;
        }
        if (result.Edits.Count == 0) return null;
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        return result;
    }

    static bool IsStyleRun(string text, InlineRun run, string marker) {
        if (run.HtmlAlias != null) return run.HtmlAlias == marker;
        int length = run.OpenEnd - run.OpenStart;
        if (length != marker.Length) return false;
        return MatchesEmphasisMarker(text.Substring(run.OpenStart, length), marker);
    }

    static string RunMarker(EmphasisPart part, InlineRun run) {
        return part.Text.Substring(run.OpenStart, run.OpenEnd - run.OpenStart);
    }

    static string ResolvedEmphasisMarker(EmphasisPart part, string marker, int open, int openLength, int close, int closeLength) {
        if ((marker == "_" || marker == "__") &&
            (MarkdownInlineSpans.UnderscoreIntraword(part.Text, open - part.LineOffset, openLength, true) ||
             MarkdownInlineSpans.UnderscoreIntraword(part.Text, close - part.LineOffset, closeLength, false)))
            return MarkdownInlineSpans.CanonicalEmphasisMarker(marker);
        return marker;
    }

    static bool RemoveEmphasisPart(EmphasisPart part, CommandResult result) {
        List<InlineRun> all = part.AllRuns ?? InlineRuns(part.Text);
        var htmlOpen = new Dictionary<int, InlineHtml.Tag>();
        var htmlClose = new Dictionary<int, InlineHtml.Tag>();
        if (part.Text.IndexOf('<') >= 0) foreach (InlineHtml.Tag tag in InlineHtml.Parse(part.Text).Values) {
            if (tag.Name != "span" && tag.Name != "font") continue;
            htmlOpen[tag.End] = tag;
            htmlClose[tag.CloseStart] = tag;
        }
        for (int r = 0; r < part.Runs.Count; r++) {
            InlineRun run = part.Runs[r];
            int openStart = part.LineOffset + run.OpenStart;
            int openEnd = part.LineOffset + run.OpenEnd;
            int closeStart = part.LineOffset + run.CloseStart;
            int closeEnd = part.LineOffset + run.CloseEnd;
            int u0 = Math.Max(part.Start, openEnd);
            int u1 = Math.Min(part.End, closeStart);
            if (u0 >= u1) continue;
            string marker = RunMarker(part, run);
            if (u0 <= openEnd) {
                result.Add(openStart, openEnd - openStart, string.Empty);
            } else {
                int p = SplitLeft(part, all, htmlOpen, u0, openEnd);
                if (p <= openEnd) result.Add(openStart, openEnd - openStart, string.Empty);
                else {
                    string kept = ResolvedEmphasisMarker(part, marker, openStart, openEnd - openStart, p, 0);
                    if (kept != marker) result.Add(openStart, openEnd - openStart, kept);
                    result.Add(p, 0, kept == marker ? part.Text.Substring(run.CloseStart, run.CloseEnd - run.CloseStart) : kept);
                }
            }
            if (u1 >= closeStart) {
                result.Add(closeStart, closeEnd - closeStart, string.Empty);
            } else {
                int q = SplitRight(part, all, htmlClose, u1, closeStart);
                if (q >= closeStart) result.Add(closeStart, closeEnd - closeStart, string.Empty);
                else {
                    string kept = ResolvedEmphasisMarker(part, marker, q, 0, closeStart, closeEnd - closeStart);
                    if (kept != marker) result.Add(closeStart, closeEnd - closeStart, kept);
                    result.Add(q, 0, kept);
                }
            }
        }
        return true;
    }

    static int SplitLeft(EmphasisPart part, List<InlineRun> runs, Dictionary<int, InlineHtml.Tag> tags, int at, int limit) {
        string text = part.Text;
        int p = at - part.LineOffset, floor = limit - part.LineOffset;
        bool moved = true;
        while (moved) {
            moved = false;
            while (p > floor && char.IsWhiteSpace(text[p - 1])) p--;
            InlineHtml.Tag tag;
            if (tags.TryGetValue(p, out tag) && tag.Start >= floor) { p = tag.Start; moved = true; continue; }
            foreach (InlineRun other in runs) {
                if (!other.Code && other.OpenEnd == p && other.OpenStart >= floor) { p = other.OpenStart; moved = true; break; }
            }
        }
        return part.LineOffset + p;
    }

    static int SplitRight(EmphasisPart part, List<InlineRun> runs, Dictionary<int, InlineHtml.Tag> tags, int at, int limit) {
        string text = part.Text;
        int q = at - part.LineOffset, ceiling = limit - part.LineOffset;
        bool moved = true;
        while (moved) {
            moved = false;
            while (q < ceiling && char.IsWhiteSpace(text[q])) q++;
            InlineHtml.Tag tag;
            if (tags.TryGetValue(q, out tag) && tag.CloseEnd <= ceiling) { q = tag.CloseEnd; moved = true; continue; }
            foreach (InlineRun other in runs) {
                if (!other.Code && other.CloseStart == q && other.CloseEnd <= ceiling) { q = other.CloseEnd; moved = true; break; }
            }
        }
        return part.LineOffset + q;
    }

    sealed class EmphasisGroup {
        internal int Open, OpenLength, Close, CloseLength;
        internal int OpenEdit = -1, CloseEdit = -1;
        internal string Marker;
    }

    static bool ApplyEmphasisPart(TextDocument document, EmphasisPart part, string marker, CommandResult result) {
        var groups = new EmphasisGroup[part.Runs.Count];
        for (int i = 0; i < groups.Length; i++) {
            InlineRun run = part.Runs[i];
            groups[i] = new EmphasisGroup { Open=part.LineOffset + run.OpenStart, OpenLength=run.OpenEnd - run.OpenStart,
                Close=part.LineOffset + run.CloseStart, CloseLength=run.CloseEnd - run.CloseStart, Marker=RunMarker(part, run) };
        }
        int cursor = part.Start;
        for (int r = 0; r <= part.Runs.Count; r++) {
            int leftIndex = r - 1;
            int rightIndex = r < part.Runs.Count ? r : -1;
            int gapEnd = rightIndex < 0 ? part.End
                : Math.Min(part.LineOffset + part.Runs[rightIndex].OpenStart, part.End);
            if (gapEnd > cursor
                && !ApplyEmphasisGap(document, part, cursor, gapEnd, leftIndex, rightIndex, marker, result, groups)) return false;
            if (rightIndex >= 0) {
                int close = part.LineOffset + part.Runs[rightIndex].CloseEnd;
                if (close > cursor) cursor = close;
            }
        }
        var resolved = new HashSet<EmphasisGroup>();
        foreach (EmphasisGroup group in groups) {
            if (!resolved.Add(group) || group.OpenEdit < 0 && group.CloseEdit < 0) continue;
            string kept = ResolvedEmphasisMarker(part, group.Marker, group.Open, group.OpenLength, group.Close, group.CloseLength);
            if (kept == group.Marker) continue;
            if (group.OpenEdit < 0) result.Add(group.Open, group.OpenLength, kept);
            else {
                SourceEdit edit = result.Edits[group.OpenEdit];
                result.Edits[group.OpenEdit] = new SourceEdit(edit.Offset, edit.Length, kept);
            }
            if (group.CloseEdit < 0) result.Add(group.Close, group.CloseLength, kept);
            else {
                SourceEdit edit = result.Edits[group.CloseEdit];
                result.Edits[group.CloseEdit] = new SourceEdit(edit.Offset, edit.Length, kept);
            }
        }
        return true;
    }

    static bool ApplyEmphasisGap(TextDocument document, EmphasisPart part, int gapStart, int gapEnd, int leftIndex, int rightIndex, string marker, CommandResult result, EmphasisGroup[] groups) {
        bool leftTouches = leftIndex >= 0 && part.LineOffset + part.Runs[leftIndex].CloseEnd == gapStart;
        bool rightTouches = rightIndex >= 0 && part.LineOffset + part.Runs[rightIndex].OpenStart == gapEnd;
        if (leftTouches && rightTouches) {
            InlineRun mergeLeft = part.Runs[leftIndex];
            InlineRun mergeRight = part.Runs[rightIndex];
            if (string.CompareOrdinal(RunMarker(part, mergeLeft), RunMarker(part, mergeRight)) == 0) {
                result.Add(part.LineOffset + mergeLeft.CloseStart, mergeLeft.CloseEnd - mergeLeft.CloseStart, string.Empty);
                result.Add(part.LineOffset + mergeRight.OpenStart, mergeRight.OpenEnd - mergeRight.OpenStart, string.Empty);
                EmphasisGroup leftGroup = groups[leftIndex], rightGroup = groups[rightIndex];
                leftGroup.Close = rightGroup.Close;
                leftGroup.CloseLength = rightGroup.CloseLength;
                leftGroup.CloseEdit = rightGroup.CloseEdit;
                for (int i = 0; i < groups.Length; i++) if (groups[i] == rightGroup) groups[i] = leftGroup;
                return true;
            }
        }
        int a = gapStart;
        int b = gapEnd;
        while (a < b && char.IsWhiteSpace(part.Text[a - part.LineOffset])) a++;
        while (b > a && char.IsWhiteSpace(part.Text[b - part.LineOffset - 1])) b--;
        if (a >= b) return true;
        if (leftTouches) {
            InlineRun left = part.Runs[leftIndex];
            string insert = part.Text.Substring(left.CloseStart, left.CloseEnd - left.CloseStart);
            if (!CanWriteEmphasisMarkers(document, insert, b)) return false;
            result.Add(part.LineOffset + left.CloseStart, left.CloseEnd - left.CloseStart, string.Empty);
            groups[leftIndex].Close = b;
            groups[leftIndex].CloseLength = 0;
            groups[leftIndex].CloseEdit = result.Edits.Count;
            result.Add(b, 0, insert);
            return true;
        }
        if (rightTouches) {
            InlineRun right = part.Runs[rightIndex];
            string insert = RunMarker(part, right);
            if (!CanWriteEmphasisMarkers(document, insert, a)) return false;
            groups[rightIndex].Open = a;
            groups[rightIndex].OpenLength = 0;
            groups[rightIndex].OpenEdit = result.Edits.Count;
            result.Add(a, 0, insert);
            result.Add(part.LineOffset + right.OpenStart, right.OpenEnd - right.OpenStart, string.Empty);
            return true;
        }
        if (!CanWriteEmphasisMarkers(document, marker, a) || !CanWriteEmphasisMarkers(document, marker, b)) return false;
        result.Add(a, 0, marker);
        result.Add(b, 0, marker);
        return true;
    }

    static bool CanWriteEmphasisMarkers(TextDocument document, string insert, int at) {
        if (insert[0] != '~') return true;
        return !EditCreatesFence(document, at, at, insert, string.Empty);
    }

    static bool CaretInsideInlineCode(TextDocument document, int caret) {
        DocumentLine line = document.GetLineByOffset(caret);
        string text = LineText(document, line);
        int relative = caret - line.Offset;
        foreach (InlineRun run in LineInlineRuns(document, line, text)) {
            if (!run.Code) continue;
            if (relative > run.OpenStart && relative < run.CloseEnd) return true;
        }
        return false;
    }

    static bool SelectionTouchesInlineCode(TextDocument document, int start, int length) {
        int end = start + length;
        List<DocumentLine> lines = TouchedLines(document, start, length);
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            foreach (InlineRun run in LineInlineRuns(document, line, text)) {
                if (!run.Code) continue;
                int open = line.Offset + run.OpenStart;
                int close = line.Offset + run.CloseEnd;
                bool touches;
                if (length == 0) touches = start > open && start < close;
                else touches = start < close && end > open && !(start <= open && end >= close);
                if (touches) return true;
            }
        }
        return false;
    }

    static int InlineBodyStart(DocumentLine line, string text) {
        return line.Offset + ParsePrefix(text).BodyStart;
    }

    static bool CaretInEditableText(TextDocument document, ref int caret) {
        DocumentLine line = document.GetLineByOffset(caret);
        int role = LineRole(document, line);
        if (role == 0) { caret = Math.Max(caret, InlineBodyStart(line, LineText(document, line))); return true; }
        if (role == 2) return false;
        int relative = caret - line.Offset;
        string text = LineText(document, line);
        foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
            if (relative >= cell.Start && relative <= cell.End) return true;
            if (relative > cell.End && IsBlankRun(text, cell.End, relative)) {
                int pipe = relative;
                while (pipe < text.Length && (text[pipe] == ' ' || text[pipe] == '\t')) pipe++;
                if (pipe >= text.Length || text[pipe] == '|') return true;
            }
            if (cell.Start == cell.End && relative < cell.Start) {
                int a = cell.Start;
                while (a > 0 && (text[a - 1] == ' ' || text[a - 1] == '\t')) a--;
                if (a > 0 && text[a - 1] == '|' && relative >= a) return true;
            }
        }
        return false;
    }
    static bool IsBlankRun(string text, int from, int to) {
        for (int i = from; i < to && i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return false;
        return true;
    }
    #endregion

    static int MapPosition(SourceEdit[] edits, int position, bool includeInsertionAtPosition) {
        int delta = 0;
        for (int i = 0; i < edits.Length; i++) {
            SourceEdit edit = edits[i];
            if (edit.Offset + edit.Length <= position) {
                if (edit.Length > 0 || includeInsertionAtPosition || edit.Offset + edit.Length < position) {
                    delta += edit.Text.Length - edit.Length;
                }
            } else if (edit.Offset >= position) {
                break;
            } else {
                return edit.Offset + delta;
            }
        }
        return position + delta;
    }

    internal static void FinishSelection(CommandResult result, int originalStart, int originalEnd) {
        SourceEdit[] ordered = result.Edits.OrderBy(edit => edit.Offset).ToArray();
        bool caret = originalStart == originalEnd;
        int start = MapPosition(ordered, originalStart, true);
        int end = MapPosition(ordered, originalEnd, caret);
        if (end < start) end = start;
        result.SelectionStart = start;
        result.SelectionLength = end - start;
        result.SortEdits();
    }
    #endregion

    #region SetHeading
    static List<DocumentLine> ResolveBlockTargets(TextDocument document, List<DocumentLine> lines, bool skipRules) {
        List<DocumentLine> targets = new List<DocumentLine>();
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            if (IsSetextUnderlineLine(document, line)) {
                DocumentLine above = line.PreviousLine;
                if (above == null || IsInsideCode(document, above)) continue;
                line = above;
            } else if (skipRules && IsDrawnRuleLine(document, line)) {
                continue;
            }
            if (targets.Count > 0 && targets[targets.Count - 1].Offset == line.Offset) continue;
            targets.Add(line);
        }
        return targets;
    }

    struct GuardIndexedEdit {
        internal SourceEdit Edit;
        internal int ResultIndex;
    }

    sealed class PlannedGuardRow {
        internal DocumentLine Line;
        internal int[] CharOrig;
        internal bool WasSetext;
        internal string PrevDelimiter;
        internal int StartEditResultIdx;
        internal int StartEditTextPos;
        internal int PrevNewlineEditResultIdx;
        internal int PrevNewlineEditTextPos;
    }

    sealed class GuardRowProjector {
        readonly TextDocument document;
        readonly int startLineNum;
        readonly bool[] oldSetextByIndex;
        internal readonly List<PlannedGuardRow> Rows = new List<PlannedGuardRow>();
        internal readonly List<string> Texts = new List<string>();
        readonly StringBuilder sb = new StringBuilder();
        readonly List<int> charOrig = new List<int>();
        bool pendingCr;
        string prevDelim;
        int rowStreamPos;
        int firstSurvivingOffset = -1;
        int rowStartEditIdx = -1;
        int rowStartEditPos = -1;
        int prevNlEditIdx = -1;
        int prevNlEditPos = -1;

        internal GuardRowProjector(TextDocument document, int startLineNum, bool[] oldSetextByIndex, int initialStreamPos) {
            this.document = document;
            this.startLineNum = startLineNum;
            this.oldSetextByIndex = oldSetextByIndex;
            this.rowStreamPos = initialStreamPos;
        }

        internal void AppendChar(char ch, int origOffset, int editResultIdx, int editTextPos, int nextStreamPos) {
            if (pendingCr) {
                pendingCr = false;
                if (ch == '\n') {
                    prevDelim = "\r\n";
                    if (editResultIdx >= 0) {
                        prevNlEditIdx = editResultIdx;
                        prevNlEditPos = editTextPos + 1;
                    } else {
                        prevNlEditIdx = -1;
                        prevNlEditPos = -1;
                    }
                    rowStreamPos = nextStreamPos;
                    return;
                }
            }
            if (ch == '\r' || ch == '\n') {
                FlushRow();
                rowStreamPos = nextStreamPos;
                prevDelim = ch == '\r' ? "\r" : "\n";
                prevNlEditIdx = editResultIdx;
                prevNlEditPos = editResultIdx >= 0 ? editTextPos + 1 : -1;
                if (ch == '\r') pendingCr = true;
                return;
            }
            if (sb.Length == 0 && editResultIdx >= 0) {
                rowStartEditIdx = editResultIdx;
                rowStartEditPos = editTextPos;
            }
            sb.Append(ch);
            charOrig.Add(origOffset);
            if (origOffset >= 0 && firstSurvivingOffset < 0) firstSurvivingOffset = origOffset;
        }

        internal void FlushRow() {
            int anchorOffset = firstSurvivingOffset >= 0 ? firstSurvivingOffset : rowStreamPos;
            if (anchorOffset < 0) anchorOffset = 0;
            if (anchorOffset > document.TextLength) anchorOffset = document.TextLength;
            DocumentLine anchorLine = document.GetLineByOffset(anchorOffset);
            int idx = anchorLine.LineNumber - startLineNum;
            bool wasSetext = firstSurvivingOffset >= 0 && idx >= 0 && idx < oldSetextByIndex.Length && oldSetextByIndex[idx];
            Rows.Add(new PlannedGuardRow {
                Line = anchorLine,
                CharOrig = charOrig.ToArray(),
                WasSetext = wasSetext,
                PrevDelimiter = prevDelim,
                StartEditResultIdx = rowStartEditIdx,
                StartEditTextPos = rowStartEditPos,
                PrevNewlineEditResultIdx = prevNlEditIdx,
                PrevNewlineEditTextPos = prevNlEditPos
            });
            Texts.Add(sb.ToString());
            sb.Length = 0;
            charOrig.Clear();
            prevDelim = null;
            firstSurvivingOffset = -1;
            rowStartEditIdx = -1;
            rowStartEditPos = -1;
            prevNlEditIdx = -1;
            prevNlEditPos = -1;
        }
    }

    static bool IsOffsetStrictlyInsideEdit(List<GuardIndexedEdit> sorted, int[] sortedPrefixMaxEnd, int offset) {
        int lo = 0, hi = sorted.Count - 1, pos = -1;
        while (lo <= hi) {
            int mid = lo + ((hi - lo) >> 1);
            if (sorted[mid].Edit.Offset < offset) {
                pos = mid;
                lo = mid + 1;
            } else {
                hi = mid - 1;
            }
        }
        return pos >= 0 && sortedPrefixMaxEnd[pos] > offset;
    }

    static void SpliceGuardBlankInEdit(CommandResult result, ref Dictionary<int, int> editTextShift, int resultIdx, int origTextPos, string nl) {
        if (editTextShift == null) editTextShift = new Dictionary<int, int>();
        int shift;
        editTextShift.TryGetValue(resultIdx, out shift);
        int pos = origTextPos + shift;
        SourceEdit prev = result.Edits[resultIdx];
        result.Edits[resultIdx] = new SourceEdit(prev.Offset, prev.Length, prev.Text.Insert(pos, nl));
        editTextShift[resultIdx] = shift + nl.Length;
    }

    static string GuardBlankNewline(TextDocument document, DocumentLine prevSurviving, DocumentLine target) {
        if (prevSurviving != null && prevSurviving.DelimiterLength > 0)
            return document.GetText(prevSurviving.EndOffset, prevSurviving.DelimiterLength);
        return NewlineConverter.ForLine(document, target, NewlineConverter.DefaultNewline);
    }

    static void InsertGuardBlank(CommandResult result, Dictionary<int, int> offsetToEdit, ref Dictionary<int, int> editTextShift, int lineStart, string nl, bool adjustCaret) {
        int existing;
        if (offsetToEdit.TryGetValue(lineStart, out existing)) {
            SourceEdit prev = result.Edits[existing];
            result.Edits[existing] = new SourceEdit(prev.Offset, prev.Length, nl + prev.Text);
            if (editTextShift == null) editTextShift = new Dictionary<int, int>();
            int shift;
            editTextShift.TryGetValue(existing, out shift);
            editTextShift[existing] = shift + nl.Length;
        } else {
            offsetToEdit[lineStart] = result.Edits.Count;
            result.Add(lineStart, 0, nl);
        }
        if (adjustCaret && result.SelectionStart >= lineStart) result.SelectionStart += nl.Length;
    }

    static string EscapeAtxClosing(CommandResult result, DocumentLine line, string text, int attachAt) {
        int contentStart = attachAt;
        while (contentStart < text.Length && (text[contentStart] == ' ' || text[contentStart] == '\t')) contentStart++;
        int hashPos = MarkdownLivePreview.AtxClosingHashStart(text, contentStart);
        if (hashPos < 0) return string.Empty;
        if (hashPos == attachAt) return "\\";
        result.Add(line.Offset + hashPos, 0, "\\");
        return string.Empty;
    }

    internal static void GuardSetextAfterEdits(TextDocument document, CommandResult result, bool adjustCaret = false) {
        if (document == null || result == null || result.Edits.Count == 0) return;
        List<GuardIndexedEdit> sorted = new List<GuardIndexedEdit>(result.Edits.Count);
        for (int i = 0; i < result.Edits.Count; i++) {
            sorted.Add(new GuardIndexedEdit { Edit = result.Edits[i], ResultIndex = i });
        }
        sorted.Sort(delegate(GuardIndexedEdit a, GuardIndexedEdit b) {
            return a.Edit.Offset != b.Edit.Offset ? a.Edit.Offset.CompareTo(b.Edit.Offset) : a.Edit.Length.CompareTo(b.Edit.Length);
        });
        int minOffset = sorted[0].Edit.Offset;
        int maxEnd = 0;
        int[] sortedPrefixMaxEnd = new int[sorted.Count];
        for (int i = 0; i < sorted.Count; i++) {
            int end = sorted[i].Edit.Offset + sorted[i].Edit.Length;
            if (end > maxEnd) maxEnd = end;
            sortedPrefixMaxEnd[i] = maxEnd;
        }
        int origFront = MarkdownLivePreview.GuardFrontMatterEnd(document);
        DocumentLine firstLine = document.GetLineByOffset(Math.Max(0, Math.Min(minOffset, document.TextLength)));
        DocumentLine startLine = (origFront > 0 && firstLine.LineNumber <= origFront)
            ? document.GetLineByNumber(1)
            : (firstLine.PreviousLine ?? firstLine);
        DocumentLine lastLine = document.GetLineByOffset(Math.Max(0, Math.Min(maxEnd, document.TextLength)));
        while (lastLine.NextLine != null && lastLine.Offset < maxEnd) lastLine = lastLine.NextLine;

        int scanLimit = adjustCaret ? MarkdownLivePreview.KeystrokeBlockScanLimit : MarkdownLivePreview.CommandBlockScanLimit;
        MarkdownLivePreview.LineBlockInfo startInfo = MarkdownLivePreview.BlockAt(document, startLine, false, scanLimit);
        if (!startInfo.StateKnown) return;

        Dictionary<int, int> offsetToEdit = new Dictionary<int, int>(result.Edits.Count);
        for (int i = 0; i < result.Edits.Count; i++) {
            int off = result.Edits[i].Offset;
            int prevIdx;
            if (!offsetToEdit.TryGetValue(off, out prevIdx) || (result.Edits[i].Length == 0 && result.Edits[prevIdx].Length != 0))
                offsetToEdit[off] = i;
        }
        Dictionary<int, int> editTextShift = null;

        MarkdownLivePreview.BlockState oldState = startInfo.Before;
        bool[] oldSetextByIndex = new bool[lastLine.LineNumber - startLine.LineNumber + 1];
        for (DocumentLine cur = startLine; cur != null; cur = cur == lastLine ? null : cur.NextLine) {
            bool oldIsSetext;
            oldState = MarkdownLivePreview.StepGuardDocumentRow(document, cur, origFront, oldState, out oldIsSetext);
            oldSetextByIndex[cur.LineNumber - startLine.LineNumber] = oldIsSetext;
        }

        GuardRowProjector projector = new GuardRowProjector(document, startLine.LineNumber, oldSetextByIndex, startLine.Offset);
        int rangeEnd = lastLine.EndOffset;
        int pos = startLine.Offset;
        for (int i = 0; i < sorted.Count; i++) {
            GuardIndexedEdit item = sorted[i];
            SourceEdit e = item.Edit;
            int eStart = e.Offset;
            int eEnd = eStart + e.Length;
            int gapEnd = eStart < rangeEnd ? eStart : rangeEnd;
            if (gapEnd > pos) {
                string seg = document.GetText(pos, gapEnd - pos);
                for (int k = 0; k < seg.Length; k++)
                    projector.AppendChar(seg[k], pos + k, -1, -1, pos + k + 1);
            }
            if (eStart >= startLine.Offset && eStart <= rangeEnd && e.Text.Length > 0) {
                for (int k = 0; k < e.Text.Length; k++)
                    projector.AppendChar(e.Text[k], -1, item.ResultIndex, k, eStart);
            }
            if (eEnd > pos) pos = eEnd;
        }
        if (rangeEnd > pos) {
            string tail = document.GetText(pos, rangeEnd - pos);
            for (int k = 0; k < tail.Length; k++)
                projector.AppendChar(tail[k], pos + k, -1, -1, pos + k + 1);
        }
        projector.FlushRow();
        List<PlannedGuardRow> pRows = projector.Rows;
        List<string> pTexts = projector.Texts;

        DocumentLine plannedLast = lastLine;
        List<string> finalized = new List<string>(pTexts.Count + 4);
        int newFront = MarkdownLivePreview.GuardPlannedFrontMatterEnd(document, startLine, plannedLast, finalized, pTexts, 0, origFront);
        MarkdownLivePreview.BlockState newState = startInfo.Before;
        int newLineNum = startLine.LineNumber;
        for (int r = 0; r < pRows.Count; r++) {
            bool isSetext;
            MarkdownLivePreview.BlockState nextState = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, r, newLineNum, newFront, newState, out isSetext);
            if (isSetext && !pRows[r].WasSetext) {
                string stars = MarkdownLivePreview.NeutralizeDashRule(pTexts[r]);
                bool neutralized = false;
                if (stars != null) {
                    int firstDash = pTexts[r].IndexOf('-');
                    int lastDash = pTexts[r].LastIndexOf('-');
                    int[] origMap = pRows[r].CharOrig;
                    bool contiguous = firstDash >= 0 && lastDash >= firstDash && origMap[firstDash] >= 0;
                    for (int d = firstDash + 1; contiguous && d <= lastDash; d++) {
                        if (origMap[d] != origMap[d - 1] + 1) contiguous = false;
                    }
                    if (contiguous) {
                        result.Add(origMap[firstDash], lastDash - firstDash + 1, stars.Substring(firstDash, lastDash - firstDash + 1));
                        pTexts[r] = stars;
                        if (startLine.LineNumber <= 200 && newLineNum <= 200)
                            newFront = MarkdownLivePreview.GuardPlannedFrontMatterEnd(document, startLine, plannedLast, finalized, pTexts, r, origFront);
                        nextState = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, r, newLineNum, newFront, newState, out isSetext);
                        neutralized = true;
                    }
                }
                if (!neutralized) {
                    PlannedGuardRow row = pRows[r];
                    DocumentLine curLine = row.Line;
                    DocumentLine prevSurviving = r > 0 ? pRows[r - 1].Line : curLine.PreviousLine;
                    string nl = !string.IsNullOrEmpty(row.PrevDelimiter)
                        ? row.PrevDelimiter
                        : GuardBlankNewline(document, prevSurviving, curLine);
                    if (row.PrevNewlineEditResultIdx >= 0) {
                        SpliceGuardBlankInEdit(result, ref editTextShift, row.PrevNewlineEditResultIdx, row.PrevNewlineEditTextPos, nl);
                    } else if (row.StartEditResultIdx >= 0 && result.Edits[row.StartEditResultIdx].Offset < curLine.Offset) {
                        SpliceGuardBlankInEdit(result, ref editTextShift, row.StartEditResultIdx, row.StartEditTextPos, nl);
                    } else if (!IsOffsetStrictlyInsideEdit(sorted, sortedPrefixMaxEnd, curLine.Offset)) {
                        InsertGuardBlank(result, offsetToEdit, ref editTextShift, curLine.Offset, nl, adjustCaret);
                    } else if (row.StartEditResultIdx >= 0) {
                        SpliceGuardBlankInEdit(result, ref editTextShift, row.StartEditResultIdx, row.StartEditTextPos, nl);
                    } else if (row.CharOrig.Length > 0 && row.CharOrig[0] >= 0) {
                        InsertGuardBlank(result, offsetToEdit, ref editTextShift, row.CharOrig[0], nl, adjustCaret);
                    }
                    finalized.Add(string.Empty);
                    if (startLine.LineNumber <= 200 && newLineNum <= 200)
                        newFront = MarkdownLivePreview.GuardPlannedFrontMatterEnd(document, startLine, plannedLast, finalized, pTexts, r, origFront);
                    bool unused;
                    MarkdownLivePreview.BlockState afterBlank = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, r, newLineNum, newFront, newState, out unused);
                    newLineNum++;
                    nextState = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, r, newLineNum, newFront, afterBlank, out isSetext);
                }
            }
            finalized.Add(pTexts[r]);
            newState = nextState;
            newLineNum++;
        }

        DocumentLine prevTrail = lastLine;
        DocumentLine origLine = lastLine.NextLine;
        int trailingSteps = 0;
        int donePending = pTexts.Count;
        while (origLine != null && trailingSteps < scanLimit) {
            bool frontConverged = origFront == newFront || (origLine.LineNumber > origFront && newLineNum > newFront);
            if (trailingSteps > 0 && frontConverged && MarkdownLivePreview.SameGuardState(oldState, newState)) break;
            bool oldIsSetext;
            MarkdownLivePreview.BlockState nextOld = MarkdownLivePreview.StepGuardDocumentRow(document, origLine, origFront, oldState, out oldIsSetext);
            bool newIsSetext;
            MarkdownLivePreview.BlockState nextNew = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, donePending, newLineNum, newFront, newState, out newIsSetext);
            if (newIsSetext && !oldIsSetext) {
                for (DocumentLine fill = plannedLast.NextLine; fill != null && fill != origLine; fill = fill.NextLine)
                    finalized.Add(LineText(document, fill));
                string origText = LineText(document, origLine);
                string stars = MarkdownLivePreview.NeutralizeDashRule(origText);
                if (stars != null) {
                    int firstDash = origText.IndexOf('-');
                    int lastDash = origText.LastIndexOf('-');
                    result.Add(origLine.Offset + firstDash, lastDash - firstDash + 1, stars.Substring(firstDash, lastDash - firstDash + 1));
                    finalized.Add(stars);
                    plannedLast = origLine;
                    if (startLine.LineNumber <= 200 && newLineNum <= 200)
                        newFront = MarkdownLivePreview.GuardPlannedFrontMatterEnd(document, startLine, plannedLast, finalized, pTexts, donePending, origFront);
                    nextNew = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, donePending, newLineNum, newFront, newState, out newIsSetext);
                } else {
                    string nl = GuardBlankNewline(document, prevTrail, origLine);
                    InsertGuardBlank(result, offsetToEdit, ref editTextShift, origLine.Offset, nl, adjustCaret);
                    finalized.Add(string.Empty);
                    finalized.Add(origText);
                    plannedLast = origLine;
                    if (startLine.LineNumber <= 200 && newLineNum <= 200)
                        newFront = MarkdownLivePreview.GuardPlannedFrontMatterEnd(document, startLine, plannedLast, finalized, pTexts, donePending, origFront);
                    bool unused;
                    MarkdownLivePreview.BlockState afterBlank = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, donePending, newLineNum, newFront, newState, out unused);
                    newLineNum++;
                    nextNew = MarkdownLivePreview.StepGuardPlannedRow(document, startLine, plannedLast, finalized, pTexts, donePending, newLineNum, newFront, afterBlank, out newIsSetext);
                }
            }
            oldState = nextOld;
            newState = nextNew;
            prevTrail = origLine;
            origLine = origLine.NextLine;
            newLineNum++;
            trailingSteps++;
        }
    }

    internal static CommandResult SetHeading(TextDocument document, int selectionStart, int selectionLength, int level) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (level < 0 || level > 6) return null;
        List<DocumentLine> lines = EditableLines(document, selectionStart, selectionLength);
        if (lines.Count == 0) return null;
        List<DocumentLine> targets = ResolveBlockTargets(document, lines, true);
        if (targets.Count == 0) return null;
        targets = NonBlankTargets(document, targets);
        bool allAtLevel = true;
        for (int i = 0; i < targets.Count; i++) {
            if (HeadingLevelAt(document, targets[i]) != level) allAtLevel = false;
        }
        int target = allAtLevel ? 0 : level;

        CommandResult result = new CommandResult();
        int freshStart = -1;
        for (int i = 0; i < targets.Count; i++) {
            DocumentLine line = targets[i];
            string text = LineText(document, line);
            LinePrefix prefix = ParsePrefix(text);
            DocumentLine underline = SetextUnderlineFor(document, line);
            int setext = underline == null ? 0 : MarkdownLivePreview.ReadSetextUnderlineLevel(LineText(document, underline));
            if (prefix.Heading.Html && target > 0) {
                if (prefix.HeadingLevel != target) {
                    string digit = target.ToString(CultureInfo.InvariantCulture);
                    result.Add(line.Offset + prefix.Heading.OpenStart + 2, 1, digit);
                    result.Add(line.Offset + prefix.Heading.CloseStart + 3, 1, digit);
                }
                continue;
            }
            bool removeList = prefix.HasList;
            bool deepRoom = prefix.QuoteEnd == prefix.IndentEnd && prefix.IndentEnd > 3;
            bool deepLine = deepRoom && !prefix.HasList;
            bool removeHeading = prefix.HeadingLevel > 0 && (deepLine || target == 0 || prefix.HeadingLevel != target);
            bool addHeading = target > 0 && (deepLine || prefix.HeadingLevel != target) && target != setext;
            bool dropUnderline = underline != null && target != setext;
            bool removeClosing = removeHeading && target == 0 && prefix.Heading.CloseStart >= 0;
            if (!addHeading && (removeList || removeHeading)
                && RemovalStartsFence(removeClosing ? text.Remove(prefix.Heading.CloseStart, prefix.Heading.CloseEnd - prefix.Heading.CloseStart) : text,
                    removeList ? prefix.ListStart : -1, removeList ? prefix.ListEnd : -1,
                    removeHeading ? prefix.HeadingStart : -1, removeHeading ? prefix.HeadingEnd : -1)) continue;
            if (!removeList && !removeHeading && !addHeading && !dropUnderline) continue;

            int slot = deepRoom && addHeading ? line.Offset : line.Offset + (!removeList && removeHeading ? prefix.HeadingStart : prefix.QuoteEnd);
            int listStart = removeList && addHeading ? (deepRoom ? 0 : prefix.QuoteEnd) : prefix.ListStart;
            if (removeList) result.Add(line.Offset + listStart, prefix.ListEnd - listStart, string.Empty);
            else if (deepRoom && addHeading) result.Add(line.Offset, prefix.IndentEnd, string.Empty);
            if (removeHeading) result.Add(line.Offset + prefix.HeadingStart, prefix.HeadingEnd - prefix.HeadingStart, string.Empty);
            if (removeClosing) result.Add(line.Offset + prefix.Heading.CloseStart, prefix.Heading.CloseEnd - prefix.Heading.CloseStart, string.Empty);
            if (addHeading) {
                string heading = new string('#', target) + " ";
                string esc = prefix.HeadingLevel == 0
                    ? EscapeAtxClosing(result, line, text, removeList ? prefix.ListEnd : (deepRoom ? prefix.IndentEnd : prefix.QuoteEnd))
                    : string.Empty;
                result.Add(slot, 0, heading + esc);
                if (i == 0 && deepRoom && prefix.HeadingLevel == 0 && selectionStart == line.Offset)
                    freshStart = slot + heading.Length;
            }
            if (dropUnderline) RemoveSetextUnderline(result, underline);
        }

        if (result.Edits.Count == 0) return null;
        GuardSetextAfterEdits(document, result);
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        if (freshStart >= 0) {
            int end = result.SelectionStart + result.SelectionLength;
            if (end < freshStart) end = freshStart;
            result.SelectionStart = freshStart;
            result.SelectionLength = end - freshStart;
        }
        return result;
    }

    static int HeadingLevelAt(TextDocument document, DocumentLine line) {
        LinePrefix prefix = ParsePrefix(LineText(document, line));
        if (prefix.HeadingLevel > 0 && (prefix.HasList || prefix.QuoteEnd > prefix.IndentEnd || prefix.IndentEnd <= 3)) return prefix.HeadingLevel;
        DocumentLine underline = SetextUnderlineFor(document, line);
        return underline == null ? 0 : MarkdownLivePreview.ReadSetextUnderlineLevel(LineText(document, underline));
    }

    static DocumentLine SetextUnderlineFor(TextDocument document, DocumentLine line) {
        DocumentLine next = line.NextLine;
        if (next == null || MarkdownLivePreview.ReadSetextUnderlineLevel(LineText(document, next)) == 0) return null;
        return IsSetextUnderlineLine(document, next) ? next : null;
    }

    static void RemoveSetextUnderline(CommandResult result, DocumentLine underline) {
        int offset = underline.Offset;
        int length = underline.TotalLength;
        if (underline.DelimiterLength == 0 && underline.PreviousLine != null) {
            offset = underline.PreviousLine.Offset + underline.PreviousLine.Length;
            length = underline.Offset + underline.Length - offset;
        }
        result.Add(offset, length, string.Empty);
    }
    #endregion

    static List<DocumentLine> NonBlankTargets(TextDocument document, List<DocumentLine> lines) {
        var nonBlank = new List<DocumentLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++) {
            string text = LineText(document, lines[i]);
            if (!string.IsNullOrWhiteSpace(text.Substring(ParsePrefix(text).QuoteEnd))) nonBlank.Add(lines[i]);
        }
        return nonBlank.Count > 0 ? nonBlank : lines;
    }

    #region ToggleList
    sealed class NumberListLevel {
        internal int OldIndent;
        internal int OldContent;
        internal int NewContent;
        internal int Count;
        internal bool WasList;
    }

    static int IndentColumns(string text, int from, int to) {
        int cols = 0;
        for (int i = from; i < to; i++) cols += text[i] == '\t' ? 4 : 1;
        return cols;
    }

    internal static CommandResult ToggleList(TextDocument document, int selectionStart, int selectionLength, ListKind kind) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (kind != ListKind.Bullet && kind != ListKind.Number && kind != ListKind.Task) return null;
        List<DocumentLine> lines = ResolveBlockTargets(document, EditableLines(document, selectionStart, selectionLength), true);
        return ToggleListCore(document, selectionStart, selectionLength, kind, lines);
    }

    static CommandResult ToggleListCore(TextDocument document, int selectionStart, int selectionLength, ListKind kind, List<DocumentLine> lines) {
        if (lines.Count == 0) return null;
        lines = NonBlankTargets(document, lines);
        bool allKind = true;
        for (int i = 0; i < lines.Count; i++) {
            LinePrefix prefix = ParsePrefix(LineText(document, lines[i]));
            if (!prefix.HasList || prefix.Kind != kind) allKind = false;
        }

        CommandResult result = new CommandResult();
        Dictionary<string, List<NumberListLevel>> stacks = new Dictionary<string, List<NumberListLevel>>();
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            LinePrefix prefix = ParsePrefix(text);
            string marker;
            int quoteEnd = prefix.QuoteEnd > prefix.IndentEnd ? prefix.QuoteEnd : 0;
            int indentShift = 0;
            if (allKind) {
                if (RemovalStartsFence(text, prefix.ListStart, prefix.ListEnd, -1, -1)) continue;
                marker = string.Empty;
            } else if (kind == ListKind.Bullet) {
                marker = "- ";
            } else if (kind == ListKind.Task) {
                if (prefix.HasList && prefix.Kind == ListKind.Task) continue;
                marker = "- [ ] ";
            } else {
                string quoteKey = text.Substring(0, quoteEnd);
                List<NumberListLevel> stack;
                if (!stacks.TryGetValue(quoteKey, out stack)) {
                    stack = new List<NumberListLevel>();
                    stacks[quoteKey] = stack;
                }
                int oldIndent = IndentColumns(text, quoteEnd, prefix.ListStart);
                while (stack.Count > 0 && stack[stack.Count - 1].OldIndent > oldIndent) stack.RemoveAt(stack.Count - 1);
                NumberListLevel current = stack.Count > 0 && stack[stack.Count - 1].OldIndent == oldIndent ? stack[stack.Count - 1] : null;
                NumberListLevel parent = current != null
                    ? (stack.Count >= 2 ? stack[stack.Count - 2] : null)
                    : (stack.Count >= 1 ? stack[stack.Count - 1] : null);
                if (prefix.HasList && parent != null && parent.WasList && oldIndent >= parent.OldContent && oldIndent < parent.NewContent)
                    indentShift = parent.NewContent - oldIndent;
                int number = current != null ? current.Count + 1 : 1;
                marker = number.ToString(CultureInfo.InvariantCulture) + ". ";
                int oldMarkerWidth = prefix.HasList ? IndentColumns(text, prefix.ListStart, prefix.ListEnd) : 0;
                int oldContent = oldIndent + oldMarkerWidth;
                int newContent = oldIndent + indentShift + marker.Length;
                if (current == null) {
                    current = new NumberListLevel();
                    stack.Add(current);
                }
                current.OldIndent = oldIndent;
                current.OldContent = oldContent;
                current.NewContent = newContent;
                current.Count = number;
                current.WasList = prefix.HasList;
            }
            DocumentLine underline = allKind ? null : SetextUnderlineFor(document, line);
            int setext = underline == null ? 0 : MarkdownLivePreview.ReadSetextUnderlineLevel(LineText(document, underline));
            string headingPrefix = setext > 0
                ? new string('#', setext) + " " + EscapeAtxClosing(result, line, text, prefix.ListStart)
                : string.Empty;
            if (indentShift > 0) {
                string newLead = text.Substring(quoteEnd, prefix.ListStart - quoteEnd) + new string(' ', indentShift);
                result.Add(line.Offset + quoteEnd, prefix.ListEnd - quoteEnd, newLead + marker + headingPrefix);
            } else {
                int offset = line.Offset + prefix.ListStart;
                if (prefix.HasList) result.Add(offset, prefix.ListEnd - prefix.ListStart, marker + headingPrefix);
                else result.Add(offset, 0, marker + headingPrefix);
            }
            if (underline != null) RemoveSetextUnderline(result, underline);
        }

        if (result.Edits.Count == 0) return null;
        GuardSetextAfterEdits(document, result);
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        return result;
    }
    #endregion

    #region ToggleTaskCheck
    internal static CommandResult ToggleTaskCheck(TextDocument document, int caretOffset) {
        if (!Validate(document, caretOffset, 0)) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        if (IsInsideCode(document, line)) return null;
        string text = LineText(document, line);
        LinePrefix prefix = ParsePrefix(text);
        if (!prefix.HasList || prefix.Kind != ListKind.Task) return null;

        int offset = line.Offset + prefix.TaskBoxStart + 1;
        string replacement = document.GetCharAt(offset) == ' ' ? "x" : " ";
        CommandResult result = new CommandResult();
        result.Add(offset, 1, replacement);
        result.SelectionStart = caretOffset;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region ToggleQuote
    internal static CommandResult ToggleQuote(TextDocument document, int selectionStart, int selectionLength) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        List<DocumentLine> lines = ResolveBlockTargets(document, EditableLines(document, selectionStart, selectionLength), false);
        if (lines.Count == 0) return null;
        bool allQuoted = true;
        foreach (DocumentLine target in NonBlankTargets(document, lines)) {
            LinePrefix prefix = ParsePrefix(LineText(document, target));
            if (prefix.QuoteEnd <= prefix.IndentEnd) allQuoted = false;
        }

        CommandResult result = new CommandResult();
        int freshStart = -1;
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            LinePrefix prefix = ParsePrefix(text);
            if (allQuoted) {
                if (prefix.QuoteEnd <= prefix.IndentEnd) continue;
                int start = line.Offset + prefix.IndentEnd;
                int end = line.Offset + prefix.FirstQuoteEnd;
                result.Add(start, end - start, string.Empty);
            } else if (MarkdownLivePreview.QuoteMarkers(text).Depth < MarkdownLivePreview.MaxQuoteMarkers) {
                DocumentLine underline = SetextUnderlineFor(document, line);
                int setext = underline == null ? 0 : MarkdownLivePreview.ReadSetextUnderlineLevel(LineText(document, underline));
                if (setext > 0) {
                    string hashes = new string('#', setext) + " ";
                    int indent = prefix.IndentEnd;
                    string esc = EscapeAtxClosing(result, line, text, indent);
                    if (indent == 0) result.Add(line.Offset, 0, "> " + hashes + esc);
                    else if (indent > 3) {
                        string combined = "> " + hashes;
                        result.Add(line.Offset, indent, combined + esc);
                        if (i == 0 && selectionStart == line.Offset) freshStart = line.Offset + combined.Length;
                    } else {
                        result.Add(line.Offset, 0, "> ");
                        result.Add(line.Offset + indent, 0, hashes + esc);
                    }
                    RemoveSetextUnderline(result, underline);
                } else {
                    result.Add(line.Offset, 0, text.Length == 0 ? ">" : "> ");
                }
            }
        }

        if (result.Edits.Count == 0) return null;
        GuardSetextAfterEdits(document, result);
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        if (freshStart >= 0) {
            int end = result.SelectionStart + result.SelectionLength;
            if (end < freshStart) end = freshStart;
            result.SelectionStart = freshStart;
            result.SelectionLength = end - freshStart;
        }
        return result;
    }
    #endregion

    #region InsertRule
    internal static bool IsDrawnRuleLine(TextDocument document, DocumentLine line, int maxScanLines = MarkdownLivePreview.CommandBlockScanLimit) {
        return MarkdownLivePreview.IsThematicBreakAt(document, line, maxScanLines);
    }

    internal static CommandResult InsertRule(TextDocument document, int caretOffset, string selectedNewline = NewlineConverter.DefaultNewline) {
        if (!Validate(document, caretOffset, 0)) return null;
        DocumentLine line = document.GetLineByOffset(caretOffset);
        if (IsInsideCode(document, line)) return null;
        string newline = NewlineConverter.ForLine(document, line, selectedNewline);
        bool terminated = line.DelimiterLength > 0;
        int offset = terminated ? line.Offset + line.TotalLength : line.Offset + line.Length;
        string leading = string.Empty;
        if (!terminated && !(line.Length == 0 && line.Offset == 0)) leading += newline;
        if (line.Length > 0) leading += newline;
        string trailing = string.Empty;
        if (offset < document.TextLength) {
            trailing = newline;
            DocumentLine next = document.GetLineByOffset(offset);
            if (next != null && next.Length > 0) trailing += newline;
        }
        CommandResult result = new CommandResult();
        result.Add(offset, 0, leading + "---" + (trailing.Length > 0 ? trailing : newline));
        result.SelectionStart = offset + leading.Length + 3 + newline.Length;
        result.SelectionLength = 0;
        return result;
    }

    internal static CommandResult ToggleRule(TextDocument document, DocumentLine line, int insertAt, bool drawnRule, string selectedNewline = NewlineConverter.DefaultNewline) {
        if (document == null || line == null || line.IsDeleted) return null;
        if (IsInsideCode(document, line)) return null;
        if (!drawnRule) return InsertRule(document, insertAt, selectedNewline);
        DocumentLine first = line, last = line;
        if (BlankOrSpaces(document, line.PreviousLine)) first = line.PreviousLine;
        else if (BlankOrSpaces(document, line.NextLine)) last = line.NextLine;
        int start = first.Offset, end = last.Offset + last.TotalLength;
        if (last.DelimiterLength == 0 && first.PreviousLine != null) start = first.PreviousLine.EndOffset;
        CommandResult result = new CommandResult();
        result.SelectionStart = start;
        result.SelectionLength = 0;
        result.Add(start, end - start, string.Empty);
        GuardSetextAfterEdits(document, result, true);
        result.SortEdits();
        return result;
    }

    static bool BlankOrSpaces(TextDocument document, DocumentLine line) {
        if (line == null) return false;
        for (int at = line.Offset; at < line.EndOffset; at++) {
            char ch = document.GetCharAt(at);
            if (ch != ' ' && ch != '\t') return false;
        }
        return true;
    }
    #endregion

    #region InsertCodeBlock
    internal static CommandResult InsertCodeBlock(TextDocument document, int selectionStart, int selectionLength, string language, string selectedNewline = NewlineConverter.DefaultNewline) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (TouchesFence(document, selectionStart, selectionLength)) return RemoveCodeBlock(document, selectionStart, selectionLength);
        if (TouchesCode(document, selectionStart, selectionLength)) return null;
        string fence = "```" + (language ?? string.Empty);

        if (selectionLength == 0) {
            DocumentLine line = document.GetLineByOffset(selectionStart);
            string newline = NewlineConverter.ForLine(document, line, selectedNewline);
            int offset;
            string leading;
            BlockStart(document, line, newline, out offset, out leading);
            string trailing = offset < document.TextLength ? newline : string.Empty;
            CommandResult caretResult = new CommandResult();
            caretResult.Add(offset, 0, leading + fence + newline + newline + "```" + trailing);
            caretResult.SelectionStart = offset + leading.Length + fence.Length + newline.Length;
            caretResult.SelectionLength = 0;
            return caretResult;
        }

        List<DocumentLine> lines = TouchedLines(document, selectionStart, selectionLength);
        DocumentLine first = lines[0];
        DocumentLine last = lines[lines.Count - 1];
        string separator = NewlineConverter.ForLine(document, first, selectedNewline);
        CommandResult result = new CommandResult();
        result.Add(first.Offset, 0, fence + separator);
        if (last.DelimiterLength > 0) {
            result.Add(last.Offset + last.TotalLength, 0, "```" + separator);
        } else {
            result.Add(document.TextLength, 0, separator + "```");
        }
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        return result;
    }

    static bool FindFencePair(TextDocument document, DocumentLine line, out DocumentLine opener, out DocumentLine closer) {
        char fenceChar;
        int fenceLength;
        return MarkdownLivePreview.TryFencePair(document, line, MarkdownLivePreview.CommandBlockScanLimit, out opener, out fenceChar, out fenceLength, out closer)
            == MarkdownLivePreview.FenceStatus.Closed;
    }

    static CommandResult RemoveCodeBlock(TextDocument document, int selectionStart, int selectionLength) {
        int selectionEnd = selectionStart + selectionLength;
        if (selectionLength > 0) {
            int trimStart = selectionStart, trimEnd = selectionEnd;
            while (trimStart < trimEnd && char.IsWhiteSpace(document.GetCharAt(trimStart))) trimStart++;
            while (trimEnd > trimStart && char.IsWhiteSpace(document.GetCharAt(trimEnd - 1))) trimEnd--;
            if (trimEnd > trimStart) { selectionStart = trimStart; selectionEnd = trimEnd; }
        }
        DocumentLine first = document.GetLineByOffset(selectionStart);
        DocumentLine opener;
        DocumentLine closer;
        if (!FindFencePair(document, first, out opener, out closer)) return null;
        if (selectionStart < opener.Offset) return null;
        int blockEnd = closer.Offset + closer.TotalLength;
        if (selectionEnd > blockEnd) return null;
        int openerEnd = opener.Offset + opener.TotalLength;
        int contentStart = openerEnd;
        int contentEnd = closer.Offset;
        if (contentStart > contentEnd) return null;
        int closeStart = closer.Offset;
        if (closer.DelimiterLength == 0 && closer.PreviousLine != null) closeStart = closer.PreviousLine.EndOffset;
        CommandResult result = new CommandResult();
        if (closeStart <= openerEnd) {
            result.Add(opener.Offset, closer.Offset + closer.TotalLength - opener.Offset, string.Empty);
        } else {
            result.Add(opener.Offset, opener.TotalLength, string.Empty);
            result.Add(closeStart, closer.Offset + closer.TotalLength - closeStart, string.Empty);
        }
        GuardSetextAfterEdits(document, result);
        FinishSelection(result, contentStart, contentEnd);
        return result;
    }

    internal static CommandResult DeleteFenceBlock(TextDocument document, int offset) {
        return DeleteFenceBlock(document, offset, true);
    }

    internal static CommandResult DeleteFenceBlock(TextDocument document, int offset, bool requireBasicView) {
        if (document == null || offset < 0 || offset > document.TextLength) return null;
        if (requireBasicView && !MarkdownLivePreview.IsBasicView(document)) return null;
        return DeleteFenceBlockAtLine(document, document.GetLineByOffset(offset), offset);
    }

    internal static CommandResult DeleteFenceBlockAtLine(TextDocument document, DocumentLine fence, int offset) {
        if (!IsFenceEnd(document, fence)) return null;
        DocumentLine opener;
        DocumentLine closer;
        if (!FindFencePair(document, fence, out opener, out closer)) return null;
        CommandResult result = new CommandResult();
        AddFencePairRemoval(document, opener, closer, result);
        GuardSetextAfterEdits(document, result);
        result.SelectionStart = MapCaretAfterEdits(result.Edits, offset);
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static bool IsFenceEnd(TextDocument document, DocumentLine line) {
        if (line == null) return false;
        return MarkdownLivePreview.BlockAt(document, line, true, MarkdownLivePreview.CommandBlockScanLimit).IsHiddenFence;
    }

    static void AddFencePairRemoval(TextDocument document, DocumentLine opener, DocumentLine closer, CommandResult result) {
        int openerEnd = opener.Offset + opener.TotalLength;
        int closeStart = closer.Offset;
        if (closer.DelimiterLength == 0 && closer.PreviousLine != null) closeStart = closer.PreviousLine.EndOffset;
        if (closeStart <= openerEnd) {
            result.Add(opener.Offset, closer.Offset + closer.TotalLength - opener.Offset, string.Empty);
        } else {
            result.Add(opener.Offset, opener.TotalLength, string.Empty);
            result.Add(closeStart, closer.Offset + closer.TotalLength - closeStart, string.Empty);
        }
    }

    internal static CommandResult RemoveSelectionWithFences(TextDocument document, int selectionStart, int selectionLength) {
        return RemoveSelectionWithFences(document, selectionStart, selectionLength, true);
    }

    internal static CommandResult RemoveSelectionWithFences(TextDocument document, int selectionStart, int selectionLength, bool requireBasicView) {
        if (!Validate(document, selectionStart, selectionLength) || selectionLength <= 0) return null;
        if (requireBasicView && !MarkdownLivePreview.IsBasicView(document)) return null;
        int start = selectionStart;
        int end = selectionStart + selectionLength;
        if (start == 0 && end >= document.TextLength) return null;
        DocumentLine first = document.GetLineByOffset(start);
        DocumentLine last = document.GetLineByOffset(end - 1);
        bool anyFenceShape = false;
        for (DocumentLine line = first; line != null; line = line.NextLine) {
            if (end > line.Offset && start < line.EndOffset) {
                char probeFence = '\0';
                int probeLength = 0;
                bool isFenceShape;
                MarkdownLivePreview.StepFence(document, line, ref probeFence, ref probeLength, out isFenceShape);
                if (isFenceShape) { anyFenceShape = true; break; }
            }
            if (Object.ReferenceEquals(line, last)) break;
        }
        if (!anyFenceShape) return null;
        MarkdownLivePreview.LineBlockInfo firstInfo = MarkdownLivePreview.BlockAt(document, first, false, MarkdownLivePreview.CommandBlockScanLimit);
        if (!firstInfo.StateKnown) return null;
        List<SourceEdit> removals = new List<SourceEdit>();
        MarkdownLivePreview.BlockState curAfter = firstInfo.Before;
        for (DocumentLine line = first; line != null; line = line.NextLine) {
            MarkdownLivePreview.BlockState before = curAfter;
            MarkdownLivePreview.BlockState after = Object.ReferenceEquals(line, first)
                ? firstInfo.After
                : MarkdownLivePreview.Step(document, line, before);
            curAfter = after;
            if (before.Fence != '\0' && after.Fence == '\0') {
                DocumentLine opener = before.FenceStart;
                bool openerTouched = opener != null && end > opener.Offset && start < opener.EndOffset;
                bool closerTouched = end > line.Offset && start < line.EndOffset;
                if (opener != null && (openerTouched || closerTouched) && !(opener.Offset >= start && line.EndOffset <= end)) {
                    AddFenceLineRemoval(document, opener, removals);
                    AddFenceLineRemoval(document, line, removals);
                }
            }
            if (Object.ReferenceEquals(line, last)) break;
        }
        if (curAfter.Fence != '\0' && curAfter.FenceStart != null) {
            DocumentLine openLine = curAfter.FenceStart;
            if (end > openLine.Offset && start < openLine.EndOffset) {
                DocumentLine opener;
                char fenceChar;
                int fenceLength;
                DocumentLine closer;
                if (MarkdownLivePreview.TryFencePair(document, last, MarkdownLivePreview.CommandBlockScanLimit, out opener, out fenceChar, out fenceLength, out closer)
                    == MarkdownLivePreview.FenceStatus.Closed
                    && opener != null
                    && !(opener.Offset >= start && closer.EndOffset <= end)) {
                    AddFenceLineRemoval(document, opener, removals);
                    AddFenceLineRemoval(document, closer, removals);
                }
            }
        }
        if (removals.Count == 0) return null;
        removals.Sort(delegate(SourceEdit a, SourceEdit b) { return a.Offset.CompareTo(b.Offset); });
        removals.Add(new SourceEdit(start, selectionLength, string.Empty));
        removals.Sort(delegate(SourceEdit a, SourceEdit b) { return a.Offset.CompareTo(b.Offset); });
        CommandResult result = new CommandResult();
        SourceEdit merged = removals[0];
        for (int i = 1; i < removals.Count; i++) {
            SourceEdit edit = removals[i];
            if (edit.Offset <= merged.Offset + merged.Length) {
                int mergedEnd = Math.Max(merged.Offset + merged.Length, edit.Offset + edit.Length);
                merged = new SourceEdit(merged.Offset, mergedEnd - merged.Offset, string.Empty);
            } else {
                result.Add(merged.Offset, merged.Length, string.Empty);
                merged = edit;
            }
        }
        result.Add(merged.Offset, merged.Length, string.Empty);
        GuardSetextAfterEdits(document, result);
        result.SelectionStart = MapCaretAfterEdits(result.Edits, start);
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static void AddFenceLineRemoval(TextDocument document, DocumentLine line, List<SourceEdit> removals) {
        int start = line.Offset;
        if (line.DelimiterLength == 0 && line.PreviousLine != null) start = line.PreviousLine.EndOffset;
        removals.Add(new SourceEdit(start, line.Offset + line.TotalLength - start, string.Empty));
    }

    static int MapCaretAfterEdits(List<SourceEdit> edits, int position) {
        int target = position;
        for (int i = 0; i < edits.Count; i++) {
            SourceEdit edit = edits[i];
            if (edit.Offset < target && edit.Offset + edit.Length >= target) target = edit.Offset;
        }
        int shift = 0;
        for (int i = 0; i < edits.Count; i++) {
            SourceEdit edit = edits[i];
            if (edit.Offset + edit.Length <= target) shift += edit.Length - edit.Text.Length;
        }
        return target - shift;
    }
    #endregion

    #region InsertLink
    static string AddressLink(string address, bool tablePipe) {
        string target = address;
        string angle = "<" + address + ">";
        if (address.IndexOf(':') < 0 && address.IndexOf('@') >= 0 && MarkdownPlainText.AutolinkEnd(angle, 0) == angle.Length)
            target = "mailto:" + address;
        string label = EscapeLinkLabel(EncodeLinkLineBreaks(address)).Replace("<", "\\<");
        if (tablePipe) {
            label = label.Replace("|", "\\|");
            target = target.Replace("|", "%7C");
        }
        return LinkMarkdown(label, SerializeLinkDestination(target));
    }

    static bool LinkTargetHasTablePipe(TextDocument document, int start, string target) {
        return target.IndexOf('|') >= 0 && TableLineKind(document, document.GetLineByOffset(start)) == 1;
    }

    static string LinkMarkdown(string escapedLabel, string escapedTarget) {
        return "[" + escapedLabel + "](" + escapedTarget + ")";
    }

    static bool LinkUnderlineContext(string piece, int start, int end, out bool underlined) {
        underlined = false;
        foreach (InlineHtml.Tag tag in InlineHtml.Parse(piece).Values) {
            if (tag.Name != UnderlineTag && tag.Name != UnderlineAlias) continue;
            TagSelection relation = ClassifyTagSelection(tag, start, end);
            if (relation == TagSelection.Inside) underlined = true;
            else if (relation == TagSelection.Crossing) return false;
        }
        return true;
    }

    static string WithLinkUnderline(string link, bool alreadyUnderlined) {
        return alreadyUnderlined ? link : UnderlineOpen + link + UnderlineClose;
    }

    static int AddNewLink(CommandResult result, int start, int length, string link, string piece, int column) {
        bool escapeBang = link[0] == '[' && MarkdownLivePreview.IsImageBang(piece, column);
        if (escapeBang) result.Add(start - 1, 1, "\\!");
        result.Add(start, length, link);
        return escapeBang ? 1 : 0;
    }

    static bool FindLinkEdit(TextDocument document, int start, int length, out LinkSpan match) {
        match = new LinkSpan();
        int end = start + length;
        foreach (DocumentLine line in TouchedLines(document, start, length)) {
            foreach (LinkSpan link in LineLinksForLine(document, line, LineText(document, line), true)) {
                bool overlaps = length == 0 ? link.Start < start && start < link.End
                    : link.Start < end && start < link.End;
                if (!overlaps) continue;
                if (match.End > match.Start) { match = new LinkSpan(); return true; }
                match = link;
            }
        }
        return match.End > match.Start;
    }

    static CommandResult EditLinkDestination(TextDocument document, LinkSpan link, int start, int length, string url) {
        if (link.End <= link.Start || link.UnresolvedReference) return null;
        int stop = link.End - link.Start - 1;
        string text = document.GetText(link.Start, stop + 1);
        int labelEnd = link.LabelEnd - link.Start;
        if (labelEnd <= 1 || (!link.Reference && link.TargetStart <= link.LabelEnd)) return null;
        string destination = SerializeLinkDestination(url);
        if (LinkTargetHasTablePipe(document, link.Start, destination)) destination = destination.Replace("|", "%7C");
        int a = labelEnd + 1, b = stop + 1;
        if (link.Reference) {
            destination = "(" + destination + ")";
        } else {
            int targetStart = link.TargetStart - link.Start;
            MarkdownPlainText.TargetRange target = MarkdownPlainText.TargetRangeAt(text, targetStart, link.TargetEnd - link.Start);
            a = target.DestinationStart;
            b = target.DestinationEnd;
            if (!target.Angle && a == b && target.HasTitle) a = b = targetStart;
        }
        var result = new CommandResult();
        result.Add(link.Start + a, b - a, destination);
        result.SelectionStart = MapCaretThroughEdits(result.Edits, start);
        result.SelectionLength = MapCaretThroughEdits(result.Edits, start + length) - result.SelectionStart;
        return result;
    }

    static bool SelectionTouchesInlineMath(TextDocument document, int start, int length) {
        foreach (DocumentLine line in TouchedLines(document, start, length)) {
            string text = LineText(document, line);
            if (text.IndexOf('$') < 0) continue;
            int from = start - line.Offset, to = from + length;
            foreach (var token in MarkdownLivePreview.CommandInlineTokens(document, text, TableLineKind(document, line) == 1))
                if (MarkdownLivePreview.InlineMathOverlaps(token, from, to)) return true;
        }
        return false;
    }

    internal static CommandResult InsertLink(TextDocument document, int selectionStart, int selectionLength, string url) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (TouchesCode(document, selectionStart, selectionLength) || SelectionTouchesInlineMath(document, selectionStart, selectionLength)) return null;
        if (selectionLength == 0 && !CaretInEditableText(document, ref selectionStart)) return null;
        LinkSpan existing;
        if (FindLinkEdit(document, selectionStart, selectionLength, out existing))
            return EditLinkDestination(document, existing, selectionStart, selectionLength, url);
        if (SelectionTouchesInlineCode(document, selectionStart, selectionLength)) return null;
        CommandResult result = new CommandResult();
        if (selectionLength == 0) {
            int offset; string piece; bool underlined = false;
            if (InlinePieceSlice(document, selectionStart, out offset, out piece)
                && !LinkUnderlineContext(piece, selectionStart - offset, selectionStart - offset, out underlined)) return null;
            string address = url == null ? string.Empty : url.Trim();
            string link = WithLinkUnderline(AddressLink(address, LinkTargetHasTablePipe(document, selectionStart, address)), underlined);
            int bangShift = AddNewLink(result, selectionStart, 0, link, piece, selectionStart - offset);
            result.SelectionStart = selectionStart + bangShift + link.Length;
            result.SelectionLength = 0;
            result.SortEdits();
            return result;
        }
        List<LineSegment> segments = InlineSegments(document, selectionStart, selectionLength);
        if (segments.Count == 0) return null;
        string target = SerializeLinkDestination(url);
        for (int i = 0; i < segments.Count; i++) {
            LineSegment segment = segments[i];
            string piece = document.GetText(segment.PieceStart, segment.PieceEnd - segment.PieceStart);
            int start = segment.Start - segment.PieceStart, end = segment.End - segment.PieceStart;
            bool underlined;
            if (!LinkUnderlineContext(piece, start, end, out underlined)) return null;
            if (LinkPasteRules.CutsInlinePair(piece, start, end, TableLineKind(document, document.GetLineByOffset(segment.Start)) == 1)) return null;
            string label = EscapeLinkLabel(piece.Substring(start, end - start), true);
            string destination = LinkTargetHasTablePipe(document, segment.Start, target) ? target.Replace("|", "%7C") : target;
            string link = WithLinkUnderline(LinkMarkdown(label, destination), underlined);
            int bangShift = AddNewLink(result, segment.Start, end - start, link, piece, start);
            if (segments.Count == 1 && segment.Start == selectionStart && end - start == selectionLength) {
                result.SelectionStart = selectionStart + bangShift + (underlined ? 0 : UnderlineOpen.Length) + 1;
                result.SelectionLength = label.Length;
                result.SortEdits();
                return result;
            }
        }
        if (result.Edits.Count == 0) return null;
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        return result;
    }

    internal static string SerializeLinkDestination(string url, bool rawPathInput = true) {
        string value = url ?? string.Empty;
        bool pathData = rawPathInput && !value.StartsWith("//", StringComparison.Ordinal) && IsWindowsPath(value, false);
        return SerializeDestination(pathData ? value.Replace('/', '\\') : value, pathData);
    }

    static string SerializeDestination(string value, bool pathData) {
        if (pathData) value = value.Replace("%", "%25").Replace("#", "%23").Replace("?", "%3F");
        return EncodeLinkLineBreaks(value).Replace("\\", "%5C").Replace("(", "%28").Replace(")", "%29")
            .Replace("<", "%3C").Replace(">", "%3E").Replace(" ", "%20").Replace("\t", "%09");
    }

    static int PathSeparatorLength(string value, int index, bool escaped) {
        if (index >= value.Length) return 0;
        char c = value[index];
        if (c == '\\' || c == '/') return 1;
        if (escaped && c == '%' && index + 2 < value.Length) {
            char a = value[index + 1], b = Char.ToUpperInvariant(value[index + 2]);
            if (a == '5' && b == 'C' || a == '2' && b == 'F') return 3;
        }
        return 0;
    }

    static bool IsWindowsPath(string value, bool escaped) {
        int first = PathSeparatorLength(value, 0, escaped);
        if (first != 0) return PathSeparatorLength(value, first, escaped) != 0;
        if (value.Length < 3 || !((value[0] >= 'A' && value[0] <= 'Z') || (value[0] >= 'a' && value[0] <= 'z'))) return false;
        int colon = value[1] == ':' ? 1 : escaped && String.Compare(value, 1, "%3A", 0, 3, StringComparison.OrdinalIgnoreCase) == 0 ? 3 : 0;
        return colon != 0 && PathSeparatorLength(value, 1 + colon, escaped) != 0;
    }

    static string DestinationScheme(string value, out bool windowsPath) {
        windowsPath = IsWindowsPath(value, true);
        if (windowsPath) return null;
        int colon = value.IndexOf(':');
        if (colon < 1) return null;
        string scheme = value.Substring(0, colon);
        return Uri.CheckSchemeName(scheme) ? scheme.ToLowerInvariant() : null;
    }

    internal static string LocalDestinationPath(string value, bool link, out bool windowsPath, out string suffix) {
        suffix = string.Empty;
        if (DestinationScheme(value, out windowsPath) != null) return null;
        if (link) {
            int separator = value.IndexOfAny(new[] { '#', '?' });
            if (separator >= 0) { suffix = value.Substring(separator); value = value.Substring(0, separator); }
        }
        return DecodeDestinationPath(value);
    }

    static string DecodeDestinationPath(string value) {
        return Uri.UnescapeDataString(value);
    }

    internal static string ImageDestinationPath(string value, out bool absolute, out Uri remote) {
        remote = null;
        string scheme = DestinationScheme(value, out absolute);
        if (scheme == null) return DecodeDestinationPath(value);
        Uri uri;
        if (scheme != Uri.UriSchemeFile && scheme != Uri.UriSchemeHttp && scheme != Uri.UriSchemeHttps ||
            !Uri.TryCreate(value, UriKind.Absolute, out uri) || uri.Scheme != scheme) return null;
        if (uri.IsFile) { absolute = true; return uri.LocalPath; }
        remote = uri;
        return null;
    }

    internal static Uri ResolveImageUri(string source, string baseDirectory) {
        if (String.IsNullOrWhiteSpace(source)) return null;
        try {
            bool absolute;
            Uri remote;
            string path = ImageDestinationPath(source.Trim(), out absolute, out remote);
            if (path == null) return remote;
            if (!absolute && String.IsNullOrEmpty(baseDirectory)) return null;
            return FilePathUri(Path.GetFullPath(absolute ? path : Path.Combine(baseDirectory, path)));
        } catch (ArgumentException) { return null; }
        catch (UriFormatException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (PathTooLongException) { return null; }
    }

    internal static Uri FilePathUri(string fullPath) {
        string path = fullPath.Replace('\\', '/');
        bool unc = path.StartsWith("//", StringComparison.Ordinal);
        int start = unc ? path.IndexOf('/', 2) : 2;
        if (start < 0) return null;
        string prefix = (unc ? "file:" : "file:///") + path.Substring(0, start);
        string tail = path.Substring(start).Replace("%", "%25").Replace("#", "%23").Replace("?", "%3F");
        Uri uri;
        return Uri.TryCreate(prefix + tail, UriKind.Absolute, out uri) && uri.IsFile ? uri : null;
    }

    static string EncodeLinkLineBreaks(string value) {
        return value.Replace("\r", "%0D").Replace("\n", "%0A");
    }

    static string EscapeLinkLabel(string label, bool markdownSource = false) {
        string value = label ?? string.Empty;
        StringBuilder escaped = new StringBuilder(value.Length + 4);
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            if (markdownSource && c == '\\') {
                escaped.Append(c);
                if (i + 1 < value.Length) escaped.Append(value[++i]);
                else escaped.Append('\\');
            } else if (c == '\\') {
                bool atEnd = i + 1 >= value.Length;
                char next = atEnd ? '\0' : value[i + 1];
                if (atEnd || next == '[' || next == ']') escaped.Append('\\');
                escaped.Append('\\');
            } else if (c == '[' || c == ']') {
                escaped.Append('\\').Append(c);
            } else {
                escaped.Append(c);
            }
        }
        return escaped.ToString();
    }
    #endregion

    #region InsertImage
    internal static CommandResult InsertImage(TextDocument document, int caretOffset, string path, string alt) {
        if (!Validate(document, caretOffset, 0)) return null;
        string prefix = string.Empty;
        if (TouchesFence(document, caretOffset, 0)) {
            int below = BelowCodeBlock(document, caretOffset, out prefix);
            if (below < 0) return null;
            caretOffset = below;
        } else {
            if (TouchesCode(document, caretOffset, 0)) return null;
            if (CaretInsideInlineCode(document, caretOffset)) return null;
            if (!CaretInEditableText(document, ref caretOffset)) return null;
        }
        string target = path ?? string.Empty;
        if (target.IndexOf(' ') >= 0) target = "<" + target + ">";
        string text = prefix + "![" + ImageAlt(alt) + "](" + target + ")";
        CommandResult result = new CommandResult();
        result.Add(caretOffset, 0, text);
        result.SelectionStart = caretOffset + text.Length;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }
    #endregion

    #region ImageReference
    internal static string ImageReference(string documentPath, string imagePath) {
        string full;
        try {
            full = Path.GetFullPath(imagePath ?? string.Empty);
        } catch (Exception) {
            return SerializeDestination((imagePath ?? string.Empty).Replace('\\', '/'), true);
        }
        string reference = null;
        if (!String.IsNullOrEmpty(documentPath)) {
            try {
                string folder = MarkdownLivePreview.DocumentBaseFolder(documentPath);
                if (!String.IsNullOrEmpty(folder) && String.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase))
                    reference = RelativeImagePath(folder, full);
            } catch (Exception) {
                reference = null;
            }
        }
        if (reference == null) reference = full.Replace('\\', '/');
        return SerializeDestination(reference, true);
    }

    static string RelativeImagePath(string folder, string file) {
        string root = Path.GetPathRoot(file) ?? string.Empty;
        string[] from = ImagePathSegments(folder, root);
        string[] to = ImagePathSegments(file, root);
        int common = 0;
        while (common < from.Length && common < to.Length && String.Equals(from[common], to[common], StringComparison.OrdinalIgnoreCase)) common++;
        var parts = new List<string>();
        for (int i = common; i < from.Length; i++) parts.Add("..");
        for (int i = common; i < to.Length; i++) parts.Add(to[i]);
        return String.Join("/", parts.ToArray());
    }

    static string[] ImagePathSegments(string path, string root) {
        string rest = path.Length > root.Length ? path.Substring(root.Length) : string.Empty;
        return rest.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
    }

    static string ImageAlt(string alt) {
        string value = alt ?? string.Empty;
        StringBuilder cleaned = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            if (c == '[' || c == ']' || c == '\r' || c == '\n' || c == '\t') continue;
            cleaned.Append(c);
        }
        return cleaned.ToString();
    }

    internal static string ImageMarkdown(string reference, string alt) {
        return "![" + ImageAlt(alt) + "](" + (reference ?? string.Empty) + ")";
    }

    internal static CommandResult InsertImages(TextDocument document, int caretOffset, IList<string> references, IList<string> alts, string selectedNewline = NewlineConverter.DefaultNewline) {
        if (!Validate(document, caretOffset, 0)) return null;
        if (references == null || alts == null || references.Count == 0 || references.Count != alts.Count) return null;
        string prefix = string.Empty;
        if (TouchesFence(document, caretOffset, 0)) {
            int below = BelowCodeBlock(document, caretOffset, out prefix);
            if (below < 0) return null;
            caretOffset = below;
        } else {
            if (TouchesCode(document, caretOffset, 0)) return null;
            if (CaretInsideInlineCode(document, caretOffset)) return null;
            if (!CaretInEditableText(document, ref caretOffset)) return null;
        }
        DocumentLine line = document.GetLineByOffset(caretOffset);
        bool row = references.Count > 1 && TableLineKind(document, line) == 1;
        string newline = NewlineConverter.ForLine(document, line, selectedNewline);
        var text = new StringBuilder(prefix);
        for (int i = 0; i < references.Count; i++) {
            if (i > 0) text.Append(row ? " " : newline);
            text.Append(ImageMarkdown(references[i], alts[i]));
        }
        CommandResult result = new CommandResult();
        result.Add(caretOffset, 0, text.ToString());
        result.SelectionStart = caretOffset + text.Length;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    internal const string ImageFileFilter = "Image|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff";

    internal static bool IsImageFile(string path) {
        switch (Path.GetExtension(path ?? string.Empty).ToLowerInvariant()) {
        case ".png": case ".jpg": case ".jpeg": case ".gif": case ".bmp": case ".tif": case ".tiff": return true;
        default: return false;
        }
    }

    internal static bool AllImageFiles(IList<string> files) {
        if (files == null || files.Count == 0) return false;
        foreach (string file in files) if (!IsImageFile(file)) return false;
        return true;
    }

    internal static string[] ExistingImageFiles(IList<string> files) {
        var existing = new List<string>();
        if (files == null) return existing.ToArray();
        foreach (string file in files) if (IsImageFile(file) && File.Exists(file)) existing.Add(file);
        return existing.ToArray();
    }
    #endregion

    #region InsertTable
    internal static CommandResult InsertTable(TextDocument document, int caretOffset, int rows, int columns) {
        return InsertTable(document, caretOffset, rows, columns, null);
    }

    internal static CommandResult InsertTable(TextDocument document, int caretOffset, int rows, int columns, string header, string selectedNewline = NewlineConverter.DefaultNewline) {
        return MarkdownTableCommands.InsertTableSafely(document, caretOffset, rows, columns, header, selectedNewline);
    }

    internal static void BlockStart(TextDocument document, DocumentLine line, string newline, out int offset, out string leading) {
        if (line.DelimiterLength > 0) {
            offset = line.Offset + line.TotalLength;
            leading = string.Empty;
        } else if (line.Length == 0) {
            offset = line.Offset;
            leading = string.Empty;
        } else {
            offset = document.TextLength;
            leading = newline;
        }
    }
    #endregion

    #region SetSpanStyle
    const string SpanClose = "</span>";
    const string ColorProperty = "color";
    const string SizeProperty = "font-size";

    sealed class SpanMatch {
        internal bool Inside;
        internal int SpanStart;
        internal int SpanEnd;
        internal int StyleStart;
        internal int StyleLength;
        internal int AttributeStart;
        internal int AttributeEnd;
        internal int InnerStart;
        internal int InnerEnd;
    }

    internal static CommandResult SetSpanColor(TextDocument document, int selectionStart, int selectionLength, string cssColor) {
        string color = null;
        if (cssColor != null) {
            color = NormalizeColor(cssColor);
            if (color == null) return null;
        }
        if (selectionLength == 0) return SetSpanPropertyAtCaret(document, selectionStart, ColorProperty, color);
        return SetSpanProperty(document, selectionStart, selectionLength, ColorProperty, color);
    }

    static CommandResult SetSpanPropertyAtCaret(TextDocument document, int caret, string property, string value) {
        if (!Validate(document, caret, 0)) return null;
        if (TouchesCode(document, caret, 0)) return null;
        if (!CaretInEditableText(document, ref caret)) return null;
        if (value != null && CaretInsideInlineCode(document, caret) && !IsStrictlyInsideWord(document, caret)) return null;
        if (IsStrictlyInsideWord(document, caret)) {
            int wordStart, wordEnd;
            if (ExpandWord(document, caret, out wordStart, out wordEnd)) {
                CommandResult word = SetSpanProperty(document, wordStart, wordEnd - wordStart, property, value, true);
                if (word == null) return null;
                word.SelectionStart = word.SpanWordContentStart >= 0 ? word.SpanWordContentStart + caret - wordStart
                    : word.SelectionLength == wordEnd - wordStart
                    ? word.SelectionStart + caret - wordStart : MapSpanWordCaret(word, caret, wordStart);
                word.SelectionLength = 0;
                return word;
            }
        }
        if (value == null) {
            int moveOffset;
            if (!FindSpanCloseEdge(document, caret, property, out moveOffset)) return null;
            CommandResult move = new CommandResult();
            move.SelectionStart = moveOffset;
            move.SelectionLength = 0;
            move.SteppedPast = property;
            return move;
        }
        CommandResult result = new CommandResult();
        result.TypingOpen = SpanOpening(property, value);
        result.TypingClose = SpanClose;
        result.SelectionStart = caret;
        result.SelectionLength = 0;
        return result;
    }

    internal static string SpanOpening(string property, string value) {
        return "<span style=\"" + property + ":" + value + "\">";
    }

    static int MapSpanWordCaret(CommandResult result, int caret, int wordStart) {
        int delta = 0;
        for (int i = 0; i < result.Edits.Count; i++) {
            SourceEdit edit = result.Edits[i];
            if (edit.Offset + edit.Length <= wordStart) delta += edit.Text.Length - edit.Length;
        }
        for (int i = 0; i < result.Edits.Count; i++) {
            SourceEdit edit = result.Edits[i];
            if (edit.Offset + edit.Length <= wordStart) continue;
            if (edit.Offset > wordStart) continue;
            int opening = edit.Text.Length - edit.Length - SpanClose.Length;
            if (opening > 0) return edit.Offset + delta + opening + (caret - edit.Offset);
            int removedOpening = edit.Length - edit.Text.Length - SpanClose.Length;
            return caret + delta - Math.Max(0, removedOpening);
        }
        return caret + delta;
    }

    static bool FindSpanCloseEdge(TextDocument document, int caret, string property, out int moveOffset) {
        moveOffset = caret;
        int sliceOffset;
        string slice;
        List<MarkdownInlineSpans.Span> spans = LineSpansAtCaret(document, caret, out sliceOffset, out slice);
        if (spans == null || spans.Count == 0) return false;
        int rel = caret - sliceOffset;
        int runStart, runEnd;
        if (!ContiguousCloseRun(spans, rel, out runStart, out runEnd)) return false;
        if (!TagCloseRunHasProperty(spans, runStart, runEnd, property)) return false;
        moveOffset = rel < runEnd ? sliceOffset + runEnd : caret;
        return true;
    }

    static bool TagCloseRunHasProperty(List<MarkdownInlineSpans.Span> spans, int runStart, int runEnd, string property) {
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.Kind != MarkdownInlineSpans.SpanKind.Tag || span.CloseLen <= 0) continue;
            if (span.CloseStart >= runStart && span.CloseStart + span.CloseLen <= runEnd
                && TagHasStyleProperty(span.OpenText, property)) return true;
        }
        return false;
    }

    static bool TagHasStyleProperty(string openTag, string property) {
        if (string.IsNullOrEmpty(openTag)) return false;
        InlineHtml.Tag tag = InlineHtml.Read(openTag, 0);
        int start, length, attributeStart, attributeEnd;
        return tag != null && tag.Name == "span" && FindSpanStyle(openTag, tag, out start, out length, out attributeStart, out attributeEnd)
            && InlineHtml.HasStyleProperty(openTag.Substring(start, length), property);
    }

    internal static CommandResult SetSpanSize(TextDocument document, int selectionStart, int selectionLength, int pixels) {
        if (pixels < 0) return null;
        string size = pixels == 0 ? null : pixels.ToString(CultureInfo.InvariantCulture) + "px";
        return SetSpanProperty(document, selectionStart, selectionLength, SizeProperty, size);
    }

    internal static CommandResult SetTypingSize(TextDocument document, int caret, int pixels) {
        if (pixels < 0) return null;
        string size = pixels == 0 ? null : pixels.ToString(CultureInfo.InvariantCulture) + "px";
        CommandResult result = SetSpanPropertyAtCaret(document, caret, SizeProperty, size);
        if (result == null && pixels == 0 && Validate(document, caret, 0))
            return new CommandResult { SelectionStart=caret, DisarmedProperty=SizeProperty };
        return result;
    }

    #region InlineSpanSelection
    struct InlineRun {
        internal int OpenStart, OpenEnd, CloseStart, CloseEnd;
        internal bool Code;
        internal string HtmlAlias;
    }

    internal static void NormalizeInlineSelection(TextDocument document, ref int selectionStart, ref int selectionLength) {
        if (selectionLength <= 0) return;
        int end = selectionStart + selectionLength;
        DocumentLine line = document.GetLineByOffset(selectionStart);
        if (end > line.EndOffset) return;
        string text = LineText(document, line);
        List<InlineRun> runs = LineInlineRuns(document, line, text);
        if (runs.Count == 0) return;
        int start = selectionStart - line.Offset, stop = end - line.Offset;
        for (int pass = 0; pass < 8; pass++) {
            bool changed = false;
            foreach (InlineRun run in runs) {
                if (start > run.OpenStart && start < run.OpenEnd) { start = run.OpenStart; changed = true; }
                if (stop > run.CloseStart && stop < run.CloseEnd) { stop = run.CloseEnd; changed = true; }
                bool covers = start <= run.OpenEnd && stop >= run.CloseStart;
                bool overlapsCode = run.Code && start < run.CloseStart && stop > run.OpenEnd;
                bool splitsOpen = start < run.OpenEnd && stop > run.OpenEnd && stop < run.CloseStart;
                bool splitsClose = start > run.OpenEnd && start < run.CloseStart && stop > run.CloseStart;
                if (!covers && !overlapsCode && !splitsOpen && !splitsClose) continue;
                int opened = Math.Min(start, run.OpenStart), closed = Math.Max(stop, run.CloseEnd);
                if (opened != start || closed != stop) { start = opened; stop = closed; changed = true; }
            }
            if (!changed) break;
        }
        selectionStart = line.Offset + start;
        selectionLength = stop - start;
    }

    static List<InlineRun> LineInlineRuns(TextDocument document, DocumentLine line, string text, bool htmlEmphasis = false) {
        if (text.IndexOf('|') < 0 || TableLineKind(document, line) != 1) return InlineRuns(document, text, htmlEmphasis: htmlEmphasis);
        List<InlineRun> runs = new List<InlineRun>();
        foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
            foreach (InlineRun item in InlineRuns(document, text.Substring(cell.Start, cell.End - cell.Start), true, htmlEmphasis)) {
                InlineRun shifted = item;
                shifted.OpenStart += cell.Start;
                shifted.OpenEnd += cell.Start;
                shifted.CloseStart += cell.Start;
                shifted.CloseEnd += cell.Start;
                runs.Add(shifted);
            }
        }
        return runs;
    }

    static List<LinkSpan> LineLinksForLine(TextDocument document, DocumentLine line, string text, bool linkEdit = false) {
        if (text.IndexOf('|') < 0 || TableLineKind(document, line) != 1) return LineLinks(document, text, line.Offset, false, linkEdit);
        List<LinkSpan> links = new List<LinkSpan>();
        foreach (MarkdownLivePreview.Cell cell in MarkdownLivePreview.SplitCells(text)) {
            links.AddRange(LineLinks(document, text.Substring(cell.Start, cell.End - cell.Start), line.Offset + cell.Start, true, linkEdit));
        }
        return links;
    }

    static List<InlineRun> InlineRuns(string text) {
        return InlineRuns(null, text);
    }

    static List<InlineRun> InlineRuns(TextDocument document, string text, bool table = false, bool htmlEmphasis = false) {
        List<InlineRun> runs = new List<InlineRun>();
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.CommandInlineTokens(document, text, table)) {
            bool code = token.Kind == MarkdownLivePreview.InlineTokenKind.Code;
            string alias = null;
            if (htmlEmphasis && token.Kind == MarkdownLivePreview.InlineTokenKind.Html && token.Tag != null && token.Tag.CloseEnd > token.Tag.End)
                alias = HtmlEmphasisAlias(token.Tag.Name);
            if (!code && alias == null && token.Kind != MarkdownLivePreview.InlineTokenKind.Emphasis && token.Kind != MarkdownLivePreview.InlineTokenKind.Strong
                && token.Kind != MarkdownLivePreview.InlineTokenKind.Strike && token.Kind != MarkdownLivePreview.InlineTokenKind.Highlight) continue;
            int pad = code ? token.BodyStart - token.Start - token.DelimiterLength : 0;
            runs.Add(new InlineRun { OpenStart=token.Start, OpenEnd=token.BodyStart - pad,
                CloseStart=token.BodyEnd + pad, CloseEnd=token.End, Code=code, HtmlAlias=alias });
        }
        return runs;
    }

    #endregion

    static CommandResult SetSpanProperty(TextDocument document, int selectionStart, int selectionLength, string property, string value, bool caretWord = false) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (value != null && caretWord) NormalizeInlineSelection(document, ref selectionStart, ref selectionLength);
        WidenSelectionToLinks(document, ref selectionStart, ref selectionLength);
        if (TouchesCode(document, selectionStart, selectionLength)) return null;
        if (selectionLength == 0) return null;
        List<LineSegment> segments = InlineSegments(document, selectionStart, selectionLength);
        if (segments.Count == 0) return null;
        if (segments.Count == 1 && segments[0].Start == selectionStart && segments[0].End == selectionStart + selectionLength)
            return SetSpanPropertyRange(document, selectionStart, selectionLength, property, value);
        return MergeSpanSegments(document, segments, property, value, selectionStart, selectionStart + selectionLength, caretWord);
    }

    static CommandResult MergeSpanSegments(TextDocument document, List<LineSegment> segments, string property, string value, int originalStart, int originalEnd, bool caretWord) {
        CommandResult merged = new CommandResult();
        for (int i = 0; i < segments.Count; i++) {
            LineSegment segment = segments[i];
            int start = segment.Start;
            int length = segment.End - segment.Start;
            if (length <= 0) continue;
            if (value != null && caretWord) NormalizeInlineSelection(document, ref start, ref length);
            if (length <= 0 || TouchesCode(document, start, length)) continue;
            CommandResult part = SetSpanPropertyRange(document, start, length, property, value);
            if (part == null) continue;
            for (int e = 0; e < part.Edits.Count; e++) merged.Edits.Add(part.Edits[e]);
        }
        if (merged.Edits.Count == 0) return null;
        FinishSelection(merged, originalStart, originalEnd);
        return merged;
    }

    static CommandResult SetSpanPropertyRange(TextDocument document, int selectionStart, int selectionLength, string property, string value) {
        SpanMatch match;
        List<SpanMatch> enclosed;
        CommandResult crossing;
        if (!TryFindSpan(document, ref selectionStart, ref selectionLength, property, value, out match, out enclosed, out crossing)) return null;
        if (crossing != null) return crossing;
        if (selectionLength <= 0) return null;
        if (value == null) {
            bool found;
            CommandResult split = ClearPartialSpan(document, selectionStart, selectionLength, property, out found);
            if (found) return split;
        }
        if (match == null) {
            string selected = SpanBodyWithoutProperty(document, selectionStart, selectionLength, enclosed, property);
            if (value == null) {
                if (selected == null) return null;
                CommandResult clear = new CommandResult();
                clear.Add(selectionStart, selectionLength, selected);
                clear.SelectionStart = selectionStart;
                clear.SelectionLength = selected.Length;
                return clear;
            }
            if (selected == null) selected = document.GetText(selectionStart, selectionLength);
            string opening = SpanOpening(property, value);
            CommandResult wrap = new CommandResult();
            wrap.Add(selectionStart, selectionLength, opening + selected + SpanClose);
            wrap.SelectionStart = selectionStart + opening.Length;
            wrap.SelectionLength = selected.Length;
            wrap.SortEdits();
            return wrap;
        }

        int innerLength = match.InnerEnd - match.InnerStart;
        string body = SpanBodyWithoutProperty(document, match.InnerStart, innerLength, enclosed, property);
        string oldStyle = document.GetText(match.StyleStart, match.StyleLength);
        string newStyle = value == null && !InlineHtml.HasStyleProperty(oldStyle, property) ? oldStyle : MergeStyle(oldStyle, property, value);
        bool styleChanged = !string.Equals(newStyle, oldStyle, StringComparison.Ordinal);
        if (!styleChanged && body == null) return null;

        CommandResult result = new CommandResult();
        int delta = 0;
        if (styleChanged && newStyle.Length == 0) {
            if (!SpanHasOtherAttributes(document, match)) {
                string inner = body ?? document.GetText(match.InnerStart, innerLength);
                result.Add(match.SpanStart, match.SpanEnd - match.SpanStart, inner);
                result.SelectionStart = match.SpanStart;
                result.SelectionLength = inner.Length;
                result.SortEdits();
                return result;
            }
            result.Add(match.AttributeStart, match.AttributeEnd - match.AttributeStart, string.Empty);
            delta = match.AttributeStart - match.AttributeEnd;
        } else if (styleChanged) {
            result.Add(match.StyleStart, match.StyleLength, newStyle);
            delta = newStyle.Length - match.StyleLength;
        }
        if (body != null) result.Add(match.InnerStart, innerLength, body);
        int bodyLength = body == null ? innerLength : body.Length;
        if (match.Inside) {
            result.SelectionStart = match.SpanStart;
            result.SelectionLength = (match.SpanEnd - match.SpanStart) + delta + bodyLength - innerLength;
        } else {
            result.SelectionStart = match.InnerStart + delta;
            result.SelectionLength = bodyLength;
        }
        result.SortEdits();
        return result;
    }

    static CommandResult ClearPartialSpan(TextDocument document, int start, int length, string property, out bool found) {
        found = false;
        int pieceStart;
        string piece;
        if (!InlinePieceSlice(document, start, out pieceStart, out piece)) return null;
        int a = start - pieceStart, b = a + length;
        var tags = InlineHtml.Parse(piece);
        InlineHtml.Tag target = null;
        int styleStart = 0, styleLength = 0, attributeStart = 0, attributeEnd = 0;
        foreach (InlineHtml.Tag tag in tags.Values) {
            if (tag.Name != "span" || ClassifyTagSelection(tag, a, b) != TagSelection.Inside ||
                (a == tag.End && b == tag.CloseStart)) continue;
            int s, n, x, y;
            if (!FindSpanStyle(piece, tag, out s, out n, out x, out y) || !InlineHtml.HasStyleProperty(piece.Substring(s, n), property)) continue;
            if (target != null && target.Start < tag.Start) continue;
            target = tag; styleStart = s; styleLength = n; attributeStart = x; attributeEnd = y;
        }
        if (target == null) return null;
        found = true;
        var pairs = StylePairs(piece, tags.Values, InlineRuns(piece));
        pairs.RemoveAll(p => p.OpenStart < target.End || p.CloseStart + p.CloseLen > target.CloseStart);
        int originalA = a;
        for (int pass = 0; pass < 8; pass++) {
            int beforeA = a, beforeB = b;
            foreach (var pair in pairs) {
                int openEnd = pair.OpenStart + pair.OpenLen, closeEnd = pair.CloseStart + pair.CloseLen;
                if (pair.OpenStart < a && a <= openEnd && b > openEnd) a = pair.OpenStart;
                else if (pair.CloseStart <= a && a < closeEnd) a = closeEnd;
                if (pair.CloseStart <= b && b < closeEnd && a < pair.CloseStart) b = closeEnd;
                else if (pair.OpenStart < b && b <= openEnd) b = pair.OpenStart;
            }
            if (a >= b) return null;
            if (a == beforeA && b == beforeB) break;
        }
        var leftTags = new List<MarkdownInlineSpans.Span>();
        var rightTags = new List<MarkdownInlineSpans.Span>();
        foreach (var pair in pairs) {
            bool crossesLeft = pair.OpenStart + pair.OpenLen < a && a < pair.CloseStart;
            bool crossesRight = pair.OpenStart + pair.OpenLen < b && b < pair.CloseStart;
            if (!crossesLeft && !crossesRight) continue;
            if (pair.Kind == MarkdownInlineSpans.SpanKind.Code) return null;
            if (pair.Kind == MarkdownInlineSpans.SpanKind.Tag) {
                InlineHtml.Tag tag = tags[pair.OpenStart];
                if (tag.Name == "a") return null;
            }
            if (crossesLeft) leftTags.Add(pair);
            if (crossesRight) rightTags.Add(pair);
        }
        string opening = piece.Substring(target.Start, target.End - target.Start);
        string closing = piece.Substring(target.CloseStart, target.CloseEnd - target.CloseStart);
        string middleOpen = ClearSpanOpening(opening, styleStart - target.Start, styleLength,
            attributeStart - target.Start, attributeEnd - target.Start, property);
        string leftClose, leftOpen, rightClose, rightOpen;
        MarkdownInlineSpans.SplitMarkers(leftTags, out leftClose, out leftOpen);
        MarkdownInlineSpans.SplitMarkers(rightTags, out rightClose, out rightOpen);
        string selected = piece.Substring(a, b - a);
        bool leftEmphasis = leftTags.Exists(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis);
        bool rightEmphasis = rightTags.Exists(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis);
        int contentStart = originalA - a + leftOpen.Length;
        if (!MarkdownInlineSpans.IsEdgeWhitespaceOnly(selected))
            selected = CloseStyleFragment(OpenStyleFragment(selected, leftOpen, leftEmphasis), rightClose, rightEmphasis);
        var nested = new List<SpanMatch>();
        foreach (InlineHtml.Tag tag in InlineHtml.Parse(selected).Values) {
            SpanMatch match = StyledSpanMatch(selected, tag, 0, false);
            if (match != null) nested.Add(match);
        }
        SourceEdit[] removals = SpanPropertyRemovals(selected, 0, nested, property);
        if (removals.Length != 0) {
            contentStart = MapPosition(removals, contentStart, false);
            selected = ApplySpanPropertyRemovals(selected, 0, removals);
        }
        string left = piece.Substring(target.End, a - target.End), right = piece.Substring(b, target.CloseStart - b);
        string before = left.Length == 0 ? "" : opening + CloseStyleFragment(left, leftClose, leftEmphasis) + closing;
        string after = right.Length == 0 ? "" : opening + OpenStyleFragment(right, rightOpen, rightEmphasis) + closing;
        var result = new CommandResult();
        result.Add(pieceStart + target.Start, target.CloseEnd - target.Start, before + middleOpen + selected + (middleOpen.Length == 0 ? "" : closing) + after);
        result.SelectionStart = pieceStart + target.Start + before.Length + middleOpen.Length;
        result.SelectionLength = selected.Length;
        result.SpanWordContentStart = result.SelectionStart + contentStart;
        return result;
    }

    static string ClearSpanOpening(string opening, int styleStart, int styleLength, int attributeStart, int attributeEnd, string property) {
        string style = MergeStyle(opening.Substring(styleStart, styleLength), property, null);
        if (style.Length > 0) return opening.Remove(styleStart, styleLength).Insert(styleStart, style);
        if (SpanHasOtherAttributes(opening, 0, opening.Length, attributeStart, attributeEnd))
            return opening.Remove(attributeStart, attributeEnd - attributeStart);
        return string.Empty;
    }

    static string OpenStyleFragment(string text, string opening, bool flanking) {
        int at = 0;
        if (flanking) while (at < text.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(text[at])) at++;
        return text.Insert(at, opening);
    }

    static string CloseStyleFragment(string text, string closing, bool flanking) {
        int at = text.Length;
        if (flanking) while (at > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(text[at - 1])) at--;
        return text.Insert(at, closing);
    }

    static string MergeStyle(string style, string property, string value) {
        if (value == null) {
            var kept = new List<string>();
            foreach (string raw in InlineHtml.StyleDeclarations(style)) {
                int colon = raw.IndexOf(':');
                if (colon >= 0 && raw.Substring(0, colon).Trim().Equals(property, StringComparison.OrdinalIgnoreCase)) continue;
                kept.Add(raw);
            }
            return string.Join(";", kept.ToArray());
        }
        string color = null, size = null;
        List<string> others = new List<string>();
        foreach (string raw in InlineHtml.StyleDeclarations(style)) {
            int colon = raw.IndexOf(':');
            if (colon < 0) { others.Add(raw); continue; }
            string name = raw.Substring(0, colon).Trim();
            string oldValue = raw.Substring(colon + 1).Trim();
            if (name.Length == 0 || oldValue.Length == 0) { others.Add(raw); continue; }
            if (name.Equals(ColorProperty, StringComparison.OrdinalIgnoreCase)) color = oldValue;
            else if (name.Equals(SizeProperty, StringComparison.OrdinalIgnoreCase)) size = oldValue;
            else others.Add(raw);
        }
        if (string.Equals(property, ColorProperty, StringComparison.Ordinal)) color = value;
        else size = value;

        StringBuilder builder = new StringBuilder();
        if (color != null) builder.Append(ColorProperty).Append(':').Append(color);
        if (size != null) {
            if (builder.Length > 0) builder.Append(';');
            builder.Append(SizeProperty).Append(':').Append(size);
        }
        for (int i = 0; i < others.Count; i++) {
            if (builder.Length > 0) builder.Append(';');
            builder.Append(others[i]);
        }
        return builder.ToString();
    }

    static string NormalizeColor(string cssColor) {
        string value = cssColor.Trim();
        if (value.Length == 0) return null;
        if (value[0] != '#') value = "#" + value;
        return value;
    }

    enum TagSelection { Disjoint, Inside, Enclosed, Crossing }

    static TagSelection ClassifyTagSelection(InlineHtml.Tag tag, int start, int end) {
        if (tag.CloseEnd <= start || end <= tag.Start) return TagSelection.Disjoint;
        if (tag.End <= start && end <= tag.CloseStart) return TagSelection.Inside;
        if (start <= tag.Start && tag.CloseEnd <= end) return TagSelection.Enclosed;
        return TagSelection.Crossing;
    }

    static bool FindSpanStyle(string text, InlineHtml.Tag tag, out int styleStart, out int styleLength, out int attributeStart, out int attributeEnd) {
        styleStart = styleLength = attributeStart = attributeEnd = 0;
        bool hasStyle = false;
        foreach (KeyValuePair<string, string> attribute in InlineHtml.Attributes(text, tag))
            if (attribute.Value != null && attribute.Key.Equals("style", StringComparison.OrdinalIgnoreCase)) { hasStyle = true; break; }
        if (!hasStyle) return false;
        int p = tag.Start + 1 + tag.Name.Length;
        while (p < tag.End - 1) {
            int whitespace = p;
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
            if (!key.Equals("style", StringComparison.OrdinalIgnoreCase)) continue;
            styleStart = start; styleLength = end - start;
            attributeStart = whitespace; attributeEnd = p;
            return true;
        }
        return false;
    }

    static bool SpanHasOtherAttributes(TextDocument document, SpanMatch span) {
        string opening = document.GetText(span.SpanStart, span.InnerStart - span.SpanStart);
        return SpanHasOtherAttributes(opening, 0, opening.Length, span.AttributeStart - span.SpanStart, span.AttributeEnd - span.SpanStart);
    }

    static bool SpanHasOtherAttributes(string text, int spanStart, int innerStart, int attributeStart, int attributeEnd) {
        int nameEnd = spanStart + 5;
        return text.Substring(nameEnd, attributeStart - nameEnd).Trim().Length > 0
            || text.Substring(attributeEnd, innerStart - 1 - attributeEnd).Trim().Length > 0;
    }

    static List<MarkdownInlineSpans.Span> StylePairs(string piece, ICollection<InlineHtml.Tag> tags, List<InlineRun> runs) {
        var pairs = new List<MarkdownInlineSpans.Span>();
        foreach (InlineHtml.Tag tag in tags) {
            if (tag.Void) continue;
            AddStylePair(pairs, piece, tag.Start, tag.End, tag.CloseStart, tag.CloseEnd,
                InlineHtml.Code(tag.Name) ? MarkdownInlineSpans.SpanKind.Code : MarkdownInlineSpans.SpanKind.Tag);
        }
        foreach (InlineRun run in runs) {
            int pad = run.Code && IsPaddedCodeSpan(piece, run.OpenEnd, run.CloseStart) ? 1 : 0;
            AddStylePair(pairs, piece, run.OpenStart, run.OpenEnd + pad, run.CloseStart - pad, run.CloseEnd,
                run.Code ? MarkdownInlineSpans.SpanKind.Code : MarkdownInlineSpans.SpanKind.Emphasis);
        }
        return pairs;
    }

    static void AddStylePair(List<MarkdownInlineSpans.Span> pairs, string text, int a, int b, int c, int d, MarkdownInlineSpans.SpanKind kind) {
        pairs.Add(new MarkdownInlineSpans.Span { Kind=kind, OpenStart=a, OpenLen=b-a, CloseStart=c, CloseLen=d-c,
            OpenText=text.Substring(a,b-a), CloseText=text.Substring(c,d-c) });
    }

    static void NormalizeStyleEdges(List<MarkdownInlineSpans.Span> pairs, ref int start, ref int end) {
        for (int pass = 0; pass < 8 && start < end; pass++) {
            int a = start, b = end;
            foreach (var pair in pairs) {
                int openEnd = pair.OpenStart + pair.OpenLen, closeEnd = pair.CloseStart + pair.CloseLen;
                if (start == openEnd && end == pair.CloseStart && WrapWholeStylePair(pair)) {
                    start = pair.OpenStart; end = closeEnd;
                }
                if (pair.OpenStart < start && start <= openEnd && end > pair.CloseStart) start = pair.OpenStart;
                else if (pair.OpenStart < start && start < openEnd) start = openEnd;
                if (pair.CloseStart <= start && start < closeEnd) start = closeEnd;
                if (pair.OpenStart < end && end <= openEnd) end = pair.OpenStart;
                if (pair.CloseStart < end && end < closeEnd || end == pair.CloseStart && start < openEnd) end = closeEnd;
            }
            if (a == start && b == end) break;
        }
    }

    static bool WrapWholeStylePair(MarkdownInlineSpans.Span pair) {
        if (pair.Kind == MarkdownInlineSpans.SpanKind.Emphasis) return true;
        if (pair.Kind == MarkdownInlineSpans.SpanKind.Code) return pair.OpenText.StartsWith("`", StringComparison.Ordinal);
        if (pair.Kind != MarkdownInlineSpans.SpanKind.Tag) return false;
        InlineHtml.Tag tag = InlineHtml.Read(pair.OpenText, 0);
        if (tag == null) return false;
        int start, length, attributeStart, attributeEnd;
        return tag.Name != "span" || !FindSpanStyle(pair.OpenText, tag, out start, out length, out attributeStart, out attributeEnd);
    }

    static bool CrossesSiblingStyleSpans(string piece, ICollection<InlineHtml.Tag> tags, int start, int end) {
        bool left = false, right = false;
        foreach (InlineHtml.Tag tag in tags) {
            if (tag.Name != "span") continue;
            int styleStart, styleLength, attributeStart, attributeEnd;
            if (!FindSpanStyle(piece, tag, out styleStart, out styleLength, out attributeStart, out attributeEnd)) continue;
            if (tag.End <= start && start < tag.CloseStart && tag.CloseStart < end) left = true;
            if (start < tag.End && tag.End < end && end <= tag.CloseStart) right = true;
        }
        return left && right;
    }

    static bool CrossesStyleEdge(MarkdownInlineSpans.Span pair, int start, int end) {
        return start < pair.CloseStart + pair.CloseLen && end > pair.OpenStart &&
            !(start <= pair.OpenStart && end >= pair.CloseStart + pair.CloseLen) &&
            !(start >= pair.OpenStart + pair.OpenLen && end <= pair.CloseStart);
    }

    static CommandResult WrapCrossedStylePairs(string text, int offset, int start, int end, string opening, string body,
        List<MarkdownInlineSpans.Span> left, List<MarkdownInlineSpans.Span> right, int runCount) {
        int from = start, to = end;
        int leftEmphasis = left.FindAll(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis).Count;
        int rightEmphasis = right.FindAll(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis).Count;
        if (leftEmphasis != 0)
            while (from > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(text[from - 1])) from--;
        if (rightEmphasis != 0)
            while (to < text.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(text[to])) to++;
        foreach (var pair in left) if (from <= pair.OpenStart + pair.OpenLen) return null;
        foreach (var pair in right) if (to >= pair.CloseStart) return null;
        string leftClose, leftOpen, rightClose, rightOpen;
        MarkdownInlineSpans.SplitMarkers(left, out leftClose, out leftOpen);
        MarkdownInlineSpans.SplitMarkers(right, out rightClose, out rightOpen);
        int bodyStart = 0, bodyEnd = body.Length;
        if (leftEmphasis != 0)
            while (bodyStart < bodyEnd && MarkdownLivePreview.IsInlineFlankingWhitespace(body[bodyStart])) bodyStart++;
        if (rightEmphasis != 0)
            while (bodyEnd > bodyStart && MarkdownLivePreview.IsInlineFlankingWhitespace(body[bodyEnd - 1])) bodyEnd--;
        if (bodyStart == bodyEnd) return null;
        string before = leftClose + text.Substring(from, start - from) + opening;
        string inside = body.Substring(0, bodyStart) + leftOpen + body.Substring(bodyStart, bodyEnd - bodyStart)
            + rightClose + body.Substring(bodyEnd);
        string replacement = before + inside + SpanClose + text.Substring(end, to - end) + rightOpen;
        string candidate = text.Substring(0, from) + replacement + text.Substring(to);
        InlineHtml.Tag wrap;
        if (!InlineHtml.Parse(candidate).TryGetValue(from + before.Length - opening.Length, out wrap) ||
            wrap.CloseStart != from + before.Length + inside.Length ||
            InlineRuns(candidate).Count != runCount + leftEmphasis + rightEmphasis) return null;
        var result = new CommandResult { SelectionStart=offset + from + before.Length, SelectionLength=inside.Length };
        result.Add(offset + from, to - from, replacement);
        return result;
    }

    static bool TryFindSpan(TextDocument document, ref int selectionStart, ref int selectionLength, string property, string value,
        out SpanMatch match, out List<SpanMatch> enclosed, out CommandResult crossing) {
        match = null;
        enclosed = null;
        crossing = null;
        int pieceStart;
        string piece;
        if (!InlinePieceSlice(document, selectionStart, out pieceStart, out piece)) return true;
        int start = selectionStart - pieceStart, end = start + selectionLength;
        if (end > piece.Length || (value == null && piece.IndexOf('<') < 0)) return true;
        var tags = InlineHtml.Parse(piece).Values;
        if (value != null && CrossesSiblingStyleSpans(piece, tags, start, end)) return false;
        if (value == null) {
            var targets = new List<InlineHtml.Tag>();
            foreach (InlineHtml.Tag tag in tags) {
                if (tag.CloseStart <= start || end <= tag.End) continue;
                SpanMatch styled = StyledSpanMatch(piece, tag, 0, false);
                if (styled != null && InlineHtml.HasStyleProperty(piece.Substring(styled.StyleStart, styled.StyleLength), property))
                    targets.Add(tag);
            }
            targets.Sort((a, b) => a.Start.CompareTo(b.Start));
            int outerEnd = -1, outerCount = 0;
            InlineHtml.Tag leftEdge = null, rightEdge = null;
            foreach (InlineHtml.Tag tag in targets) {
                if (tag.Start < outerEnd) continue;
                outerEnd = tag.CloseEnd;
                outerCount++;
                if (ClassifyTagSelection(tag, start, end) != TagSelection.Crossing) continue;
                if (tag.Start < start) leftEdge = tag;
                if (end < tag.CloseEnd) rightEdge = tag;
            }
            if (leftEdge != null || rightEdge != null) {
                if (outerCount > 1) {
                    crossing = ClearAcrossSpanEdges(document, pieceStart, start, end, property, leftEdge, rightEdge);
                    return crossing != null;
                }
                InlineHtml.Tag overlap = leftEdge ?? rightEdge;
                start = Math.Max(start, overlap.End);
                end = Math.Min(end, overlap.CloseStart);
                selectionStart = pieceStart + start;
                selectionLength = end - start;
            }
        }
        var left = new List<MarkdownInlineSpans.Span>();
        var right = new List<MarkdownInlineSpans.Span>();
        int runCount = 0;
        if (value != null && piece.IndexOfAny(new[] { '<', '*', '_', '~', '=', '`' }) >= 0) {
            List<InlineRun> runs = InlineRuns(piece);
            runCount = runs.Count;
            var pairs = StylePairs(piece, tags, runs);
            NormalizeStyleEdges(pairs, ref start, ref end);
            if (start >= end) return false;
            selectionStart = pieceStart + start;
            selectionLength = end - start;
            foreach (var pair in pairs) {
                if (!CrossesStyleEdge(pair, start, end)) continue;
                if (pair.Kind == MarkdownInlineSpans.SpanKind.Code) return false;
                if (pair.OpenStart < start) left.Add(pair); else right.Add(pair);
            }
        }
        foreach (InlineHtml.Tag tag in tags) {
            if (tag.Name != "span") continue;
            TagSelection relation = ClassifyTagSelection(tag, start, end);
            if (relation == TagSelection.Crossing && value != null) return false;
            bool whole = start == tag.Start && end == tag.CloseEnd;
            bool content = start == tag.End && end == tag.CloseStart;
            if (!content && relation != TagSelection.Enclosed) continue;
            SpanMatch candidate = StyledSpanMatch(piece, tag, pieceStart, whole);
            if (candidate == null) continue;
            if (whole || (content && match == null)) match = candidate;
            if (!whole && relation == TagSelection.Enclosed) {
                if (enclosed == null) enclosed = new List<SpanMatch>();
                enclosed.Add(candidate);
            }
        }
        if (left.Count != 0 || right.Count != 0) {
            string opening = SpanOpening(property, value);
            string body = SpanBodyWithoutProperty(document, selectionStart, selectionLength, enclosed, property)
                ?? piece.Substring(start, end - start);
            crossing = WrapCrossedStylePairs(piece, pieceStart, start, end, opening, body, left, right, runCount);
            if (crossing == null) {
                foreach (var pair in left) end = Math.Min(end, pair.CloseStart);
                foreach (var pair in right) start = Math.Max(start, pair.OpenStart + pair.OpenLen);
                if (start >= end) return false;
                var noSplits = new List<MarkdownInlineSpans.Span>();
                body = SpanBodyWithoutProperty(document, pieceStart + start, end - start, enclosed, property)
                    ?? piece.Substring(start, end - start);
                crossing = WrapCrossedStylePairs(piece, pieceStart, start, end, opening, body, noSplits, noSplits, runCount);
            }
            return crossing != null;
        }
        return true;
    }

    static CommandResult ClearAcrossSpanEdges(TextDocument document, int pieceStart, int start, int end, string property,
        InlineHtml.Tag left, InlineHtml.Tag right) {
        var parts = new List<CommandResult>();
        if (left != null) parts.Add(SetSpanPropertyRange(document, pieceStart + start, left.CloseStart - start, property, null));
        int middleStart = left == null ? start : left.CloseEnd;
        int middleEnd = right == null ? end : right.Start;
        if (middleStart < middleEnd) parts.Add(SetSpanPropertyRange(document, pieceStart + middleStart, middleEnd - middleStart, property, null));
        if (right != null) parts.Add(SetSpanPropertyRange(document, pieceStart + right.End, end - right.End, property, null));
        var result = new CommandResult();
        int delta = 0;
        foreach (CommandResult part in parts) {
            if (part == null) continue;
            if (result.Edits.Count == 0) result.SelectionStart = part.SelectionStart;
            result.SelectionLength = part.SelectionStart + part.SelectionLength + delta - result.SelectionStart;
            foreach (SourceEdit edit in part.Edits) {
                result.Edits.Add(edit);
                delta += edit.Text.Length - edit.Length;
            }
        }
        if (result.Edits.Count == 0) return null;
        result.SortEdits();
        return result;
    }

    static SpanMatch StyledSpanMatch(string text, InlineHtml.Tag tag, int offset, bool inside) {
        int styleStart, styleLength, attributeStart, attributeEnd;
        if (tag.Name != "span" || tag.Void || !FindSpanStyle(text, tag, out styleStart, out styleLength, out attributeStart, out attributeEnd)) return null;
        return new SpanMatch { Inside=inside, SpanStart=offset + tag.Start, SpanEnd=offset + tag.CloseEnd,
            StyleStart=offset + styleStart, StyleLength=styleLength, AttributeStart=offset + attributeStart,
            AttributeEnd=offset + attributeEnd, InnerStart=offset + tag.End, InnerEnd=offset + tag.CloseStart };
    }

    static string SpanBodyWithoutProperty(TextDocument document, int start, int length, List<SpanMatch> enclosed, string property) {
        if (enclosed == null || enclosed.Count == 0) return null;
        string text = document.GetText(start, length);
        SourceEdit[] edits = SpanPropertyRemovals(text, start, enclosed, property);
        return edits.Length == 0 ? null : ApplySpanPropertyRemovals(text, start, edits);
    }

    static SourceEdit[] SpanPropertyRemovals(string text, int start, List<SpanMatch> enclosed, string property) {
        var edits = new List<SourceEdit>();
        foreach (SpanMatch span in enclosed) {
            if (span.SpanStart < start || span.SpanEnd > start + text.Length) continue;
            string style = text.Substring(span.StyleStart - start, span.StyleLength);
            if (!InlineHtml.HasStyleProperty(style, property)) continue;
            string updated = MergeStyle(style, property, null);
            if (updated.Length == 0) {
                if (SpanHasOtherAttributes(text, span.SpanStart - start, span.InnerStart - start,
                    span.AttributeStart - start, span.AttributeEnd - start))
                    edits.Add(new SourceEdit(span.AttributeStart, span.AttributeEnd - span.AttributeStart, string.Empty));
                else {
                    edits.Add(new SourceEdit(span.SpanStart, span.InnerStart - span.SpanStart, string.Empty));
                    edits.Add(new SourceEdit(span.InnerEnd, span.SpanEnd - span.InnerEnd, string.Empty));
                }
            } else edits.Add(new SourceEdit(span.StyleStart, span.StyleLength, updated));
        }
        edits.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return edits.ToArray();
    }

    static string ApplySpanPropertyRemovals(string text, int start, SourceEdit[] edits) {
        var result = new StringBuilder(text.Length);
        int at = 0;
        foreach (SourceEdit edit in edits) {
            int offset = edit.Offset - start;
            if (offset > at) result.Append(text, at, offset - at);
            result.Append(edit.Text);
            at = offset + edit.Length;
        }
        result.Append(text, at, text.Length - at);
        return result.ToString();
    }
    #endregion
}
}
