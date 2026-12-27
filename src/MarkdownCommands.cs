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

internal sealed class RowSplice {
    int[] offsets;
    readonly int removal, insertion;
    readonly int extra;
    int[] lengths;
    int alternateRemoval;
    string alternateText;
    int count, first, cursor, origin;
    StringBuilder output;
    string commonText;
    string whole;
    ITextSourceVersion version;
    internal bool Closed;

    internal RowSplice(int capacity, int remove, int insert, int extraLength = 0) {
        offsets = new int[capacity];
        removal = remove;
        insertion = insert;
        extra = extraLength;
    }

    internal void Append(string source, int offset, int remove, string insert, string prefix = "", int repeat = 1) {
        int size = checked(prefix.Length + repeat * insert.Length);
        if (output == null) {
            first = offset;
            long expected = source.Length + (long)offsets.Length * (insertion - removal) + extra;
            output = new StringBuilder((int)Math.Max(0, Math.Min(expected, int.MaxValue)));
        }
        if (count == offsets.Length) {
            Array.Resize(ref offsets, checked(count * 2));
            if (lengths != null) Array.Resize(ref lengths, checked(2 * offsets.Length));
        }
        bool simple = prefix.Length == 0 && repeat == 1;
        if (simple && remove == removal && size == insertion && (commonText == null || insert == commonText)) {
            commonText = insert;
            offsets[count] = offset;
        } else if (simple && (alternateText == null || (remove == alternateRemoval && insert == alternateText))) {
            alternateRemoval = remove;
            alternateText = insert;
            offsets[count] = ~offset;
        } else {
            if (lengths == null) lengths = new int[2 * offsets.Length];
            lengths[2 * count] = remove + 1;
            lengths[2 * count + 1] = size;
            offsets[count] = offset;
        }
        count++;
        output.Append(source, cursor, offset - cursor);
        if (prefix.Length > 0) output.Append(prefix);
        for (int i = 0; i < repeat; i++) output.Append(insert);
        cursor = offset + remove;
    }

    internal CommandResult Finish(TextDocument document, string source, int start, int length, bool closed, int sourceOffset) {
        var result = new CommandResult { SelectionStart = start, SelectionLength = length };
        if (count == 0) return result;
        origin = sourceOffset;
        version = document.Version;
        if (closed && count > 1 && origin == 0 && source.Length == document.TextLength) {
            whole = source;
            output.Append(source, cursor, source.Length - cursor);
            result.Add(0, source.Length, output.ToString());
        } else result.Add(origin + first, cursor - first, output.ToString(first, output.Length - first));
        output = null;
        Closed = closed;
        if (count > 1) result.Splice = this;
        return result;
    }

    internal bool IsCurrent(TextDocument document) {
        return Object.ReferenceEquals(version, document.Version);
    }

    internal string Original(TextDocument document) {
        return IsCurrent(document) ? whole : null;
    }

    internal SourceEdit Clip(SourceEdit span) {
        if (whole == null) return span;
        int length = span.Text.Length - first - (whole.Length - cursor);
        return new SourceEdit(first, cursor - first, span.Text.Substring(first, length));
    }

    int ReadEdit(int i, out int removed, out int added, out string text) {
        int offset = offsets[i];
        if (offset < 0) {
            removed = alternateRemoval;
            text = alternateText;
            added = text.Length;
            return ~offset;
        }
        if (lengths != null && lengths[2 * i] > 0) {
            removed = lengths[2 * i] - 1;
            added = lengths[2 * i + 1];
            text = null;
        } else {
            removed = removal;
            added = insertion;
            text = commonText;
        }
        return offset;
    }

    internal List<DocumentHistory.Edit> HistoryParts(DocumentHistory.Edit span) {
        var rows = new List<DocumentHistory.Edit>(count);
        int delta = origin - span.At;
        string shared = null;
        for (int i = 0; i < count; i++) {
            int removed, added;
            string text;
            int offset = ReadEdit(i, out removed, out added, out text);
            int at = origin + offset;
            if (text == null) text = added == 0 ? "" : span.Inserted.Substring(offset + delta, added);
            string old = "";
            if (removed != 0) {
                if (shared != null && shared.Length == removed &&
                    string.CompareOrdinal(span.Removed, at - span.At, shared, 0, removed) == 0) old = shared;
                else old = shared = span.Removed.Substring(at - span.At, removed);
            }
            if (old != text) rows.Add(new DocumentHistory.Edit { At=at, Removed=old, Inserted=text });
            delta += added - removed;
        }
        rows.Reverse();
        return rows;
    }

    internal OffsetChangeMap OffsetMap() {
        var map = new OffsetChangeMap();
        for (int i = count - 1; i >= 0; i--) {
            int removed, added;
            string text;
            int offset = ReadEdit(i, out removed, out added, out text);
            map.Add(new OffsetChangeMapEntry(origin + offset, removed, added));
        }
        map.Freeze();
        return map;
    }
}

internal sealed class CommandResult {
    internal List<SourceEdit> Edits = new List<SourceEdit>();
    internal List<SourceEdit> RowEdits;
    internal bool PrefixRows;
    internal RowSplice Splice;
    internal bool RotatedNeighbour;
    internal bool ClosedRotation;
    internal int SelectionStart;
    internal int SelectionLength;
    internal string TypingOpen;
    internal string TypingClose;
    internal bool KeepMarks;
    internal string TypingMarker;
    internal string SteppedPast;
    internal string DisarmedProperty;

    internal void Add(int offset, int length, string text) {
        Edits.Add(new SourceEdit(offset, length, text));
    }

    internal void SortEdits() {
        Edits.Sort(CompareEdits);
    }

    internal CommandResult CompactRows(TextDocument document, string source = null, int origin = 0) {
        if (Edits.Count < 2) return this;
        SourceEdit right = Edits[0];
        int start = Edits[Edits.Count - 1].Offset, end = right.Offset + right.Length;
        if (start < 0 || end > document.TextLength || end <= start ||
            document.GetLineByOffset(start) == document.GetLineByOffset(right.Offset)) return this;
        if (source == null) {
            origin = start;
            source = document.GetText(start, end - start);
        }
        int cursor = start;
        long size = end - start;
        for (int i = Edits.Count - 1; i >= 0; i--) {
            SourceEdit edit = Edits[i];
            if (edit.Offset < cursor || edit.Length < 0 || edit.Offset > end - edit.Length ||
                edit.Text.IndexOf('\r') >= 0 || edit.Text.IndexOf('\n') >= 0) return this;
            if (edit.Length > 0) {
                int from = edit.Offset - origin;
                if (source.IndexOf('\r', from, edit.Length) >= 0 || source.IndexOf('\n', from, edit.Length) >= 0) return this;
                if (edit.Text.Length == 0 && edit.Offset > 0 &&
                    (from > 0 ? source[from - 1] : document.GetCharAt(edit.Offset - 1)) == '\r') {
                    int after = edit.Offset + edit.Length;
                    if ((i > 0 && Edits[i - 1].Offset == after) ||
                        (after < document.TextLength && document.GetCharAt(after) == '\n')) return this;
                }
            }
            cursor = edit.Offset + edit.Length;
            size += edit.Text.Length - edit.Length;
        }
        if (size > int.MaxValue - (document.TextLength - (end - start))) return this;
        var text = new StringBuilder((int)size);
        cursor = start;
        for (int i = Edits.Count - 1; i >= 0; i--) {
            SourceEdit edit = Edits[i];
            text.Append(source, cursor - origin, edit.Offset - cursor).Append(edit.Text);
            cursor = edit.Offset + edit.Length;
        }
        RowEdits = Edits;
        Edits = new List<SourceEdit>(1);
        Add(start, end - start, text.ToString());
        return this;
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
        internal int ItemQuoteEnd;
        internal bool HasList;
        internal int MarkerWidth;
        internal ListKind Kind;
        internal int TaskBoxStart;
        internal int HeadingStart;
        internal int HeadingEnd;
        internal MarkdownLivePreview.HeadingRange Heading;
        internal int HeadingLevel;
        internal int BodyStart;
    }

    sealed class InlinePlan {
        internal InlinePiece Piece;
        internal int S;
        internal int E;
        internal bool Wrapped;
        internal int ContentStart;
        internal int ContentEnd;
        internal int LeftStart;
        internal int LeftEnd;
        internal int RightStart;
        internal int RightEnd;
        internal List<InlinePlan> Runs;
        internal int SelS;
        internal int SelE;
        internal PlannedPair CodePair, RightFragment;
        internal bool Unwrapped;
    }

    sealed class HtmlTogglePart {
        internal int Offset, Start, End;
        internal InlinePiece Piece;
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
            int offset; string text; bool table;
            if (!CaretInsideInlineCode(document, caret) && InlinePieceSlice(document, caret, out offset, out text, out table)) {
                CommandResult edge = ToggleHtmlAtEdge(document, text, LiteralMask(document, text, offset, table), offset, caret, name, alias, trackClosedEdge, table);
                if (edge != null) return RemovalOpensFence(document, edge) ? null : edge;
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
        foreach (HtmlTogglePart part in parts) if (!ToggleHtmlPiece(result, part, allCovered, opening, closing)) return null;
        int first = parts[0].Offset + parts[0].Start;
        HtmlTogglePart tail = parts[parts.Count - 1];
        int last = tail.Offset + tail.End;
        if (result.Edits.Count == 0) return null;
        result.Edits.Sort(delegate(SourceEdit a, SourceEdit b) {
            int order = a.Offset.CompareTo(b.Offset);
            return order != 0 ? order : a.Length.CompareTo(b.Length);
        });
        FinishSelection(result, caretOnly ? caret : first, caretOnly ? caret : last);
        return RemovalOpensFence(document, result) ? null : result;
    }

    static List<InlineHtml.Tag> MatchingHtmlTags(string text, bool[] literal, string primary, string alias) {
        var tags = new List<InlineHtml.Tag>();
        foreach (InlineHtml.Tag tag in InlineHtml.Parse(text).Values)
            if ((tag.Name == primary || tag.Name == alias) && !LiteralTag(tag, literal)) tags.Add(tag);
        tags.Sort(delegate(InlineHtml.Tag a, InlineHtml.Tag b) { return a.Start.CompareTo(b.Start); });
        return tags;
    }

    static bool[] LiteralMask(TextDocument document, string text, int offset, bool table) {
        return new InlinePiece(document, text, offset, table, false).Literal;
    }

    static bool LiteralTag(InlineHtml.Tag tag, bool[] literal) {
        return tag.Start < literal.Length && literal[tag.Start] || tag.CloseStart >= 0 && tag.CloseStart < literal.Length && literal[tag.CloseStart];
    }

    static CommandResult ToggleHtmlAtEdge(TextDocument document, string text, bool[] literal, int offset, int caret, string name, string alias, bool trackClosedEdge, bool table) {
        int point = caret - offset;
        List<InlineHtml.Tag> tags = MatchingHtmlTags(text, literal, name, alias);
        foreach (InlineHtml.Tag tag in tags) {
            if (tag.End == point && tag.CloseStart == point) {
                var remove = new CommandResult { SelectionStart=offset + tag.Start };
                remove.Add(offset + tag.Start, tag.CloseEnd - tag.Start, string.Empty);
                return remove;
            }
        }
        var spans = CommandSpans(document, caret, text, table);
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

    static void NormalizeHtmlToggleEdges(InlinePiece piece, List<MarkdownInlineSpans.Span> spans, List<InlineHtml.Tag> tags, ref int start, ref int end) {
        for (int pass = 0; pass < 8; pass++) {
            int a = start, b = end;
            WidenToHtmlCode(piece, 0, ref start, ref end);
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
        var piece = new InlinePiece(document, text, offset, segment.Table, false);
        List<InlineHtml.Tag> tags = MatchingHtmlTags(text, piece.Literal, name, alias);
        var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, text, segment.Table), text);
        NormalizeHtmlToggleEdges(piece, spans, tags, ref a, ref b);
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
        return new HtmlTogglePart { Offset=offset, Start=a, End=b, Piece=piece, Tags=tags, AllCovered=all,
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

    static bool ToggleHtmlPiece(CommandResult target, HtmlTogglePart part, bool remove, string opening, string closing) {
        if (!remove && part.AllCovered) return true;
        var result = new CommandResult();
        int offset = part.Offset, a = part.Start, b = part.End;
        if (part.Tags.Count == 0) {
            result.Add(offset + a, 0, opening);
            result.Add(offset + b, 0, closing);
        } else RetagHtmlPiece(result, part, remove, opening, closing);
        if (!SettleInlineEdits(part.Piece, result.Edits, KeptPairs(part.Piece, null))) return false;
        target.Edits.AddRange(result.Edits);
        return true;
    }

    static void RetagHtmlPiece(CommandResult result, HtmlTogglePart part, bool remove, string opening, string closing) {
        int offset = part.Offset, a = part.Start, b = part.End;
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

    #region Planned markers
    struct MarkPlace {
        internal int At, Into;
        internal bool Inserted;
    }

    sealed class PlannedPair {
        internal MarkPlace Open, Close;
        internal int Length;
    }

    static MarkPlace MarkAt(int at) { return new MarkPlace { At=at }; }
    static MarkPlace MarkInto(int at, int into) { return new MarkPlace { At=at, Into=into, Inserted=true }; }

    static void PlanPair(List<PlannedPair> pairs, string marker, MarkPlace open, MarkPlace close) {
        if ("*_~=".IndexOf(marker[0]) >= 0) pairs.Add(new PlannedPair { Open=open, Close=close, Length=marker.Length });
    }

    static List<PlannedPair> KeptPairs(InlinePiece piece, HashSet<int> replaced) {
        var pairs = new List<PlannedPair>();
        foreach (InlineRun run in piece.Runs) {
            if (run.Code || run.HtmlAlias != null || (replaced != null && replaced.Contains(run.OpenStart))) continue;
            PlanPair(pairs, piece.Text.Substring(run.OpenStart, run.OpenEnd - run.OpenStart),
                MarkAt(piece.Start + run.OpenStart), MarkAt(piece.Start + run.CloseStart));
        }
        return pairs;
    }

    static int OutsideEscape(string text, int at, bool table) {
        return at < text.Length && MarkdownPlainText.EscapablePunctuation.IndexOf(text[at]) >= 0
            && MarkdownInlineSpans.EscapesNext(text, at, table) ? at - 1 : at;
    }

    static void GuardMarkerBackslash(InlinePiece piece, List<SourceEdit> edits, int at) {
        if (MarkdownInlineSpans.EscapesNext(piece.Text, at - piece.Start, piece.Table)
            && !edits.Exists(edit => edit.Offset == at - 1 && edit.Length > 0)) edits.Add(new SourceEdit(at - 1, 1, "\\\\"));
    }

    static string LinkOpenerEscape(string text, int at, bool bracket, bool table) {
        if (MarkdownInlineSpans.EscapesNext(text, at, table)) return "\\\\";
        return bracket && MarkdownLivePreview.IsImageBang(text, at) ? "\\!" : null;
    }

    static bool GuardLinkOpeners(InlinePiece piece, List<SourceEdit> edits, IEnumerable<InlinePlan> codePlans = null) {
        if (piece.Text.IndexOf('[') < 0 || (piece.Text.IndexOf('!') < 0 && piece.Text.IndexOf('\\') < 0) || !edits.Exists(e => e.Length > 0)) return true;
        SourceEdit[] ordered = AscendingEdits(edits);
        string edited = ApplyOrderedEdits(piece.Text, piece.Start, ordered, 0, ordered.Length);
        if (edited.IndexOf("![", StringComparison.Ordinal) < 0 && edited.IndexOf("\\[", StringComparison.Ordinal) < 0) return true;
        var starts = new HashSet<int>();
        foreach (LinkSpan link in piece.Links)
            if (link.LabelEnd >= 0) starts.Add(piece.Start + link.Start);
        if (codePlans != null) {
            var images = new HashSet<int>();
            foreach (var token in MarkdownLivePreview.CommandInlineTokens(piece.Document, edited, piece.Table))
                if (token.Kind == MarkdownLivePreview.InlineTokenKind.Image) images.Add(piece.Start + token.Start + 1);
            foreach (InlinePlan plan in codePlans) {
                if (!plan.Wrapped) continue;
                int mapped = MapPosition(ordered, plan.ContentStart, true);
                if (images.Contains(mapped)) starts.Add(plan.ContentStart);
                else {
                    int at = mapped - piece.Start;
                    if (at > 0 && at < edited.Length && edited[at] == '[' && edited[at - 1] == '\\' &&
                        LineLinks(piece.Document, edited.Substring(at), 0, piece.Table).Exists(link => link.Start == 0 && link.LabelEnd >= 0))
                        starts.Add(plan.ContentStart);
                }
            }
        }
        foreach (int start in starts) {
            int bracket = MapPosition(ordered, start, true) - piece.Start;
            if (bracket >= edited.Length || edited[bracket] != '[') continue;
            string escape = LinkOpenerEscape(edited, bracket, true, piece.Table);
            if (escape == null) continue;
            int lead = start - 1;
            for (int i = ordered.Length - 1; i >= 0; i--) {
                SourceEdit edit = ordered[i];
                if (edit.Offset > lead) continue;
                if (edit.Offset + edit.Length != lead + 1 || edit.Text.Length != 0) break;
                lead = edit.Offset - 1;
            }
            if (lead < piece.Start || piece.Text[lead - piece.Start] != edited[bracket - 1] ||
                edits.Exists(edit => edit.Offset <= lead && lead < edit.Offset + edit.Length)) return false;
            edits.Add(new SourceEdit(lead, 1, escape));
        }
        return true;
    }

    static bool DropRepeatedEdits(List<SourceEdit> edits) {
        if (edits.Count <= 1) return true;
        Dictionary<int, SourceEdit> seen = null;
        int kept = 0;
        for (int i = 0; i < edits.Count; i++) {
            SourceEdit edit = edits[i], first;
            if (edit.Length != 0) {
                if (seen == null) seen = new Dictionary<int, SourceEdit>();
                if (seen.TryGetValue(edit.Offset, out first)) {
                    if (first.Length != edit.Length || first.Text != edit.Text) return false;
                    continue;
                }
                seen.Add(edit.Offset, edit);
            }
            if (kept != i) edits[kept] = edit;
            kept++;
        }
        if (kept < edits.Count) edits.RemoveRange(kept, edits.Count - kept);
        return true;
    }

    static int PlannedOffset(InlinePiece piece, SourceEdit[] ordered, int[] shifts, MarkPlace mark) {
        int lo = 0, hi = ordered.Length;
        while (lo < hi) {
            int mid = lo + (hi - lo) / 2;
            SourceEdit edit = ordered[mid];
            if (edit.Offset < mark.At || (edit.Offset == mark.At && edit.Length == 0 && !mark.Inserted)) lo = mid + 1;
            else hi = mid;
        }
        return mark.At - piece.Start + mark.Into + shifts[lo];
    }

    static bool SettleInlineEdits(InlinePiece piece, List<SourceEdit> edits, List<PlannedPair> pairs, bool preserveReferences = true) {
        int untracked = 0;
        return SettleInlineEdits(piece, edits, pairs, -1, ref untracked, preserveReferences);
    }

    static bool PointInsideOriginalMath(InlinePiece piece, int rel) {
        if (piece == null || piece.Text.IndexOf('$') < 0 || rel <= 0 || rel >= piece.Text.Length) return false;
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.CommandInlineTokens(piece.Document, piece.Text, piece.Table))
            if (token.Kind == MarkdownLivePreview.InlineTokenKind.Math && token.Start < rel && rel < token.End) return true;
        return false;
    }

    static bool WritesIntoMath(InlinePiece piece, List<SourceEdit> edits) {
        if (piece.Text.IndexOf('$') < 0) return false;
        SourceEdit[] ordered = AscendingEdits(edits);
        foreach (SourceEdit edit in ordered) {
            int rel = edit.Offset - piece.Start;
            if (PointInsideOriginalMath(piece, rel) || (edit.Length > 0 && PointInsideOriginalMath(piece, rel + edit.Length))) return true;
        }
        string edited = ApplyOrderedEdits(piece.Text, piece.Start, ordered, 0, ordered.Length);
        if (edited.Length > MarkdownLivePreview.ParseLimit) return false;
        List<MarkdownLivePreview.InlineToken> formulas = MarkdownLivePreview.CommandInlineTokens(piece.Document, edited, piece.Table)
            .FindAll(token => token.Kind == MarkdownLivePreview.InlineTokenKind.Math);
        int delta = -piece.Start;
        foreach (SourceEdit edit in ordered) {
            int from = edit.Offset + delta, to = from + edit.Text.Length;
            delta += edit.Text.Length - edit.Length;
            if (edit.Length == 0 && from < to && formulas.Exists(token => token.Start < from && to < token.End)) return true;
        }
        return false;
    }

    static bool SettleInlineEdits(InlinePiece piece, List<SourceEdit> edits, List<PlannedPair> pairs, int trackAt, ref int trackInto, bool preserveReferences) {
        if (!DropRepeatedEdits(edits)) return false;
        if (preserveReferences && !PreserveReferenceLabels(piece, edits)) return false;
        if (piece.Text.IndexOf('\\') >= 0)
            foreach (SourceEdit edit in edits.ToArray())
                if (edit.Length == 0 && edit.Text.Length > 0) GuardMarkerBackslash(piece, edits, edit.Offset);
        if (!GuardLinkOpeners(piece, edits) || WritesIntoMath(piece, edits)) return false;
        if (pairs.Count == 0) return true;
        SourceEdit[] ordered = AscendingEdits(edits);
        string edited = ApplyOrderedEdits(piece.Text, piece.Start, ordered, 0, ordered.Length);
        if (edited.Length > MarkdownLivePreview.ParseLimit) return true;
        var planned = new List<MarkdownInlineSpans.Span>(pairs.Count);
        var shifts = new int[ordered.Length + 1];
        for (int i = 0; i < ordered.Length; i++) shifts[i + 1] = shifts[i] + ordered[i].Text.Length - ordered[i].Length;
        foreach (PlannedPair pair in pairs) {
            int open = PlannedOffset(piece, ordered, shifts, pair.Open), close = PlannedOffset(piece, ordered, shifts, pair.Close);
            planned.Add(new MarkdownInlineSpans.Span { Kind=MarkdownInlineSpans.SpanKind.Emphasis, OpenStart=open, OpenLen=pair.Length,
                CloseStart=close, CloseLen=pair.Length, OpenText=edited.Substring(open, pair.Length), CloseText=edited.Substring(close, pair.Length) });
        }
        var none = new List<SourceEdit>();
        List<MarkdownInlineSpans.Span> dead = UncoveredPairs(piece, edited, planned, none);
        if (dead.Count == 0) return true;
        foreach (List<MarkdownInlineSpans.Span> retained in new[] { dead, planned }) {
            var fixes = new List<SourceEdit>();
            string repaired = MarkdownInlineSpans.RepairPlannedDelimiters(retained, edited, piece.Table, fixes);
            if (repaired == null || UncoveredPairs(piece, repaired, planned, fixes).Count > 0) continue;
            ApplyMarkerFixes(edits, pairs, planned, fixes, trackAt, ref trackInto);
            return true;
        }
        return false;
    }

    static readonly MarkdownLivePreview.Style[] PlannedStyles = {
        MarkdownLivePreview.Style.Italic, MarkdownLivePreview.Style.Bold, MarkdownLivePreview.Style.Strike, MarkdownLivePreview.Style.Highlight
    };

    static int PlannedStyle(string marker) {
        return marker[0] == '~' ? 2 : marker[0] == '=' ? 3 : marker.Length == 1 ? 0 : 1;
    }

    static MarkdownLivePreview.Style TokenStyle(MarkdownLivePreview.InlineToken token) {
        switch (token.Kind) {
        case MarkdownLivePreview.InlineTokenKind.Emphasis: return MarkdownLivePreview.Style.Italic;
        case MarkdownLivePreview.InlineTokenKind.Strong: return MarkdownLivePreview.Style.Bold;
        case MarkdownLivePreview.InlineTokenKind.Strike: return MarkdownLivePreview.Style.Strike;
        case MarkdownLivePreview.InlineTokenKind.Highlight: return MarkdownLivePreview.Style.Highlight;
        case MarkdownLivePreview.InlineTokenKind.Html:
            if (token.Tag == null) return MarkdownLivePreview.Style.None;
            switch (HtmlEmphasisAlias(token.Tag.Name)) {
            case "**": return MarkdownLivePreview.Style.Bold;
            case "*": return MarkdownLivePreview.Style.Italic;
            case "~~": return MarkdownLivePreview.Style.Strike;
            case "==": return MarkdownLivePreview.Style.Highlight;
            default: return MarkdownLivePreview.Style.None;
            }
        default: return MarkdownLivePreview.Style.None;
        }
    }

    static List<MarkdownInlineSpans.Span> UncoveredPairs(InlinePiece piece, string text, List<MarkdownInlineSpans.Span> planned, List<SourceEdit> fixes) {
        bool[] delimiter = new bool[text.Length], opener = new bool[text.Length], closer = new bool[text.Length];
        var plain = new int[PlannedStyles.Length][];
        for (int k = 0; k < plain.Length; k++) plain[k] = new int[text.Length + 1];
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.CommandInlineTokens(piece.Document, text, piece.Table)) {
            if (token.Kind != MarkdownLivePreview.InlineTokenKind.Image) MarkdownInlineSpans.MarkRun(delimiter, token.Start, token.BodyStart - token.Start);
            MarkdownInlineSpans.MarkRun(delimiter, token.BodyEnd, token.End - token.BodyEnd);
            MarkdownLivePreview.Style style = TokenStyle(token);
            bool tracked = false;
            for (int k = 0; k < plain.Length; k++) {
                if ((style & PlannedStyles[k]) == 0) continue;
                tracked = true;
                plain[k][token.BodyStart]++;
                plain[k][token.BodyEnd]--;
            }
            if (!tracked) continue;
            MarkdownInlineSpans.MarkRun(opener, token.Start, token.BodyStart - token.Start);
            MarkdownInlineSpans.MarkRun(closer, token.BodyEnd, token.End - token.BodyEnd);
        }
        foreach (int[] row in plain) {
            int depth = 0, count = 0;
            for (int p = 0; p <= text.Length; p++) {
                depth += row[p];
                row[p] = count;
                if (p < text.Length && !delimiter[p] && !char.IsWhiteSpace(text[p]) && depth <= 0) count++;
            }
        }
        int[] shifts = null;
        if (fixes.Count > 0) {
            int original = text.Length;
            foreach (SourceEdit fix in fixes) original += fix.Length - fix.Text.Length;
            shifts = new int[original + 1];
            foreach (SourceEdit fix in fixes) shifts[fix.Offset + fix.Length] += fix.Text.Length - fix.Length;
            for (int i = 1; i < shifts.Length; i++) shifts[i] += shifts[i - 1];
        }
        return planned.FindAll(delegate(MarkdownInlineSpans.Span span) {
            int start = MapPastFixes(shifts, span.OpenStart), from = MapPastFixes(shifts, span.OpenStart + span.OpenLen);
            int to = MapPastFixes(shifts, span.CloseStart), end = MapPastFixes(shifts, span.CloseStart + span.CloseLen);
            int[] counts = plain[PlannedStyle(span.OpenText)];
            return from < to && (counts[to] > counts[from] || Array.IndexOf(opener, false, start, from - start) >= 0
                || Array.IndexOf(closer, false, to, end - to) >= 0);
        });
    }

    static int MapPastFixes(int[] shifts, int at) {
        return shifts == null ? at : at + shifts[at];
    }

    static void ApplyMarkerFixes(List<SourceEdit> edits, List<PlannedPair> pairs, List<MarkdownInlineSpans.Span> planned,
        List<SourceEdit> fixes, int trackAt, ref int trackInto) {
        var changes = new List<KeyValuePair<MarkPlace, SourceEdit>>();
        var byOffset = new Dictionary<int, SourceEdit>(fixes.Count);
        foreach (SourceEdit fix in fixes) byOffset.Add(fix.Offset, fix);
        for (int i = 0; i < pairs.Count; i++) {
            SourceEdit fix;
            if (byOffset.TryGetValue(planned[i].OpenStart, out fix)) changes.Add(new KeyValuePair<MarkPlace, SourceEdit>(pairs[i].Open, fix));
            if (byOffset.TryGetValue(planned[i].CloseStart, out fix)) changes.Add(new KeyValuePair<MarkPlace, SourceEdit>(pairs[i].Close, fix));
        }
        var indices = new Dictionary<int, int>(edits.Count);
        for (int i = 0; i < edits.Count; i++) {
            int key = edits[i].Length == 0 ? edits[i].Offset : ~edits[i].Offset;
            if (!indices.ContainsKey(key)) indices.Add(key, i);
        }
        changes.Sort((x, y) => y.Key.Into.CompareTo(x.Key.Into));
        int tracked = trackInto;
        foreach (KeyValuePair<MarkPlace, SourceEdit> change in changes) {
            MarkPlace mark = change.Key;
            SourceEdit fix = change.Value;
            int found;
            if (!mark.Inserted) {
                if (indices.TryGetValue(~mark.At, out found)) edits[found] = new SourceEdit(mark.At, edits[found].Length, fix.Text);
                else {
                    indices.Add(~mark.At, edits.Count);
                    edits.Add(new SourceEdit(mark.At, fix.Length, fix.Text));
                }
                continue;
            }
            found = indices[mark.At];
            edits[found] = new SourceEdit(mark.At, 0, edits[found].Text.Remove(mark.Into, fix.Length).Insert(mark.Into, fix.Text));
            if (mark.At == trackAt && mark.Into < tracked) trackInto += fix.Text.Length - fix.Length;
        }
    }
    #endregion

    #region ToggleInline
    internal static CommandResult ToggleInline(TextDocument document, int selectionStart, int selectionLength, string marker, bool trackClosedEdge = true) {
        if (selectionLength > 0 && Validate(document, selectionStart, selectionLength) && IsKnownMarker(marker)) {
            CommandResult plain = PlainInlineRows(document, selectionStart, selectionStart + selectionLength, marker);
            if (plain != null) return plain;
        }
        CommandResult result = ToggleInlineCore(document, selectionStart, selectionLength, marker, trackClosedEdge, null, false);
        if (result == null || RemovalOpensFence(document, result)) return null;
        return selectionLength > 0 ? result.CompactRows(document) : result;
    }

    static CommandResult PlainInlineRows(TextDocument document, int start, int end, string marker) {
        DocumentLine first = document.GetLineByOffset(start), last = document.GetLineByOffset(end - 1);
        int origin = first.Offset;
        if (first == last || start > origin + marker.Length || end < last.EndOffset - marker.Length) return null;
        if (origin != 0 && MarkdownLivePreview.StructuralBlockAt(document, first,
            MarkdownLivePreview.CommandBlockScanLimit).BlocksStructuralEditing) return null;
        bool isolated = origin == 0 && last.Offset + last.TotalLength == document.TextLength;
        string source = document.GetText(origin, isolated ? document.TextLength : last.EndOffset - origin);
        RowSplice splice = null;
        int width = marker.Length, delta = 0, pos = 0, selectedStart = 0, selectedEnd = 0;
        bool remove = false, merged = false;
        bool stars = marker == "*" || marker == "**";
        for (DocumentLine line = first; ; line = line.NextLine) {
            int a = pos, b = pos + line.Length;
            if (line.Length > MarkdownLivePreview.ParseLimit - 2 * width) return null;
            while (a < b && (source[a] == ' ' || source[a] == '\t')) a++;
            while (a < b && (source[b - 1] == ' ' || source[b - 1] == '\t')) b--;
            if (a == b) {
                if (!isolated) return null;
                if (line == last) break;
                pos += line.TotalLength;
                continue;
            }
            bool wrapped = b - a > 2 * width &&
                string.CompareOrdinal(source, a, marker, 0, width) == 0 &&
                string.CompareOrdinal(source, b - width, marker, 0, width) == 0;
            if (splice == null) {
                remove = wrapped;
                selectedStart = origin + a + (remove ? 0 : width);
                splice = new RowSplice(2 * (last.LineNumber - first.LineNumber + 1), remove ? width : 0, remove ? 0 : width);
            } else if (remove != wrapped) return null;
            int left = a + (remove ? width : 0), right = b - (remove ? width : 0);
            if (line == first && start != origin && (!remove || start != origin + left)) return null;
            if (line == last && end < last.EndOffset && (!remove || end != origin + right)) return null;
            if (!char.IsLetterOrDigit(source[left]) || char.IsWhiteSpace(source[right - 1])) return null;
            int open = -1, codeClose = -1;
            bool started = false, extend = stars && char.IsLetterOrDigit(source[right - 1]);
            for (int i = left + 1; i < right; i++) {
                char c = source[i];
                if (extend && c == '`' && open < 0) {
                    if (i == codeClose) codeClose = -1;
                    else {
                        int run, budget = right - i;
                        if (!MarkdownLivePreview.MatchCodeSpan(source, i, right, ref budget, out run, out codeClose) || run != 1) return null;
                    }
                    continue;
                }
                if (extend && !remove && c == '*' && codeClose < 0) {
                    int after = i + width;
                    if (after >= right || (width == 2 && source[i + 1] != '*')) return null;
                    if (open < 0) {
                        if (!char.IsWhiteSpace(source[i - 1]) || !char.IsLetterOrDigit(source[after])) return null;
                        open = i;
                    } else {
                        if (!char.IsLetterOrDigit(source[i - 1]) || !char.IsWhiteSpace(source[after]) ||
                            !MarkdownLivePreview.StarCanFlank(source, open, width, i, width)) return null;
                        if (!started) splice.Append(source, a, 0, marker);
                        started = true;
                        splice.Append(source, open, width, "");
                        splice.Append(source, i, width, "");
                        delta -= 2 * width;
                        merged = true;
                        open = -1;
                    }
                    i = after - 1;
                    continue;
                }
                if (c == '.' && char.IsLetter(source[left])) continue;
                if (c != ' ' && c != '\t' && c != '-' && c != ',' && c != '!' && c != '?' && !char.IsLetterOrDigit(c)) return null;
            }
            if (open >= 0 || codeClose >= 0) return null;
            if (!started) splice.Append(source, a, remove ? width : 0, remove ? "" : marker);
            splice.Append(source, right, remove ? width : 0, remove ? "" : marker);
            selectedEnd = origin + right + delta + (remove ? -width : width);
            delta += remove ? -2 * width : 2 * width;
            if (line == last) break;
            pos += line.TotalLength;
        }
        if (splice == null) return null;
        if (merged) {
            if (selectedStart != start + width) selectedStart = start;
            if (selectedEnd != end + delta - width) selectedEnd = end + delta;
        }
        return splice.Finish(document, source, selectedStart, selectedEnd - selectedStart, isolated, origin);
    }

    static CommandResult ToggleInlineCore(TextDocument document, int selectionStart, int selectionLength, string marker, bool trackClosedEdge, List<LineSegment> codeLiterals, bool table, TextDocument referenceSource = null) {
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
        if (caretOnly && IsStrictlyInsideWord(document, selectionStart))
            insideWord = ExpandWord(document, selectionStart, out wordStart, out wordEnd);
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
        List<LineSegment> segments = InlineSegments(document, selectionStart, selectionLength);
        if (segments.Count == 0) return null;
        bool htmlEmphasis = true;
        foreach (LineSegment segment in segments) {
            string text = document.GetText(segment.PieceStart, segment.PieceEnd - segment.PieceStart);
            segment.Piece = new InlinePiece(referenceSource ?? document, text, segment.PieceStart, table || segment.Table, htmlEmphasis);
        }
        bool replacedOpposite;
        CommandResult exclusive = ReplaceOppositeInline(document, segments, marker, insideWord ? caret : -1, out replacedOpposite);
        if (replacedOpposite) return exclusive;
        bool labelHandled;
        CommandResult labelResult = ToggleLinkLabelStyle(document, segments, selectionStart, selectionLength, preStart, preEnd, marker, caretOnly, insideWord, caret, out labelHandled);
        if (labelHandled) return labelResult;
        bool wholeSelection;
        CommandResult emphasis = ToggleEmphasisSelection(document, segments, selectionStart, selectionLength, marker, out wholeSelection);
        if (wholeSelection) {
            if (emphasis == null) return null;
            if (insideWord) {
                emphasis.SelectionStart = MapCaretThroughEdits(emphasis.Edits, caret);
                emphasis.SelectionLength = 0;
            }
            emphasis.SortEdits();
            return emphasis;
        }

        return ApplyInlinePlans(document, BuildInlinePlans(segments, marker), marker, insideWord ? caret : -1, codeLiterals, table, false);
    }

    static CommandResult ApplyInlinePlans(TextDocument document, List<InlinePlan> plans, string marker, int caret,
        List<LineSegment> codeLiterals, bool table, bool forceApply) {
        if (plans == null) return null;
        bool any = false;
        bool allWrapped = !forceApply;
        for (int i = 0; i < plans.Count; i++) {
            InlinePlan plan = plans[i];
            if (plan.S >= plan.E) continue;
            any = true;
            if (!plan.Wrapped) allWrapped = false;
        }
        if (!any) return null;
        bool codeParts = allWrapped && marker == "`" && caret < 0;

        CommandResult result = new CommandResult();
        int delta = 0;
        int firstStart = -1;
        int lastEnd = 0;
        for (int i = 0; i < plans.Count; i++) {
            InlinePlan plan = plans[i];
            if (plan.S >= plan.E) continue;
            if (allWrapped && marker == "`") {
                if (codeParts && plan.Runs == null) {
                    CommandResult part;
                    CodePartKind kind = UnwrapCodePart(document, plan, out part);
                    if (kind == CodePartKind.Refuse) return null;
                    if (kind == CodePartKind.Skip) continue;
                    if (kind == CodePartKind.Partial) {
                        AppendSegment(result, part, ref delta, ref firstStart, ref lastEnd);
                        continue;
                    }
                }
                int leftLength = plan.LeftEnd - plan.LeftStart;
                int rightLength = plan.RightEnd - plan.RightStart;
                plan.Unwrapped = true;
                result.Add(plan.LeftStart, leftLength, string.Empty);
                delta -= leftLength;
                int contentStart = plan.ContentStart + delta;
                int contentEnd = contentStart + (plan.ContentEnd - plan.ContentStart);
                if (firstStart < 0) firstStart = contentStart;
                lastEnd = contentEnd;
                result.Add(plan.RightStart, rightLength, string.Empty);
                delta -= rightLength;
            } else if (!plan.Wrapped && marker == "`") {
                CommandResult code = WrapCodePlan(document, plan, codeLiterals, table);
                if (code == null) return null;
                AppendSegment(result, code, ref delta, ref firstStart, ref lastEnd);
            } else if (allWrapped || !plan.Wrapped) {
                CommandResult part = PlanPieceMarkers(document, plans, marker, allWrapped, ref i);
                if (part == null) return null;
                AppendSegment(result, part, ref delta, ref firstStart, ref lastEnd);
            } else {
                int contentStart = plan.ContentStart + delta;
                int contentEnd = contentStart + (plan.ContentEnd - plan.ContentStart);
                if (firstStart < 0) firstStart = contentStart;
                lastEnd = contentEnd;
            }
        }
        if (allWrapped && result.Edits.Count == 0) return null;

        result.SortEdits();
        if (allWrapped && RemovalOpensFence(document, result)) return null;
        if (caret >= 0) {
            result.SelectionStart = MapCaretThroughEdits(result.Edits, caret);
            result.SelectionLength = 0;
        } else {
            result.SelectionStart = firstStart;
            result.SelectionLength = lastEnd - firstStart;
        }
        if (marker == "`" && !SettleCodePlans(plans, result)) return null;
        return result;
    }

    static PlannedPair InsertedCodePair(int open, int close, string trail) {
        int pad = trail[0] == ' ' ? 1 : 0;
        return new PlannedPair { Open=MarkInto(open, 0), Close=MarkInto(close, pad), Length=trail.Length - pad };
    }

    static bool PreserveReferenceLabels(InlinePiece piece, List<SourceEdit> edits, Action<SourceEdit, int> added = null) {
        if (edits.Count == 0 || piece.Text.IndexOf('[') < 0 || !piece.Links.Exists(link => link.Reference && !link.UnresolvedReference)) return true;
        SourceEdit[] ordered = AscendingEdits(edits);
        string projected = ApplyOrderedEdits(piece.Text, piece.Start, ordered, 0, ordered.Length);
        foreach (var link in CommandSpans(piece.Document, piece.Start, piece.Text, piece.Table)) {
            if (link.ReferenceLabel == null) continue;
            int labelStart = piece.Start + link.OpenStart + link.OpenLen, labelEnd = piece.Start + link.CloseStart;
            int from = MapPosition(ordered, labelStart, false) - piece.Start;
            int to = MapPosition(ordered, labelEnd, true) - piece.Start;
            if (from < 0 || to < from || to > projected.Length) return false;
            string closer = MarkdownInlineSpans.ReferenceCloser(link, projected.Substring(from, to - from), piece.Table);
            if (closer == null) continue;
            int existing = edits.FindIndex(e => e.Offset == labelEnd && e.Length > 0);
            if (existing >= 0) {
                if (edits[existing].Length != link.CloseLen || !edits[existing].Text.EndsWith(closer, StringComparison.Ordinal)) return false;
                continue;
            }
            var preserve = new SourceEdit(labelEnd, link.CloseLen, closer);
            edits.Add(preserve);
            if (added != null) added(preserve, piece.Start + to + link.CloseLen);
        }
        return true;
    }

    static bool SettleCodePlans(List<InlinePlan> plans, CommandResult result) {
        SourceEdit[] all = AscendingEdits(result.Edits);
        int index = 0, priorShift = 0, start = result.SelectionStart, end = start + result.SelectionLength;
        foreach (var group in plans.GroupBy(plan => plan.Piece)) {
            InlinePiece piece = group.Key;
            int first = index;
            while (index < all.Length && all[index].Offset <= piece.End) index++;
            if (index == first) continue;
            var edits = new List<SourceEdit>();
            for (int i = first; i < index; i++) edits.Add(all[i]);
            Action<SourceEdit, int> added = delegate(SourceEdit preserve, int at) {
                int extra = preserve.Text.Length - preserve.Length;
                if (priorShift + at <= start) result.SelectionStart += extra;
                else if (priorShift + at <= end) result.SelectionLength += extra;
                result.Edits.Add(preserve);
            };
            if (!PreserveReferenceLabels(piece, edits, added)) return false;
            int beforeGuards = edits.Count;
            if (!GuardLinkOpeners(piece, edits, group)) return false;
            if (edits.Count > beforeGuards) {
                SourceEdit[] original = edits.GetRange(0, index - first).ToArray();
                for (int i = beforeGuards; i < edits.Count; i++)
                    added(edits[i], MapPosition(original, edits[i].Offset + edits[i].Length, true));
            }
            for (int i = first; i < index; i++) priorShift += all[i].Text.Length - all[i].Length;
            SourceEdit[] ordered = AscendingEdits(edits);
            var shifts = new int[ordered.Length + 1];
            var changed = new HashSet<int>();
            for (int i = 0; i < ordered.Length; i++) {
                SourceEdit edit = ordered[i];
                shifts[i + 1] = shifts[i] + edit.Text.Length - edit.Length;
                if (edit.Length > 0) changed.Add(edit.Offset);
            }
            var expected = new Dictionary<int, InlineRun>();
            var released = new List<LineSegment>();
            foreach (InlineRun run in piece.Runs) {
                if (!run.Code || changed.Contains(piece.Start + run.OpenStart)) continue;
                int open = PlannedOffset(piece, ordered, shifts, MarkAt(piece.Start + run.OpenStart));
                int close = PlannedOffset(piece, ordered, shifts, MarkAt(piece.Start + run.CloseStart));
                expected[open] = new InlineRun { CloseStart=close, CloseEnd=close + run.CloseEnd - run.CloseStart };
            }
            foreach (InlinePlan plan in group) {
                if (plan.Unwrapped) released.Add(new LineSegment {
                    Start=PlannedOffset(piece, ordered, shifts, MarkAt(plan.ContentStart)),
                    End=PlannedOffset(piece, ordered, shifts, MarkInto(plan.ContentEnd, 0)) });
                foreach (PlannedPair pair in new[] { plan.CodePair, plan.RightFragment }) {
                    if (pair == null) continue;
                    int open = PlannedOffset(piece, ordered, shifts, pair.Open);
                    int close = PlannedOffset(piece, ordered, shifts, pair.Close);
                    expected[open] = new InlineRun { CloseStart=close, CloseEnd=close + pair.Length };
                }
            }
            string edited = ApplyOrderedEdits(piece.Text, piece.Start, ordered, 0, ordered.Length);
            foreach (InlineRun run in InlineRuns(piece.Document, edited, piece.Table)) {
                if (!run.Code) continue;
                InlineRun wanted;
                if (!expected.TryGetValue(run.OpenStart, out wanted)) {
                    if (released.Exists(range => range.Start <= run.OpenStart && run.CloseEnd <= range.End)) continue;
                    return false;
                }
                if (wanted.CloseStart != run.CloseStart || wanted.CloseEnd != run.CloseEnd) return false;
                expected.Remove(run.OpenStart);
            }
            if (expected.Count != 0) return false;
        }
        if (index != all.Length || !CoalesceEdits(result.Edits)) return false;
        result.SortEdits();
        return true;
    }

    static CommandResult PlanPieceMarkers(TextDocument document, List<InlinePlan> plans, string marker, bool remove, ref int index) {
        var result = new CommandResult();
        InlinePiece piece = plans[index].Piece;
        var pairs = new List<PlannedPair>();
        var removed = new HashSet<int>();
        int start = remove ? plans[index].ContentStart : plans[index].S, end = start;
        for (int i = index; i < plans.Count && plans[i].Piece == piece; i++) {
            index = i;
            InlinePlan plan = plans[i];
            if (plan.S >= plan.E) continue;
            end = plan.Wrapped ? plan.ContentEnd : plan.E;
            if (remove) {
                result.Add(plan.LeftStart, plan.LeftEnd - plan.LeftStart, string.Empty);
                result.Add(plan.RightStart, plan.RightEnd - plan.RightStart, string.Empty);
                removed.Add(plan.LeftStart - piece.Start);
            }
            if (plan.Wrapped) continue;
            string lead = marker;
            if (EditCreatesFence(document, plan.S, plan.E, lead, marker, true)) {
                if (marker != "~~" || !StartsWithText(document, plan.S, plan.E, marker)
                    || EditCreatesFence(document, plan.S, plan.E, string.Empty, marker, true)) return null;
                lead = string.Empty;
            }
            if (lead.Length > 0) result.Add(plan.S, 0, lead);
            result.Add(plan.E, 0, marker);
            PlanPair(pairs, marker, lead.Length > 0 ? MarkInto(plan.S, 0) : MarkAt(plan.S), MarkInto(plan.E, 0));
        }
        pairs.AddRange(KeptPairs(piece, removed));
        if (!SettleInlineEdits(piece, result.Edits, pairs)) return null;
        SourceEdit[] ordered = AscendingEdits(result.Edits);
        result.SelectionStart = MapPosition(ordered, start, true);
        result.SelectionLength = MapPosition(ordered, end, false) - result.SelectionStart;
        return result;
    }

    enum CodePartKind { Whole, Partial, Skip, Refuse }

    static CodePartKind UnwrapCodePart(TextDocument document, InlinePlan plan, out CommandResult result) {
        result = null;
        int s = Math.Max(plan.SelS, plan.ContentStart), e = Math.Min(plan.SelE, plan.ContentEnd);
        if (s >= e) return CodePartKind.Skip;
        if (s == plan.ContentStart && e == plan.ContentEnd) return CodePartKind.Whole;
        int leftEnd = s, rightStart = e;
        while (leftEnd > plan.ContentStart && char.IsWhiteSpace(document.GetCharAt(leftEnd - 1))) leftEnd--;
        while (rightStart < plan.ContentEnd && char.IsWhiteSpace(document.GetCharAt(rightStart))) rightStart++;
        string left = document.GetText(plan.ContentStart, leftEnd - plan.ContentStart);
        string right = document.GetText(rightStart, plan.ContentEnd - rightStart);
        if (left.Trim('`').Length == 0 && right.Trim('`').Length == 0) return CodePartKind.Whole;
        var part = new CommandResult();
        string lead, trail;
        int shift = 0;
        if (left.Length > 0) {
            CodeDelimiters(left, out lead, out trail, true);
            plan.CodePair = InsertedCodePair(plan.LeftStart, leftEnd, trail);
            part.Add(plan.LeftStart, plan.ContentStart - plan.LeftStart, lead);
            part.Add(leftEnd, 0, trail);
            shift = lead.Length - (plan.ContentStart - plan.LeftStart) + trail.Length;
        } else {
            part.Add(plan.LeftStart, plan.ContentStart - plan.LeftStart, string.Empty);
            shift = plan.LeftStart - plan.ContentStart;
        }
        if (right.Length > 0) {
            int slashes = 0;
            for (int k = rightStart - 1; k >= s && document.GetCharAt(k) == '\\'; k--) slashes++;
            if (slashes == rightStart - s && left.Length == 0 && s == plan.ContentStart) {
                int lineStart = document.GetLineByOffset(plan.LeftStart).Offset;
                for (int k = plan.LeftStart - 1; k >= lineStart && document.GetCharAt(k) == '\\'; k--) slashes++;
            }
            if ((slashes & 1) == 1) return CodePartKind.Refuse;
            CodeDelimiters(right, out lead, out trail, true);
            plan.RightFragment = InsertedCodePair(rightStart, plan.ContentEnd, trail);
            part.Add(rightStart, 0, lead);
            part.Add(plan.ContentEnd, plan.RightEnd - plan.ContentEnd, trail);
        } else part.Add(plan.ContentEnd, plan.RightEnd - plan.ContentEnd, string.Empty);
        int exposed = 0;
        if (left.Length > 0 && leftEnd == s && document.GetCharAt(s) == '`') {
            part.Add(s, 1, "\\`");
            exposed++;
        }
        if (right.Length > 0 && rightStart == e && document.GetCharAt(e - 1) == '`' && (e - s > 1 || exposed == 0)) {
            part.Add(e - 1, 1, "\\`");
            exposed++;
        }
        if (RemovalOpensFence(document, part) || !CoalesceEdits(part.Edits)) return CodePartKind.Refuse;
        part.SortEdits();
        part.SelectionStart = s + shift;
        part.SelectionLength = e - s + exposed;
        result = part;
        return CodePartKind.Partial;
    }

    static void AppendSegment(CommandResult result, CommandResult part, ref int delta, ref int first, ref int last) {
        if (first < 0) first = part.SelectionStart + delta;
        last = part.SelectionStart + part.SelectionLength + delta;
        foreach (SourceEdit edit in part.Edits) {
            result.Edits.Add(edit);
            delta += edit.Text.Length - edit.Length;
        }
    }

    internal static bool CaretAfterClosedHighlight(TextDocument document, int caret) {
        if (document == null || caret <= 0 || caret > document.TextLength) return false;
        DocumentLine line = document.GetLineByOffset(caret);
        InlinePiece piece = ResolveInlinePiece(document, line, caret, MarkdownLivePreview.KeystrokeBlockScanLimit);
        if (piece == null) return false;
        int point = caret - piece.Start;
        foreach (InlineRun run in piece.Runs) {
            if (run.Code || !IsStyleRun(piece.Text, run, "==")) continue;
            if (point == run.CloseEnd) return true;
        }
        return false;
    }

    static InlinePiece ResolveInlinePiece(TextDocument document, DocumentLine line, int offset, int maxScanLines) {
        int start, end;
        bool table;
        if (!TryResolvePiece(document, line, offset, maxScanLines, out start, out end, out table)) return null;
        return new InlinePiece(document, document.GetText(start, end - start), start, table, true);
    }

    static int SnapHighlightEdge(InlinePiece piece, int at, bool opening) {
        if (piece == null) return at;
        foreach (InlineRun run in piece.Runs) {
            if (run.Code || !IsStyleRun(piece.Text, run, "==")) continue;
            int a = piece.Start + (opening ? run.OpenStart : run.CloseStart);
            int b = piece.Start + (opening ? run.OpenEnd : run.CloseEnd);
            if (at > a && at < b) return opening ? a : b;
        }
        return at;
    }

    static void SnapHighlightEdges(TextDocument document, ref int start, ref int length) {
        if (length <= 0) return;
        int end = start + length;
        start = SnapHighlightEdge(ResolveInlinePiece(document, document.GetLineByOffset(start), start, MarkdownLivePreview.CommandBlockScanLimit), start, true);
        end = SnapHighlightEdge(ResolveInlinePiece(document, document.GetLineByOffset(end), end, MarkdownLivePreview.CommandBlockScanLimit), end, false);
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

    enum OppositeOutcome { Skip, Changed, Refuse }

    static CommandResult ReplaceOppositeInline(TextDocument document, List<LineSegment> segments, string marker, int caret, out bool handled) {
        handled = false;
        if (marker != "==" && marker != "`") return null;
        var changes = new List<CommandResult>();
        foreach (LineSegment segment in segments) {
            CommandResult change;
            OppositeOutcome outcome = ReplaceOppositeSegment(document, segment, marker, caret, out change);
            if (outcome != OppositeOutcome.Skip) handled = true;
            if (outcome == OppositeOutcome.Refuse) return null;
            changes.Add(change);
        }
        if (!handled) return null;
        var result = new CommandResult();
        int delta = 0, first = -1, last = 0;
        for (int i = 0; i < segments.Count; i++) {
            CommandResult change = changes[i];
            if (change == null) {
                LineSegment segment = segments[i];
                var single = new List<LineSegment> { segment };
                if (marker == "==" && segment.Piece.Spans.Exists(span => span.Opaque &&
                    segment.Start >= segment.PieceStart + span.OpenStart && segment.End <= segment.PieceStart + span.CloseEnd)) continue;
                bool planned;
                change = ToggleEmphasisSelection(document, single, segment.Start, segment.End - segment.Start, marker, out planned, true);
                if (!planned) {
                    List<InlinePlan> plans = BuildInlinePlans(single, marker);
                    if (plans != null && plans.Count == 0) continue;
                    change = ApplyInlinePlans(document, plans, marker, -1, null, segment.Table, true);
                }
                if (change == null) return null;
            }
            AppendSegment(result, change, ref delta, ref first, ref last);
        }
        if (result.Edits.Count == 0) return null;
        result.KeepMarks = true;
        result.SelectionStart = first;
        result.SelectionLength = Math.Max(0, last - first);
        result.SortEdits();
        return result;
    }

    static OppositeOutcome ReplaceOppositeSegment(TextDocument document, LineSegment segment, string marker, int caret, out CommandResult change) {
        change = null;
        InlinePiece piece = segment.Piece;
        if (piece == null || !piece.Runs.Exists(run => OppositeRun(piece, run, marker, segment.Start, segment.End))) return OppositeOutcome.Skip;
        string before = "x " + piece.Text;
        var projected = new TextDocument(before);
        var projection = new InlinePiece(piece.Document, before, 0, piece.Table, piece.HtmlEmphasis);
        int a = 2 + segment.Start - piece.Start, b = 2 + segment.End - piece.Start;
        if (marker == "==") WidenToCodeRun(projection, 0, ref a, ref b);
        else {
            a = SnapHighlightEdge(projection, a, true); b = SnapHighlightEdge(projection, b, false);
            WidenToHtmlCode(projection, 0, ref a, ref b);
        }
        var part = new EmphasisPart { Start=a, End=b, Piece=projection };
        var codeLiterals = marker == "`" ? new List<LineSegment>() : null;
        var remove = new CommandResult();
        foreach (InlineRun run in projection.Runs) {
            if (!OppositeRun(projection, run, marker, a, b)) continue;
            if (run.Code) {
                var plan = new InlinePlan();
                DescribeParsedCode(before, 0, run, plan);
                int innerStart = plan.ContentStart;
                int innerEnd = plan.ContentEnd;
                remove.Add(run.OpenStart, innerStart - run.OpenStart, "");
                remove.Add(innerEnd, run.CloseEnd - innerEnd, "");
                for (int p = innerStart; p < innerEnd; p++) {
                    char c = before[p];
                    if (piece.Table && c == '\\' && p + 1 < innerEnd && before[p + 1] == '|') { p++; continue; }
                    string literal = c == '&' ? "&amp;" : c == '<' ? "&lt;" : c == '>' ? "&gt;"
                        : ("\\`*_~[]=^$:".IndexOf(c) >= 0 || (piece.Table && c == '|')) ? "\\" + c : null;
                    if (literal != null) remove.Add(p, 1, literal);
                }
            } else {
                part.Runs.Add(run);
                codeLiterals.Add(new LineSegment { Start=Math.Max(a, run.OpenEnd), End=Math.Min(b, run.CloseStart) });
            }
        }
        if (!RemoveEmphasisPart(part, remove) || remove.Edits.Count == 0 ||
            !SettleInlineEdits(projection, remove.Edits, new List<PlannedPair>()) || !CoalesceEdits(remove.Edits)) return OppositeOutcome.Refuse;
        if (codeLiterals != null && codeLiterals.Count > 0) {
            SourceEdit[] ordered = AscendingEdits(remove.Edits);
            foreach (LineSegment range in codeLiterals) {
                range.Start = MapPosition(ordered, range.Start, true);
                range.End = MapPosition(ordered, range.End, false);
            }
        }
        FinishSelection(remove, a, b);
        int mappedCaret = caret >= piece.Start && caret <= piece.End ? MapCaretThroughEdits(remove.Edits, 2 + caret - piece.Start) : -1;
        foreach (SourceEdit edit in remove.Edits) projected.Replace(edit.Offset, edit.Length, edit.Text);
        a = remove.SelectionStart; b = a + remove.SelectionLength;
        MarkdownLivePreview.LineInfo parsed = MarkdownLivePreview.ParseCommandInlineText(piece.Document, projected.Text, piece.Table);
        MarkdownLivePreview.Style wanted = marker == "==" ? MarkdownLivePreview.Style.Highlight : MarkdownLivePreview.Style.Code;
        bool already = SelectionHasInlineStyle(parsed, a, b, wanted);
        CommandResult apply = already ? null : ToggleInlineCore(projected, a, b - a, marker, true, codeLiterals, piece.Table, piece.Document);
        if (!already && apply == null) return OppositeOutcome.Refuse;
        if (apply != null) {
            if (mappedCaret >= 0) mappedCaret = codeLiterals == null ? MapCaretThroughEdits(apply.Edits, mappedCaret)
                : MapPosition(AscendingEdits(apply.Edits), mappedCaret, true);
            foreach (SourceEdit edit in apply.Edits) projected.Replace(edit.Offset, edit.Length, edit.Text);
            a = apply.SelectionStart; b = a + apply.SelectionLength;
        }
        string changed = projected.GetText(2, projected.TextLength - 2);
        if (changed == piece.Text) return OppositeOutcome.Refuse;
        change = new CommandResult();
        AddMinimalReplace(change, piece.Start, piece.Text, changed);
        change.KeepMarks = true;
        change.SelectionStart = piece.Start + (mappedCaret >= 0 ? mappedCaret : a) - 2;
        change.SelectionLength = mappedCaret >= 0 ? 0 : b - a;
        return OppositeOutcome.Changed;
    }

    static void AddMinimalReplace(CommandResult result, int offset, string before, string after) {
        int prefix = 0;
        int minLen = Math.Min(before.Length, after.Length);
        while (prefix < minLen && before[prefix] == after[prefix]) prefix++;
        int suffix = 0;
        while (suffix < minLen - prefix && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;
        result.Add(offset + prefix, before.Length - prefix - suffix, after.Substring(prefix, after.Length - prefix - suffix));
    }

    static bool OppositeRun(InlinePiece piece, InlineRun run, string marker, int start, int end) {
        return (marker == "==" ? run.Code : !run.Code && IsStyleRun(piece.Text, run, "=="))
            && start < piece.Start + run.CloseStart && end > piece.Start + run.OpenEnd;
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
                    int semicolon = MarkdownPlainText.FindEntityEnd(body, p, end);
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

    static CommandResult ToggleLinkLabelStyle(TextDocument document, List<LineSegment> segments, int start, int length, int preStart, int preEnd, string marker, bool caretOnly, bool insideWord, int caret, out bool handled) {
        handled = false;
        if (marker == "`" || length <= 0 || segments.Count != 1) return null;
        InlinePiece piece = segments[0].Piece;
        string text = piece.Text;
        int labelClose = -1;
        int open = start - piece.Start;
        foreach (LinkSpan candidate in piece.Links) {
            if (candidate.Start == open && candidate.End == open + length && candidate.LabelEnd >= 0) {
                labelClose = candidate.LabelEnd;
                break;
            }
        }
        if (labelClose < 0) return null;
        string label = text.Substring(open + 1, labelClose - open - 1);
        int labelAt = start + 1;
        List<InlineRun> styled = new List<InlineRun>();
        foreach (InlineRun run in InlineRuns(piece.Document, label, piece.Table, piece.HtmlEmphasis)) {
            if (!run.Code && IsStyleRun(label, run, marker)) styled.Add(run);
        }
        if (styled.Count == 0) return null;
        InlinePlan outer = new InlinePlan();
        outer.S = start;
        outer.E = start + length;
        DescribeWrap(text, piece.Start, piece.Runs, start, start + length, marker, outer);
        bool keepCaret = caretOnly && (insideWord || !CaretTouchesWord(document, caret));
        CommandResult result = new CommandResult();
        var dropped = new HashSet<int>();
        for (int i = 0; i < styled.Count; i++) dropped.Add(open + 1 + styled[i].OpenStart);
        if (outer.Wrapped) {
            result.Add(outer.LeftStart, outer.LeftEnd - outer.LeftStart, string.Empty);
            for (int i = 0; i < styled.Count; i++) {
                result.Add(labelAt + styled[i].OpenStart, styled[i].OpenEnd - styled[i].OpenStart, string.Empty);
                result.Add(labelAt + styled[i].CloseStart, styled[i].CloseEnd - styled[i].CloseStart, string.Empty);
            }
            result.Add(outer.RightStart, outer.RightEnd - outer.RightStart, string.Empty);
            dropped.Add(outer.LeftStart - piece.Start);
            handled = true;
            if (!SettleInlineEdits(piece, result.Edits, KeptPairs(piece, dropped))) return null;
            if (keepCaret) {
                result.SortEdits();
                result.SelectionStart = MapCaretThroughEdits(result.Edits, caret);
                result.SelectionLength = 0;
            } else {
                FinishSelection(result, start, start + length);
            }
            return result;
        }
        foreach (InlineRun run in piece.Runs) {
            if (run.Code || !IsStyleRun(text, run, marker) || run.OpenEnd > open || run.CloseStart < open + length) continue;
            bool splitHandled;
            handled = true;
            CommandResult split = ToggleEmphasisSelection(document, segments, start, length, marker, out splitHandled);
            if (split == null) return null;
            for (int i = 0; i < styled.Count; i++) {
                split.Add(labelAt + styled[i].OpenStart, styled[i].OpenEnd - styled[i].OpenStart, string.Empty);
                split.Add(labelAt + styled[i].CloseStart, styled[i].CloseEnd - styled[i].CloseStart, string.Empty);
            }
            if (!CoalesceEdits(split.Edits) || !SettleInlineEdits(piece, split.Edits, new List<PlannedPair>())) return null;
            if (keepCaret) {
                split.SortEdits();
                split.SelectionStart = MapCaretThroughEdits(split.Edits, caret);
                split.SelectionLength = 0;
            } else {
                FinishSelection(split, start, start + length);
            }
            return split;
        }
        List<InlineRun> active = new List<InlineRun>();
        for (int i = 0; i < styled.Count; i++) {
            bool inside = caretOnly
                ? (labelAt + styled[i].OpenEnd <= preStart && preEnd <= labelAt + styled[i].CloseStart)
                : (labelAt + styled[i].OpenStart <= preStart && preEnd <= labelAt + styled[i].CloseEnd);
            if (inside) active.Add(styled[i]);
        }
        if (active.Count == 0 && LabelFullyStyled(piece.Document, label, styled, piece.Table)) active = styled;
        if (active.Count > 0) {
            var removed = new HashSet<int>();
            for (int i = 0; i < active.Count; i++) {
                result.Add(labelAt + active[i].OpenStart, active[i].OpenEnd - active[i].OpenStart, string.Empty);
                result.Add(labelAt + active[i].CloseStart, active[i].CloseEnd - active[i].CloseStart, string.Empty);
                removed.Add(open + 1 + active[i].OpenStart);
            }
            handled = true;
            if (!SettleInlineEdits(piece, result.Edits, KeptPairs(piece, removed))) return null;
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
        handled = true;
        result.Add(start, 0, marker);
        for (int i = 0; i < styled.Count; i++) {
            result.Add(labelAt + styled[i].OpenStart, styled[i].OpenEnd - styled[i].OpenStart, string.Empty);
            result.Add(labelAt + styled[i].CloseStart, styled[i].CloseEnd - styled[i].CloseStart, string.Empty);
        }
        result.Add(start + length, 0, marker);
        List<PlannedPair> pairs = KeptPairs(piece, dropped);
        PlanPair(pairs, marker, MarkInto(start, 0), MarkInto(start + length, 0));
        if (!SettleInlineEdits(piece, result.Edits, pairs)) return null;
        if (keepCaret) {
            result.SortEdits();
            result.SelectionStart = MapCaretThroughEdits(result.Edits, caret);
            result.SelectionLength = 0;
        } else {
            FinishSelection(result, start, start + length);
        }
        return result;
    }

    static bool LabelFullyStyled(TextDocument document, string label, List<InlineRun> styled, bool table) {
        bool[] markers = InlineMarkerMask(document, label, table);
        foreach (InlineRun run in styled) MarkdownInlineSpans.MarkRun(markers, run.OpenStart, run.CloseEnd - run.OpenStart);
        return VisibleContentCount(label, markers, 0, label.Length) == 0;
    }

    static bool IsKnownMarker(string marker) {
        return marker == "**" || marker == "*" || marker == "~~" || marker == "==" || marker == "`";
    }

    static List<InlinePlan> BuildInlinePlans(List<LineSegment> segments, string marker) {
        List<InlinePlan> plans = new List<InlinePlan>();
        foreach (LineSegment segment in segments) {
            if (marker == "`") CodePlansAroundMarkup(plans, segment);
            else AddInlinePlan(plans, segment.Piece, segment.Start, segment.End, marker);
        }
        return MergeInlinePlans(plans, marker);
    }

    static void AddInlinePlan(List<InlinePlan> plans, InlinePiece piece, int a, int b, string marker) {
        int offset = piece.Start;
        WidenToCodeRun(piece, offset, ref a, ref b);
        while (a < b && char.IsWhiteSpace(piece.Text[a - offset])) a++;
        while (b > a && char.IsWhiteSpace(piece.Text[b - offset - 1])) b--;
        if (a >= b) return;
        var whole = new InlinePlan();
        DescribeWrap(piece.Text, offset, piece.Runs, a, b, marker, whole);
        if (whole.Wrapped) {
            plans.Add(new InlinePlan { Piece=piece, S=a, E=b });
            return;
        }
        List<int> segments = EmphasisSegments(piece, a - offset, b - offset);
        for (int i = 0; i < segments.Count; i += 2)
            plans.Add(new InlinePlan { Piece=piece, S=offset + segments[i], E=offset + segments[i + 1] });
    }

    static List<InlinePlan> MergeInlinePlans(List<InlinePlan> plans, string marker) {
        plans.Sort((x, y) => x.S.CompareTo(y.S));
        var merged = new List<InlinePlan>();
        InlinePlan previous = null;
        foreach (InlinePlan plan in plans) {
            if (plan.S < plan.Piece.Start || plan.E > plan.Piece.End || plan.S >= plan.E) return null;
            if (previous != null && previous.Piece == plan.Piece && (plan.S < previous.E || (plan.S == previous.E && marker != "`"))) {
                previous.E = Math.Max(previous.E, plan.E);
                continue;
            }
            merged.Add(plan);
            previous = plan;
        }
        int end = 0;
        foreach (InlinePlan plan in merged) {
            InlinePiece piece = plan.Piece;
            if (marker == "`") {
                foreach (InlineRun run in piece.Runs) {
                    if (!run.Code || plan.S != piece.Start + run.OpenStart || plan.E != piece.Start + run.CloseEnd) continue;
                    DescribeParsedCode(piece.Text, piece.Start, run, plan);
                    break;
                }
            } else DescribeWrap(piece.Text, piece.Start, piece.Runs, plan.S, plan.E, marker, plan);
            if ((plan.Wrapped ? plan.LeftStart : plan.S) < end) return null;
            end = plan.Wrapped ? plan.RightEnd : plan.E;
        }
        return merged;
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
        int pad = MarkdownInlineSpans.CodePadding(text, run.OpenEnd, run.CloseStart);
        plan.Wrapped = true;
        plan.LeftStart = offset + run.OpenStart;
        plan.LeftEnd = plan.ContentStart = offset + run.OpenEnd + pad;
        plan.RightStart = plan.ContentEnd = offset + run.CloseStart - pad;
        plan.RightEnd = offset + run.CloseEnd;
    }

    static CommandResult WrapCodePlan(TextDocument document, InlinePlan plan, List<LineSegment> codeLiterals, bool table) {
        var result = new CommandResult();
        List<InlinePlan> runs = plan.Runs ?? new List<InlinePlan>();
        var body = new StringBuilder();
        int p = plan.S;
        for (int i = 0; i <= runs.Count; i++) {
            int plainEnd = i < runs.Count ? runs[i].LeftStart : plan.E;
            if (plainEnd > p) {
                string plain = document.GetText(p, plainEnd - p);
                body.Append(codeLiterals == null ? plain : DecodeHighlightedCode(plain, p, codeLiterals, table, result.Edits));
            }
            if (i == runs.Count) break;
            body.Append(document.GetText(runs[i].ContentStart, runs[i].ContentEnd - runs[i].ContentStart));
            p = runs[i].RightEnd;
        }
        string lead, trail;
        CodeDelimiters(body.ToString(), out lead, out trail, runs.Count > 0 || result.Edits.Count > 0);
        if (EditCreatesFence(document, plan.S, plan.E, lead, trail, true)) return null;
        InlinePlan first = runs.Count > 0 && runs[0].LeftStart == plan.S ? runs[0] : null;
        InlinePlan last = runs.Count > 0 && runs[runs.Count - 1].RightEnd == plan.E ? runs[runs.Count - 1] : null;
        result.Add(plan.S, first == null ? 0 : first.ContentStart - plan.S, lead);
        foreach (InlinePlan run in runs) {
            if (run != first) result.Add(run.LeftStart, run.ContentStart - run.LeftStart, "");
            if (run != last) result.Add(run.ContentEnd, run.RightEnd - run.ContentEnd, "");
        }
        int close = last == null ? plan.E : last.ContentEnd;
        plan.CodePair = InsertedCodePair(plan.S, close, trail);
        result.Add(close, plan.E - close, trail);
        GuardMarkerBackslash(plan.Piece, result.Edits, plan.S);
        if (WritesIntoMath(plan.Piece, result.Edits)) return null;
        result.SelectionStart = MapCodeGroupOffset(result.Edits, runs, plan.SelS, false);
        result.SelectionLength = MapCodeGroupOffset(result.Edits, runs, plan.SelE, true) - result.SelectionStart;
        return result;
    }

    static int MapCodeGroupOffset(List<SourceEdit> edits, List<InlinePlan> runs, int p, bool endBias) {
        foreach (InlinePlan run in runs) {
            if (p >= run.LeftStart && p < run.ContentStart) p = run.ContentStart;
            else if (p > run.ContentEnd && p <= run.RightEnd) p = run.ContentEnd;
        }
        int delta = 0, inside = -1;
        foreach (SourceEdit edit in edits) {
            int end = edit.Offset + edit.Length;
            if (end < p || (end == p && (edit.Length > 0 || !endBias))) delta += edit.Text.Length - edit.Length;
            else if (edit.Offset < p) inside = edit.Offset + edit.Text.Length;
        }
        return (inside >= 0 ? inside : p) + delta;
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
                || (preservePadding && MarkdownInlineSpans.CodePadding(body, 0, body.Length) > 0)));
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
        if (e > line.EndOffset) return false;
        int p = 0;
        while (p < column && p < 4 && document.GetCharAt(line.Offset + p) == ' ') p++;
        if (p > 3) return false;
        if (column > p) {
            char before = document.GetCharAt(line.Offset + p);
            if (before != '`' && before != '~') return false;
            for (int i = p + 1; i < column; i++) if (document.GetCharAt(line.Offset + i) != before) return false;
        } else if (lead.Length > 0 && lead[0] != '`' && lead[0] != '~' && lead[0] != ' ') return false;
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

    static bool RemovalOpensFence(TextDocument document, CommandResult result) {
        if (result == null || !result.Edits.Exists(edit => edit.Length > 0)) return false;
        SourceEdit[] edits = AscendingEdits(result.Edits);
        for (int i = 0; i < edits.Length;) {
            DocumentLine line = document.GetLineByOffset(edits[i].Offset);
            int first = i;
            bool removal = false;
            while (i < edits.Length && edits[i].Offset <= line.EndOffset) {
                if (edits[i].Length > 0) removal = true;
                i++;
            }
            if (!removal) continue;
            string projected = ApplyOrderedEdits(LineText(document, line), line.Offset, edits, first, i);
            char fence;
            int length;
            bool blank;
            if (MarkdownLivePreview.TryReadFence(projected, out fence, out length, out blank)) return true;
        }
        return false;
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
        int maskOffset;
        bool[] mask = UnderscoreDelimiterMask(document, caret, out maskOffset);
        while (left > line.Offset && IsWordCharAt(document, left - 1, mask, maskOffset)) left--;
        while (right < line.EndOffset && IsWordCharAt(document, right, mask, maskOffset)) right++;
        start = left;
        end = right;
        return left < right;
    }

    static bool CaretTouchesWord(TextDocument document, int caret) {
        DocumentLine line = document.GetLineByOffset(caret);
        int maskOffset;
        bool[] mask = UnderscoreDelimiterMask(document, caret, out maskOffset);
        if (caret > line.Offset && IsWordCharAt(document, caret - 1, mask, maskOffset)) return true;
        return caret < line.EndOffset && IsWordCharAt(document, caret, mask, maskOffset);
    }

    static bool[] UnderscoreDelimiterMask(TextDocument document, int caret, out int maskOffset) {
        maskOffset = 0;
        if (LineText(document, document.GetLineByOffset(caret)).IndexOf('_') < 0) return null;
        string slice;
        List<MarkdownInlineSpans.Span> spans = LineSpansAtCaret(document, caret, out maskOffset, out slice);
        if (spans == null) return null;
        bool[] mask = null;
        foreach (MarkdownInlineSpans.Span span in spans) {
            if (span.Kind != MarkdownInlineSpans.SpanKind.Emphasis || span.CloseLen <= 0
                || String.IsNullOrEmpty(span.OpenText) || span.OpenText[0] != '_') continue;
            if (mask == null) mask = new bool[slice.Length];
            MarkdownInlineSpans.MarkRun(mask, span.OpenStart, span.OpenLen);
            MarkdownInlineSpans.MarkRun(mask, span.CloseStart, span.CloseLen);
        }
        return mask;
    }

    static bool IsWordCharAt(TextDocument document, int offset, bool[] mask, int maskOffset) {
        char c = document.GetCharAt(offset);
        if (!IsWordChar(c)) return false;
        int relative = offset - maskOffset;
        return c != '_' || mask == null || relative < 0 || relative >= mask.Length || !mask[relative];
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
        int maskOffset;
        bool[] mask = UnderscoreDelimiterMask(document, caret, out maskOffset);
        return IsWordCharAt(document, caret - 1, mask, maskOffset) && IsWordCharAt(document, caret, mask, maskOffset);
    }

    static CommandResult ToggleInlineAtEdge(TextDocument document, int caret, string marker, bool trackClosedEdge) {
        int m = marker.Length;
        int sliceOffset;
        string slice;
        bool table;
        List<MarkdownInlineSpans.Span> spans = LineSpansAtCaret(document, caret, out sliceOffset, out slice, out table);
        int point = caret - sliceOffset, emptyStart = point - m, emptyEnd = point + m;
        if (marker != "`" && emptyStart >= 0 && emptyEnd <= slice.Length
            && string.CompareOrdinal(slice, emptyStart, marker + marker, 0, 2 * m) == 0
            && !MarkdownPlainText.PipeEscaped(slice, emptyStart)
            && (emptyStart == 0 || slice[emptyStart - 1] != marker[0])
            && (emptyEnd == slice.Length || slice[emptyEnd] != marker[0])
            && !MarkdownLivePreview.IsInCodeSpan(slice, emptyStart)) {
            if (spans != null && spans.Exists(span =>
                span.OpenStart < emptyEnd && emptyStart < span.OpenStart + span.OpenLen ||
                span.CloseStart < emptyEnd && emptyStart < span.CloseStart + span.CloseLen)) return null;
            CommandResult remove = new CommandResult { SelectionStart=caret - m };
            remove.Add(caret - m, 2 * m, string.Empty);
            if (slice.IndexOf('$') >= 0 && WritesIntoMath(new InlinePiece(document, slice, sliceOffset, table, false), remove.Edits)) return null;
            return remove;
        }
        if (spans != null && spans.Count > 0) {
            int rel = caret - sliceOffset;
            if (marker == "`") {
                CommandResult codeEdge = ToggleCodeAtEdge(spans, slice, sliceOffset, rel);
                if (codeEdge != null) return codeEdge;
                foreach (MarkdownInlineSpans.Span span in spans)
                    if (span.Kind == MarkdownInlineSpans.SpanKind.Code && span.CloseLen > 0
                        && span.OpenStart + span.OpenLen < rel && rel < span.CloseStart) return null;
            } else {
                CommandResult emphasisEdge = ToggleEmphasisAtEdge(spans, sliceOffset, rel, marker, trackClosedEdge);
                if (emphasisEdge != null) return emphasisEdge;
            }
        }
        if (marker == "`" && slice.IndexOf('<') >= 0 && CaretInsideInlineCode(document, caret)) return null;
        CommandResult result = new CommandResult();
        result.TypingOpen = marker;
        result.TypingClose = marker;
        result.TypingMarker = marker;
        result.SelectionStart = caret;
        result.SelectionLength = 0;
        return result;
    }

    static bool InlinePieceSlice(TextDocument document, int caret, out int sliceOffset, out string slice, out bool table) {
        sliceOffset = caret;
        slice = string.Empty;
        DocumentLine line = document.GetLineByOffset(caret);
        int start, end;
        if (!TryResolvePiece(document, line, caret, MarkdownLivePreview.CommandBlockScanLimit, out start, out end, out table)) return false;
        if (!table && (caret < start || caret > end || IsRuleRoleLine(document, line))) return false;
        sliceOffset = start;
        slice = document.GetText(start, end - start);
        return true;
    }

    static List<MarkdownInlineSpans.Span> LineSpansAtCaret(TextDocument document, int caret, out int sliceOffset, out string slice) {
        bool table;
        return LineSpansAtCaret(document, caret, out sliceOffset, out slice, out table);
    }

    static List<MarkdownInlineSpans.Span> LineSpansAtCaret(TextDocument document, int caret, out int sliceOffset, out string slice, out bool table) {
        if (!InlinePieceSlice(document, caret, out sliceOffset, out slice, out table) || slice.Length == 0) {
            return null;
        }
        return CommandSpans(document, caret, slice, table);
    }

    static List<MarkdownInlineSpans.Span> CommandSpans(TextDocument document, int caret, string slice, bool table) {
        List<MarkdownInlineSpans.Span> spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, slice, table), slice);
        InlineHtml.Tag block, details;
        if (!table && spans != null && MarkdownLivePreview.TryFrameTags(slice, out block, out details)
            && MarkdownLivePreview.IsBlockFrame(block, slice, MarkdownLivePreview.BlockAt(document, document.GetLineByOffset(caret), false, MarkdownLivePreview.CommandBlockScanLimit).Before))
            spans.RemoveAll(delegate(MarkdownInlineSpans.Span span) {
                return span.Kind == MarkdownInlineSpans.SpanKind.Tag && span.CloseStart == block.CloseStart;
            });
        return spans;
    }

    static bool MatchesEmphasisMarker(string spanMarker, string marker) {
        if (string.IsNullOrEmpty(spanMarker) || string.IsNullOrEmpty(marker)) return false;
        return MarkdownInlineSpans.CanonicalEmphasisMarker(spanMarker) == MarkdownInlineSpans.CanonicalEmphasisMarker(marker);
    }

    static CommandResult ToggleCodeAtEdge(List<MarkdownInlineSpans.Span> spans, string slice, int sliceOffset, int rel) {
        for (int i = 0; i < spans.Count; i++) {
            MarkdownInlineSpans.Span span = spans[i];
            if (span.Kind != MarkdownInlineSpans.SpanKind.Code || span.CloseLen <= 0) continue;
            int pad = MarkdownInlineSpans.CodePadding(slice, span.OpenStart + span.OpenLen, span.CloseStart);
            if (rel == span.CloseStart || rel == span.CloseStart - pad) {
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
            int pad = MarkdownInlineSpans.CodePadding(slice, openEnd, span.CloseStart);
            if (rel == openEnd || rel == openEnd + pad) {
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
        string marker = InlineHtml.FormatIdentity(name);
        return !String.IsNullOrEmpty(marker) && MarkdownInlineSpans.IsDelimiterChar(marker[0]) ? marker : null;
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
    internal static CommandResult WrapTyped(TextDocument document, int caret, string open, string close, string text, string exclusiveMarker, bool carryCrossing = false, List<string> excludedCrossingMarkers = null) {
        if (!Validate(document, caret, 0)) return null;
        if (open == null || close == null || string.IsNullOrEmpty(text)) return null;
        string typed = text;
        int origin = caret;
        text = MarkdownInlineSpans.GuardTypedClose(text, close);
        InlinePiece piece = ResolveInlinePiece(document, document.GetLineByOffset(caret), caret, MarkdownLivePreview.KeystrokeBlockScanLimit);
        if (text.IndexOfAny(new[] { '\r', '\n' }) >= 0) return PlainTyped(document, piece, origin, typed);
        if (piece != null && (exclusiveMarker == "==" || exclusiveMarker == "`")) {
            foreach (InlineRun run in piece.Runs) {
                int pieceBase = piece.Start;
                string value = piece.Text;
                bool opposite = exclusiveMarker == "==" ? run.Code : !run.Code && IsStyleRun(value, run, "==");
                int point = caret - pieceBase;
                if (!opposite || point < run.OpenEnd || point > run.CloseEnd || (run.Code && point == run.CloseEnd)) continue;
                int contentStart = run.OpenEnd, contentEnd = run.CloseStart;
                if (run.Code) {
                    var plan = new InlinePlan();
                    DescribeParsedCode(value, 0, run, plan);
                    contentStart = plan.ContentStart; contentEnd = plan.ContentEnd;
                }
                point = Math.Max(contentStart, Math.Min(point, contentEnd));
                string left, right, crossOpen = string.Empty, crossClose = string.Empty;
                if (run.Code) {
                    left = CodeTypingFragment(document, pieceBase + contentStart, pieceBase + point);
                    right = CodeTypingFragment(document, pieceBase + point, pieceBase + contentEnd);
                } else if (!SplitHighlightFragments(piece, run, point, out left, out right, out crossOpen, out crossClose, carryCrossing ? excludedCrossingMarkers : null, carryCrossing))
                    return PlainTyped(document, piece, origin, typed);
                if (left.Length == 0 || right.Length == 0) {
                    caret = pieceBase + (left.Length == 0 ? run.OpenStart : run.CloseEnd);
                    break;
                }
                string inserted = left + crossOpen + open + text + close + crossClose + right;
                var split = new CommandResult();
                AddMinimalReplace(split, pieceBase + run.OpenStart, value.Substring(run.OpenStart, run.CloseEnd - run.OpenStart), inserted);
                split.KeepMarks = true;
                if (!PreserveReferenceLabels(piece, split.Edits) ||
                    !ReadsSplitTyped(piece, run, split.Edits, inserted.Length, left.Length, crossOpen + open, text.Length, close + crossClose)
                    || TypedReadsAsBlock(document, caret, split)) return PlainTyped(document, piece, origin, typed);
                split.SelectionStart = pieceBase + run.OpenStart + left.Length + crossOpen.Length + open.Length + text.Length;
                split.SortEdits();
                return split;
            }
        }
        CommandResult result = new CommandResult();
        int at = caret, into = open.Length + text.Length;
        bool settles = piece != null && caret >= piece.Start && caret <= piece.End;
        if (settles) at = piece.Start + OutsideEscape(piece.Text, caret - piece.Start, piece.Table);
        if (at != caret && MarkdownInlineSpans.EndsWithOpenEscape(close)) close = close.Substring(0, close.Length - 1);
        result.Add(at, 0, open + text + close);
        if (settles) {
            List<PlannedPair> pairs = KeptPairs(piece, null);
            PlanTypedPairs(pairs, open, close, at, into);
            if (!SettleInlineEdits(piece, result.Edits, pairs, at, ref into, preserveReferences: true) || !ReadsTyped(piece, result.Edits, at, into, text.Length))
                return PlainTyped(document, piece, origin, typed);
        }
        if (TypedReadsAsBlock(document, at, result)) return PlainTyped(document, piece, origin, typed);
        result.SelectionStart = at + into;
        foreach (SourceEdit edit in result.Edits) if (edit.Offset < at) result.SelectionStart += edit.Text.Length - edit.Length;
        result.SelectionLength = 0;
        result.SortEdits();
        return result;
    }

    static CommandResult PlainTyped(TextDocument document, InlinePiece piece, int at, string text) {
        if (piece == null || !piece.Table) return MarkdownLivePreview.PlanPlainCommit(document, at, text);
        if (!PlainCellText(document, ref at, ref text)) return null;
        var plain = new CommandResult { SelectionStart=at + text.Length };
        plain.Add(at, 0, text);
        return plain;
    }

    static bool TypedReadsAsBlock(TextDocument document, int at, CommandResult result) {
        DocumentLine line = document.GetLineByOffset(at);
        SourceEdit[] edits = AscendingEdits(result.Edits);
        return MarkdownLivePreview.PlannedLineReadsAsBlock(document, line,
            ApplyOrderedEdits(LineText(document, line), line.Offset, edits, 0, edits.Length), MarkdownLivePreview.KeystrokeBlockScanLimit);
    }

    static bool ReadsTyped(InlinePiece piece, List<SourceEdit> edits, int at, int into, int length) {
        SourceEdit[] ordered = AscendingEdits(edits);
        string edited = ApplyOrderedEdits(piece.Text, piece.Start, ordered, 0, ordered.Length), inserted = string.Empty;
        if (edited.Length > MarkdownLivePreview.ParseLimit) return true;
        int start = at - piece.Start;
        foreach (SourceEdit edit in ordered) {
            if (edit.Offset == at && edit.Length == 0) inserted = edit.Text;
            if (edit.Offset >= at) continue;
            if (edit.Offset + edit.Length > at) return false;
            start += edit.Text.Length - edit.Length;
        }
        return ReadsArmedMarkers(MarkdownLivePreview.CommandInlineTokens(piece.Document, edited, piece.Table),
            start, inserted.Substring(0, into - length), length, inserted.Substring(into));
    }

    static bool ReadsSplitTyped(InlinePiece piece, InlineRun run, List<SourceEdit> edits, int insertedLength, int left, string open, int length, string close) {
        SourceEdit[] ordered = AscendingEdits(edits);
        string edited = ApplyOrderedEdits(piece.Text, piece.Start, ordered, 0, ordered.Length);
        if (edited.Length > MarkdownLivePreview.ParseLimit) return true;
        List<MarkdownLivePreview.InlineToken> tokens = MarkdownLivePreview.CommandInlineTokens(piece.Document, edited, piece.Table);
        int start = run.OpenStart + left, end = start + open.Length + length + close.Length;
        return ReadsArmedMarkers(tokens, start, open, length, close) && ReadsFragment(tokens, edited, run.OpenStart, start)
            && ReadsFragment(tokens, edited, end, run.OpenStart + insertedLength);
    }

    static bool ReadsFragment(List<MarkdownLivePreview.InlineToken> tokens, string text, int from, int to) {
        while (from < to && char.IsWhiteSpace(text[from])) from++;
        while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
        return from == to || tokens.Exists(token => token.Start == from && token.End == to);
    }

    static bool ReadsArmedMarkers(List<MarkdownLivePreview.InlineToken> tokens, int start, string open, int length, string close) {
        int bodyStart = start + open.Length, bodyEnd = bodyStart + length, left = start, right = bodyEnd + close.Length, next = 0;
        List<int> widths = MarkdownInlineSpans.DelimiterRuns(open, false);
        foreach (MarkdownLivePreview.InlineToken token in tokens) {
            if (token.Start < left) continue;
            if (left >= bodyStart || token.Start > left || token.End != right) break;
            int openLength = token.BodyStart - token.Start, closeLength = token.End - token.BodyEnd;
            switch (token.Kind) {
            case MarkdownLivePreview.InlineTokenKind.Emphasis:
            case MarkdownLivePreview.InlineTokenKind.Strong:
            case MarkdownLivePreview.InlineTokenKind.Strike:
            case MarkdownLivePreview.InlineTokenKind.Highlight:
                if (next >= widths.Count || widths[next + 1] != openLength) return false;
                char runChar = open[widths[next]];
                bool kindMatches = token.Kind == MarkdownLivePreview.InlineTokenKind.Strike ? runChar == '~'
                    : token.Kind == MarkdownLivePreview.InlineTokenKind.Highlight ? runChar == '='
                    : (runChar == '*' || runChar == '_');
                if (!kindMatches) return false;
                next += 2;
                break;
            case MarkdownLivePreview.InlineTokenKind.Code:
                openLength = closeLength = token.DelimiterLength;
                break;
            case MarkdownLivePreview.InlineTokenKind.Html:
                break;
            default:
                return false;
            }
            left += openLength;
            right -= closeLength;
        }
        return left == bodyStart && right == bodyEnd;
    }

    static bool PlainCellText(TextDocument document, ref int at, ref string text) {
        DocumentLine line = document.GetLineByOffset(at);
        string row = LineText(document, line);
        at = line.Offset + MarkdownTableCommands.ClampIntoCell(MarkdownLivePreview.SplitCells(row), at - line.Offset, row);
        return MarkdownTableCommands.TryCellInsertText(document, at, 0, text.Replace("\\|", "|"), out text);
    }

    static void PlanTypedPairs(List<PlannedPair> pairs, string open, string close, int at, int closeInto) {
        foreach (var pair in MarkdownInlineSpans.TypedPairs(open, 0, close, closeInto, false))
            PlanPair(pairs, pair.OpenText, MarkInto(at, pair.OpenStart), MarkInto(at, pair.CloseStart));
    }

    static string CodeTypingFragment(TextDocument document, int start, int end) {
        if (start >= end) return "";
        string lead, trail;
        string body = document.GetText(start, end - start);
        CodeDelimiters(body, out lead, out trail, true);
        return lead + body + trail;
    }

    static string CrossingMarkerIdentity(string value, InlineRun span) {
        if (span.Code) return "`";
        string open = value.Substring(span.OpenStart, span.OpenEnd - span.OpenStart);
        string close = value.Substring(span.CloseStart, span.CloseEnd - span.CloseStart);
        return MarkdownLivePreview.Session.CanonicalFormatIdentity(open, close);
    }

    static bool SplitHighlightFragments(InlinePiece piece, InlineRun highlight, int point, out string left, out string right) {
        string crossOpen, crossClose;
        return SplitHighlightFragments(piece, highlight, point, out left, out right, out crossOpen, out crossClose, null, false);
    }

    static bool SplitHighlightFragments(InlinePiece piece, InlineRun highlight, int point, out string left, out string right, out string crossOpen, out string crossClose, List<string> excludedMarkers, bool captureCrossing) {
        left = right = null;
        crossOpen = crossClose = string.Empty;
        string value = piece.Text;
        var inner = new List<InlineRun>();
        foreach (InlineRun span in piece.Spans)
            if (!span.Link && span.OpenStart >= highlight.OpenEnd && span.CloseEnd <= highlight.CloseStart) inner.Add(span);
        for (int pass = 0; pass < 8; pass++) {
            int before = point;
            foreach (InlineRun span in inner) {
                if (span.OpenStart < point && point <= span.OpenEnd) point = span.OpenStart;
                else if (span.CloseStart <= point && point < span.CloseEnd) point = span.CloseEnd;
            }
            if (point == before) break;
        }
        foreach (InlineRun run in piece.Runs)
            if (run.Code && run.OpenStart < point && point < run.CloseEnd) return false;
        foreach (LinkSpan link in piece.Links)
            if (link.Start < point && point < link.End &&
                !(link.Start < highlight.OpenStart && highlight.CloseEnd <= link.LabelEnd)) return false;
        var crossing = new List<InlineRun>();
        foreach (InlineRun span in inner)
            if (span.OpenEnd < point && point < span.CloseStart) crossing.Add(span);
        crossing.Sort(delegate(InlineRun x, InlineRun y) {
            int order = x.OpenStart.CompareTo(y.OpenStart);
            return order != 0 ? order : y.CloseEnd.CompareTo(x.CloseEnd);
        });
        var closers = new StringBuilder();
        var openers = new StringBuilder();
        var keepOpen = captureCrossing ? new StringBuilder() : null;
        var keepClose = captureCrossing ? new StringBuilder() : null;
        for (int i = 0; i < crossing.Count; i++) {
            openers.Append(value, crossing[i].OpenStart, crossing[i].OpenEnd - crossing[i].OpenStart);
            InlineRun last = crossing[crossing.Count - 1 - i];
            closers.Append(value, last.CloseStart, last.CloseEnd - last.CloseStart);
            if (captureCrossing) {
                string openId = CrossingMarkerIdentity(value, crossing[i]);
                if (openId != "==" && openId != "q" && (excludedMarkers == null || !excludedMarkers.Contains(openId)))
                    keepOpen.Append(value, crossing[i].OpenStart, crossing[i].OpenEnd - crossing[i].OpenStart);
                string closeId = CrossingMarkerIdentity(value, last);
                if (closeId != "==" && closeId != "q" && (excludedMarkers == null || !excludedMarkers.Contains(closeId)))
                    keepClose.Append(value, last.CloseStart, last.CloseEnd - last.CloseStart);
            }
        }
        if (captureCrossing) { crossOpen = keepOpen.ToString(); crossClose = keepClose.ToString(); }
        string openMarker = value.Substring(highlight.OpenStart, highlight.OpenEnd - highlight.OpenStart);
        string closeMarker = value.Substring(highlight.CloseStart, highlight.CloseEnd - highlight.CloseStart);
        left = MarkupFragment(value.Substring(highlight.OpenEnd, point - highlight.OpenEnd), string.Empty, closers.ToString(), openMarker, closeMarker);
        right = MarkupFragment(value.Substring(point, highlight.CloseStart - point), openers.ToString(), string.Empty, openMarker, closeMarker);
        return true;
    }

    static string MarkupFragment(string body, string openers, string closers, string openMarker, string closeMarker) {
        int a = 0, b = body.Length;
        while (a < b && Char.IsWhiteSpace(body[a])) a++;
        while (b > a && Char.IsWhiteSpace(body[b - 1])) b--;
        if (a == b) return body;
        string inner = body.Substring(a, b - a);
        if (MarkdownInlineSpans.EndsWithOpenEscape(inner)) inner += "\\";
        return body.Substring(0, a) + openMarker + openers + inner + closers + closeMarker + body.Substring(b);
    }

    static int MapCaretThroughEdits(List<SourceEdit> edits, int caret) {
        int delta = 0, insideOffset = -1;
        for (int i = 0; i < edits.Count; i++) {
            SourceEdit edit = edits[i];
            if (edit.Offset + edit.Length <= caret) {
                delta += edit.Text.Length - edit.Length;
            } else if (edit.Offset < caret) {
                insideOffset = edit.Offset + edit.Text.Length;
            }
        }
        return insideOffset >= 0 ? insideOffset + delta : caret + delta;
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
        prefix.MarkerWidth = prefix.HasList ? list.Content - list.Indent : 0;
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

        prefix.ItemQuoteEnd = prefix.ListEnd;
        if (prefix.HasList && prefix.ListEnd < text.Length && text[prefix.ListEnd] == '>')
            prefix.ItemQuoteEnd += MarkdownLivePreview.QuoteMarkers(text.Substring(prefix.ListEnd), quote.Depth).BodyStart;
        if (prefix.HeadingLevel > 0) prefix.BodyStart = prefix.HeadingEnd;
        else if (prefix.HasList) prefix.BodyStart = prefix.ItemQuoteEnd;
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

    static int BelowCodeBlock(TextDocument document, int caret, string selectedNewline, out string prefix) {
        prefix = string.Empty;
        if (caret < 0 || caret > document.TextLength) return -1;
        DocumentLine line = document.GetLineByOffset(caret);
        DocumentLine opener;
        char fenceChar;
        int fenceLength;
        DocumentLine closer;
        MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit);
        if (block.StateKnown && block.InMath) {
            closer = document.GetLineByNumber(line.LineNumber + block.After.Math);
            prefix = NewlineConverter.ForLine(document, closer, selectedNewline);
            return closer.EndOffset;
        }
        if (MarkdownLivePreview.TryFencePair(document, line, MarkdownLivePreview.CommandBlockScanLimit, out opener, out fenceChar, out fenceLength, out closer)
            != MarkdownLivePreview.FenceStatus.Closed) return -1;
        prefix = NewlineConverter.ForLine(document, closer, selectedNewline);
        return closer.EndOffset;
    }

    #region InlineSegments
    sealed class LineSegment {
        internal int Start;
        internal int End;
        internal int PieceStart;
        internal int PieceEnd;
        internal bool Table;
        internal InlinePiece Piece;
    }

    sealed class LineBlock {
        readonly TextDocument document;
        readonly DocumentLine line;
        readonly int maxScanLines;
        bool read;
        MarkdownLivePreview.LineBlockInfo info;

        internal LineBlock(TextDocument document, DocumentLine line, int maxScanLines) {
            this.document = document;
            this.line = line;
            this.maxScanLines = maxScanLines;
        }

        internal MarkdownLivePreview.LineBlockInfo Info {
            get {
                if (!read) { info = MarkdownLivePreview.BlockAt(document, line, false, maxScanLines); read = true; }
                return info;
            }
        }
    }

    static int TableLineKind(TextDocument document, DocumentLine line) {
        return TableLineKind(LineText(document, line), new LineBlock(document, line, MarkdownLivePreview.CommandBlockScanLimit));
    }

    static int TableLineKind(string text, LineBlock block) {
        if (text.IndexOf('|') < 0) return 0;
        var pipes = new List<int>();
        MarkdownLivePreview.SplitCells(text, pipes, null);
        if (pipes.Count == 0) return 0;
        if (!block.Info.StateKnown) return 1;
        if (!block.Info.InTable) return 0;
        return block.Info.Before.TableHeader ? 2 : 1;
    }

    static bool IsSetextUnderlineLine(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.IsSetextUnderline(document, line, MarkdownLivePreview.CommandBlockScanLimit);
    }

    static int LineRole(TextDocument document, DocumentLine line, string text, LineBlock block) {
        int kind = TableLineKind(text, block);
        if (kind != 0) return kind;
        return IsRuleRoleLine(document, line) ? 2 : 0;
    }

    static bool IsRuleRoleLine(TextDocument document, DocumentLine line) {
        return IsDrawnRuleLine(document, line) || IsSetextUnderlineLine(document, line);
    }

    static List<LineSegment> InlineSegments(TextDocument document, int start, int length) {
        List<LineSegment> segments = new List<LineSegment>();
        int end = start + length;
        List<DocumentLine> lines = TouchedLines(document, start, length);
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            var block = new LineBlock(document, line, MarkdownLivePreview.CommandBlockScanLimit);
            int role = LineRole(document, line, text, block);
            if (role == 2) continue;
            if (role == 1) {
                foreach (MarkdownLivePreview.Cell cell in InlineEditableCells(document, line, text)) {
                    int a = Math.Max(start, line.Offset + cell.Start);
                    int b = Math.Min(end, line.Offset + cell.End);
                    if (b > a) AddSegment(segments, text, line.Offset, a, b, line.Offset + cell.Start, line.Offset + cell.End, true);
                }
                continue;
            }
            int bodyStart, bodyEnd;
            if (!InlineBodyRange(line, text, block, out bodyStart, out bodyEnd)) continue;
            int from = Math.Max(start, bodyStart);
            int to = Math.Min(end, bodyEnd);
            if (to > from) AddSegment(segments, text, line.Offset, from, to, bodyStart, bodyEnd);
        }
        return segments;
    }

    static void AddSegment(List<LineSegment> segments, string line, int lineOffset, int start, int end, int pieceStart, int pieceEnd, bool table = false) {
        string piece = line.IndexOf('\\') < 0 ? string.Empty : line.Substring(pieceStart - lineOffset, pieceEnd - pieceStart);
        start = pieceStart + OutsideEscape(piece, start - pieceStart, table);
        end = pieceStart + OutsideEscape(piece, end - pieceStart, table);
        if (end > start) segments.Add(new LineSegment { Start=start, End=end, PieceStart=pieceStart, PieceEnd=pieceEnd, Table=table });
    }

    static void WidenToHtmlCode(InlinePiece piece, int offset, ref int a, ref int b) {
        foreach (InlineHtml.Tag tag in piece.Html) {
            if (!IsHtmlCode(tag) || b <= offset + tag.Start || a >= offset + tag.CloseEnd) continue;
            a = Math.Min(a, offset + tag.Start);
            b = Math.Max(b, offset + tag.CloseEnd);
        }
    }

    static void WidenToCodeRun(InlinePiece piece, int lineOffset, ref int a, ref int b) {
        if (a >= b) return;
        foreach (InlineRun run in piece.Runs) {
            if (!run.Code) continue;
            int open = lineOffset + run.OpenStart;
            int close = lineOffset + run.CloseEnd;
            if (b <= open || a >= close) continue;
            if (a <= open && b >= close) continue;
            if (open < a) a = open;
            if (close > b) b = close;
        }
        WidenToHtmlCode(piece, lineOffset, ref a, ref b);
    }

    struct LinkSpan {
        internal int Start;
        internal int End;
        internal int LabelEnd;
        internal int TargetStart, TargetEnd;
        internal bool Reference, UnresolvedReference;
    }

    static List<LinkSpan> LineLinks(TextDocument document, string text, int lineOffset, bool table = false, bool linkEdit = false, bool includeNested = false) {
        List<LinkSpan> links = new List<LinkSpan>();
        int covered = 0;
        foreach (MarkdownLivePreview.InlineToken token in MarkdownLivePreview.CommandInlineTokens(document, text, table, linkEdit)) {
            if (!includeNested && token.Start < covered) continue;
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

    sealed class InlinePiece {
        internal readonly TextDocument Document;
        internal readonly int Start;
        internal int End { get { return Start + Text.Length; } }
        internal readonly string Text;
        internal readonly bool Table, HtmlEmphasis;
        internal readonly List<InlineRun> Runs;
        List<LinkSpan> links;
        List<InlineHtml.Tag> html;
        List<InlineRun> spans;
        bool[] literal;

        internal InlinePiece(TextDocument document, string text, int offset, bool table, bool htmlEmphasis) {
            Document = document;
            Text = text;
            Start = offset;
            Table = table;
            HtmlEmphasis = htmlEmphasis;
            Runs = InlineRuns(document, text, table, htmlEmphasis);
        }

        internal List<LinkSpan> Links {
            get {
                if (links != null) return links;
                links = LineLinks(Document, Text, Start, Table, includeNested: true);
                for (int i = 0; i < links.Count; i++) {
                    LinkSpan link = links[i];
                    link.Start -= Start;
                    link.End -= Start;
                    if (link.LabelEnd >= 0) link.LabelEnd -= Start;
                    link.TargetStart -= Start;
                    link.TargetEnd -= Start;
                    links[i] = link;
                }
                return links;
            }
        }

        internal bool[] Literal {
            get {
                if (literal != null) return literal;
                literal = new bool[Text.Length];
                foreach (InlineRun run in Runs)
                    if (run.Code) for (int p = run.OpenStart; p < run.CloseEnd; p++) literal[p] = true;
                foreach (LinkSpan link in Links)
                    for (int p = link.LabelEnd < 0 ? link.Start : link.LabelEnd; p < link.End; p++) literal[p] = true;
                return literal;
            }
        }

        internal List<InlineHtml.Tag> Html {
            get {
                if (html != null) return html;
                html = new List<InlineHtml.Tag>();
                if (Text.IndexOf('<') < 0) return html;
                bool[] literal = Literal;
                foreach (InlineHtml.Tag tag in InlineHtml.Parse(Text).Values) {
                    if (tag.Void || tag.CloseEnd <= tag.End || literal[tag.Start] || literal[tag.CloseStart]) continue;
                    html.Add(tag);
                }
                return html;
            }
        }

        internal List<InlineRun> Spans {
            get { return spans ?? (spans = NonCodeSpans(this)); }
        }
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

    static void CodePlansAroundMarkup(List<InlinePlan> plans, LineSegment segment) {
        InlinePiece piece = segment.Piece;
        var cuts = new List<LinkSpan>();
        foreach (InlineRun span in piece.Spans) {
            cuts.Add(new LinkSpan { Start=piece.Start + span.OpenStart, End=piece.Start + span.OpenEnd });
            if (!span.Opaque) cuts.Add(new LinkSpan { Start=piece.Start + span.CloseStart, End=piece.Start + span.CloseEnd });
        }
        if (piece.Table && piece.Text.IndexOf('<') >= 0)
            foreach (var token in MarkdownLivePreview.CommandInlineTokens(piece.Document, piece.Text, true))
                if (token.Kind == MarkdownLivePreview.InlineTokenKind.Html && token.Tag != null && token.Tag.Name == "br")
                    cuts.Add(new LinkSpan { Start=piece.Start + token.Start, End=piece.Start + token.Tag.End });
        cuts.Sort((x, y) => x.Start.CompareTo(y.Start));
        int from = segment.Start;
        foreach (LinkSpan cut in cuts) {
            if (cut.Start >= segment.End) break;
            if (cut.Start > from) AddCodeGroups(plans, piece, from, cut.Start);
            if (cut.End > from) from = cut.End;
        }
        if (from < segment.End) AddCodeGroups(plans, piece, from, segment.End);
    }

    static void AddCodeGroups(List<InlinePlan> plans, InlinePiece piece, int a, int b) {
        int offset = piece.Start;
        string text = piece.Text;
        int selS = a, selE = b, first = plans.Count;
        while (selS < selE && char.IsWhiteSpace(text[selS - offset])) selS++;
        while (selE > selS && char.IsWhiteSpace(text[selE - offset - 1])) selE--;
        WidenToCodeRun(piece, offset, ref a, ref b);
        while (a < b && char.IsWhiteSpace(text[a - offset])) a++;
        while (b > a && char.IsWhiteSpace(text[b - offset - 1])) b--;
        if (a >= b) return;
        var all = new List<InlinePlan>();
        foreach (InlineRun run in piece.Runs) {
            if (!run.Code) continue;
            var described = new InlinePlan();
            DescribeParsedCode(text, offset, run, described);
            all.Add(described);
        }
        all.Sort((x, y) => x.LeftStart.CompareTo(y.LeftStart));
        InlinePlan group = null;
        int cursor = a;
        foreach (InlinePlan run in all) {
            if (run.LeftStart < a || run.RightEnd > b) continue;
            group = AddPlainItem(plans, piece, all, group, cursor, run.LeftStart);
            if (group == null) group = new InlinePlan { Piece=piece, S=run.LeftStart, Runs=new List<InlinePlan>() };
            group.Runs.Add(run);
            group.E = run.RightEnd;
            cursor = run.RightEnd;
        }
        group = AddPlainItem(plans, piece, all, group, cursor, b);
        CloseCodeGroup(plans, all, group);
        for (int i = first; i < plans.Count; i++) {
            InlinePlan plan = plans[i];
            if (plan.Runs != null) continue;
            plan.SelS = Math.Max(selS, plan.S);
            plan.SelE = Math.Min(selE, plan.E);
        }
    }

    static InlinePlan AddPlainItem(List<InlinePlan> plans, InlinePiece piece, List<InlinePlan> all, InlinePlan group, int from, int to) {
        int s = from, e = to;
        while (s < e && char.IsWhiteSpace(piece.Text[s - piece.Start])) s++;
        while (e > s && char.IsWhiteSpace(piece.Text[e - piece.Start - 1])) e--;
        if (s > from || (s == e && to > from)) {
            CloseCodeGroup(plans, all, group);
            group = null;
        }
        if (s == e) return group;
        if (group == null) group = new InlinePlan { Piece=piece, S=s, Runs=new List<InlinePlan>() };
        group.E = e;
        if (e < to) {
            CloseCodeGroup(plans, all, group);
            group = null;
        }
        return group;
    }

    static void CloseCodeGroup(List<InlinePlan> plans, List<InlinePlan> all, InlinePlan group) {
        if (group == null) return;
        group.SelS = group.S;
        group.SelE = group.E;
        if (group.Runs.Count == 1 && group.S == group.Runs[0].LeftStart && group.E == group.Runs[0].RightEnd) {
            plans.Add(new InlinePlan { Piece=group.Piece, S=group.S, E=group.E });
            return;
        }
        bool plainStart = group.Runs.Count == 0 || group.Runs[0].LeftStart != group.S;
        bool plainEnd = group.Runs.Count == 0 || group.Runs[group.Runs.Count - 1].RightEnd != group.E;
        foreach (InlinePlan run in all) {
            if (plainStart && run.RightEnd == group.SelS) {
                group.Runs.Insert(0, run);
                group.S = run.LeftStart;
            }
            if (plainEnd && run.LeftStart == group.SelE) {
                group.Runs.Add(run);
                group.E = run.RightEnd;
            }
        }
        plans.Add(group);
    }

    static bool TryResolvePiece(TextDocument document, DocumentLine line, int offset, int maxScanLines, out int pieceStart, out int pieceEnd, out bool isTable) {
        string text = LineText(document, line);
        var block = new LineBlock(document, line, maxScanLines);
        pieceStart = pieceEnd = line.Offset;
        isTable = false;
        int kind = TableLineKind(text, block);
        if (kind == 0) return InlineBodyRange(line, text, block, out pieceStart, out pieceEnd);
        if (kind == 2) return false;
        List<MarkdownLivePreview.Cell> cells = InlineEditableCells(document, line, text);
        int cell = MarkdownLivePreview.OwningCellAt(cells, offset - line.Offset);
        if (cell < 0) return false;
        int innerStart, innerEnd;
        MarkdownLivePreview.CellBounds(cells, cell, out innerStart, out innerEnd);
        pieceStart = line.Offset + innerStart;
        pieceEnd = line.Offset + innerEnd;
        isTable = true;
        return true;
    }

    static List<MarkdownLivePreview.Cell> InlineEditableCells(TextDocument document, DocumentLine line, string text) {
        List<MarkdownLivePreview.Cell> cells = MarkdownLivePreview.SplitCells(text);
        int limit = MarkdownLivePreview.AttachedEditableTableCellCount(document, line);
        if (limit > 0 && limit < cells.Count) cells.RemoveRange(limit, cells.Count - limit);
        return cells;
    }

    sealed class EmphasisPart {
        internal int Start;
        internal int End;
        internal InlinePiece Piece;
        internal bool Covered;
        internal int LineOffset { get { return Piece.Start; } }
        internal string Text { get { return Piece.Text; } }
        internal readonly List<InlineRun> Runs = new List<InlineRun>();
    }

    static CommandResult ToggleEmphasisSelection(TextDocument document, List<LineSegment> segments, int selectionStart, int selectionLength, string marker, out bool handled, bool forceApply = false) {
        handled = false;
        if (marker == "`" || selectionLength <= 0) return null;
        List<EmphasisPart> parts = new List<EmphasisPart>();
        bool touches = false, mixed = false, partial = false, adjacent = false, hasHtmlAlias = false, allCovered = true, multiRun = false;
        for (int i = 0; i < segments.Count; i++) {
            InlinePiece piece = segments[i].Piece;
            var part = new EmphasisPart { Piece=piece, Start=segments[i].Start, End=segments[i].End };
            WidenToCodeRun(piece, piece.Start, ref part.Start, ref part.End);
            int rawStart = part.Start, rawEnd = part.End;
            while (part.Start < part.End && char.IsWhiteSpace(part.Text[part.Start - piece.Start])) part.Start++;
            while (part.End > part.Start && char.IsWhiteSpace(part.Text[part.End - 1 - piece.Start])) part.End--;
            if (part.Start >= part.End) continue;
            int covered = 0, coveredUntil = part.Start;
            bool[] markers = null;
            foreach (InlineRun run in piece.Runs) {
                if (run.Code || !IsStyleRun(part.Text, run, marker)) continue;
                int open = piece.Start + run.OpenStart;
                int close = piece.Start + run.CloseEnd;
                bool overlaps = close > part.Start && open < part.End;
                bool joins = close == part.Start || open == part.End || close == rawStart || open == rawEnd;
                if (!overlaps && !joins) continue;
                if (!overlaps) {
                    if (close == rawStart && rawStart < part.Start) part.Start = rawStart;
                    if (open == rawEnd && rawEnd > part.End) part.End = rawEnd;
                }
                part.Runs.Add(run);
                if (run.HtmlAlias != null) hasHtmlAlias = true;
                if (joins) adjacent = true;
                if (!overlaps) continue;
                int a = Math.Max(part.Start, open);
                int b = Math.Min(part.End, close);
                if (b > a) {
                    if (markers == null) markers = InlineMarkerMask(piece.Document, part.Text, piece.Table);
                    covered += VisibleContentCount(part.Text, markers, Math.Max(a, coveredUntil) - piece.Start, b - piece.Start);
                    coveredUntil = Math.Max(coveredUntil, b);
                }
                int contentStart = piece.Start + run.OpenEnd;
                int contentEnd = piece.Start + run.CloseStart;
                int u0 = Math.Max(part.Start, contentStart);
                int u1 = Math.Min(part.End, contentEnd);
                if (u1 > u0 && (u0 > contentStart || u1 < contentEnd)) partial = true;
            }
            parts.Add(part);
            if (part.Runs.Count == 0) { allCovered = false; continue; }
            if (part.Runs.Count > 1) multiRun = true;
            touches = true;
            int total = VisibleContentCount(part.Text, markers, part.Start - piece.Start, part.End - piece.Start);
            part.Covered = covered > 0 && covered == total;
            if (!part.Covered) allCovered = false;
            if (part.Covered && part.Runs.Count == 1) {
                InlineRun run = part.Runs[0];
                if (part.Start < piece.Start + run.OpenStart || part.End > piece.Start + run.CloseEnd) partial = true;
            }
            if (covered > 0 && covered < total) mixed = true;
        }
        if (!touches) return null;
        if (!mixed && !partial && !adjacent && !hasHtmlAlias && !multiRun) return null;
        handled = true;
        if (forceApply) allCovered = false;
        CommandResult result = new CommandResult();
        for (int i = 0; i < parts.Count; i++) {
            bool ok = allCovered
                ? RemoveEmphasisPart(parts[i], result)
                : parts[i].Covered || ApplyEmphasisPart(document, parts[i], marker, result);
            if (!ok) return null;
        }
        if (result.Edits.Count == 0 && !forceApply) return null;
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        if (!CoalesceEdits(result.Edits)) return null;
        result.SortEdits();
        return result;
    }

    static bool CoalesceEdits(List<SourceEdit> edits) {
        SourceEdit[] ordered = AscendingEdits(edits);
        var merged = new List<SourceEdit>();
        for (int i = 0; i < ordered.Length;) {
            int at = ordered[i].Offset, length = 0;
            string replaced = null;
            var inserted = new StringBuilder();
            for (; i < ordered.Length && ordered[i].Offset == at; i++) {
                SourceEdit edit = ordered[i];
                if (edit.Length == 0) inserted.Append(edit.Text);
                else if (replaced == null) { length = edit.Length; replaced = edit.Text; }
                else if (edit.Length != length || edit.Text != replaced) return false;
            }
            if (merged.Count > 0) {
                SourceEdit previous = merged[merged.Count - 1];
                if (previous.Offset + previous.Length > at) return false;
            }
            merged.Add(new SourceEdit(at, length, inserted.Append(replaced ?? string.Empty).ToString()));
        }
        edits.Clear();
        edits.AddRange(merged);
        return true;
    }

    static bool[] InlineMarkerMask(TextDocument document, string text, bool table) {
        var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseCommandInlineText(document, text, table), text);
        return MarkdownInlineSpans.MarkerMask(spans, text.Length);
    }

    static int VisibleContentCount(string text, bool[] markers, int from, int to) {
        int count = 0;
        for (int p = Math.Max(0, from); p < to && p < text.Length; p++)
            if ((markers == null || !markers[p]) && !char.IsWhiteSpace(text[p])) count++;
        return count;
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
        List<InlineRun> all = part.Piece.Runs;
        var htmlOpen = new Dictionary<int, InlineHtml.Tag>();
        var htmlClose = new Dictionary<int, InlineHtml.Tag>();
        var aliasStarts = new HashSet<int>();
        foreach (InlineRun run in all) if (run.HtmlAlias != null) aliasStarts.Add(run.OpenStart);
        foreach (InlineHtml.Tag tag in part.Piece.Html) {
            if (aliasStarts.Contains(tag.Start)) continue;
            htmlOpen[tag.End] = tag;
            htmlClose[tag.CloseStart] = tag;
        }
        var local = new CommandResult();
        List<InlineRun> redundant = RedundantNestedRuns(part);
        foreach (InlineRun run in redundant) {
            local.Add(part.LineOffset + run.OpenStart, run.OpenEnd - run.OpenStart, string.Empty);
            local.Add(part.LineOffset + run.CloseStart, run.CloseEnd - run.CloseStart, string.Empty);
        }
        List<InlineRun> spans = null;
        var pairs = new List<PlannedPair>();
        var consumed = new HashSet<int>();
        bool crossed = false;
        int expected = -redundant.Count;
        for (int r = 0; r < part.Runs.Count; r++) {
            InlineRun run = part.Runs[r];
            if (redundant.Exists(x => x.OpenStart == run.OpenStart && x.CloseEnd == run.CloseEnd)) continue;
            int openStart = part.LineOffset + run.OpenStart;
            int openEnd = part.LineOffset + run.OpenEnd;
            int closeStart = part.LineOffset + run.CloseStart;
            int closeEnd = part.LineOffset + run.CloseEnd;
            int u0 = Math.Max(part.Start, openEnd);
            int u1 = Math.Min(part.End, closeStart);
            if (u0 >= u1) continue;
            string marker = RunMarker(part, run);
            int p = u0 <= openEnd ? openEnd : SplitLeft(part, all, htmlOpen, u0, openEnd);
            int q = u1 >= closeStart ? closeStart : SplitRight(part, all, htmlClose, u1, closeStart);
            if (spans == null && (p > openEnd || q < closeStart)) {
                spans = new List<InlineRun>(part.Piece.Spans);
                spans.RemoveAll(s => redundant.Exists(x => x.OpenStart == s.OpenStart && x.CloseEnd == s.CloseEnd));
            }
            List<InlineRun> atLeft = p > openEnd ? CrossingSpans(spans, run, p - part.LineOffset) : new List<InlineRun>();
            List<InlineRun> atRight = q < closeStart ? CrossingSpans(spans, run, q - part.LineOffset) : new List<InlineRun>();
            int reopenAt = p, closeAt = q;
            while (reopenAt < u0 && char.IsWhiteSpace(part.Text[reopenAt - part.LineOffset])) reopenAt++;
            while (closeAt > u1 && char.IsWhiteSpace(part.Text[closeAt - 1 - part.LineOffset])) closeAt--;
            var markers = new Dictionary<int, string[]>();
            foreach (InlineRun span in atLeft.Concat(atRight)) {
                if (span.Link || span.Opaque) return false;
                if (markers.ContainsKey(span.OpenStart)) continue;
                var cuts = new List<int>();
                if (atLeft.Contains(span)) { cuts.Add(p); cuts.Add(reopenAt); }
                if (atRight.Contains(span)) { cuts.Add(closeAt); cuts.Add(q); }
                markers[span.OpenStart] = CrossedSpanMarkers(part, span, cuts, local);
            }
            if (atLeft.Count + atRight.Count > 0) crossed = true;
            PlanSplitPairs(pairs, part, run, marker, atLeft, atRight, markers, p > openEnd ? p : -1, reopenAt, closeAt, q < closeStart ? q : -1);
            consumed.Add(run.OpenStart);
            foreach (InlineRun span in atLeft.Concat(atRight)) consumed.Add(span.OpenStart);
            expected += atLeft.Count + atRight.Count + (p > openEnd && q < closeStart ? 1 : p <= openEnd && q >= closeStart ? -1 : 0);
            if (p <= openEnd) local.Add(openStart, openEnd - openStart, string.Empty);
            else {
                string kept = ResolvedEmphasisMarker(part, marker, openStart, openEnd - openStart, p, 0);
                if (kept != marker) local.Add(openStart, openEnd - openStart, kept);
                string close = CrossedClosers(atLeft, markers) + (kept == marker ? part.Text.Substring(run.CloseStart, run.CloseEnd - run.CloseStart) : kept);
                string reopen = CrossedOpeners(atLeft, markers);
                if (reopen.Length > 0 && reopenAt == p) local.Add(p, 0, close + reopen);
                else {
                    local.Add(p, 0, close);
                    if (reopen.Length > 0) local.Add(reopenAt, 0, reopen);
                }
            }
            if (q >= closeStart) local.Add(closeStart, closeEnd - closeStart, string.Empty);
            else {
                string kept = ResolvedEmphasisMarker(part, marker, q, 0, closeStart, closeEnd - closeStart);
                if (kept != marker) local.Add(closeStart, closeEnd - closeStart, kept);
                string close = CrossedClosers(atRight, markers);
                string reopen = kept + CrossedOpeners(atRight, markers);
                if (close.Length > 0 && closeAt == q) local.Add(q, 0, close + reopen);
                else {
                    if (close.Length > 0) local.Add(closeAt, 0, close);
                    local.Add(q, 0, reopen);
                }
            }
        }
        foreach (InlineRun run in redundant) consumed.Add(run.OpenStart);
        pairs.AddRange(KeptPairs(part.Piece, consumed));
        if (!SettleInlineEdits(part.Piece, local.Edits, pairs) || !CoalesceEdits(local.Edits)) return false;
        if (crossed && SpanCount(part.Piece, EditedLine(part, local.Edits)) != part.Piece.Spans.Count + expected) return false;
        result.Edits.AddRange(local.Edits);
        return true;
    }

    static void PlanSplitPairs(List<PlannedPair> pairs, EmphasisPart part, InlineRun run, string marker, List<InlineRun> atLeft, List<InlineRun> atRight,
        Dictionary<int, string[]> markers, int leftAt, int reopenAt, int closeAt, int rightAt) {
        int leftClosers = CrossedClosers(atLeft, markers).Length, rightClosers = CrossedClosers(atRight, markers).Length;
        int width = run.OpenEnd - run.OpenStart, closeWidth = run.CloseEnd - run.CloseStart;
        if (leftAt >= 0) PlanPair(pairs, marker, MarkAt(part.LineOffset + run.OpenStart), MarkInto(leftAt, leftClosers));
        if (rightAt >= 0) PlanPair(pairs, marker, MarkInto(rightAt, closeAt == rightAt ? rightClosers : 0), MarkAt(part.LineOffset + run.CloseStart));
        var spans = new List<InlineRun>(atLeft);
        spans.AddRange(atRight.FindAll(span => !atLeft.Exists(left => left.OpenStart == span.OpenStart)));
        foreach (InlineRun span in spans) {
            string[] texts = markers[span.OpenStart];
            MarkPlace from = MarkAt(part.LineOffset + span.OpenStart);
            int index = atLeft.FindIndex(other => other.OpenStart == span.OpenStart);
            if (index >= 0) {
                PlanPair(pairs, texts[0], from, MarkInto(leftAt, CrossedClosers(atLeft.GetRange(index + 1, atLeft.Count - index - 1), markers).Length));
                from = MarkInto(reopenAt, (reopenAt == leftAt ? leftClosers + closeWidth : 0) + CrossedOpeners(atLeft.GetRange(0, index), markers).Length);
            }
            index = atRight.FindIndex(other => other.OpenStart == span.OpenStart);
            if (index >= 0) {
                PlanPair(pairs, texts[0], from, MarkInto(closeAt, CrossedClosers(atRight.GetRange(index + 1, atRight.Count - index - 1), markers).Length));
                from = MarkInto(rightAt, (closeAt == rightAt ? rightClosers : 0) + width + CrossedOpeners(atRight.GetRange(0, index), markers).Length);
            }
            PlanPair(pairs, texts[0], from, MarkAt(part.LineOffset + span.CloseStart));
        }
    }

    static List<InlineRun> RedundantNestedRuns(EmphasisPart part) {
        var redundant = new List<InlineRun>();
        foreach (InlineRun run in part.Runs) {
            if (!OverlapsPartContent(part, run)) continue;
            foreach (InlineRun outer in part.Runs) {
                if (outer.OpenEnd > run.OpenStart || run.CloseEnd > outer.CloseStart || !OverlapsPartContent(part, outer)) continue;
                redundant.Add(run);
                break;
            }
        }
        return redundant;
    }

    static bool OverlapsPartContent(EmphasisPart part, InlineRun run) {
        return Math.Max(part.Start, part.LineOffset + run.OpenEnd) < Math.Min(part.End, part.LineOffset + run.CloseStart);
    }

    static List<InlineRun> NonCodeSpans(InlinePiece piece) {
        var spans = new List<InlineRun>();
        foreach (InlineRun run in piece.Runs) if (!run.Code && run.HtmlAlias == null) spans.Add(run);
        foreach (InlineHtml.Tag tag in piece.Html) {
            bool opaque = IsHtmlCode(tag);
            spans.Add(new InlineRun { OpenStart=tag.Start, OpenEnd=opaque ? tag.CloseEnd : tag.End,
                CloseStart=opaque ? tag.CloseEnd : tag.CloseStart, CloseEnd=tag.CloseEnd, HtmlAlias=tag.Name, Opaque=opaque });
        }
        foreach (LinkSpan link in piece.Links) {
            bool opaque = link.LabelEnd < 0;
            spans.Add(new InlineRun { Link=true, Opaque=opaque, OpenStart=link.Start,
                OpenEnd=opaque ? link.End : link.Start + 1, CloseStart=opaque ? link.End : link.LabelEnd, CloseEnd=link.End });
        }
        return spans;
    }

    static List<InlineRun> CrossingSpans(List<InlineRun> spans, InlineRun outer, int at) {
        var crossing = new List<InlineRun>();
        foreach (InlineRun span in spans) {
            if (span.OpenStart < outer.OpenEnd || span.CloseEnd > outer.CloseStart) continue;
            if (span.Opaque ? span.OpenStart < at && at < span.CloseEnd : span.OpenEnd < at && at < span.CloseStart) crossing.Add(span);
        }
        crossing.Sort(delegate(InlineRun x, InlineRun y) {
            int order = x.OpenStart.CompareTo(y.OpenStart);
            return order != 0 ? order : y.CloseEnd.CompareTo(x.CloseEnd);
        });
        return crossing;
    }

    static string[] CrossedSpanMarkers(EmphasisPart part, InlineRun span, List<int> cuts, CommandResult edits) {
        string open = part.Text.Substring(span.OpenStart, span.OpenEnd - span.OpenStart);
        string close = part.Text.Substring(span.CloseStart, span.CloseEnd - span.CloseStart);
        if (span.HtmlAlias != null) return new[] { open, close };
        int from = part.LineOffset + span.OpenStart, fromLength = open.Length;
        bool flip = false;
        for (int i = 0; i <= cuts.Count && !flip; i += 2) {
            int to = i < cuts.Count ? cuts[i] : part.LineOffset + span.CloseStart;
            int toLength = i < cuts.Count ? 0 : close.Length;
            flip = ResolvedEmphasisMarker(part, open, from, fromLength, to, toLength) != open;
            if (i + 1 < cuts.Count) { from = cuts[i + 1]; fromLength = 0; }
        }
        if (!flip) return new[] { open, close };
        string canonical = MarkdownInlineSpans.CanonicalEmphasisMarker(open);
        edits.Add(part.LineOffset + span.OpenStart, open.Length, canonical);
        edits.Add(part.LineOffset + span.CloseStart, close.Length, canonical);
        return new[] { canonical, canonical };
    }

    static string CrossedClosers(List<InlineRun> crossing, Dictionary<int, string[]> markers) {
        var text = new StringBuilder();
        for (int i = crossing.Count - 1; i >= 0; i--) text.Append(markers[crossing[i].OpenStart][1]);
        return text.ToString();
    }

    static string CrossedOpeners(List<InlineRun> crossing, Dictionary<int, string[]> markers) {
        var text = new StringBuilder();
        for (int i = 0; i < crossing.Count; i++) text.Append(markers[crossing[i].OpenStart][0]);
        return text.ToString();
    }

    static string EditedLine(EmphasisPart part, List<SourceEdit> edits) {
        var text = new StringBuilder(part.Text);
        SourceEdit[] ordered = AscendingEdits(edits);
        for (int i = ordered.Length - 1; i >= 0; i--)
            text.Remove(ordered[i].Offset - part.LineOffset, ordered[i].Length).Insert(ordered[i].Offset - part.LineOffset, ordered[i].Text);
        return text.ToString();
    }

    static int SpanCount(InlinePiece piece, string text) {
        var edited = new InlinePiece(piece.Document, text, piece.Start, piece.Table, piece.HtmlEmphasis);
        return edited.Links.Count == piece.Links.Count ? edited.Spans.Count : -1;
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

    static bool ApplyEmphasisPart(TextDocument document, EmphasisPart part, string marker, CommandResult target) {
        var result = new CommandResult();
        var pairs = new List<PlannedPair>();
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
                && !ApplyEmphasisGap(document, part, cursor, gapEnd, leftIndex, rightIndex, marker, result, groups, pairs)) return false;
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
        var consumed = new HashSet<int>();
        foreach (InlineRun run in part.Runs) consumed.Add(run.OpenStart);
        pairs.AddRange(KeptPairs(part.Piece, consumed));
        foreach (EmphasisGroup group in resolved) {
            PlanPair(pairs, group.Marker, new MarkPlace { At=group.Open, Inserted=group.OpenEdit >= 0 },
                new MarkPlace { At=group.Close, Inserted=group.CloseEdit >= 0 });
        }
        if (!SettleInlineEdits(part.Piece, result.Edits, pairs)) return false;
        target.Edits.AddRange(result.Edits);
        return true;
    }

    static bool ApplyEmphasisGap(TextDocument document, EmphasisPart part, int gapStart, int gapEnd, int leftIndex, int rightIndex, string marker, CommandResult result, EmphasisGroup[] groups, List<PlannedPair> pairs) {
        bool leftTouches = leftIndex >= 0 && part.LineOffset + part.Runs[leftIndex].CloseEnd == gapStart;
        bool rightTouches = rightIndex >= 0 && part.LineOffset + part.Runs[rightIndex].OpenStart == gapEnd;
        List<InlineRun> others = part.Piece.Spans;
        if (leftTouches && rightTouches) {
            InlineRun mergeLeft = part.Runs[leftIndex];
            InlineRun mergeRight = part.Runs[rightIndex];
            if (string.CompareOrdinal(RunMarker(part, mergeLeft), RunMarker(part, mergeRight)) == 0
                && !MoveCrossesSpan(others, mergeLeft.CloseStart, mergeRight.OpenEnd, mergeLeft, mergeRight)) {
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
        if (leftTouches && MoveCrossesSpan(others, part.Runs[leftIndex].CloseStart, b - part.LineOffset, part.Runs[leftIndex])) leftTouches = false;
        if (rightTouches && MoveCrossesSpan(others, a - part.LineOffset, part.Runs[rightIndex].OpenEnd, part.Runs[rightIndex])) rightTouches = false;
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
        List<int> segments = EmphasisSegments(part.Piece, a - part.LineOffset, b - part.LineOffset);
        for (int i = 0; i < segments.Count; i += 2) {
            if (!CanWriteEmphasisMarkers(document, marker, part.LineOffset + segments[i])
                || !CanWriteEmphasisMarkers(document, marker, part.LineOffset + segments[i + 1])) return false;
        }
        for (int i = 0; i < segments.Count; i += 2) {
            result.Add(part.LineOffset + segments[i], 0, marker);
            result.Add(part.LineOffset + segments[i + 1], 0, marker);
            PlanPair(pairs, marker, MarkInto(part.LineOffset + segments[i], 0), MarkInto(part.LineOffset + segments[i + 1], 0));
        }
        return true;
    }

    static bool MoveCrossesSpan(List<InlineRun> spans, int from, int to, params InlineRun[] moved) {
        foreach (InlineRun span in spans) {
            if (Array.Exists(moved, m => span.OpenStart == m.OpenStart && span.CloseEnd == m.CloseEnd)) continue;
            if (to <= span.OpenStart || from >= span.CloseEnd) continue;
            if (span.Opaque || StraddlesSpan(span, from, to)) return true;
        }
        return false;
    }

    static bool StraddlesSpan(InlineRun span, int a, int b) {
        return b > span.OpenStart && a < span.CloseEnd &&
            !(a >= span.OpenEnd && b <= span.CloseStart) && !(a <= span.OpenStart && b >= span.CloseEnd);
    }

    static List<int> EmphasisSegments(InlinePiece piece, int a, int b) {
        string text = piece.Text;
        var segments = new List<int>();
        var cuts = new List<int> { a, b };
        var straddled = new List<InlineRun>();
        foreach (InlineRun span in piece.Spans) {
            if (!StraddlesSpan(span, a, b)) continue;
            straddled.Add(span);
            foreach (int cut in new[] { span.OpenStart, span.OpenEnd, span.CloseStart, span.CloseEnd })
                if (cut > a && cut < b) cuts.Add(cut);
        }
        if (straddled.Count == 0) { segments.Add(a); segments.Add(b); return segments; }
        cuts.Sort();
        for (int i = 0; i + 1 < cuts.Count; i++) {
            int x = cuts[i], y = cuts[i + 1];
            bool inMarker = false;
            foreach (InlineRun span in straddled)
                if ((x >= span.OpenStart && y <= span.OpenEnd) || (x >= span.CloseStart && y <= span.CloseEnd)) inMarker = true;
            if (inMarker) continue;
            while (x < y && char.IsWhiteSpace(text[x])) x++;
            while (y > x && char.IsWhiteSpace(text[y - 1])) y--;
            if (x >= y) continue;
            segments.Add(x);
            segments.Add(y);
        }
        return segments;
    }

    static bool CanWriteEmphasisMarkers(TextDocument document, string insert, int at) {
        if (insert[0] != '~') return true;
        return !EditCreatesFence(document, at, at, insert, string.Empty);
    }

    static bool CaretInsideInlineCode(TextDocument document, int caret) {
        return SelectionTouchesInlineCode(document, caret, 0);
    }

    static bool SelectionTouchesInlineCode(TextDocument document, int start, int length) {
        int end = start + length;
        List<DocumentLine> lines = TouchedLines(document, start, length);
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            var block = new LineBlock(document, line, MarkdownLivePreview.CommandBlockScanLimit);
            if (TableLineKind(text, block) != 1) {
                int bodyStart, bodyEnd;
                if (!InlineBodyRange(line, text, block, out bodyStart, out bodyEnd)) continue;
                string body = bodyStart == line.Offset && bodyEnd == line.EndOffset
                    ? text : text.Substring(bodyStart - line.Offset, bodyEnd - bodyStart);
                if (PieceTouchesCode(document, body, false, start - bodyStart, end - bodyStart)) return true;
            } else foreach (MarkdownLivePreview.Cell cell in InlineEditableCells(document, line, text)) {
                int offset = line.Offset + cell.Start;
                if (PieceTouchesCode(document, text.Substring(cell.Start, cell.End - cell.Start), true, start - offset, end - offset)) return true;
            }
        }
        return false;
    }

    static bool IsHtmlCode(InlineHtml.Tag tag) {
        return tag != null && (InlineHtml.Code(tag.Name) || tag.Name == "pre");
    }

    static bool PieceTouchesCode(TextDocument document, string text, bool table, int start, int end) {
        foreach (var token in MarkdownLivePreview.CommandInlineTokens(document, text, table)) {
            if (token.Kind != MarkdownLivePreview.InlineTokenKind.Code &&
                !(token.Kind == MarkdownLivePreview.InlineTokenKind.Html && IsHtmlCode(token.Tag))) continue;
            if (token.Start < end && start < token.End && !(start <= token.Start && end >= token.End)) return true;
        }
        return false;
    }

    static bool InlineBodyRange(DocumentLine line, string text, LineBlock block, out int bodyStart, out int bodyEnd) {
        LinePrefix prefix = ParsePrefix(text);
        int start = prefix.HeadingLevel > 0 ? prefix.Heading.BodyStart : prefix.BodyStart;
        bool editable = prefix.HeadingLevel > 0 || text.IndexOf('[', start) < 0 || SkipBlockMarker(text, prefix, block, ref start);
        int end = prefix.HeadingLevel > 0 ? prefix.Heading.BodyEnd : line.Length;
        if (editable && prefix.HeadingLevel == 0 && start == prefix.IndentEnd && text.IndexOf('<') >= 0 && !block.Info.InTable) {
            InlineHtml.Tag frame, details;
            if (MarkdownLivePreview.TryFrameTags(text, out frame, out details)
                && MarkdownLivePreview.IsBlockFrame(frame, text, block.Info.Before) && frame.Name != "pre") {
                start = frame.End;
                end = frame.CloseStart;
            }
        }
        bodyStart = line.Offset + start;
        bodyEnd = line.Offset + end;
        return editable;
    }

    static bool SkipBlockMarker(string text, LinePrefix prefix, LineBlock block, ref int start) {
        if (start > (prefix.HasList ? prefix.ListEnd : prefix.IndentEnd)) {
            int markerEnd, title;
            string word;
            if (MarkdownPlainText.AlertMarker(text, start, out markerEnd, out title, out word) == AlertKind.None
                || !StartsAlert(text, prefix, block.Info)) return true;
            start = title;
            return title < text.Length;
        }
        if (prefix.HasList) return true;
        bool note;
        int idStart, idEnd, colon, body, end;
        if (!MarkdownPlainText.DefinitionAt(text, start, out note, out idStart, out idEnd, out colon, out body, out end))
            return !MarkdownPlainText.TocAt(text, start) || !MarkdownLivePreview.IsTocAt(block.Info);
        if (IndentColumns(text, 0, start) > 3 || !ReferenceTable.CanDefine(block.Info)) return true;
        if (!note) return false;
        while (body < text.Length && (text[body] == ' ' || text[body] == '\t')) body++;
        start = body;
        return true;
    }

    static bool StartsAlert(string text, LinePrefix prefix, MarkdownLivePreview.LineBlockInfo info) {
        if (!info.StateKnown) return false;
        if (prefix.HasList) return info.After.Alert == AlertKind.None;
        int depth = MarkdownLivePreview.QuoteMarkers(text).Depth;
        if (info.After.Quote > 0) return depth > info.Before.Quote;
        return !Object.ReferenceEquals(info.After.List, info.Before.List) || depth > info.Before.ItemQuote;
    }

    static bool CaretInEditableText(TextDocument document, ref int caret) {
        DocumentLine line = document.GetLineByOffset(caret);
        int start, end;
        bool table;
        if (!TryResolvePiece(document, line, caret, MarkdownLivePreview.CommandBlockScanLimit, out start, out end, out table)) return false;
        if (table) return true;
        if (IsRuleRoleLine(document, line)) return false;
        caret = Math.Max(start, Math.Min(caret, end));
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

    internal static SourceEdit[] AscendingEdits(List<SourceEdit> edits) {
        return edits.OrderBy(edit => edit.Offset).ThenBy(edit => edit.Length).ToArray();
    }

    internal static void FinishSelection(CommandResult result, int originalStart, int originalEnd) {
        SourceEdit[] ordered = AscendingEdits(result.Edits);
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
        internal int FirstOrigin;
        internal int DashOrigin;
        internal bool WasSetext;
        internal bool IntactFenceBody;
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
        readonly bool[] fenceBody;
        internal readonly List<PlannedGuardRow> Rows = new List<PlannedGuardRow>();
        internal readonly List<string> Texts = new List<string>();
        readonly StringBuilder sb = new StringBuilder();
        int firstOrigin = -1, dashOrigin = -1, previousOrigin;
        bool intactOrigins = true, afterDashGap, seenDash;
        bool pendingCr;
        string prevDelim;
        int rowStreamPos;
        int firstSurvivingOffset = -1;
        int rowStartEditIdx = -1;
        int rowStartEditPos = -1;
        int prevNlEditIdx = -1;
        int prevNlEditPos = -1;

        internal GuardRowProjector(TextDocument document, int startLineNum, bool[] oldSetextByIndex, bool[] fenceBody, int initialStreamPos) {
            this.document = document;
            this.startLineNum = startLineNum;
            this.oldSetextByIndex = oldSetextByIndex;
            this.fenceBody = fenceBody;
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
            if (sb.Length == 0) firstOrigin = origOffset;
            if (origOffset < 0 || origOffset != firstOrigin + sb.Length) intactOrigins = false;
            if (dashOrigin >= 0 && (origOffset < 0 || origOffset != previousOrigin + 1)) afterDashGap = true;
            if (ch == '-') {
                if (!seenDash) { dashOrigin = origOffset; seenDash = true; }
                else if (afterDashGap) dashOrigin = -1;
            }
            previousOrigin = origOffset;
            sb.Append(ch);
            if (origOffset >= 0 && firstSurvivingOffset < 0) firstSurvivingOffset = origOffset;
        }

        internal void FlushRow() {
            int anchorOffset = firstSurvivingOffset >= 0 ? firstSurvivingOffset : rowStreamPos;
            if (anchorOffset < 0) anchorOffset = 0;
            if (anchorOffset > document.TextLength) anchorOffset = document.TextLength;
            DocumentLine anchorLine = document.GetLineByOffset(anchorOffset);
            int idx = anchorLine.LineNumber - startLineNum;
            bool wasSetext = firstSurvivingOffset >= 0 && idx >= 0 && idx < oldSetextByIndex.Length && oldSetextByIndex[idx];
            bool intact = intactOrigins && firstSurvivingOffset == anchorLine.Offset && idx >= 0 && idx < fenceBody.Length && fenceBody[idx] && sb.Length == anchorLine.Length;
            Rows.Add(new PlannedGuardRow {
                Line = anchorLine,
                FirstOrigin = firstOrigin,
                DashOrigin = dashOrigin,
                WasSetext = wasSetext,
                IntactFenceBody = intact,
                PrevDelimiter = prevDelim,
                StartEditResultIdx = rowStartEditIdx,
                StartEditTextPos = rowStartEditPos,
                PrevNewlineEditResultIdx = prevNlEditIdx,
                PrevNewlineEditTextPos = prevNlEditPos
            });
            Texts.Add(sb.ToString());
            sb.Length = 0;
            firstOrigin = dashOrigin = -1;
            intactOrigins = true;
            seenDash = afterDashGap = false;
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

    static void SpliceGuardBlankInEdit(TextDocument document, CommandResult result, ref Dictionary<int, int> editTextShift, int resultIdx, int origTextPos, string nl) {
        if (editTextShift == null) editTextShift = new Dictionary<int, int>();
        int shift;
        editTextShift.TryGetValue(resultIdx, out shift);
        int pos = origTextPos + shift;
        SourceEdit prev = result.Edits[resultIdx];
        string nextText = prev.Text.Insert(pos, nl);
        result.Edits[resultIdx] = new SourceEdit(prev.Offset, prev.Length, nextText);
        if (pos == 0) LineMarks.ExtendGapNote(document, prev.Offset, prev.Text, nextText, prev.Offset + nl.Length, nl.Length);
        editTextShift[resultIdx] = shift + nl.Length;
    }

    static string GuardBlankNewline(TextDocument document, DocumentLine prevSurviving, DocumentLine target) {
        if (prevSurviving != null && prevSurviving.DelimiterLength > 0)
            return document.GetText(prevSurviving.EndOffset, prevSurviving.DelimiterLength);
        return NewlineConverter.ForLine(document, target, NewlineConverter.DefaultNewline);
    }

    static void InsertGuardBlank(TextDocument document, CommandResult result, Dictionary<int, int> offsetToEdit, ref Dictionary<int, int> editTextShift, int lineStart, string nl, bool adjustCaret) {
        int existing;
        if (offsetToEdit.TryGetValue(lineStart, out existing)) {
            SourceEdit prev = result.Edits[existing];
            string nextText = nl + prev.Text;
            result.Edits[existing] = new SourceEdit(prev.Offset, prev.Length, nextText);
            LineMarks.ExtendGapNote(document, prev.Offset, prev.Text, nextText, prev.Offset + nl.Length, nl.Length);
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
        bool[] fenceBody = new bool[oldSetextByIndex.Length];
        for (DocumentLine cur = startLine; cur != null; cur = cur == lastLine ? null : cur.NextLine) {
            bool oldIsSetext;
            fenceBody[cur.LineNumber - startLine.LineNumber] = oldState.Fence != '\0';
            oldState = MarkdownLivePreview.StepGuardDocumentRow(document, cur, origFront, oldState, out oldIsSetext);
            oldSetextByIndex[cur.LineNumber - startLine.LineNumber] = oldIsSetext;
        }

        GuardRowProjector projector = new GuardRowProjector(document, startLine.LineNumber, oldSetextByIndex, fenceBody, startLine.Offset);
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
                string stars = pRows[r].IntactFenceBody ? null : MarkdownLivePreview.NeutralizeDashRule(pTexts[r]);
                bool neutralized = false;
                if (stars != null) {
                    int firstDash = pTexts[r].IndexOf('-');
                    int lastDash = pTexts[r].LastIndexOf('-');
                    if (pRows[r].DashOrigin >= 0) {
                        result.Add(pRows[r].DashOrigin, lastDash - firstDash + 1, stars.Substring(firstDash, lastDash - firstDash + 1));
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
                        SpliceGuardBlankInEdit(document, result, ref editTextShift, row.PrevNewlineEditResultIdx, row.PrevNewlineEditTextPos, nl);
                    } else if (row.StartEditResultIdx >= 0 && result.Edits[row.StartEditResultIdx].Offset < curLine.Offset) {
                        SpliceGuardBlankInEdit(document, result, ref editTextShift, row.StartEditResultIdx, row.StartEditTextPos, nl);
                    } else if (!IsOffsetStrictlyInsideEdit(sorted, sortedPrefixMaxEnd, curLine.Offset)) {
                        InsertGuardBlank(document, result, offsetToEdit, ref editTextShift, curLine.Offset, nl, adjustCaret);
                    } else if (row.StartEditResultIdx >= 0) {
                        SpliceGuardBlankInEdit(document, result, ref editTextShift, row.StartEditResultIdx, row.StartEditTextPos, nl);
                    } else if (row.FirstOrigin >= 0) {
                        InsertGuardBlank(document, result, offsetToEdit, ref editTextShift, row.FirstOrigin, nl, adjustCaret);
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
                string stars = oldState.Fence != '\0' ? null : MarkdownLivePreview.NeutralizeDashRule(origText);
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
                    InsertGuardBlank(document, result, offsetToEdit, ref editTextShift, origLine.Offset, nl, adjustCaret);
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

    internal static bool PlainWordBody(string text, int first, int end) {
        if (first >= end || !char.IsLetter(text[first])) return false;
        for (int i = first + 1; i < end; i++) {
            char c = text[i];
            if (c != ' ' && c != '\t' && c != ',' && c != '!' && c != '?' && !char.IsLetterOrDigit(c)) return false;
        }
        return true;
    }

    static CommandResult PlainPrefixRows(TextDocument document, int start, int length, string marker) {
        if (start != 0 || length != document.TextLength || document.LineCount < 2 ||
            document.LineCount > MarkdownLivePreview.CommandBlockScanLimit) return null;
        DocumentLine first = document.GetLineByNumber(1);
        if (first.Length == 0 || first.Length > MarkdownLivePreview.ParseLimit) return null;
        string sample = LineText(document, first);
        LinePrefix prefix = ParsePrefix(sample);
        bool heading = marker[0] == '#';
        if (prefix.HasList && (prefix.Kind != ListKind.Bullet || !heading && marker != "> ")) return null;
        if (prefix.QuoteEnd > 0 && marker == "> ") return null;
        int body = prefix.ListEnd;
        if (prefix.IndentEnd != 0 || body != prefix.QuoteEnd + (prefix.HasList ? 2 : 0) ||
            (prefix.QuoteEnd != 0 && !sample.StartsWith("> ", StringComparison.Ordinal)) ||
            prefix.QuoteEnd > 2 || !PlainWordBody(sample, body, sample.Length)) return null;
        int remove = heading ? body - prefix.QuoteEnd : 0;
        int slot = marker == "> " ? 0 : prefix.QuoteEnd;
        int delta = marker.Length - remove;
        if (length + (long)document.LineCount * delta > int.MaxValue) return null;
        string raw = document.GetText(0, length);
        var splice = new RowSplice(document.LineCount, remove, marker.Length);
        int pos = 0;
        for (DocumentLine line = first; line != null; line = line.NextLine) {
            if (line.Length <= body || line.Length > MarkdownLivePreview.ParseLimit - delta ||
                string.CompareOrdinal(raw, pos, sample, 0, body) != 0 ||
                !PlainWordBody(raw, pos + body, pos + line.Length)) return null;
            splice.Append(raw, pos + slot, remove, marker);
            pos += line.TotalLength;
        }
        int selectedStart = slot == 0 ? marker.Length : 0;
        return splice.Finish(document, raw, selectedStart, length + document.LineCount * delta - selectedStart, true, 0);
    }

    internal static CommandResult SetHeading(TextDocument document, int selectionStart, int selectionLength, int level) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (level < 0 || level > 6) return null;
        if (level > 0 && selectionLength > 0) {
            var plain = PlainPrefixRows(document, selectionStart, selectionLength, new string('#', level) + " ");
            if (plain != null) return plain;
        }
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
            bool itemQuote = prefix.ItemQuoteEnd > prefix.ListEnd;
            int lineBody = itemQuote ? prefix.ItemQuoteEnd : prefix.QuoteEnd;
            bool removeList = prefix.HasList && !itemQuote;
            bool deepRoom = !itemQuote && prefix.QuoteEnd == prefix.IndentEnd && prefix.IndentEnd > 3;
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

            int slot = deepRoom && addHeading ? line.Offset : line.Offset + (!removeList && removeHeading ? prefix.HeadingStart : lineBody);
            int listStart = removeList && target > 0 ? (deepRoom ? 0 : prefix.QuoteEnd) : prefix.ListStart;
            bool replaceHeading = removeHeading && addHeading && !removeList && !(deepRoom && addHeading) && slot == line.Offset + prefix.HeadingStart;
            if (removeList) result.Add(line.Offset + listStart, prefix.ListEnd - listStart, string.Empty);
            else if (deepRoom && addHeading) result.Add(line.Offset, prefix.IndentEnd, string.Empty);
            if (removeHeading && !replaceHeading) result.Add(line.Offset + prefix.HeadingStart, prefix.HeadingEnd - prefix.HeadingStart, string.Empty);
            if (removeClosing) result.Add(line.Offset + prefix.Heading.CloseStart, prefix.Heading.CloseEnd - prefix.Heading.CloseStart, string.Empty);
            if (addHeading) {
                string heading = new string('#', target) + " ";
                string esc = prefix.HeadingLevel == 0
                    ? EscapeAtxClosing(result, line, text, removeList ? prefix.ListEnd : (deepRoom ? prefix.IndentEnd : lineBody))
                    : string.Empty;
                result.Add(slot, replaceHeading ? prefix.HeadingEnd - prefix.HeadingStart : 0, heading + esc);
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
        result.PrefixRows = true;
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

    sealed class ListConversion {
        internal int IndentShift, OldContent, NewContent;
        internal int ContentShift { get { return Math.Max(0, NewContent - OldContent); } }
    }

    sealed class ListDependents {
        readonly int depth;
        readonly Dictionary<int, int> targets;
        readonly Dictionary<int, ListConversion> conversions;
        readonly HashSet<int> removed;
        readonly CommandResult result;
        readonly Dictionary<MarkdownLivePreview.ListState, ListConversion> shifts = new Dictionary<MarkdownLivePreview.ListState, ListConversion>();
        int blockColumns, blockContent, blockShift, quoteContent, quoteShift;

        internal ListDependents(int depth, Dictionary<int, int> targets, Dictionary<int, ListConversion> conversions, HashSet<int> removed, CommandResult result) {
            this.depth = depth;
            this.targets = targets;
            this.conversions = conversions;
            this.removed = removed;
            this.result = result;
        }

        internal bool Follow(MarkdownLivePreview.BlockState state) {
            if (quoteShift > 0 || (blockShift > 0 && MarkdownLivePreview.IsVerbatimOpen(state))) return true;
            for (MarkdownLivePreview.ListState item = state.List; item != null; item = item.Parent) {
                ListConversion shift;
                if (shifts.TryGetValue(item, out shift) && shift.ContentShift > 0) return true;
            }
            return false;
        }

        internal bool Move(DocumentLine line, int start, string text, MarkdownLivePreview.BlockState before, MarkdownLivePreview.BlockState after) {
            bool verbatim = MarkdownLivePreview.IsVerbatimOpen(after);
            if (MarkdownLivePreview.IsVerbatimOpen(before)) return blockShift == 0 || MoveVerbatim(line, start, text, !verbatim, before.Fence != '\0');
            int runContent = quoteContent, runShift = quoteShift, at = 0;
            quoteShift = blockShift = 0;
            while (at < text.Length && (text[at] == ' ' || text[at] == '\t')) at++;
            if (at == text.Length || removed.Contains(line.LineNumber)) return true;
            int columns = IndentColumns(text, 0, at), content = 0;
            MarkdownLivePreview.ListPrefix prefix;
            bool item = after.List != null && !after.Table && MarkdownLivePreview.ReadList(text, out prefix);
            ListConversion owner = null, sibling = null;
            for (MarkdownLivePreview.ListState state = item ? after.List.Parent : after.List; state != null && owner == null; state = state.Parent)
                if (columns >= state.Content && shifts.TryGetValue(state, out owner)) content = state.Content;
            int shift = owner == null ? 0 : owner.ContentShift;
            for (MarkdownLivePreview.ListState state = item ? before.List : null; state != null && sibling == null; state = state.Parent)
                if (state.QuoteDepth == 0 && state.Indent == columns && shifts.TryGetValue(state, out sibling)) shift = sibling.IndentShift;
            if (text[at] == '>') {
                if (owner == null && runShift > 0 && columns >= runContent) {
                    shift = runShift;
                    content = runContent;
                }
                quoteShift = shift;
                quoteContent = content;
            }
            int targetDepth;
            if (targets.TryGetValue(line.LineNumber, out targetDepth) && targetDepth == depth) {
                ListConversion conversion;
                if (item && conversions.TryGetValue(line.LineNumber, out conversion)) shifts[after.List] = conversion;
                return true;
            }
            if (shift > 0) {
                if (MarkdownStructuralInput.ChildShiftCrosses(text, 0, at, shift)) return false;
                result.Add(line.Offset + start + at, 0, new string(' ', shift));
            }
            if (verbatim) {
                blockShift = shift;
                blockColumns = columns;
                blockContent = content;
            } else if (item)
                shifts[after.List] = new ListConversion { IndentShift=shift, OldContent=after.List.Content, NewContent=after.List.Content + shift };
            return true;
        }

        bool MoveVerbatim(DocumentLine line, int start, string text, bool closes, bool fence) {
            int at = 0, columns = 0;
            while (at < text.Length && columns < blockColumns && (text[at] == ' ' || text[at] == '\t')) columns += text[at++] == '\t' ? 4 : 1;
            if (columns < blockContent || string.IsNullOrWhiteSpace(text)) return true;
            if (closes) {
                int body = at;
                while (text[body] == ' ' || text[body] == '\t') body++;
                if (MarkdownStructuralInput.ChildShiftCrosses(text, 0, body, blockShift)) return false;
            } else if (fence && text.IndexOf('\t', 0, at) >= 0) return true;
            result.Add(line.Offset + start + at, 0, new string(' ', blockShift));
            return true;
        }
    }

    sealed class QuoteContainer {
        readonly DocumentLine[] lines;
        readonly string[] rows;
        readonly int[] starts;
        int[] runs;
        MarkdownLivePreview.LineBlockInfo[] blocks;

        internal int First { get { return lines[0].LineNumber; } }
        internal int Last { get { return lines[lines.Length - 1].LineNumber; } }

        internal QuoteContainer(IList<DocumentLine> lines, IList<string> rows, IList<int> starts, int first, int end) {
            this.lines = new DocumentLine[end - first];
            this.rows = new string[end - first];
            this.starts = new int[end - first];
            for (int i = 0; i < this.rows.Length; i++) {
                string text = rows[first + i];
                MarkdownLivePreview.QuotePrefix quote = MarkdownLivePreview.QuoteMarkers(text);
                int start = quote.Depth > 0 ? quote.FirstBodyStart : quote.IndentEnd;
                this.lines[i] = lines[first + i];
                this.rows[i] = text.Substring(start);
                this.starts[i] = starts[first + i] + start;
            }
        }

        internal MarkdownLivePreview.LineBlockInfo Block(int line) {
            if (runs == null) runs = QuoteRuns();
            return blocks[line - First];
        }

        internal QuoteContainer Inner(int line) {
            if (runs == null) runs = QuoteRuns();
            int at = line - First, end = at + 1;
            while (end < runs.Length && runs[end] == runs[at]) end++;
            return new QuoteContainer(lines, rows, starts, runs[at], end);
        }

        int[] QuoteRuns() {
            var result = new int[rows.Length];
            blocks = new MarkdownLivePreview.LineBlockInfo[rows.Length];
            var state = new MarkdownLivePreview.BlockState();
            MarkdownLivePreview.ListState owner = null;
            bool joined = false;
            for (int i = 0; i < rows.Length; i++) {
                MarkdownLivePreview.LineBlockInfo block;
                state = MarkdownLivePreview.StepBlock(rows, i, 0, state, out block);
                blocks[i] = block;
                bool marked = MarkdownLivePreview.QuoteMarkers(rows[i]).Depth > 0;
                result[i] = joined && MarkdownLivePreview.ContinuesQuoteRun(owner, block, marked) ? result[i - 1] : i;
                owner = MarkdownLivePreview.ItemQuoteOwnerAt(block);
                joined = owner != null || MarkdownLivePreview.ContinuesQuoteRun(null, block, marked);
            }
            return result;
        }

        internal bool Follow(int from, ListDependents dependents) {
            var state = new MarkdownLivePreview.BlockState();
            for (int i = 0, skipped = from - First; i < rows.Length; i++) {
                bool opened;
                MarkdownLivePreview.BlockState before = state;
                state = MarkdownLivePreview.StepPastedBlock(rows, i, null, -1, before, out opened);
                if (i >= skipped && !dependents.Move(lines[i], starts[i], rows[i], before, state)) return false;
            }
            return true;
        }
    }

    static bool ShiftListDependents(TextDocument document, List<DocumentLine> lines, Dictionary<int, ListConversion> conversions, HashSet<int> removed, CommandResult result) {
        bool grows = false;
        foreach (ListConversion item in conversions.Values) if (item.ContentShift > 0) grows = true;
        if (!grows) return true;
        var targets = new Dictionary<int, int>();
        foreach (DocumentLine line in lines) targets[line.LineNumber] = MarkdownLivePreview.QuoteMarkers(LineText(document, line)).Depth;
        var reached = new Dictionary<int, int>();
        var containers = new QuoteContainer[MarkdownLivePreview.MaxQuoteMarkers];
        foreach (DocumentLine line in lines) {
            int depth = targets[line.LineNumber], done;
            if (!conversions.ContainsKey(line.LineNumber) || (reached.TryGetValue(depth, out done) && line.LineNumber <= done)) continue;
            var dependents = new ListDependents(depth, targets, conversions, removed, result);
            done = lines[lines.Count - 1].LineNumber;
            if (!(depth == 0 ? FollowDocument(document, line, done, dependents) : FollowQuote(document, line, depth, containers, dependents, out done))) return false;
            reached[depth] = done;
        }
        return true;
    }

    static bool FollowDocument(TextDocument document, DocumentLine first, int last, ListDependents dependents) {
        MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, first, false, MarkdownLivePreview.CommandBlockScanLimit);
        if (!block.StateKnown) return false;
        MarkdownLivePreview.BlockState state = block.Before;
        for (DocumentLine line = first; line != null && (line.LineNumber <= last || dependents.Follow(state)); line = line.NextLine) {
            if (line.LineNumber - first.LineNumber > MarkdownLivePreview.CommandBlockScanLimit) return false;
            MarkdownLivePreview.BlockState before = state;
            state = MarkdownLivePreview.Step(document, line, before);
            if (!dependents.Move(line, 0, LineText(document, line), before, state)) return false;
        }
        return true;
    }

    static bool FindQuoteContainers(TextDocument document, DocumentLine item, int depth, QuoteContainer[] containers) {
        int number = item.LineNumber;
        for (int level = 0; level < depth; level++) {
            if (containers[level] == null || number < containers[level].First || number > containers[level].Last)
                containers[level] = level == 0 ? DocumentQuoteAt(document, item) : containers[level - 1].Inner(number);
            if (containers[level] == null) return false;
        }
        return true;
    }

    static bool FollowQuote(TextDocument document, DocumentLine item, int depth, QuoteContainer[] containers, ListDependents dependents, out int last) {
        const int scanLimit = MarkdownLivePreview.CommandBlockScanLimit;
        int number = last = item.LineNumber;
        if (!FindQuoteContainers(document, item, depth, containers)) return false;
        if (number - containers[0].First > scanLimit || containers[0].Last - number > scanLimit) return false;
        last = containers[depth - 1].Last;
        return containers[depth - 1].Follow(number, dependents);
    }

    static QuoteContainer DocumentQuoteAt(TextDocument document, DocumentLine item) {
        const int scanLimit = MarkdownLivePreview.CommandBlockScanLimit;
        MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, item, false, scanLimit);
        if (!block.StateKnown) return null;
        MarkdownLivePreview.ListState owner = MarkdownLivePreview.ItemQuoteOwnerAt(block);
        var run = new List<DocumentLine> { item };
        var bodies = new List<string> { LineText(document, item) };
        foreach (bool up in new[] { true, false }) {
            for (DocumentLine line = up ? item.PreviousLine : item.NextLine; line != null; line = up ? line.PreviousLine : line.NextLine) {
                string text = LineText(document, line);
                block = MarkdownLivePreview.BlockAt(document, line, false, scanLimit);
                if (!block.StateKnown) return null;
                if (!MarkdownLivePreview.ContinuesQuoteRun(owner, block, MarkdownLivePreview.QuoteMarkers(text).Depth > 0)) break;
                if (Math.Abs(line.LineNumber - item.LineNumber) > scanLimit) return null;
                run.Add(line);
                bodies.Add(text);
            }
            if (up) {
                run.Reverse();
                bodies.Reverse();
            }
        }
        return new QuoteContainer(run, bodies, new int[run.Count], 0, run.Count);
    }

    internal static CommandResult ToggleList(TextDocument document, int selectionStart, int selectionLength, ListKind kind) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        if (kind != ListKind.Bullet && kind != ListKind.Number && kind != ListKind.Task) return null;
        if (kind == ListKind.Bullet) {
            var plain = PlainPrefixRows(document, selectionStart, selectionLength, "- ");
            if (plain != null) return plain;
        }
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
        var conversions = new Dictionary<int, ListConversion>();
        var removedUnderlines = new HashSet<int>();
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
                if (parent != null && parent.WasList && oldIndent >= parent.OldContent && oldIndent < parent.NewContent)
                    indentShift = parent.NewContent - oldIndent;
                int number = current != null ? current.Count + 1 : 1;
                marker = number.ToString(CultureInfo.InvariantCulture) + ". ";
                int oldMarkerWidth = prefix.MarkerWidth;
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
                if (prefix.HasList) conversions[line.LineNumber] = new ListConversion { IndentShift=indentShift, OldContent=oldContent, NewContent=newContent };
            }
            DocumentLine underline = allKind ? null : SetextUnderlineFor(document, line);
            int setext = underline == null ? 0 : MarkdownLivePreview.ReadSetextUnderlineLevel(LineText(document, underline));
            string headingPrefix = setext > 0
                ? new string('#', setext) + " " + EscapeAtxClosing(result, line, text, prefix.ListStart)
                : string.Empty;
            if (!allKind && kind == ListKind.Bullet && headingPrefix.Length == 0 &&
                prefix.ListEnd < text.Length && text[prefix.ListEnd] == '[') {
                MarkdownLivePreview.ListPrefix projected;
                if (MarkdownLivePreview.ReadList(marker + text.Substring(prefix.ListEnd), out projected) && projected.Task) marker += "\\";
            }
            if (indentShift > 0) {
                string newLead = text.Substring(quoteEnd, prefix.ListStart - quoteEnd) + new string(' ', indentShift);
                result.Add(line.Offset + quoteEnd, prefix.ListEnd - quoteEnd, newLead + marker + headingPrefix);
            } else {
                int offset = line.Offset + prefix.ListStart;
                if (prefix.HasList) result.Add(offset, prefix.ListEnd - prefix.ListStart, marker + headingPrefix);
                else result.Add(offset, 0, marker + headingPrefix);
            }
            if (underline != null) {
                RemoveSetextUnderline(result, underline);
                removedUnderlines.Add(underline.LineNumber);
            }
        }

        if (result.Edits.Count == 0) return null;
        if (!ShiftListDependents(document, lines, conversions, removedUnderlines, result)) return null;
        GuardSetextAfterEdits(document, result);
        FinishSelection(result, selectionStart, selectionStart + selectionLength);
        result.PrefixRows = true;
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
    static string WithoutQuoteMarkers(string text, int depth) {
        for (int level = 0; level < depth; level++) {
            MarkdownLivePreview.QuotePrefix quote = MarkdownLivePreview.QuoteMarkers(text);
            if (quote.Depth == 0) return null;
            text = text.Substring(quote.FirstBodyStart);
        }
        return text;
    }

    static string WithoutOuterQuote(string text, LinePrefix prefix) {
        if (prefix.QuoteEnd <= prefix.IndentEnd || RemovalStartsFence(text, prefix.IndentEnd, prefix.FirstQuoteEnd, -1, -1)) return null;
        return text.Remove(prefix.IndentEnd, prefix.FirstQuoteEnd - prefix.IndentEnd);
    }

    static string LazyQuoteBreak(TextDocument document, DocumentLine line, string planned, string following, DocumentLine plannedLine, string plannedText, QuoteContainer[] containers) {
        DocumentLine previous = line.PreviousLine;
        if (previous == null) return null;
        MarkdownLivePreview.QuotePrefix kept = MarkdownLivePreview.QuoteMarkers(planned);
        MarkdownLivePreview.LineBlockInfo block;
        if (previous == plannedLine) {
            string row = WithoutQuoteMarkers(plannedText, kept.Depth);
            if (row == null) return null;
            MarkdownLivePreview.StepBlock(new[] { row }, 0, 0, new MarkdownLivePreview.BlockState(), out block);
        } else if (kept.Depth == 0) {
            block = MarkdownLivePreview.BlockAt(document, previous, false, MarkdownLivePreview.CommandBlockScanLimit);
        } else {
            if (!FindQuoteContainers(document, line, kept.Depth, containers) ||
                previous.LineNumber < containers[kept.Depth - 1].First) return null;
            block = containers[kept.Depth - 1].Block(previous.LineNumber);
        }
        if (!block.StateKnown) return null;
        string inner = WithoutQuoteMarkers(planned, kept.Depth);
        string after = following == null ? null : WithoutQuoteMarkers(following, kept.Depth);
        MarkdownLivePreview.LineBlockInfo next;
        MarkdownLivePreview.StepBlock(after == null ? new[] { inner } : new[] { inner, after }, 0, 0, block.After, out next);
        if (next.After.Quote <= 0 || MarkdownLivePreview.QuoteMarkers(inner).Depth > 0) return null;
        string markers = kept.Depth == 0 ? string.Empty : planned.Substring(0, kept.BodyStart).TrimEnd(' ', '\t');
        return GuardBlankNewline(document, previous, line) + markers;
    }

    internal static CommandResult ToggleQuote(TextDocument document, int selectionStart, int selectionLength) {
        if (!Validate(document, selectionStart, selectionLength)) return null;
        var plain = PlainPrefixRows(document, selectionStart, selectionLength, "> ");
        if (plain != null) return plain;
        List<DocumentLine> lines = ResolveBlockTargets(document, EditableLines(document, selectionStart, selectionLength), false);
        if (lines.Count == 0) return null;
        bool allQuoted = true;
        foreach (DocumentLine target in NonBlankTargets(document, lines)) {
            LinePrefix prefix = ParsePrefix(LineText(document, target));
            if (prefix.QuoteEnd <= prefix.IndentEnd) {
                allQuoted = false;
                break;
            }
        }

        CommandResult result = new CommandResult();
        int freshStart = -1;
        var containers = new QuoteContainer[MarkdownLivePreview.MaxQuoteMarkers];
        DocumentLine plannedLine = null;
        string plannedText = null;
        for (int i = 0; i < lines.Count; i++) {
            DocumentLine line = lines[i];
            string text = LineText(document, line);
            LinePrefix prefix = ParsePrefix(text);
            if (allQuoted) {
                if (prefix.QuoteEnd <= prefix.IndentEnd) continue;
                string planned = WithoutOuterQuote(text, prefix);
                if (planned == null) continue;
                int start = line.Offset + prefix.IndentEnd;
                int end = line.Offset + prefix.FirstQuoteEnd;
                DocumentLine below = line.NextLine;
                string following = below == null ? null : LineText(document, below);
                if (i + 1 < lines.Count && lines[i + 1] == below) following = WithoutOuterQuote(following, ParsePrefix(following)) ?? following;
                string gap = LazyQuoteBreak(document, line, planned, following, plannedLine, plannedText, containers);
                if (gap != null) result.Add(line.PreviousLine.EndOffset, 0, gap);
                result.Add(start, end - start, string.Empty);
                plannedLine = line;
                plannedText = planned;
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
        result.PrefixRows = true;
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
        line = BlockAnchorLine(document, line);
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
        int addedLines = 0;
        if (!terminated && !(line.Length == 0 && line.Offset == 0)) addedLines++;
        if (line.Length > 0) addedLines++;
        int ruleLine = line.LineNumber + (terminated ? 1 : 0) + addedLines;
        string rule = ruleLine <= 200 && document.LineCount > 0 && MarkdownLivePreview.FrontMatterEnd(document) == 0
            && MarkdownLivePreview.IsFrontMatterOpener(LineText(document, document.GetLineByNumber(1))) ? "***" : "---";
        CommandResult result = new CommandResult();
        result.Add(offset, 0, leading + rule + (trailing.Length > 0 ? trailing : newline));
        result.SelectionStart = offset + leading.Length + rule.Length + newline.Length;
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
        if (IsSetextUnderlineLine(document, first)) {
            for (int step = 0; step < MaxSetextLookahead && first.PreviousLine != null && InSetextSpan(document, first); step++) first = first.PreviousLine;
        }
        last = BlockAnchorLine(document, last);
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

    static bool SelectionMutatesFenceLine(DocumentLine line, int start, int end) {
        if (end > line.Offset && start < line.EndOffset) return true;
        if (end == line.Offset) {
            DocumentLine first = line;
            while (first.Offset > start) first = first.PreviousLine;
            return start > first.Offset && start <= first.EndOffset;
        }
        if (start != line.EndOffset || line.NextLine == null || end < line.NextLine.Offset) return false;
        DocumentLine next = line.NextLine;
        while (next.NextLine != null && next.NextLine.Offset <= end) next = next.NextLine;
        return end < next.EndOffset;
    }

    internal static CommandResult RemoveSelectionWithFences(TextDocument document, int selectionStart, int selectionLength, bool requireBasicView) {
        if (!Validate(document, selectionStart, selectionLength) || selectionLength <= 0) return null;
        if (requireBasicView && !MarkdownLivePreview.IsBasicView(document)) return null;
        int start = selectionStart;
        int end = selectionStart + selectionLength;
        if (start == 0 && end >= document.TextLength) return null;
        DocumentLine first = document.GetLineByOffset(start);
        DocumentLine last = document.GetLineByOffset(end - 1);
        if (last.NextLine != null && end == last.NextLine.Offset) last = last.NextLine;
        bool anyFenceShape = false;
        for (DocumentLine line = first; line != null; line = line.NextLine) {
            if (SelectionMutatesFenceLine(line, start, end)) {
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
                bool openerTouched = opener != null && SelectionMutatesFenceLine(opener, start, end);
                bool closerTouched = SelectionMutatesFenceLine(line, start, end);
                if (opener != null && (openerTouched || closerTouched) && !(opener.Offset >= start && line.EndOffset <= end)) {
                    AddFenceLineRemoval(document, opener, removals);
                    AddFenceLineRemoval(document, line, removals);
                }
            }
            if (Object.ReferenceEquals(line, last)) break;
        }
        if (curAfter.Fence != '\0' && curAfter.FenceStart != null) {
            DocumentLine openLine = curAfter.FenceStart;
            if (SelectionMutatesFenceLine(openLine, start, end)) {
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
    static string NormalizeLinkDestination(string destination) {
        string value = destination == null ? string.Empty : destination.Trim();
        string angle = "<" + value + ">";
        if (value.IndexOf(':') < 0 && value.IndexOf('@') >= 0 && MarkdownPlainText.AutolinkEnd(angle, 0) == angle.Length)
            return "mailto:" + value;
        return value;
    }

    static string AddressLink(string address, bool tablePipe) {
        string target = NormalizeLinkDestination(address);
        string label = EscapeLinkLabel(EncodeLinkLineBreaks(address));
        if (tablePipe) {
            label = EscapeCellPipes(label);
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

    static bool LinkUnderlineContext(string piece, bool[] literal, int start, int end, out bool underlined) {
        underlined = false;
        foreach (InlineHtml.Tag tag in InlineHtml.Parse(piece).Values) {
            if (tag.Name != UnderlineTag && tag.Name != UnderlineAlias || LiteralTag(tag, literal)) continue;
            TagSelection relation = ClassifyTagSelection(tag, start, end);
            if (relation == TagSelection.Inside) underlined = true;
            else if (relation == TagSelection.Crossing) return false;
        }
        return true;
    }

    static string WithLinkUnderline(string link, bool alreadyUnderlined) {
        return alreadyUnderlined ? link : UnderlineOpen + link + UnderlineClose;
    }

    static int AddNewLink(CommandResult result, int start, int length, string link, string piece, int column, bool table) {
        string escape = LinkOpenerEscape(piece, column, link[0] == '[', table);
        if (escape != null) result.Add(start - 1, 1, escape);
        result.Add(start, length, link);
        return escape == null ? 0 : 1;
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
        string destination = SerializeLinkDestination(NormalizeLinkDestination(url));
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
        int end = start + length;
        foreach (DocumentLine line in TouchedLines(document, start, length)) {
            string text = LineText(document, line);
            if (text.IndexOf('$') < 0) continue;
            var block = new LineBlock(document, line, MarkdownLivePreview.CommandBlockScanLimit);
            if (TableLineKind(text, block) != 1) {
                int bodyStart, bodyEnd;
                if (!InlineBodyRange(line, text, block, out bodyStart, out bodyEnd)) continue;
                string body = bodyStart == line.Offset && bodyEnd == line.EndOffset
                    ? text : text.Substring(bodyStart - line.Offset, bodyEnd - bodyStart);
                if (body.IndexOf('$') < 0) continue;
                foreach (var token in MarkdownLivePreview.CommandInlineTokens(document, body, false))
                    if (MarkdownLivePreview.InlineMathOverlaps(token, start - bodyStart, end - bodyStart)) return true;
            } else foreach (MarkdownLivePreview.Cell cell in InlineEditableCells(document, line, text)) {
                string cellText = text.Substring(cell.Start, cell.End - cell.Start);
                if (cellText.IndexOf('$') < 0) continue;
                int offset = line.Offset + cell.Start;
                foreach (var token in MarkdownLivePreview.CommandInlineTokens(document, cellText, true))
                    if (MarkdownLivePreview.InlineMathOverlaps(token, start - offset, end - offset)) return true;
            }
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
        if (SelectionTouchesInlineCode(document, selectionStart, selectionLength) || TouchesHtmlAnchor(document, selectionStart, selectionLength)) return null;
        CommandResult result = new CommandResult();
        if (selectionLength == 0) {
            int offset; string piece; bool underlined = false, table;
            if (InlinePieceSlice(document, selectionStart, out offset, out piece, out table)
                && !LinkUnderlineContext(piece, LiteralMask(document, piece, offset, table), selectionStart - offset, selectionStart - offset, out underlined)) return null;
            string address = url == null ? string.Empty : url.Trim();
            string link = WithLinkUnderline(AddressLink(address, LinkTargetHasTablePipe(document, selectionStart, address)), underlined);
            int leadShift = AddNewLink(result, selectionStart, 0, link, piece, selectionStart - offset, table);
            result.SelectionStart = selectionStart + leadShift + link.Length;
            result.SelectionLength = 0;
            if (!table) GuardSetextAfterEdits(document, result);
            result.SortEdits();
            return result;
        }
        List<LineSegment> segments = InlineSegments(document, selectionStart, selectionLength);
        if (segments.Count == 0) return null;
        string target = SerializeLinkDestination(NormalizeLinkDestination(url));
        bool anyNonTable = false;
        for (int i = 0; i < segments.Count; i++) {
            LineSegment segment = segments[i];
            if (!segment.Table) anyNonTable = true;
            string piece = document.GetText(segment.PieceStart, segment.PieceEnd - segment.PieceStart);
            int start = segment.Start - segment.PieceStart, end = segment.End - segment.PieceStart;
            bool underlined;
            var inline = new InlinePiece(document, piece, segment.PieceStart, segment.Table, false);
            if (!LinkUnderlineContext(piece, inline.Literal, start, end, out underlined)) return null;
            if (LinkPasteRules.CutsInlinePair(piece, start, end, TableLineKind(document, document.GetLineByOffset(segment.Start)) == 1)) return null;
            string label = EscapeLinkLabel(piece.Substring(start, end - start), true, CodeMask(inline, start, end));
            string destination = LinkTargetHasTablePipe(document, segment.Start, target) ? target.Replace("|", "%7C") : target;
            string link = WithLinkUnderline(LinkMarkdown(label, destination), underlined);
            int leadShift = AddNewLink(result, segment.Start, end - start, link, piece, start, segment.Table);
            if (segments.Count == 1 && segment.Start == selectionStart && end - start == selectionLength) {
                result.SelectionStart = selectionStart + leadShift + (underlined ? 0 : UnderlineOpen.Length) + 1;
                result.SelectionLength = label.Length;
                if (!segment.Table) GuardSetextAfterEdits(document, result);
                result.SortEdits();
                return result;
            }
        }
        if (result.Edits.Count == 0) return null;
        if (anyNonTable) GuardSetextAfterEdits(document, result);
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
        if (link) suffix = SplitDestinationSuffix(ref value);
        return DecodeDestinationPath(value);
    }

    static string SplitDestinationSuffix(ref string value) {
        int separator = value.IndexOfAny(new[] { '#', '?' });
        if (separator < 0) return string.Empty;
        string suffix = value.Substring(separator);
        value = value.Substring(0, separator);
        return suffix;
    }

    static string DecodeDestinationPath(string value) {
        return Uri.UnescapeDataString(value);
    }

    internal static string ImageDestinationPath(string value, out bool absolute, out Uri remote) {
        string suffix;
        string path = ImageDestinationPath(value, out absolute, out remote, out suffix);
        return suffix.Length == 0 ? path : DecodeDestinationPath(value);
    }

    internal static string ImageDestinationPath(string value, out bool absolute, out Uri remote, out string suffix) {
        remote = null;
        suffix = string.Empty;
        string scheme = DestinationScheme(value, out absolute);
        if (scheme == null) {
            suffix = SplitDestinationSuffix(ref value);
            return DecodeDestinationPath(value);
        }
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

    static bool[] CodeMask(InlinePiece piece, int start, int end) {
        bool[] mask = null;
        foreach (InlineRun run in piece.Runs) {
            if (!run.Code) continue;
            for (int p = Math.Max(start, run.OpenStart); p < Math.Min(end, run.CloseEnd); p++) {
                if (mask == null) mask = new bool[end - start];
                mask[p - start] = true;
            }
        }
        return mask;
    }

    static string EscapeLinkLabel(string label, bool markdownSource = false, bool[] code = null) {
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
                if (atEnd || MarkdownLivePreview.IsEscapableAsciiPunctuation(next)) escaped.Append('\\');
                escaped.Append('\\');
            } else if ((c == '[' || c == ']' || !markdownSource && c == '<') && !(code != null && i < code.Length && code[i])) {
                escaped.Append('\\').Append(c);
            } else {
                escaped.Append(c);
            }
        }
        return markdownSource ? escaped.ToString() : EscapeLabelFormatting(escaped.ToString());
    }

    static string EscapeLabelFormatting(string value) {
        while (true) {
            bool[] markers = null;
            foreach (var token in MarkdownLivePreview.InlineTokens(value)) {
                switch (token.Kind) {
                case MarkdownLivePreview.InlineTokenKind.Code:
                case MarkdownLivePreview.InlineTokenKind.Strong:
                case MarkdownLivePreview.InlineTokenKind.Emphasis:
                case MarkdownLivePreview.InlineTokenKind.Highlight:
                case MarkdownLivePreview.InlineTokenKind.Strike:
                case MarkdownLivePreview.InlineTokenKind.Math:
                    if (markers == null) markers = new bool[value.Length];
                    int width = token.Kind == MarkdownLivePreview.InlineTokenKind.Code ? token.DelimiterLength : token.BodyStart - token.Start;
                    for (int i = 0; i < width; i++) markers[token.Start + i] = markers[token.End - 1 - i] = true;
                    break;
                }
            }
            if (markers == null) return value;
            var text = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++) {
                if (markers[i]) text.Append('\\');
                text.Append(value[i]);
            }
            value = text.ToString();
        }
    }
    #endregion

    #region InsertImage
    internal static CommandResult InsertImage(TextDocument document, int caretOffset, string path, string alt, string selectedNewline = NewlineConverter.DefaultNewline) {
        return InsertImages(document, caretOffset, new[] { path }, new[] { alt }, selectedNewline);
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
        return ImageMarkdown(reference, alt, false);
    }

    static string ImageMarkdown(string reference, string alt, bool table) {
        string target = reference ?? string.Empty;
        string label = ImageAlt(alt);
        if (table) {
            target = target.Replace("|", "%7C");
            label = EscapeCellPipes(label);
        }
        if (target.IndexOf(' ') >= 0) target = "<" + target + ">";
        return "![" + label + "](" + target + ")";
    }

    static string EscapeCellPipes(string value) {
        if (value.IndexOf('|') < 0) return value;
        var text = new StringBuilder(value.Length);
        int slashes = 0;
        foreach (char c in value) {
            if (c == '|' && (slashes & 1) == 0) text.Append('\\');
            text.Append(c);
            slashes = c == '\\' ? slashes + 1 : 0;
        }
        return text.ToString();
    }

    static bool TouchesHtmlAnchor(TextDocument document, int start, int length) {
        if (length == 0) {
            int offset; string piece; bool table;
            if (!InlinePieceSlice(document, start, out offset, out piece, out table) || piece.IndexOf('<') < 0) return false;
            return PieceTouchesHtmlAnchor(document, piece, table, start - offset, start - offset, false);
        }
        foreach (LineSegment segment in InlineSegments(document, start, length)) {
            string piece = document.GetText(segment.PieceStart, segment.PieceEnd - segment.PieceStart);
            if (piece.IndexOf('<') < 0) continue;
            if (PieceTouchesHtmlAnchor(document, piece, segment.Table, segment.Start - segment.PieceStart, segment.End - segment.PieceStart, true)) return true;
        }
        return false;
    }

    static bool PieceTouchesHtmlAnchor(TextDocument document, string piece, bool table, int start, int end, bool range) {
        foreach (var token in MarkdownLivePreview.CommandInlineTokens(document, piece, table))
            if (token.Kind == MarkdownLivePreview.InlineTokenKind.Html && token.Tag != null && token.Tag.Name == "a"
                && (range ? token.Start < end && start < token.End : token.Start < start && start < token.End)
                && !string.IsNullOrEmpty(InlineHtml.Attribute(piece, token.Tag, "href"))) return true;
        return false;
    }

    internal static CommandResult InsertImages(TextDocument document, int caretOffset, IList<string> references, IList<string> alts, string selectedNewline = NewlineConverter.DefaultNewline) {
        if (!Validate(document, caretOffset, 0)) return null;
        if (references == null || alts == null || references.Count == 0 || references.Count != alts.Count) return null;
        string prefix = string.Empty;
        int below = BelowCodeBlock(document, caretOffset, selectedNewline, out prefix);
        if (below >= 0) {
            caretOffset = below;
        } else {
            if (TouchesCode(document, caretOffset, 0)) return null;
            if (!CaretInEditableText(document, ref caretOffset)) return null;
            if (CaretInsideInlineCode(document, caretOffset) || SelectionTouchesInlineMath(document, caretOffset, 0)) return null;
            LinkSpan link;
            if (FindLinkEdit(document, caretOffset, 0, out link)) return null;
            if (TouchesHtmlAnchor(document, caretOffset, 0)) return null;
        }
        DocumentLine line = document.GetLineByOffset(caretOffset);
        bool row = prefix.Length == 0 && TableLineKind(document, line) == 1;
        string newline = NewlineConverter.ForLine(document, line, selectedNewline);
        var text = new StringBuilder(prefix);
        if (below < 0) {
            string source = LineText(document, line);
            int point = caretOffset - line.Offset;
            int outside = OutsideEscape(source, point, row);
            if (outside != point) caretOffset = line.Offset + outside;
            else if (MarkdownInlineSpans.EscapesNext(source, point, row)) text.Append('\\');
        }
        for (int i = 0; i < references.Count; i++) {
            if (i > 0) text.Append(row ? " " : newline);
            text.Append(ImageMarkdown(references[i], alts[i], row));
        }
        if (!row && below < 0 && references.Count > 1) {
            int offset;
            string slice;
            var spans = LineSpansAtCaret(document, caretOffset, out offset, out slice);
            if (spans != null && spans.Count > 0) {
                var balanced = MainWindow.PlanSpanBalancedPaste(spans, slice, offset, caretOffset - offset, 0,
                    text.ToString(), newline, false, false, null);
                if (balanced != null) {
                    GuardSetextAfterEdits(document, balanced, true);
                    balanced.SortEdits();
                    return balanced;
                }
            }
        }
        CommandResult result = new CommandResult();
        result.Add(caretOffset, 0, text.ToString());
        if (!row) GuardSetextAfterEdits(document, result);
        FinishSelection(result, caretOffset, caretOffset);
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

    const int MaxSetextLookahead = 128;

    static DocumentLine BlockAnchorLine(TextDocument document, DocumentLine line) {
        DocumentLine cursor = line;
        for (int step = 0; step < MaxSetextLookahead && cursor.NextLine != null; step++) {
            if (IsSetextUnderlineLine(document, cursor.NextLine)) return cursor.NextLine;
            if (!InSetextSpan(document, cursor.NextLine)) break;
            cursor = cursor.NextLine;
        }
        return line;
    }

    static bool InSetextSpan(TextDocument document, DocumentLine line) {
        return MarkdownLivePreview.BlockAt(document, line, false, MarkdownLivePreview.CommandBlockScanLimit).Before.Setext;
    }

    internal static void BlockStart(TextDocument document, DocumentLine line, string newline, out int offset, out string leading) {
        line = BlockAnchorLine(document, line);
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
        if (value != null && SelectionTouchesInlineMath(document, caret, 0)) return null;
        if (value != null && CaretInsideInlineCode(document, caret) && !IsStrictlyInsideWord(document, caret)) return null;
        if (IsStrictlyInsideWord(document, caret)) {
            int wordStart, wordEnd;
            if (ExpandWord(document, caret, out wordStart, out wordEnd)) {
                CommandResult word = SetSpanProperty(document, wordStart, wordEnd - wordStart, property, value, true);
                if (word == null) return null;
                word.SelectionStart = MapWordCaret(document, word, caret, wordStart, wordEnd);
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

    static int MapWordCaret(TextDocument document, CommandResult result, int caret, int wordStart, int wordEnd) {
        DocumentLine line = document.GetLineByOffset(caret);
        int newLength = document.TextLength, lineShift = 0;
        var lineEdits = new List<SourceEdit>();
        bool outsideLine = false;
        foreach (SourceEdit edit in result.Edits) {
            newLength += edit.Text.Length - edit.Length;
            if (edit.Offset + edit.Length <= line.Offset && edit.Offset < line.Offset) lineShift += edit.Text.Length - edit.Length;
            else if (edit.Offset >= line.Offset && edit.Offset + edit.Length <= line.EndOffset) lineEdits.Add(new SourceEdit(edit.Offset - line.Offset, edit.Length, edit.Text));
            else if (edit.Offset <= line.EndOffset) outsideLine = true;
        }
        int mapped = MapCaretThroughEdits(result.Edits, caret);
        if (!outsideLine) {
            string before = LineText(document, line);
            var after = new StringBuilder(before);
            SourceEdit[] ordered = AscendingEdits(lineEdits);
            for (int i = ordered.Length - 1; i >= 0; i--)
                after.Remove(ordered[i].Offset, ordered[i].Length).Insert(ordered[i].Offset, ordered[i].Text);
            string word = document.GetText(wordStart, wordEnd - wordStart);
            int ordinal = VisibleOccurrences(before, word).IndexOf(wordStart - line.Offset);
            List<int> found = VisibleOccurrences(after.ToString(), word);
            if (ordinal >= 0 && ordinal < found.Count) mapped = line.Offset + lineShift + found[ordinal] + caret - wordStart;
        }
        return Math.Max(0, Math.Min(newLength, mapped));
    }

    static List<int> VisibleOccurrences(string text, string word) {
        bool[] hidden = new bool[text.Length];
        foreach (InlineHtml.Tag tag in InlineHtml.Parse(text).Values) {
            MarkdownInlineSpans.MarkRun(hidden, tag.Start, tag.End - tag.Start);
            if (tag.CloseEnd > tag.End) MarkdownInlineSpans.MarkRun(hidden, tag.CloseStart, tag.CloseEnd - tag.CloseStart);
        }
        var found = new List<int>();
        for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal)) {
            bool visible = true;
            for (int p = at; p < at + word.Length && visible; p++) visible = !hidden[p];
            if (visible) found.Add(at);
        }
        return found;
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
        internal bool Code, Link, Opaque;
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
        var block = new LineBlock(document, line, MarkdownLivePreview.CommandBlockScanLimit);
        if (TableLineKind(text, block) != 1) {
            int bodyStart, bodyEnd;
            if (!InlineBodyRange(line, text, block, out bodyStart, out bodyEnd)) return new List<InlineRun>();
            int lead = bodyStart - line.Offset, len = bodyEnd - bodyStart;
            if (lead == 0 && len == text.Length) return InlineRuns(document, text, htmlEmphasis: htmlEmphasis);
            List<InlineRun> shiftedRuns = new List<InlineRun>();
            foreach (InlineRun item in InlineRuns(document, text.Substring(lead, len), false, htmlEmphasis)) {
                InlineRun shifted = item;
                shifted.OpenStart += lead; shifted.OpenEnd += lead;
                shifted.CloseStart += lead; shifted.CloseEnd += lead;
                shiftedRuns.Add(shifted);
            }
            return shiftedRuns;
        }
        List<InlineRun> runs = new List<InlineRun>();
        foreach (MarkdownLivePreview.Cell cell in InlineEditableCells(document, line, text)) {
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
        var block = new LineBlock(document, line, MarkdownLivePreview.CommandBlockScanLimit);
        if (TableLineKind(text, block) != 1) {
            int bodyStart, bodyEnd;
            if (!InlineBodyRange(line, text, block, out bodyStart, out bodyEnd)) return new List<LinkSpan>();
            string body = bodyStart == line.Offset && bodyEnd == line.EndOffset
                ? text : text.Substring(bodyStart - line.Offset, bodyEnd - bodyStart);
            return LineLinks(document, body, bodyStart, false, linkEdit);
        }
        List<LinkSpan> links = new List<LinkSpan>();
        foreach (MarkdownLivePreview.Cell cell in InlineEditableCells(document, line, text)) {
            links.AddRange(LineLinks(document, text.Substring(cell.Start, cell.End - cell.Start), line.Offset + cell.Start, true, linkEdit));
        }
        return links;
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
        if (caretWord) NormalizeInlineSelection(document, ref selectionStart, ref selectionLength);
        WidenSelectionToLinks(document, ref selectionStart, ref selectionLength);
        if (TouchesCode(document, selectionStart, selectionLength)) return null;
        if (selectionLength == 0) return null;
        List<LineSegment> segments = InlineSegments(document, selectionStart, selectionLength);
        if (segments.Count == 0) return null;
        CommandResult result = segments.Count == 1 && segments[0].Start == selectionStart && segments[0].End == selectionStart + selectionLength
            ? SetSpanPropertyRange(document, selectionStart, selectionLength, property, value)
            : MergeSpanSegments(document, segments, property, value, selectionStart, selectionStart + selectionLength, caretWord);
        return RemovalOpensFence(document, result) ? null : result;
    }

    static CommandResult MergeSpanSegments(TextDocument document, List<LineSegment> segments, string property, string value, int originalStart, int originalEnd, bool caretWord) {
        CommandResult merged = new CommandResult();
        int delta = 0, localStart = -1, localEnd = -1;
        for (int i = 0; i < segments.Count; i++) {
            LineSegment segment = segments[i];
            int start = segment.Start;
            int length = segment.End - segment.Start;
            if (length <= 0) continue;
            if (caretWord) NormalizeInlineSelection(document, ref start, ref length);
            if (length <= 0 || TouchesCode(document, start, length)) continue;
            CommandResult part = SetSpanPropertyRange(document, start, length, property, value);
            if (part == null) continue;
            if (part.Edits.Exists(e => e.Offset < originalStart && originalStart < e.Offset + e.Length))
                localStart = part.SelectionStart + delta;
            if (part.Edits.Exists(e => e.Offset < originalEnd && originalEnd < e.Offset + e.Length))
                localEnd = part.SelectionStart + part.SelectionLength + delta;
            foreach (SourceEdit edit in part.Edits) {
                merged.Edits.Add(edit);
                delta += edit.Text.Length - edit.Length;
            }
        }
        if (merged.Edits.Count == 0) return null;
        SourceEdit[] ordered = AscendingEdits(merged.Edits);
        merged.SelectionStart = localStart >= 0 ? localStart : MapPosition(ordered, originalStart, true);
        int end = localEnd >= 0 ? localEnd : MapPosition(ordered, originalEnd, false);
        merged.SelectionLength = Math.Max(0, end - merged.SelectionStart);
        merged.SortEdits();
        return merged;
    }

    static CommandResult SetSpanPropertyRange(TextDocument document, int selectionStart, int selectionLength, string property, string value) {
        return SetSpanPropertyRange(document, null, selectionStart, selectionLength, property, value, true);
    }

    static CommandResult SetSpanPropertyRange(TextDocument document, InlinePiece prepared, int selectionStart, int selectionLength, string property, string value, bool allowAcross) {
        SpanMatch match;
        List<SpanMatch> enclosed;
        CommandResult crossing;
        InlinePiece inline;
        if (!TryFindSpan(document, prepared, ref selectionStart, ref selectionLength, property, value, allowAcross, out match, out enclosed, out crossing, out inline)) return null;
        if (crossing != null) return crossing;
        if (selectionLength <= 0) return null;
        if (value == null && inline != null) {
            bool found;
            CommandResult split = ClearPartialSpan(inline, selectionStart, selectionLength, property, out found);
            if (found) return split;
        }
        bool detached = prepared != null;
        if (match == null) {
            int selectionEnd = selectionStart + selectionLength;
            List<SourceEdit> edits = SpanRemovals(document, detached ? inline : null, selectionStart, selectionLength, enclosed, property);
            if (value != null) {
                edits.Add(new SourceEdit(selectionStart, 0, SpanOpening(property, value)));
                edits.Add(new SourceEdit(selectionEnd, 0, SpanClose));
            } else if (edits.Count == 0) return null;
            return JoinSpanEdits(document, inline, edits, selectionStart, selectionEnd, detached);
        }

        int innerLength = match.InnerEnd - match.InnerStart;
        List<SourceEdit> removals = SpanRemovals(document, detached ? inline : null, match.InnerStart, innerLength, enclosed, property);
        string oldStyle = detached ? inline.Text.Substring(match.StyleStart - inline.Start, match.StyleLength) : document.GetText(match.StyleStart, match.StyleLength);
        string newStyle = value == null && !InlineHtml.HasStyleProperty(oldStyle, property) ? oldStyle : MergeStyle(oldStyle, property, value);
        bool styleChanged = !string.Equals(newStyle, oldStyle, StringComparison.Ordinal);
        if (!styleChanged && removals.Count == 0) return null;
        bool hasOther = detached
            ? SpanHasOtherAttributes(inline.Text, match.SpanStart - inline.Start, match.InnerStart - inline.Start, match.AttributeStart - inline.Start, match.AttributeEnd - inline.Start)
            : SpanHasOtherAttributes(document, match);
        if (styleChanged && newStyle.Length == 0 && !hasOther) {
            removals.Add(new SourceEdit(match.SpanStart, match.InnerStart - match.SpanStart, string.Empty));
            removals.Add(new SourceEdit(match.InnerEnd, match.SpanEnd - match.InnerEnd, string.Empty));
            return JoinSpanEdits(document, inline, removals, match.InnerStart, match.InnerEnd, detached);
        }
        string body = null;
        if (removals.Count > 0) {
            CommandResult inner = JoinSpanEdits(document, inline, removals, match.InnerStart, match.InnerEnd, detached, combine: true);
            if (inner == null || inner.Edits[0].Offset != match.InnerStart || inner.Edits[0].Length != innerLength) return null;
            body = inner.Edits[0].Text;
        }

        CommandResult result = new CommandResult();
        int delta = 0;
        if (styleChanged && newStyle.Length == 0) {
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

    static CommandResult JoinSpanEdits(TextDocument document, InlinePiece inline, List<SourceEdit> edits, int start, int end, bool detached, bool combine = false) {
        if (inline != null && !SettleInlineEdits(inline, edits, KeptPairs(inline, null))) return null;
        var joined = new CommandResult();
        joined.Edits.AddRange(edits);
        FinishSelection(joined, start, end);
        if (detached && !combine) { joined.SortEdits(); return joined; }
        SourceEdit[] ordered = AscendingEdits(edits);
        int first = Math.Min(start, ordered[0].Offset), last = end;
        foreach (SourceEdit edit in ordered) last = Math.Max(last, edit.Offset + edit.Length);
        joined.Edits.Clear();
        string slice = detached ? inline.Text.Substring(first - inline.Start, last - first) : document.GetText(first, last - first);
        joined.Add(first, last - first, ApplyOrderedEdits(slice, first, ordered, 0, ordered.Length));
        return joined;
    }

    static CommandResult ClearPartialSpan(InlinePiece inline, int start, int length, string property, out bool found) {
        found = false;
        int pieceStart = inline.Start;
        string piece = inline.Text;
        int a = start - pieceStart, b = a + length;
        var tags = inline.Html.ToDictionary(tag => tag.Start);
        InlineHtml.Tag target = null;
        foreach (InlineHtml.Tag tag in tags.Values) {
            if (tag.Name != "span" || ClassifyTagSelection(tag, a, b) != TagSelection.Inside ||
                (a == tag.End && b == tag.CloseStart)) continue;
            int s, n, x, y;
            if (!FindSpanStyle(piece, tag, out s, out n, out x, out y) || !InlineHtml.HasStyleProperty(piece.Substring(s, n), property)) continue;
            if (target != null && target.Start < tag.Start) continue;
            target = tag;
        }
        if (target == null) return null;
        found = true;
        var pairs = StylePairs(piece, tags.Values, inline.Runs);
        pairs.RemoveAll(p => p.OpenStart < target.End || p.CloseStart + p.CloseLen > target.CloseStart);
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
        if (PointInsideOriginalMath(inline, a) || PointInsideOriginalMath(inline, b)) return null;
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
        string leftClose, leftOpen, rightClose, rightOpen;
        MarkdownInlineSpans.SplitMarkers(leftTags, out leftClose, out leftOpen);
        MarkdownInlineSpans.SplitMarkers(rightTags, out rightClose, out rightOpen);
        string selected = piece.Substring(a, b - a);
        if (b < target.CloseStart && MarkdownInlineSpans.EndsWithOpenEscape(selected)) selected += "\\";
        bool leftEmphasis = leftTags.Exists(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis);
        bool rightEmphasis = rightTags.Exists(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis);
        if (!MarkdownInlineSpans.IsEdgeWhitespaceOnly(selected))
            selected = CloseStyleFragment(OpenStyleFragment(selected, leftOpen, leftEmphasis), rightClose, rightEmphasis);
        string left = piece.Substring(target.End, a - target.End), right = piece.Substring(b, target.CloseStart - b);
        if (MarkdownInlineSpans.EndsWithOpenEscape(left)) left += "\\";
        string before = left.Length == 0 ? "" : opening + CloseStyleFragment(left, leftClose, leftEmphasis) + closing;
        string after = right.Length == 0 ? "" : opening + OpenStyleFragment(right, rightOpen, rightEmphasis) + closing;
        string middle = opening + selected + closing;
        int from = target.Start + before.Length;
        string split = piece.Substring(0, target.Start) + before + middle + after + piece.Substring(target.CloseEnd);
        var projected = new InlinePiece(inline.Document, split, 0, inline.Table, false);
        var enclosed = new List<SpanMatch>();
        foreach (InlineHtml.Tag tag in projected.Html) {
            if (tag.Start < from || tag.CloseEnd > from + middle.Length) continue;
            SpanMatch match = StyledSpanMatch(split, tag, 0, false);
            if (match != null) enclosed.Add(match);
        }
        var edits = new List<SourceEdit>(SpanPropertyRemovals(middle, from, enclosed, property));
        if (edits.Count == 0 || !SettleInlineEdits(projected, edits, new List<PlannedPair>())) return null;
        SourceEdit[] ordered = AscendingEdits(edits);
        string candidate = ApplyOrderedEdits(split, 0, ordered, 0, ordered.Length);
        int splits = leftTags.FindAll(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis).Count;
        if (!MarkdownInlineSpans.IsEdgeWhitespaceOnly(piece.Substring(a, b - a))) splits += rightTags.FindAll(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis).Count;
        if (InlineRuns(inline.Document, candidate, inline.Table).Count != inline.Runs.Count + splits) return null;
        var result = new CommandResult();
        int first = Math.Min(target.Start, ordered[0].Offset);
        int inner = from + opening.Length;
        result.Add(pieceStart + first, target.CloseEnd - first, candidate.Substring(first, candidate.Length - first - (piece.Length - target.CloseEnd)));
        result.SelectionStart = pieceStart + MapPosition(ordered, inner, true);
        result.SelectionLength = pieceStart + MapPosition(ordered, inner + selected.Length, false) - result.SelectionStart;
        return result;
    }

    static string OpenStyleFragment(string text, string opening, bool flanking) {
        int at = 0;
        if (flanking) while (at < text.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(text[at])) at++;
        return text.Insert(at, opening);
    }

    static string CloseStyleFragment(string text, string closing, bool flanking) {
        int at = text.Length;
        if (flanking) while (at > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(text[at - 1])) at--;
        if (closing.Length > 0 && MarkdownPlainText.PipeEscaped(text, at)) closing = "\\" + closing;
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
                IsHtmlCode(tag) ? MarkdownInlineSpans.SpanKind.Code : MarkdownInlineSpans.SpanKind.Tag);
        }
        foreach (InlineRun run in runs) {
            int pad = run.Code ? MarkdownInlineSpans.CodePadding(piece, run.OpenEnd, run.CloseStart) : 0;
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
        if (pair.Kind == MarkdownInlineSpans.SpanKind.Code) return true;
        if (pair.Kind != MarkdownInlineSpans.SpanKind.Tag) return false;
        InlineHtml.Tag tag = InlineHtml.Read(pair.OpenText, 0);
        if (tag == null) return false;
        if (InlineHtml.BlockName(tag.Name)) return false;
        int start, length, attributeStart, attributeEnd;
        return tag.Name != "span" || !FindSpanStyle(pair.OpenText, tag, out start, out length, out attributeStart, out attributeEnd);
    }

    static bool CrossesStyleEdge(MarkdownInlineSpans.Span pair, int start, int end) {
        return start < pair.CloseStart + pair.CloseLen && end > pair.OpenStart &&
            !(start <= pair.OpenStart && end >= pair.CloseStart + pair.CloseLen) &&
            !(start >= pair.OpenStart + pair.OpenLen && end <= pair.CloseStart);
    }

    static CommandResult WrapCrossedStylePairs(InlinePiece inline, int start, int end, string property, string value,
        List<MarkdownInlineSpans.Span> left, List<MarkdownInlineSpans.Span> right, int runCount) {
        string text = inline.Text;
        int offset = inline.Start;
        string opening = SpanOpening(property, value);
        string body = text.Substring(start, end - start);
        int from = start, to = end;
        int leftEmphasis = left.FindAll(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis).Count;
        int rightEmphasis = right.FindAll(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis).Count;
        if (leftEmphasis != 0)
            while (from > 0 && MarkdownLivePreview.IsInlineFlankingWhitespace(text[from - 1])) from--;
        if (rightEmphasis != 0)
            while (to < text.Length && MarkdownLivePreview.IsInlineFlankingWhitespace(text[to])) to++;
        foreach (var pair in left) if (from <= pair.OpenStart + pair.OpenLen) return null;
        foreach (var pair in right) if (to >= pair.CloseStart) return null;
        if (PointInsideOriginalMath(inline, from) || PointInsideOriginalMath(inline, start)
            || PointInsideOriginalMath(inline, end) || PointInsideOriginalMath(inline, to)) return null;
        string leftClose, leftOpen, rightClose, rightOpen;
        MarkdownInlineSpans.SplitMarkers(left, out leftClose, out leftOpen);
        MarkdownInlineSpans.SplitMarkers(right, out rightClose, out rightOpen);
        int bodyStart = 0, bodyEnd = body.Length;
        if (leftEmphasis != 0)
            while (bodyStart < bodyEnd && MarkdownLivePreview.IsInlineFlankingWhitespace(body[bodyStart])) bodyStart++;
        if (rightEmphasis != 0)
            while (bodyEnd > bodyStart && MarkdownLivePreview.IsInlineFlankingWhitespace(body[bodyEnd - 1])) bodyEnd--;
        if (bodyStart == bodyEnd) return null;
        string before = (MarkdownInlineSpans.EscapesNext(text, from, inline.Table) ? "\\" : string.Empty)
            + leftClose + text.Substring(from, start - from) + opening;
        string inside = body.Substring(0, bodyStart) + leftOpen + body.Substring(bodyStart, bodyEnd - bodyStart)
            + (MarkdownInlineSpans.EscapesNext(text, start + bodyEnd, inline.Table) ? "\\" : string.Empty)
            + rightClose + body.Substring(bodyEnd);
        inside = StripSpanProperty(inline.Document, inside, property, inline.Table);
        if (inside == null) return null;
        string replacement = before + inside + SpanClose + text.Substring(end, to - end) + rightOpen;
        string candidate = text.Substring(0, from) + replacement + text.Substring(to);
        InlineHtml.Tag wrap;
        if (!InlineHtml.Parse(candidate).TryGetValue(from + before.Length - opening.Length, out wrap) ||
            wrap.CloseStart != from + before.Length + inside.Length ||
            InlineRuns(inline.Document, candidate, inline.Table).Count != runCount + leftEmphasis + rightEmphasis) return null;
        var result = new CommandResult { SelectionStart=offset + from + before.Length, SelectionLength=inside.Length };
        result.Add(offset + from, to - from, replacement);
        return result;
    }

    static bool TryFindSpan(TextDocument document, InlinePiece prepared, ref int selectionStart, ref int selectionLength, string property, string value, bool allowAcross,
        out SpanMatch match, out List<SpanMatch> enclosed, out CommandResult crossing, out InlinePiece inline) {
        match = null;
        enclosed = null;
        crossing = null;
        inline = prepared;
        int pieceStart;
        string piece;
        bool table;
        if (prepared != null) {
            pieceStart = prepared.Start;
            piece = prepared.Text;
            table = prepared.Table;
        } else if (!InlinePieceSlice(document, selectionStart, out pieceStart, out piece, out table)) {
            return !SelectionTouchesInlineCode(document, selectionStart, selectionLength);
        }
        int start = selectionStart - pieceStart, end = start + selectionLength;
        if (start < 0 || end > piece.Length) return !SelectionTouchesInlineCode(document, selectionStart, selectionLength);
        if (value == null && piece.IndexOf('<') < 0) return true;
        if (inline == null) inline = new InlinePiece(document, piece, pieceStart, table, false);
        WidenToCodeRun(inline, 0, ref start, ref end);
        selectionStart = pieceStart + start;
        selectionLength = end - start;
        var tags = inline.Html;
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
                if (allowAcross && outerCount > 1) {
                    crossing = ClearAcrossSpanEdges(inline, start, end, property, leftEdge, rightEdge);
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
            List<InlineRun> runs = inline.Runs;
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
        bool matchHasProperty = false;
        foreach (InlineHtml.Tag tag in tags) {
            if (tag.Name != "span") continue;
            TagSelection relation = ClassifyTagSelection(tag, start, end);
            bool whole = start == tag.Start && end == tag.CloseEnd;
            bool content = start == tag.End && end == tag.CloseStart;
            if (!content && relation != TagSelection.Enclosed) continue;
            SpanMatch candidate = StyledSpanMatch(piece, tag, pieceStart, whole);
            if (candidate == null) continue;
            bool hasProperty = InlineHtml.HasStyleProperty(piece.Substring(candidate.StyleStart - pieceStart, candidate.StyleLength), property);
            if ((whole || content) && (match == null || (value == null ? hasProperty && (!matchHasProperty || whole) : whole))) {
                match = candidate;
                matchHasProperty = hasProperty;
            }
            if (!whole && relation == TagSelection.Enclosed) {
                if (enclosed == null) enclosed = new List<SpanMatch>();
                enclosed.Add(candidate);
            }
        }
        if (left.Count != 0 || right.Count != 0) {
            if (PointInsideOriginalMath(inline, start) || PointInsideOriginalMath(inline, end)) return false;
            crossing = WrapCrossedStylePairs(inline, start, end, property, value, left, right, runCount);
            if (crossing == null) {
                foreach (var pair in left) end = Math.Min(end, pair.CloseStart);
                foreach (var pair in right) start = Math.Max(start, pair.OpenStart + pair.OpenLen);
                if (start >= end) return false;
                var noSplits = new List<MarkdownInlineSpans.Span>();
                crossing = WrapCrossedStylePairs(inline, start, end, property, value, noSplits, noSplits, runCount);
            }
            return crossing != null;
        }
        return true;
    }

    static CommandResult ClearAcrossSpanEdges(InlinePiece inline, int start, int end, string property,
        InlineHtml.Tag left, InlineHtml.Tag right) {
        int pieceStart = inline.Start;
        string working = inline.Text;
        InlinePiece current = inline;
        int selStart = pieceStart + start, selEnd = pieceStart + end;
        bool changed = false;
        int middleStart = left == null ? start : left.CloseEnd;
        int middleEnd = right == null ? end : right.Start;
        int[] starts = { right == null ? 0 : right.End, middleStart, start };
        int[] ends = { right == null ? 0 : end, middleEnd, left == null ? 0 : left.CloseStart };
        for (int step = 0; step < 3; step++) {
            if (starts[step] >= ends[step]) continue;
            CommandResult part = SetSpanPropertyRange(inline.Document, current, pieceStart + starts[step], ends[step] - starts[step], property, null, false);
            if (part == null || part.Edits.Count == 0) continue;
            SourceEdit[] ordered = AscendingEdits(part.Edits);
            int prevEnd = pieceStart;
            for (int i = 0; i < ordered.Length; i++) {
                SourceEdit edit = ordered[i];
                if (edit.Offset < prevEnd || edit.Offset + edit.Length > pieceStart + working.Length) return null;
                prevEnd = edit.Offset + edit.Length;
            }
            string next = ApplyOrderedEdits(working, pieceStart, ordered, 0, ordered.Length);
            selStart = MapPosition(ordered, selStart, true);
            selEnd = MapPosition(ordered, selEnd, false);
            if (step == 0) selEnd = part.SelectionStart + part.SelectionLength;
            else if (step == 1) {
                if (left == null) selStart = part.SelectionStart;
                if (right == null) selEnd = part.SelectionStart + part.SelectionLength;
            } else selStart = part.SelectionStart;
            for (int k = step + 1; k < starts.Length; k++) {
                if (starts[k] >= ends[k]) continue;
                starts[k] = MapPosition(ordered, pieceStart + starts[k], true) - pieceStart;
                ends[k] = MapPosition(ordered, pieceStart + ends[k], false) - pieceStart;
            }
            working = next;
            current = new InlinePiece(inline.Document, working, pieceStart, inline.Table, inline.HtmlEmphasis);
            changed = true;
        }
        if (!changed || working == inline.Text) return null;
        int prefix = 0;
        while (prefix < inline.Text.Length && prefix < working.Length && inline.Text[prefix] == working[prefix]) prefix++;
        int oldEnd = inline.Text.Length, newEnd = working.Length;
        while (oldEnd > prefix && newEnd > prefix && inline.Text[oldEnd - 1] == working[newEnd - 1]) { oldEnd--; newEnd--; }
        var result = new CommandResult { SelectionStart = selStart, SelectionLength = Math.Max(0, selEnd - selStart) };
        result.Add(pieceStart + prefix, oldEnd - prefix, working.Substring(prefix, newEnd - prefix));
        return result;
    }

    static SpanMatch StyledSpanMatch(string text, InlineHtml.Tag tag, int offset, bool inside) {
        int styleStart, styleLength, attributeStart, attributeEnd;
        if (tag.Name != "span" || tag.Void || !FindSpanStyle(text, tag, out styleStart, out styleLength, out attributeStart, out attributeEnd)) return null;
        return new SpanMatch { Inside=inside, SpanStart=offset + tag.Start, SpanEnd=offset + tag.CloseEnd,
            StyleStart=offset + styleStart, StyleLength=styleLength, AttributeStart=offset + attributeStart,
            AttributeEnd=offset + attributeEnd, InnerStart=offset + tag.End, InnerEnd=offset + tag.CloseStart };
    }

    static List<SourceEdit> SpanRemovals(TextDocument document, InlinePiece detached, int start, int length, List<SpanMatch> enclosed, string property) {
        string slice = detached != null ? detached.Text.Substring(start - detached.Start, length) : document.GetText(start, length);
        return enclosed == null ? new List<SourceEdit>()
            : new List<SourceEdit>(SpanPropertyRemovals(slice, start, enclosed, property));
    }

    static string StripSpanProperty(TextDocument document, string selected, string property, bool table) {
        if (selected.IndexOf('<') < 0) return selected;
        var nested = new List<SpanMatch>();
        var piece = new InlinePiece(document, selected, 0, table, false);
        foreach (InlineHtml.Tag tag in piece.Html) {
            SpanMatch match = StyledSpanMatch(selected, tag, 0, false);
            if (match != null) nested.Add(match);
        }
        var edits = new List<SourceEdit>(SpanPropertyRemovals(selected, 0, nested, property));
        if (edits.Count == 0) return selected;
        if (!SettleInlineEdits(piece, edits, KeptPairs(piece, null))) return null;
        return ApplyOrderedEdits(selected, 0, AscendingEdits(edits), 0, edits.Count);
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

    internal static string ApplyOrderedEdits(string text, int start, SourceEdit[] edits, int first, int end) {
        var result = new StringBuilder(text.Length);
        int at = 0;
        for (int i = first; i < end; i++) {
            SourceEdit edit = edits[i];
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
