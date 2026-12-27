using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
internal static class HeadingFold {
    internal static DocumentLine ShiftedHost(TextDocument document, DocumentChangeEventArgs change, out DocumentLine prefix) {
        prefix = null;
        if (change.RemovalLength != 0 || change.InsertionLength == 0) return null;
        prefix = document.GetLineByOffset(change.Offset);
        if (prefix.Offset != change.Offset || change.InsertionLength < prefix.TotalLength || prefix.NextLine == null) return null;
        return document.GetLineByOffset(change.Offset + change.InsertionLength);
    }
    sealed class HeadingFoldState : ILineTracker {
        readonly TextDocument document;
        internal readonly HashSet<DocumentLine> Collapsed = new HashSet<DocumentLine>();
        internal List<DocumentLine> Ordered;
        internal Action Remapped;
        internal HeadingFoldState(TextDocument document) { this.document = document; document.LineTrackers.Add(this); }
        public void BeforeRemoveLine(DocumentLine line) { if (Collapsed.Remove(line)) Ordered = null; }
        public void RebuildDocument() { Collapsed.Clear(); Ordered = null; }
        public void SetLineLength(DocumentLine line, int newTotalLength) { }
        public void LineInserted(DocumentLine insertionPos, DocumentLine newLine) { }
        public void ChangeComplete(DocumentChangeEventArgs e) {
            if (Collapsed.Count == 0) return;
            DocumentLine prefix;
            var shifted = ShiftedHost(document, e, out prefix);
            if (shifted == null || !Collapsed.Remove(prefix)) return;
            Collapsed.Add(shifted);
            Ordered = null;
        }
    }
    static readonly ConditionalWeakTable<TextDocument, HeadingFoldState> states = new ConditionalWeakTable<TextDocument, HeadingFoldState>();
    internal static void WatchRemap(TextDocument doc, Action refresh, bool attach) {
        if (attach) states.GetValue(doc, d => new HeadingFoldState(d)).Remapped += refresh;
        else {
            HeadingFoldState state;
            if (states.TryGetValue(doc, out state)) state.Remapped -= refresh;
        }
    }
    internal static bool IsCollapsed(TextDocument doc, DocumentLine heading) {
        HeadingFoldState state;
        return states.TryGetValue(doc, out state) && state.Collapsed.Contains(heading);
    }
    internal static void SetCollapsed(TextDocument doc, DocumentLine heading, bool collapsed) {
        HeadingFoldState state;
        if (collapsed) state = states.GetValue(doc, d => new HeadingFoldState(d));
        else if (!states.TryGetValue(doc, out state)) return;
        if (collapsed ? state.Collapsed.Add(heading) : state.Collapsed.Remove(heading)) state.Ordered = null;
    }
    internal static void ClearAll(TextDocument doc) {
        HeadingFoldState state;
        if (states.TryGetValue(doc, out state)) state.RebuildDocument();
    }
    internal static bool HasAny(TextDocument doc) {
        HeadingFoldState state;
        return states.TryGetValue(doc, out state) && state.Collapsed.Count != 0;
    }
    internal static bool AllInstalled(TextDocument doc, int count) {
        HeadingFoldState state;
        return states.TryGetValue(doc, out state) && state.Collapsed.Count == count;
    }
    internal static bool HasAnyInRange(TextDocument doc, int firstLine, int lastLine) {
        HeadingFoldState state;
        if (!states.TryGetValue(doc, out state) || state.Collapsed.Count == 0 || firstLine > lastLine) return false;
        foreach (DocumentLine line in state.Collapsed) {
            int n = line.LineNumber;
            if (n >= firstLine && n <= lastLine) return true;
        }
        return false;
    }
    internal static void RemapLines(TextDocument doc, Func<int, int> oldLineToNewLine) {
        CaptureRemap(doc)(oldLineToNewLine);
    }
    internal static Action<Func<int, int>> CaptureRemap(TextDocument doc) {
        HeadingFoldState state;
        var numbers = new List<int>();
        if (states.TryGetValue(doc, out state)) foreach (DocumentLine line in state.Collapsed) numbers.Add(line.LineNumber);
        return delegate(Func<int, int> map) {
            ClearAll(doc);
            foreach (int number in numbers) {
                int n = map(number);
                if (n >= 1 && n <= doc.LineCount) SetCollapsed(doc, doc.GetLineByNumber(n), true);
            }
            if (state != null && state.Remapped != null) state.Remapped();
        };
    }
    internal static List<DocumentLine> OrderedHosts(TextDocument doc) {
        return new List<DocumentLine>(OrderedSnapshot(doc));
    }
    internal static List<DocumentLine> OrderedSnapshot(TextDocument doc) {
        HeadingFoldState state;
        if (!states.TryGetValue(doc, out state)) return new List<DocumentLine>();
        if (state.Ordered == null) {
            var hosts = new List<DocumentLine>(state.Collapsed);
            hosts.Sort((a,b) => a.LineNumber.CompareTo(b.LineNumber));
            state.Ordered = hosts;
        }
        return state.Ordered;
    }
}

internal static partial class MarkdownLivePreview {
    internal static int FoldDetailsDepth(ref BlockState state) {
        int depth = 0;
        for (int i = 0; i < state.HtmlDepth; i++) if (state.HtmlKindAt(i) == HtmlDetails) depth++;
        return depth;
    }
    internal sealed partial class Session {
        sealed class HeadingSection : FoldInterval { internal DocumentLine Host; }
        readonly Dictionary<DocumentLine, HeadingSection> headingSections = new Dictionary<DocumentLine, HeadingSection>();
        FoldInterval headingIndex;
        DocumentLine hoveredHeadingLine;
        bool headingHand;
        DispatcherOperation headingRefresh;
        ITextSourceVersion headingVersion;
        bool headingValidate;
        bool headingOutsideEdit;
        DocumentLine followingHeading;
        List<DocumentLine> affectedHeadings;
        DocumentLine editedHeadingHost, editedBoundaryLine, editedPrevBoundaryLine;
        bool editedHeadingAtx, editedBoundaryAtx, editedPrevBoundaryAtx;
        int editedHeadingLevel, editedBoundaryLevel, editedPrevBoundaryLevel;

        internal CollapsedLineSection HeadingFoldBelow(DocumentLine heading) {
            HeadingSection fold;
            return heading != null && headingSections.TryGetValue(heading, out fold) && fold.Section.IsCollapsed &&
                fold.Section.Start == heading.NextLine ? fold.Section : null;
        }
        HeadingSection HeadingCovering(DocumentLine line) {
            if (headingIndex == null || line == null || line.IsDeleted) return null;
            return (HeadingSection)FoldInterval.Overlap(headingIndex, line.LineNumber, line.LineNumber, true, null);
        }
        internal bool IsHeadingCollapsedLine(DocumentLine line) { return HeadingCovering(line) != null; }
        internal bool IsUserCollapsedLine(DocumentLine line) { return IsHeadingCollapsedLine(line) || IsDetailsCollapsedLine(line); }
        bool DetailsHeadingConflict(DetailsFold.Block block) {
            return IsHeadingCollapsedLine(block.Opener) || IsHeadingCollapsedLine(block.Summary) || IsHeadingCollapsedLine(block.Closer);
        }
        bool ReleaseHeadingBelow(DocumentLine host) {
            HeadingSection fold;
            if (!headingSections.TryGetValue(host, out fold)) return false;
            headingSections.Remove(host);
            headingIndex = FoldInterval.Remove(headingIndex, fold);
            if (fold.Section.IsCollapsed) fold.Section.Uncollapse();
            return true;
        }
        void ClearHeadingSections() {
            CancelHeadingRefresh();
            foreach (HeadingSection fold in headingSections.Values) if (fold.Section.IsCollapsed) fold.Section.Uncollapse();
            headingSections.Clear(); headingIndex = null; headingVersion = null; headingValidate = false;
            affectedHeadings = null; followingHeading = null; headingOutsideEdit = false;
            hoveredHeadingLine = null; headingHand = false;
        }
        void CancelHeadingRefresh() {
            if (headingRefresh != null) { headingRefresh.Abort(); headingRefresh = null; }
        }
        void RedrawHeading(DocumentLine line) {
            if (line != null && !line.IsDeleted) View.Redraw(line.Offset, line.Length);
        }
        void ExpandHeading(HeadingSection fold) {
            HeadingFold.SetCollapsed(Document, fold.Host, false);
            ReleaseHeadingBelow(fold.Host); RedrawHeading(fold.Host);
            QueueHeadingRestore();
        }
        void EnsureHeadingExpandedAt() {
            if (headingIndex == null) return;
            int caret, start, end;
            ReadActive(out caret, out start, out end);
            HeadingSection hit = HeadingCovering(Document.GetLineByNumber(caret));
            if (hit != null) ExpandHeading(hit);
            if (start <= 0) return;
            var hits = new List<FoldInterval>();
            FoldInterval.Overlap(headingIndex, start, end, true, hits);
            foreach (HeadingSection fold in hits) ExpandHeading(fold);
        }
        internal DocumentLine FirstExpandedBodyLine(DocumentLine host) {
            if (host == null || host.NextLine == null) return null;
            if (Info(host).Setext && HideDelimiter(host) && host.NextLine.NextLine != null) return host.NextLine.NextLine;
            return host.NextLine;
        }
        bool CrossesDetails(DocumentLine host, DocumentLine end) {
            blocks.TryEnsure(end.LineNumber, int.MaxValue);
            BlockState a = blocks.Before(host.LineNumber), b = blocks.After(end.LineNumber);
            int starts = FoldDetailsDepth(ref a), ends = FoldDetailsDepth(ref b);
            if (starts != ends) return true;
            if (starts == 0) return false;
            var outer = DetailsEnclosing(host, true);
            outer.RemoveAll(block => block.Opener.LineNumber >= host.LineNumber);
            var inner = DetailsEnclosing(end, true);
            if (outer.Count != starts || inner.Count != ends) return true;
            for (int i = 0; i < starts; i++) if (outer[i].Opener != inner[i].Opener) return true;
            return false;
        }
        void InstallHeading(DocumentLine host, DocumentLine end, bool explicitCollapse) {
            if (IsUserCollapsedLine(host) || HeadingFoldBelow(host) != null) return;
            if (CrossesDetails(host, end)) { HeadingFold.SetCollapsed(Document, host, false); return; }
            int from = host.LineNumber, to = end.LineNumber;
            int caret, start, last;
            ReadActive(out caret, out start, out last);
            if (BlockActive(from + 1, to, caret, start, last)) {
                if (!explicitCollapse) { HeadingFold.SetCollapsed(Document, host, false); return; }
                Editor.Select(host.EndOffset, 0);
            }
            var hits = new List<FoldInterval>();
            FoldInterval.Overlap(headingIndex, from, to, false, hits);
            foreach (HeadingSection fold in hits) ReleaseHeadingBelow(fold.Host);
            var details = new List<FoldInterval>();
            DetailsSection.Overlap(detailsIndex, from, to, false, details);
            foreach (DetailsSection fold in details) ReleaseDetailsBelow(fold.Block.Summary);
            var delimiters = new List<DocumentLine>();
            foreach (var pair in delimiterSections)
                if (pair.Value.IsCollapsed && pair.Value.End.LineNumber >= from && pair.Key.LineNumber <= to) delimiters.Add(pair.Key);
            foreach (DocumentLine key in delimiters) PrepareDelimiter(key, false);
            UncollapseReferenceOverlap(from, to);
            var rendered = mathSections.Affected(host, end, false);
            if (rendered != null) foreach (DocumentLine key in rendered)
                if (key.LineNumber <= to && ReleaseRenderedFoldBelow(key)) OnRenderedFoldSectionReleased(key);
            var section = CollapseHeading(host, end);
            headingIndex = FoldInterval.Insert(headingIndex, section);
            RedrawHeading(host);
        }
        HeadingSection CollapseHeading(DocumentLine host, DocumentLine end) {
            var section = new HeadingSection { Host = host, Section = View.CollapseLines(host.NextLine, end),
                OpenerAnchor = FoldAnchor(host.Offset, AnchorMovementType.AfterInsertion),
                CloserAnchor = FoldAnchor(end.Offset, AnchorMovementType.AfterInsertion) };
            headingSections.Add(host, section);
            return section;
        }
        LineBlockInfo HeadingBlockAt(DocumentLine line, ref string text) {
            int n = line.LineNumber;
            return BuildLineBlockInfo(new DocumentLineSource(Document, line), ref text, FrontMatterEnd, blocks.Before(n), blocks.After(n));
        }
        int HeadingLevelAt(DocumentLine line) {
            string text = ShortText(Document, line);
            if (!blocks.TryEnsure(line.LineNumber, 2)) return 0;
            LineBlockInfo block = HeadingBlockAt(line, ref text);
            if (!HeadingBlock(block)) return 0;
            HeadingRange range;
            if (TryHeadingLine(text, out range)) return IsTopLevelSectionHeading(text, block) ? range.Level : 0;
            if (block.After.Setext && line.NextLine != null) {
                string underline = ShortText(Document, line.NextLine);
                if (ReadSetextUnderlineLevel(underline) > 0 && blocks.TryEnsure(line.NextLine.LineNumber, 1)) {
                    LineBlockInfo underBlock = HeadingBlockAt(line.NextLine, ref underline);
                    if (TrySetextHeading(text, underline, underBlock, out range) &&
                        IsTopLevelSectionHeading(text, block, true, underBlock))
                        return range.Level;
                }
            }
            return 0;
        }
        int HeadingLevelForCommand(DocumentLine line) {
            blocks.TryEnsure(line.LineNumber, int.MaxValue);
            return HeadingLevelAt(line);
        }
        bool ToggleHeading(DocumentLine host) {
            HeadingSection existing;
            if (headingSections.TryGetValue(host, out existing)) { ExpandHeading(existing); return true; }
            int level = HeadingLevelForCommand(host);
            DocumentLine start, end;
            if (level == 0 || !HeadingStructure.TryFindSectionRange(Document, host, level, !IsHeadingLine(ShortText(Document, host)),
                l => false, HeadingLevelForCommand, out start, out end)) return false;
            HeadingFold.SetCollapsed(Document, host, true);
            InstallHeading(host, end, true);
            return HeadingFold.IsCollapsed(Document, host);
        }
        internal bool ToggleHeadingFoldAtCaret() {
            DocumentLine line = Document.GetLineByNumber(Editor.TextArea.Caret.Line);
            for (; line != null; line = line.PreviousLine)
                if (HeadingLevelForCommand(line) > 0) return ToggleHeading(line);
            return false;
        }
        struct HeadingInstall {
            internal DocumentLine Host, End;
            internal int From, To;
        }
        sealed class ExistingFolds {
            internal readonly List<FoldInterval> Ordered = new List<FoldInterval>();
            int cursor;
            internal ExistingFolds(FoldInterval root) { FoldInterval.Collect(root, Ordered); }
            internal bool Covers(int line) {
                while (cursor < Ordered.Count && Ordered[cursor].CloserAnchor.Line < line) cursor++;
                for (int i = cursor; i < Ordered.Count; i++) {
                    FoldInterval fold = Ordered[i];
                    if (fold.OpenerAnchor.Line > line) break;
                    if (fold.CloserAnchor.Line >= line && fold.Section.IsCollapsed && fold.Section.Start.LineNumber <= line) return true;
                }
                return false;
            }
            internal void Consume(int through) {
                while (cursor < Ordered.Count && Ordered[cursor].OpenerAnchor.Line <= through) cursor++;
            }
        }
        sealed class HeadingBatch {
            readonly ExistingFolds headings, details;
            readonly List<HeadingInstall> ranges = new List<HeadingInstall>();
            internal HeadingBatch(Session session) {
                headings = new ExistingFolds(session.headingIndex);
                details = new ExistingFolds(session.detailsIndex);
            }
            internal bool Covers(int line) { return headings.Covers(line) || details.Covers(line); }
            internal void Add(DocumentLine host, DocumentLine end, int from, int to) {
                ranges.Add(new HeadingInstall { Host = host, End = end, From = from, To = to });
                headings.Consume(to);
                details.Consume(to);
            }
            void ReleaseDetails(Session session) {
                var old = details.Ordered;
                int at = 0, kept = 0;
                for (int i = 0; i < old.Count; i++) {
                    var fold = (DetailsSection)old[i];
                    while (at < ranges.Count && ranges[at].To < fold.OpenerAnchor.Line) at++;
                    if (at == ranges.Count || ranges[at].From > fold.CloserAnchor.Line) {
                        old[kept++] = fold;
                        continue;
                    }
                    session.detailsSections.Remove(fold.Block.Summary);
                    if (fold.Section.IsCollapsed) fold.Section.Uncollapse();
                }
                if (kept != old.Count) session.detailsIndex = FoldInterval.Build(old, 0, kept, false);
            }
            internal void Apply(Session session) {
                if (ranges.Count == 0) return;
                ReleaseDetails(session);
                session.ReleaseHeadingVisuals(ranges);
                var old = headings.Ordered;
                var merged = new List<FoldInterval>(old.Count + ranges.Count);
                int at = 0;
                try {
                    foreach (HeadingInstall range in ranges) {
                        while (at < old.Count && old[at].OpenerAnchor.Line <= range.To) {
                            var fold = (HeadingSection)old[at++];
                            if (fold.CloserAnchor.Line < range.From) merged.Add(fold);
                            else {
                                session.headingSections.Remove(fold.Host);
                                if (fold.Section.IsCollapsed) fold.Section.Uncollapse();
                            }
                        }
                        merged.Add(session.CollapseHeading(range.Host, range.End));
                    }
                } finally {
                    while (at < old.Count) merged.Add(old[at++]);
                    session.headingIndex = FoldInterval.Build(merged, 0, merged.Count, old.Count == 0);
                    session.View.Redraw();
                }
            }
        }
        void ReleaseHeadingVisuals(List<HeadingInstall> ranges) {
            if (delimiterSections.Count == 0 && referenceSections.Count == 0 && mathSections.Count == 0) return;
            var covered = new int[Document.LineCount + 1];
            int line = 1, last = 0;
            foreach (HeadingInstall range in ranges) {
                while (line < range.From) covered[line++] = last;
                while (line <= range.To) { covered[line] = line; line++; }
                last = range.To;
            }
            while (line < covered.Length) covered[line++] = last;
            if (delimiterSections.Count != 0) {
                var release = new List<DocumentLine>();
                foreach (var pair in delimiterSections)
                    if (pair.Value.IsCollapsed && covered[pair.Value.End.LineNumber] >= pair.Key.LineNumber) release.Add(pair.Key);
                foreach (DocumentLine key in release) PrepareDelimiter(key, false);
            }
            if (referenceSections.Count != 0) {
                bool stale = false;
                foreach (CollapsedLineSection section in referenceSections) {
                    if (!LiveReference(section)) { stale = true; break; }
                }
                if (stale) {
                    foreach (HeadingInstall range in ranges) UncollapseReferenceOverlap(range.From, range.To);
                } else {
                    for (int i = 0; i < referenceSections.Count;) {
                        var section = referenceSections[i];
                        if (section.Start.LineNumber > last) break;
                        if (covered[section.End.LineNumber] >= section.Start.LineNumber) ReleaseReferenceAt(i);
                        else i++;
                    }
                }
            }
            if (mathSections.Count == 0) return;
            var rendered = mathSections.Affected(ranges[0].Host, ranges[ranges.Count - 1].End, false);
            if (rendered == null) return;
            foreach (DocumentLine key in rendered) {
                CollapsedLineSection section;
                if (!mathSections.TryGetValue(key, out section)) continue;
                int from = key.LineNumber;
                int to = LiveReference(section) ? section.End.LineNumber : from;
                if (covered[to] >= from && ReleaseRenderedFoldBelow(key)) OnRenderedFoldSectionReleased(key);
            }
        }
        internal void FoldAllHeadings() {
            var scan = new HeadingStructure.FoldScan(Document);
            if (scan.Entries.Count == 0) return;
            var batch = new HeadingBatch(this);
            int caret, start, last;
            ReadActive(out caret, out start, out last);
            int through = 0, number = 1;
            DocumentLine cursor = Document.GetLineByNumber(number);
            foreach (HeadingEntry entry in scan.Entries) {
                int from = entry.LineNumber, to = entry.SectionEndLine;
                if (from <= through || entry.BodyStartLine > to) continue;
                while (number < from) { cursor = cursor.NextLine; number++; }
                DocumentLine host = cursor;
                HeadingFold.SetCollapsed(Document, host, true);
                if (HeadingFoldBelow(host) != null) { through = to; continue; }
                if (batch.Covers(from)) continue;
                if (scan.RequiresDocumentState ? CrossesDetails(host, Document.GetLineByNumber(to)) : scan.Crosses(Document, from, to)) {
                    HeadingFold.SetCollapsed(Document, host, false);
                    continue;
                }
                if (BlockActive(from + 1, to, caret, start, last)) {
                    batch.Apply(this);
                    Editor.Select(host.EndOffset, 0);
                    ReadActive(out caret, out start, out last);
                    batch = new HeadingBatch(this);
                }
                while (number < to) { cursor = cursor.NextLine; number++; }
                batch.Add(host, cursor, from, to);
                through = to;
            }
            batch.Apply(this);
        }
        internal void UnfoldAllHeadings() {
            HeadingFold.ClearAll(Document);
            ClearHeadingSections(); View.Redraw();
        }
        internal void ReapplyHeadingFolds() {
            ClearHeadingSections(); View.Redraw(); RestoreHeadings(true);
        }
        internal Action CaptureFoldedView(int changedLine) {
            if (!HeadingFold.HasAny(Document) && (detailsSections == null || detailsSections.Count == 0)) return null;
            int fixedLine = Math.Min(View.GetDocumentLineByVisualTop(View.VerticalOffset).LineNumber, changedLine - 1);
            double inside = View.VerticalOffset - (fixedLine < 1 ? 0 : View.GetVisualTopByDocumentLine(fixedLine));
            return delegate {
                if (disposed) return;
                double target = inside + (fixedLine < 1 ? 0 : View.GetVisualTopByDocumentLine(fixedLine));
                if (Math.Abs(target - View.VerticalOffset) <= 0.5) return;
                scrolling = true;
                try { MainWindow.ScrollVerticalPreservingHold(Editor, target); }
                finally { scrolling = false; }
            };
        }
        static int HeadingContentEnd(VisualLine line) {
            int column = line.GetVisualColumn(line.FirstDocumentLine.Length);
            for (int i = line.Elements.Count - 1; i >= 0; i--) {
                var element = line.Elements[i];
                if (element is FillElement) column = Math.Min(column, element.VisualColumn);
                else if (!(element is InvisibleElement)) break;
            }
            return column;
        }
        internal bool TryHeadingFoldRect(TextView view, VisualLine line, LineInfo info, out Rect badgeRect) {
            badgeRect = Rect.Empty;
            if (info.Heading <= 0 || line.TextLines.Count == 0 || view.ActualWidth < 18) return false;
            DocumentLine host = line.FirstDocumentLine;
            if (HeadingLevelAt(host) <= 0) return false;
            TextLine row = line.TextLines[line.TextLines.Count - 1];
            double x = line.GetTextLineVisualXPosition(row, HeadingContentEnd(line)) - view.HorizontalOffset;
            double baseline = line.GetTextLineVisualYPosition(row, VisualYPosition.Baseline) - view.VerticalOffset;
            double above, below;
            if (!HeadingMark.Ink(line, info.Text, out above, out below)) {
                above = Options.FontSize * HeadingScale[info.Heading] * HeadingMark.CapRatio(Options.Family);
                below = 0;
            }
            double y = baseline + (below - above) / 2.0;
            bool collapsed = HeadingFoldBelow(host) != null;
            if (!collapsed && x + 3 > view.ActualWidth - 18) return false;
            badgeRect = new Rect(Math.Max(0, Math.Min(view.ActualWidth - 18, x + 3)), y - 8, 18, 16);
            return true;
        }
        internal void DrawHeadingFold(TextView view, DrawingContext dc, VisualLine line, LineInfo info) {
            bool collapsed = HeadingFoldBelow(line.FirstDocumentLine) != null;
            if (!collapsed && hoveredHeadingLine != line.FirstDocumentLine) return;
            Rect rect;
            if (!TryHeadingFoldRect(view, line, info, out rect)) return;
            double x = rect.X + rect.Width / 2, y = rect.Y + rect.Height / 2;
            if (collapsed) {
                dc.DrawRoundedRectangle(Colors.TableHead, null, rect, 6, 6);
                for (int i = -1; i <= 1; i++) dc.DrawEllipse(Colors.Muted, null, new Point(x + 4 * i, y), 1.2, 1.2);
            } else {
                var pen = new Pen(Colors.Muted, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(pen, new Point(x - 4, y - 1), new Point(x, y + 3));
                dc.DrawLine(pen, new Point(x, y + 3), new Point(x + 4, y - 1));
            }
        }
        bool HeadingFitsDetails(DocumentLine host, LineInfo info) {
            if (!HtmlHas(info.Before, HtmlDetails)) return true;
            var enclosing = DetailsEnclosing(host, true);
            if (enclosing.Count == 0) return false;
            DocumentLine closer = enclosing[enclosing.Count - 1].Closer;
            DocumentLine body = host.NextLine;
            if (info.Setext && body != null) body = body.NextLine;
            for (DocumentLine line = body; line != null && line.LineNumber < closer.LineNumber; line = line.NextLine) {
                int level = HeadingLevelAt(line);
                if (level > 0 && level <= info.Heading) return line != body && !CrossesDetails(host, line.PreviousLine);
            }
            return false;
        }
        bool HeadingAtPointer(Point point, out DocumentLine host, out bool onBadge, out bool onText) {
            host = null; onBadge = false; onText = false;
            if (disposed || Options.Busy || !View.VisualLinesValid || point.X < 0 || point.X >= View.ActualWidth ||
                point.Y < 0 || point.Y >= View.ActualHeight) return false;
            Point p = point + View.ScrollOffset;
            VisualLine line = View.GetVisualLineFromVisualTop(p.Y);
            if (line == null || line.IsDisposed || p.Y < line.VisualTop || p.Y >= line.VisualTop + line.Height) return false;
            DocumentLine first = line.FirstDocumentLine;
            LineInfo info;
            if (!lines.TryGetValue(first, out info)) return false;
            if (info.Heading <= 0 || line.TextLines.Count == 0 || HeadingLevelAt(first) <= 0) return false;
            if (HeadingFoldBelow(first) == null &&
                (!HeadingStructure.HasFoldableBodyQuick(first, info.Heading, info.Setext, HeadingLevelAt) || !HeadingFitsDetails(first, info))) return false;
            Rect rect;
            bool hasBadge = TryHeadingFoldRect(View, line, info, out rect);
            host = first;
            int col = 0, content = HeadingContentEnd(line);
            double top = line.VisualTop;
            foreach (TextLine row in line.TextLines) {
                if (p.Y >= top && p.Y < top + row.Height) {
                    int end = Math.Min(content, col + row.Length - row.NewlineLength);
                    onText = end > col && p.X >= line.GetTextLineVisualXPosition(row, col) && p.X <= line.GetTextLineVisualXPosition(row, end);
                    break;
                }
                top += row.Height; col += row.Length;
            }
            onBadge = hasBadge && rect.Contains(point);
            if (onBadge) onText = false;
            if (onText) {
                int offset = LinkHitOffset(point);
                if (offset >= 0 && LinkAt(offset) != null) onText = false;
            }
            return true;
        }
        internal bool HeadingFoldHit(Point point, bool ctrl, bool shift, out DocumentLine headingLine) {
            headingLine = null;
            bool onBadge, onText;
            return !shift && HeadingAtPointer(point, out headingLine, out onBadge, out onText) &&
                (onBadge || (onText && (IsReadOnlySurface || ctrl)));
        }
        internal bool ToggleHeadingFoldAt(Point point, bool ctrl, bool shift) {
            DocumentLine heading;
            return HeadingFoldHit(point, ctrl, shift, out heading) && ToggleHeading(heading);
        }
        void SetHeadingHover(DocumentLine heading) {
            if (heading == hoveredHeadingLine) return;
            DocumentLine old = hoveredHeadingLine; hoveredHeadingLine = heading;
            RedrawHeading(old); RedrawHeading(heading);
        }
        void HeadingFoldBeforeEdit(DocumentLine first, DocumentLine last, bool whole) {
            editedHeadingHost = editedBoundaryLine = editedPrevBoundaryLine = null;
            headingOutsideEdit = false;
            followingHeading = null;
            affectedHeadings = null;
            if (whole) { ClearHeadingSections(); return; }
            if (headingIndex == null) return;
            var hits = new List<FoldInterval>();
            FoldInterval.Overlap(headingIndex, Math.Max(1, first.LineNumber - 2), last.LineNumber + 1, false, hits);
            if (changePlain && headingRefresh == null && !headingValidate && HeadingFold.AllInstalled(Document, headingSections.Count)) {
                if (hits.Count == 0 || hits.Count == 1 && ((HeadingSection)hits[0]).Host == last.NextLine) {
                    headingOutsideEdit = true;
                    if (hits.Count != 0) followingHeading = last.NextLine;
                    return;
                }
                affectedHeadings = new List<DocumentLine>(hits.Count);
                foreach (HeadingSection fold in hits) affectedHeadings.Add(fold.Host);
            }
            foreach (HeadingSection fold in hits) {
                if (fold.CloserAnchor.Line < first.LineNumber) {
                    if (first == last && !changeMultiline) {
                        if (fold.CloserAnchor.Line == first.LineNumber - 1 && editedBoundaryLine == null) {
                            editedBoundaryLine = first;
                            editedBoundaryAtx = IsHeadingLine(ShortText(Document, first));
                            editedBoundaryLevel = HeadingLevelAt(first);
                        } else if (fold.CloserAnchor.Line == first.LineNumber - 2 && editedPrevBoundaryLine == null && first.PreviousLine != null) {
                            editedPrevBoundaryLine = first.PreviousLine;
                            editedPrevBoundaryAtx = IsHeadingLine(ShortText(Document, first.PreviousLine));
                            editedPrevBoundaryLevel = HeadingLevelAt(first.PreviousLine);
                        }
                    }
                    continue;
                }
                if (first == last && fold.Host == first && !changeMultiline) {
                    int level = HeadingLevelAt(first);
                    string text = ShortText(Document, first);
                    if (level > 0 && !(blocks.Before(first.LineNumber).Setext && ReadSetextUnderlineLevel(text) > 0)) {
                        editedHeadingHost = first;
                        editedHeadingAtx = IsHeadingLine(text);
                        editedHeadingLevel = level;
                        continue;
                    }
                }
                ReleaseHeadingBelow(fold.Host); RedrawHeading(fold.Host);
                headingVersion = null;
            }
        }
        void HeadingFoldAfterEdit(bool structural, bool stableSuffix) {
            var affected = stableSuffix && !headingValidate && headingRefresh == null ? affectedHeadings : null;
            affectedHeadings = null;
            if (affected != null) foreach (DocumentLine candidate in affected)
                if (candidate.IsDeleted || !HeadingFold.IsCollapsed(Document, candidate)) { affected = null; break; }
            if (headingOutsideEdit) {
                headingOutsideEdit = false;
                DocumentLine following = followingHeading;
                followingHeading = null;
                if (stableSuffix && headingIndex != null && headingRefresh == null && !headingValidate &&
                    (following == null || !following.IsDeleted && HeadingFoldBelow(following) != null)) {
                    headingVersion = Document.Version;
                    return;
                }
                if (following != null && ReleaseHeadingBelow(following)) {
                    RedrawHeading(following);
                    headingVersion = null;
                }
            }
            DocumentLine host = editedHeadingHost;
            DocumentLine boundary = editedBoundaryLine;
            DocumentLine prevBoundary = editedPrevBoundaryLine;
            editedHeadingHost = editedBoundaryLine = editedPrevBoundaryLine = null;
            if (host != null && (host.IsDeleted || HeadingLevelAt(host) != editedHeadingLevel ||
                IsHeadingLine(ShortText(Document, host)) != editedHeadingAtx)) {
                ReleaseHeadingBelow(host); RedrawHeading(host);
                headingValidate = true;
                QueueHeadingRestore(affected);
                return;
            }
            if ((boundary != null && (boundary.IsDeleted || HeadingLevelAt(boundary) != editedBoundaryLevel ||
                IsHeadingLine(ShortText(Document, boundary)) != editedBoundaryAtx)) ||
                (prevBoundary != null && (prevBoundary.IsDeleted || HeadingLevelAt(prevBoundary) != editedPrevBoundaryLevel ||
                IsHeadingLine(ShortText(Document, prevBoundary)) != editedPrevBoundaryAtx))) {
                headingValidate = true;
                QueueHeadingRestore(affected);
                return;
            }
            if (!HeadingFold.HasAny(Document)) { CancelHeadingRefresh(); return; }
            if (!structural && headingVersion != null && headingRefresh == null) { headingVersion = Document.Version; return; }
            headingValidate |= structural;
            QueueHeadingRestore(affected);
        }
        void QueueHeadingRestore(List<DocumentLine> affected = null) {
            headingVersion = null;
            CancelHeadingRefresh();
            RestoreHeadings(false, affected);
        }
        internal void RefreshHeadingPreferences() { RestoreHeadings(false); }
        void RestoreHeadings(bool now, List<DocumentLine> affected = null) {
            if (!HeadingFold.HasAny(Document) || Editor.ImeBusy || headingRefresh != null || headingVersion == Document.Version) return;
            int slice = now ? int.MaxValue : BlockWarmSlice, limit = now ? int.MaxValue : KeystrokeBlockScanLimit;
            var version = Document.Version;
            List<DocumentLine> hosts = affected;
            DocumentLine host = null, next = null, end = null;
            int index = 0, level = 0;
            Action step = null;
            step = delegate {
                headingRefresh = null;
                if (disposed || Document.Version != version || Editor.Document != Document || Editor.ImeBusy || headingRefresh != null) return;
                if (hosts == null) hosts = HeadingFold.OrderedSnapshot(Document);
                for (int budget = 0; budget < limit; budget++) {
                    if (host == null) {
                        if (index == hosts.Count) { headingValidate = false; headingVersion = version; return; }
                        DocumentLine candidate = hosts[index];
                        if (!HeadingFold.IsCollapsed(Document, candidate) || IsUserCollapsedLine(candidate) ||
                            !headingValidate && HeadingFoldBelow(candidate) != null) { index++; continue; }
                        if (!blocks.TryEnsure((candidate.NextLine ?? candidate).LineNumber, slice)) break;
                        index++;
                        level = HeadingLevelAt(candidate);
                        if (level == 0) {
                            if (ReleaseHeadingBelow(candidate)) RedrawHeading(candidate);
                            HeadingFold.SetCollapsed(Document, candidate, false); continue;
                        }
                        host = candidate;
                        next = host.NextLine;
                        if (next != null && !IsHeadingLine(ShortText(Document, host))) next = next.NextLine;
                        end = null;
                    }
                    if (next != null) {
                        if (!blocks.TryEnsure((next.NextLine ?? next).LineNumber, slice)) break;
                        int boundary = HeadingLevelAt(next);
                        if (boundary == 0 || boundary > level) { end = next; next = next.NextLine; continue; }
                    }
                    if (HeadingFold.IsCollapsed(Document, host)) {
                        var installed = HeadingFoldBelow(host);
                        if (installed != null && (installed.End != end || CrossesDetails(host, end))) {
                            ReleaseHeadingBelow(host); RedrawHeading(host);
                        }
                        if (end == null) HeadingFold.SetCollapsed(Document, host, false);
                        else InstallHeading(host, end, false);
                    }
                    host = null;
                }
                headingRefresh = View.Dispatcher.BeginInvoke(DispatcherPriority.Background, step);
            };
            if (now) step();
            else headingRefresh = View.Dispatcher.BeginInvoke(DispatcherPriority.Background, step);
        }
    }
}
}
