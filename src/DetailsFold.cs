using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
internal static class DetailsFold {
    internal struct Block {
        internal DocumentLine Opener, Summary, Closer;
        internal bool HasOpenAttribute;
    }

    sealed class Overrides : ILineTracker {
        readonly TextDocument document;
        internal readonly Dictionary<DocumentLine, bool> Expanded = new Dictionary<DocumentLine, bool>();
        internal Overrides(TextDocument document) { this.document = document; document.LineTrackers.Add(this); }
        public void BeforeRemoveLine(DocumentLine line) { Expanded.Remove(line); }
        public void RebuildDocument() { Expanded.Clear(); }
        public void SetLineLength(DocumentLine line, int newTotalLength) { }
        public void LineInserted(DocumentLine insertionPos, DocumentLine newLine) { }
        public void ChangeComplete(DocumentChangeEventArgs e) {
            if (Expanded.Count == 0) return;
            DocumentLine prefix;
            var shifted = HeadingFold.ShiftedHost(document, e, out prefix);
            bool value;
            if (shifted == null || !Expanded.TryGetValue(prefix, out value)) return;
            Expanded.Remove(prefix);
            Expanded[shifted] = value;
        }
    }
    static readonly ConditionalWeakTable<TextDocument, Overrides> overrides = new ConditionalWeakTable<TextDocument, Overrides>();

    internal static bool IsExpanded(TextDocument document, Block block) {
        Overrides state;
        bool expanded;
        return overrides.TryGetValue(document, out state) && state.Expanded.TryGetValue(block.Opener, out expanded)
            ? expanded : block.HasOpenAttribute;
    }
    internal static void Remember(TextDocument document, Block block, bool expanded) {
        if (expanded == block.HasOpenAttribute) {
            Overrides state;
            if (overrides.TryGetValue(document, out state)) state.Expanded.Remove(block.Opener);
            return;
        }
        overrides.GetValue(document, CreateOverrides).Expanded[block.Opener] = expanded;
    }
    static Overrides CreateOverrides(TextDocument document) { return new Overrides(document); }

    internal static Action<Func<int, int>> CaptureRemap(TextDocument document) {
        Overrides state;
        var captured = new List<KeyValuePair<int, bool>>();
        if (overrides.TryGetValue(document, out state))
            foreach (var entry in state.Expanded)
                captured.Add(new KeyValuePair<int, bool>(entry.Key.LineNumber, entry.Value));
        return delegate(Func<int, int> mapLine) {
            if (!overrides.TryGetValue(document, out state)) return;
            state.Expanded.Clear();
            foreach (var entry in captured) {
                int mappedLine = mapLine(entry.Key);
                if (mappedLine >= 1 && mappedLine <= document.LineCount)
                    state.Expanded[document.GetLineByNumber(mappedLine)] = entry.Value;
            }
        };
    }

    static bool HasOpenAttribute(string text, InlineHtml.Tag opener) {
        foreach (KeyValuePair<string, string> attribute in InlineHtml.Attributes(text, opener))
            if (String.Equals(attribute.Key, "open", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static InlineHtml.Tag ReadTag(TextDocument document, DocumentLine line, Func<DocumentLine, bool> literal,
        bool summary, out string text) {
        bool combined;
        return ReadTag(document, line, literal, summary, out text, out combined);
    }

    static InlineHtml.Tag ReadTag(TextDocument document, DocumentLine line, Func<DocumentLine, bool> literal,
        bool summary, out string text, out bool combined) {
        text = null;
        combined = false;
        if (line.Length < 9 || line.Length > MarkdownLivePreview.ParseLimit) return null;
        int head = Math.Min(5, line.Length), p = 0;
        while (p < head) {
            char c = document.GetCharAt(line.Offset + p);
            if (c != ' ' && c != '\t') break;
            p++;
        }
        if (p > 3 || document.GetCharAt(line.Offset + p) != '<') return null;
        string value = document.GetText(line.Offset, line.Length);
        int start;
        InlineHtml.Tag tag = InlineHtml.BlockTagLine(value, out start);
        if (tag != null && tag.Name == "details") {
            if (literal(line)) return null;
            text = value;
            return tag;
        }
        InlineHtml.Tag detTag, sumTag;
        if (InlineHtml.DetailsSummaryLine(value, out detTag, out sumTag)) {
            if (literal(line)) return null;
            text = value;
            combined = true;
            return detTag;
        }
        if (!summary) return null;
        tag = InlineHtml.LeadingBlockTag(value, out start);
        if (tag == null || tag.Closing || tag.Name != "summary" || literal(line) ||
            !InlineHtml.SingleLineBlock(value, out tag)) return null;
        return tag;
    }

    internal static bool TryFindBlockFromSummary(TextDocument document, DocumentLine summary,
        Func<DocumentLine, bool> literal, out Block block) {
        block = new Block();
        string combinedSource;
        InlineHtml.Tag combinedDet, combinedSum;
        if (summary != null && summary.Length >= 9 && summary.Length <= MarkdownLivePreview.ParseLimit &&
            InlineHtml.DetailsSummaryLine(document.GetText(summary.Offset, summary.Length), out combinedDet, out combinedSum))
            return TryFindBlockFromOpener(document, summary, literal, out block) && block.Summary == summary;
        int floor = summary.LineNumber - MarkdownLivePreview.HtmlLineLimit, nested = 0;
        for (DocumentLine line = summary.PreviousLine; line != null && line.LineNumber >= floor; line = line.PreviousLine) {
            InlineHtml.Tag tag = ReadTag(document, line, literal, false, out combinedSource);
            if (tag == null) continue;
            if (tag.Closing) { nested++; continue; }
            if (nested > 0) { nested--; continue; }
            return TryFindBlockFromOpener(document, line, literal, out block) && block.Summary == summary;
        }
        return false;
    }

    internal static bool TryFindBlockFromOpener(TextDocument document, DocumentLine opener,
        Func<DocumentLine, bool> literal, out Block block) {
        block = new Block();
        string source;
        InlineHtml.Tag open = ReadTag(document, opener, literal, false, out source);
        if (open == null || open.Closing) return false;
        int limit = opener.LineNumber + MarkdownLivePreview.HtmlLineLimit, depth = 1;
        InlineHtml.Tag detCheck, sumCheck;
        DocumentLine summary = InlineHtml.DetailsSummaryLine(source, out detCheck, out sumCheck) ? opener : null;
        for (DocumentLine line = opener.NextLine; line != null && line.LineNumber <= limit; line = line.NextLine) {
            string ignored;
            InlineHtml.Tag tag = ReadTag(document, line, literal, depth == 1 && summary == null, out ignored);
            if (tag == null) continue;
            if (tag.Name == "summary") { summary = line; continue; }
            if (!tag.Closing) {
                if (++depth > MarkdownLivePreview.HtmlMaxLevels) return false;
                continue;
            }
            if (--depth != 0) continue;
            if (summary == null) return false;
            block = new Block { Opener=opener, Summary=summary, Closer=line, HasOpenAttribute=HasOpenAttribute(source, open) };
            return true;
        }
        return false;
    }

    const int PageSize = MarkdownLivePreview.HtmlLineLimit;
    struct TagRow {
        internal int Number;
        internal DocumentLine Line;
        internal bool Summary, Closing, Combined, Open;
    }
    sealed class Enclosure {
        internal Block Block;
        internal int Opener, Summary, Closer;
        internal Enclosure Child;
    }
    sealed class EnclosurePage {
        readonly int first;
        readonly List<TagRow> rows = new List<TagRow>();
        readonly bool[] hidden;
        Enclosure[] cover;
        WeakReference owner;
        internal EnclosurePage(int first, List<TagRow> previous, List<TagRow> current, List<TagRow> next) {
            this.first = first;
            if (previous != null) rows.AddRange(previous);
            rows.AddRange(current);
            if (next != null) rows.AddRange(next);
            hidden = new bool[rows.Count];
        }
        internal Enclosure At(int number, Func<DocumentLine, bool> literal, object stableOwner) {
            if (rows.Count == 0) return null;
            if (stableOwner != null && owner != null && Object.ReferenceEquals(owner.Target, stableOwner))
                return cover[number - first];
            owner = null;
            for (int i = 0; i < rows.Count; i++) {
                TagRow row = rows[i];
                if (stableOwner == null && Math.Abs(row.Number - number) > PageSize) continue;
                bool skip = literal(row.Line);
                if (hidden[i] == skip) continue;
                hidden[i] = skip;
                cover = null;
            }
            if (cover == null) Build();
            if (stableOwner != null) owner = new WeakReference(stableOwner);
            return cover[number - first];
        }
        void Build() {
            var stack = new int[MarkdownLivePreview.HtmlMaxLevels];
            var summaries = new int[stack.Length];
            cover = new Enclosure[PageSize];
            int depth = 0;
            for (int i = 0; i < rows.Count; i++) {
                if (hidden[i]) continue;
                TagRow row = rows[i];
                if (row.Summary) {
                    if (depth > 0 && summaries[depth - 1] < 0) summaries[depth - 1] = i;
                } else if (!row.Closing) {
                    if (depth == stack.Length) {
                        depth--;
                        Array.Copy(stack, 1, stack, 0, depth);
                        Array.Copy(summaries, 1, summaries, 0, depth);
                    }
                    stack[depth] = i;
                    summaries[depth++] = row.Combined ? i : -1;
                } else if (depth > 0) {
                    TagRow open = rows[stack[--depth]];
                    if (summaries[depth] < 0 || row.Number - open.Number > PageSize) continue;
                    TagRow summary = rows[summaries[depth]];
                    var block = new Block { Opener = open.Line, Summary = summary.Line, Closer = row.Line, HasOpenAttribute = open.Open };
                    Enclosure chain = null;
                    int last = Math.Min(PageSize - 1, row.Number - first);
                    for (int p = Math.Max(0, open.Number - first); p <= last; p++) {
                        if (chain == null || chain.Child != cover[p])
                            chain = new Enclosure { Block = block, Child = cover[p], Opener = open.Number, Summary = summary.Number, Closer = row.Number };
                        cover[p] = chain;
                    }
                }
            }
        }
    }
    sealed class EnclosureIndex {
        ITextSourceVersion version;
        Dictionary<int, List<TagRow>> tags;
        Dictionary<int, EnclosurePage> pages;
        static bool NotLiteral(DocumentLine line) { return false; }
        static readonly Func<DocumentLine, bool> raw = NotLiteral;
        List<TagRow> Tags(TextDocument document, int first) {
            if (first < 1 || first > document.LineCount) return null;
            List<TagRow> result;
            if (tags.TryGetValue(first, out result)) return result;
            result = new List<TagRow>();
            DocumentLine line = document.GetLineByNumber(first);
            for (int i = 0; i < PageSize && line != null; i++, line = line.NextLine) {
                string text;
                bool combined;
                var tag = ReadTag(document, line, raw, true, out text, out combined);
                if (tag == null) continue;
                result.Add(new TagRow { Number = first + i, Line = line, Summary = tag.Name == "summary",
                    Closing = tag.Closing, Combined = combined, Open = !tag.Closing && tag.Name == "details" && HasOpenAttribute(text, tag) });
            }
            tags.Add(first, result);
            return result;
        }
        internal Enclosure At(TextDocument document, int number, Func<DocumentLine, bool> literal, object stableOwner) {
            if (pages == null || !Object.ReferenceEquals(version, document.Version)) {
                version = document.Version;
                tags = new Dictionary<int, List<TagRow>>();
                pages = new Dictionary<int, EnclosurePage>();
            }
            int first = PageStart(number);
            EnclosurePage page;
            if (!pages.TryGetValue(first, out page)) {
                page = new EnclosurePage(first, Tags(document, first - PageSize), Tags(document, first), Tags(document, first + PageSize));
                pages.Add(first, page);
            }
            return page.At(number, literal, stableOwner);
        }
    }
    static readonly ConditionalWeakTable<TextDocument, EnclosureIndex> indexes = new ConditionalWeakTable<TextDocument, EnclosureIndex>();
    static int PageStart(int number) { return number - (number - 1) % PageSize; }
    internal static int PageThrough(TextDocument document, int number) {
        return Math.Min(document.LineCount, PageStart(number) + 2 * PageSize - 1);
    }
    internal static bool SameBoundary(TextDocument document, int from, int to, int depth, Func<DocumentLine, bool> literal, object stableOwner) {
        var index = indexes.GetValue(document, d => new EnclosureIndex());
        Enclosure start = index.At(document, from, literal, stableOwner);
        Enclosure end = index.At(document, to, literal, stableOwner);
        while (start != null && start.Opener < from && start.Closer > from && end != null && end.Closer > to) {
            if (start.Block.Opener != end.Block.Opener) return false;
            start = start.Child;
            end = end.Child;
            depth--;
        }
        return depth == 0 && (start == null || start.Opener == from || start.Closer == from) &&
            (end == null || end.Closer == to);
    }
    internal static List<Block> EnclosingBlocks(TextDocument document, DocumentLine target, Func<DocumentLine, bool> literal, bool headingBoundary = false) {
        return IndexedEnclosures(document, target, literal, headingBoundary, null);
    }
    internal static List<Block> IndexedEnclosures(TextDocument document, DocumentLine target, Func<DocumentLine, bool> literal,
        bool headingBoundary, object stableOwner) {
        var found = new List<Block>();
        if (document == null || target == null || target.IsDeleted) return found;
        int number = target.LineNumber;
        var index = indexes.GetValue(document, d => new EnclosureIndex());
        for (Enclosure item = index.At(document, number, literal, stableOwner); item != null; item = item.Child) {
            if (headingBoundary ? number < item.Closer : item.Summary < number) found.Add(item.Block);
        }
        return found;
    }

    internal static bool HasNearbyOpener(TextDocument document, DocumentLine target) {
        if (document == null || target == null || target.IsDeleted) return false;
        int floor = Math.Max(1, target.LineNumber - MarkdownLivePreview.HtmlLineLimit);
        for (DocumentLine line = target.PreviousLine; line != null && line.LineNumber >= floor; line = line.PreviousLine) {
            if (line.Length < 9 || line.Length > MarkdownLivePreview.ParseLimit) continue;
            int head = Math.Min(5, line.Length), p = 0;
            while (p < head) {
                char c = document.GetCharAt(line.Offset + p);
                if (c != ' ' && c != '\t') break;
                p++;
            }
            if (p > 3 || document.GetCharAt(line.Offset + p) != '<') continue;
            string value = document.GetText(line.Offset, line.Length);
            int start;
            InlineHtml.Tag tag = InlineHtml.BlockTagLine(value, out start);
            if (tag != null && tag.Name == "details" && !tag.Closing) return true;
            InlineHtml.Tag detTag, sumTag;
            if (InlineHtml.DetailsSummaryLine(value, out detTag, out sumTag)) return true;
        }
        return false;
    }

    internal static IEnumerable<Block> EnclosingChildren(TextDocument document, Block outer, DocumentLine target,
        Func<DocumentLine, bool> literal) {
        int depth = 0, candidates = 0, floor = outer.Summary.LineNumber;
        for (DocumentLine line = target; line != null && line.LineNumber > floor; line = line.PreviousLine) {
            string ignored;
            InlineHtml.Tag tag = ReadTag(document, line, literal, false, out ignored);
            if (tag == null) continue;
            if (tag.Closing) { if (line != target) depth++; continue; }
            if (depth > 0) { depth--; continue; }
            if (++candidates >= MarkdownLivePreview.HtmlMaxLevels) yield break;
            Block child;
            if (TryFindBlockFromOpener(document, line, literal, out child) && child.Summary.LineNumber < target.LineNumber &&
                target.LineNumber <= child.Closer.LineNumber) yield return child;
        }
    }
}

internal sealed class DetailsToggleElement : VisualLineElement {
    internal readonly DetailsFold.Block Block;
    readonly bool expanded;
    readonly double em;
    readonly Brush brush;
    internal DetailsToggleElement(DetailsFold.Block block, bool expanded, int length, double em, Brush brush)
        : base(1, length) { Block = block; this.expanded = expanded; this.em = em; this.brush = brush; }

    public override bool IsWhitespace(int visualColumn) { return false; }

    public override int GetNextCaretPosition(int column, LogicalDirection direction, CaretPositioningMode mode) {
        return DocumentLength == 0 ? -1 : base.GetNextCaretPosition(column, direction, mode);
    }

    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
        Brush paint = brush ?? TextRunProperties.ForegroundBrush ?? Brushes.Black;
        double size = em > 0 ? em : TextRunProperties.FontRenderingEmSize;
        return new DetailsToggleRun(TextRunProperties, expanded, size, paint);
    }

    internal bool Hit(VisualLine line, Point point) {
        var row = line.GetTextLine(VisualColumn);
        double top = line.GetTextLineVisualYPosition(row, VisualYPosition.LineTop);
        if (point.Y < top || point.Y >= top + row.Height) return false;
        double a = line.GetTextLineVisualXPosition(row, VisualColumn);
        double b = line.GetTextLineVisualXPosition(row, VisualColumn + VisualLength);
        return point.X >= Math.Min(a, b) && point.X < Math.Max(a, b);
    }

    sealed class DetailsToggleRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly bool expanded;
        readonly double em, slotWidth;
        readonly Brush brush;
        internal DetailsToggleRun(TextRunProperties properties, bool expanded, double em, Brush brush) {
            this.properties = properties;
            this.expanded = expanded;
            this.em = em > 0 ? em : 16;
            this.slotWidth = Math.Max(10, this.em * 0.95);
            this.brush = brush;
        }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakPossible; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakPossible; } }
        public override bool HasFixedSize { get { return true; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(slotWidth, 0, 0);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
            return new Rect(0, -em, slotWidth, em);
        }
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) {
            double side = Math.Max(6, em * 0.54);
            double half = side * 0.5;
            double depth = side * 0.82;
            double cx = origin.X + slotWidth * 0.42;
            double cy = origin.Y - em * 0.34;
            var geometry = new StreamGeometry();
            using (StreamGeometryContext ctx = geometry.Open()) {
                if (expanded) {
                    ctx.BeginFigure(new Point(cx - half, cy - depth * 0.42), true, true);
                    ctx.LineTo(new Point(cx + half, cy - depth * 0.42), false, false);
                    ctx.LineTo(new Point(cx, cy + depth * 0.58), false, false);
                } else {
                    ctx.BeginFigure(new Point(cx - depth * 0.42, cy - half), true, true);
                    ctx.LineTo(new Point(cx + depth * 0.58, cy), false, false);
                    ctx.LineTo(new Point(cx - depth * 0.42, cy + half), false, false);
                }
            }
            geometry.Freeze();
            drawingContext.DrawGeometry(brush, null, geometry);
        }
    }
}

internal static partial class MarkdownLivePreview {
    internal sealed partial class Session {
        class FoldInterval {
            internal CollapsedLineSection Section;
            internal TextAnchor OpenerAnchor, CloserAnchor, MaxCloser;
            internal FoldInterval Left, Right;
            internal int Height;

            static int Depth(FoldInterval node) { return node == null ? 0 : node.Height; }
            void Update() {
                Height = Math.Max(Depth(Left), Depth(Right)) + 1;
                MaxCloser = CloserAnchor;
                if (Left != null && Left.MaxCloser.Offset > MaxCloser.Offset) MaxCloser = Left.MaxCloser;
                if (Right != null && Right.MaxCloser.Offset > MaxCloser.Offset) MaxCloser = Right.MaxCloser;
            }
            FoldInterval RotateLeft() {
                FoldInterval next = Right;
                Right = next.Left;
                next.Left = this;
                Update(); next.Update();
                return next;
            }
            FoldInterval RotateRight() {
                FoldInterval next = Left;
                Left = next.Right;
                next.Right = this;
                Update(); next.Update();
                return next;
            }
            FoldInterval Balance() {
                Update();
                if (Depth(Left) > Depth(Right) + 1) {
                    if (Depth(Left.Right) > Depth(Left.Left)) Left = Left.RotateLeft();
                    return RotateRight();
                }
                if (Depth(Right) > Depth(Left) + 1) {
                    if (Depth(Right.Left) > Depth(Right.Right)) Right = Right.RotateRight();
                    return RotateLeft();
                }
                return this;
            }
            internal static FoldInterval Insert(FoldInterval node, FoldInterval fold) {
                if (node == null) { fold.Update(); return fold; }
                if (fold.OpenerAnchor.Offset < node.OpenerAnchor.Offset) node.Left = Insert(node.Left, fold);
                else node.Right = Insert(node.Right, fold);
                return node.Balance();
            }
            internal static void Collect(FoldInterval node, List<FoldInterval> ordered) {
                if (node == null) return;
                Collect(node.Left, ordered);
                ordered.Add(node);
                Collect(node.Right, ordered);
            }
            internal static FoldInterval Build(List<FoldInterval> ordered, int first, int count, bool disjoint) {
                if (count == 0) return null;
                int mid = first + count / 2;
                FoldInterval node = ordered[mid];
                node.Left = Build(ordered, first, mid - first, disjoint);
                node.Right = Build(ordered, mid + 1, first + count - mid - 1, disjoint);
                if (disjoint) {
                    node.Height = Math.Max(Depth(node.Left), Depth(node.Right)) + 1;
                    node.MaxCloser = node.Right == null ? node.CloserAnchor : node.Right.MaxCloser;
                } else node.Update();
                return node;
            }
            internal static FoldInterval Remove(FoldInterval node, FoldInterval fold) {
                if (node == fold) {
                    if (node.Left == null) return node.Right;
                    if (node.Right == null) return node.Left;
                    FoldInterval next = node.Right;
                    while (next.Left != null) next = next.Left;
                    next.Right = Remove(node.Right, next);
                    next.Left = node.Left;
                    return next.Balance();
                }
                if (fold.OpenerAnchor.Offset < node.OpenerAnchor.Offset) node.Left = Remove(node.Left, fold);
                else node.Right = Remove(node.Right, fold);
                return node.Balance();
            }
            internal static FoldInterval Overlap(FoldInterval node, int from, int to, bool bodyOnly, List<FoldInterval> hits) {
                if (node == null || node.MaxCloser.Line < from) return null;
                FoldInterval hit = Overlap(node.Left, from, to, bodyOnly, hits);
                if (hit != null || node.OpenerAnchor.Line > to) return hit;
                if (node.CloserAnchor.Line >= from && (!bodyOnly || node.Section.IsCollapsed && node.Section.Start.LineNumber <= to)) {
                    if (hits == null) return node;
                    hits.Add(node);
                }
                return Overlap(node.Right, from, to, bodyOnly, hits);
            }
            internal static TextAnchor NextOpener(FoldInterval node, int after) {
                TextAnchor next = null;
                while (node != null) {
                    if (node.OpenerAnchor.Line <= after) node = node.Right;
                    else { next = node.OpenerAnchor; node = node.Left; }
                }
                return next;
            }
        }
        sealed class DetailsSection : FoldInterval { internal DetailsFold.Block Block; }
        Dictionary<DocumentLine, DetailsSection> detailsSections;
        FoldInterval detailsIndex;
        TextAnchor detailsCheckFrom;
        bool detailsCheckQueued;
        HashSet<DocumentLine> detailsRedraw;
        System.Windows.Threading.DispatcherOperation detailsTopWork;
        DocumentLine detailsTopSeen;
        double detailsTopSeenOffset = Double.NaN;
        bool detailsSeen, detailsHand;

        bool DetailsLiteralLine(DocumentLine line) {
            int number = line.LineNumber;
            if (!blocks.TryEnsure(number, HtmlLineLimit)) return true;
            BlockState before = blocks.Before(number);
            return before.Fence != '\0' || before.Math > 0 || before.HtmlTable > 0 ||
                HtmlHas(before, HtmlPre) || number <= blocks.FrontMatter.EndLine;
        }
        List<DetailsFold.Block> DetailsEnclosing(DocumentLine line, bool headingBoundary = false) {
            object owner = line != null && !line.IsDeleted && blocks.HasResolvedBefore(DetailsFold.PageThrough(Document, line.LineNumber) + 1)
                ? blocks : null;
            return DetailsFold.IndexedEnclosures(Document, line, DetailsLiteralLine, headingBoundary, owner);
        }
        bool DetailsResolved(DocumentLine line) {
            return blocks.TryEnsure(Math.Min(Document.LineCount, line.LineNumber + HtmlLineLimit), HtmlLineLimit + 1);
        }
        bool DetailsDepthAllowed(DetailsFold.Block block) {
            int number = block.Opener.LineNumber;
            return blocks.HasResolvedBefore(number + 1) && blocks.Before(number).HtmlDepth < HtmlMaxLevels;
        }
        internal bool DetailsIsExpanded(DetailsFold.Block block) { return DetailsFold.IsExpanded(Document, block); }
        void RememberDetails(DetailsFold.Block block, bool expanded) { DetailsFold.Remember(Document, block, expanded); }
        internal CollapsedLineSection DetailsBelow(DocumentLine summary) {
            DetailsSection fold;
            return detailsSections != null && detailsSections.TryGetValue(summary, out fold) && fold.Section.IsCollapsed &&
                fold.Section.Start == summary.NextLine ? fold.Section : null;
        }
        bool DetailsInstalled(DetailsFold.Block block) {
            CollapsedLineSection existing = DetailsBelow(block.Summary);
            return existing != null && existing.End == block.Closer && detailsSections[block.Summary].Block.Opener == block.Opener;
        }
        TextAnchor FoldAnchor(int offset, AnchorMovementType movement) {
            TextAnchor anchor = Document.CreateAnchor(offset);
            anchor.MovementType = movement;
            anchor.SurviveDeletion = true;
            return anchor;
        }
        void InstallDetails(DetailsFold.Block block) {
            ReleaseFoldBelow(block.Summary, false);
            var fold = new DetailsSection {
                Block = block, Section = CollapseBlockBody(block.Summary, block.Closer),
                OpenerAnchor = FoldAnchor(block.Opener.Offset, AnchorMovementType.AfterInsertion),
                CloserAnchor = FoldAnchor(block.Closer.Offset, AnchorMovementType.AfterInsertion)
            };
            if (detailsSections == null) detailsSections = new Dictionary<DocumentLine, DetailsSection>();
            detailsSections.Add(block.Summary, fold);
            detailsIndex = DetailsSection.Insert(detailsIndex, fold);
        }
        bool ReleaseDetailsBelow(DocumentLine summary) {
            DetailsSection fold;
            if (detailsSections == null || !detailsSections.TryGetValue(summary, out fold)) return false;
            detailsSections.Remove(summary);
            detailsIndex = DetailsSection.Remove(detailsIndex, fold);
            if (!fold.Section.IsCollapsed) return false;
            fold.Section.Uncollapse();
            return true;
        }
        void ClearDetailsSections() {
            detailsCheckFrom = null;
            detailsIndex = null;
            if (detailsSections == null) return;
            foreach (DetailsSection fold in detailsSections.Values) if (fold.Section.IsCollapsed) fold.Section.Uncollapse();
            detailsSections = null;
        }
        void ResetDetailsLayout() {
            ClearDetailsSections();
            detailsRedraw = null; detailsTopSeen = null; detailsTopSeenOffset = Double.NaN; detailsSeen = false;
        }
        internal Action<Func<int, int>> CaptureDetailsRemap() {
            var hosts = new List<int>();
            if (detailsSections != null) foreach (var pair in detailsSections)
                if (pair.Value.Section.IsCollapsed && !pair.Key.IsDeleted) hosts.Add(pair.Key.LineNumber);
            return delegate(Func<int, int> mapLine) {
                ClearHeadingSections();
                ResetDetailsLayout();
                foreach (int host in hosts) {
                    int number = mapLine(host);
                    if (number < 1 || number > Document.LineCount) continue;
                    DocumentLine summary = Document.GetLineByNumber(number);
                    lines.Remove(summary);
                    if (blocks.TryEnsure(Math.Min(Document.LineCount, number + HtmlLineLimit), int.MaxValue)) PrepareDetails(summary, Info(summary));
                }
                View.Redraw();
            };
        }
        bool DetailsVisibleCandidate(out DocumentLine candidate) {
            candidate = null;
            int limit = Math.Min(View.VisualLines.Count, 10);
            for (int i = 0; i < limit; i++) {
                VisualLine line = View.VisualLines[i];
                if (line == null || line.IsDisposed) continue;
                DocumentLine docLine = CurrentDocumentLine(line.FirstDocumentLine);
                if (docLine == null) continue;
                LineInfo info = Info(docLine);
                if (info.SummaryStart >= 0) continue;
                if (info.HtmlDetailDepth > 0 && !IsDetailsCollapsedLine(docLine)) {
                    candidate = docLine;
                    return true;
                }
            }
            return false;
        }
        internal void DetailsSeeTop() {
            if (disposed || detailsTopWork != null) return;
            if (Document == null || Editor.Document != Document) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) return;
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) return;
            VisualLine first = View.VisualLines[0];
            if (first == null || first.IsDisposed) return;
            DocumentLine top = CurrentDocumentLine(first.FirstDocumentLine);
            if (top == null) return;
            if (Object.ReferenceEquals(top, detailsTopSeen) && View.VerticalOffset == detailsTopSeenOffset) return;
            detailsTopSeen = top;
            detailsTopSeenOffset = View.VerticalOffset;
            DocumentLine candidate;
            if (!DetailsVisibleCandidate(out candidate)) return;
            detailsTopWork = View.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(DetailsSeeTopNow));
        }
        void DetailsSeeTopNow() {
            detailsTopWork = null;
            if (disposed || Document == null || Editor.Document != Document) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) return;
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) return;
            DocumentLine top;
            if (!DetailsVisibleCandidate(out top)) return;
            if (!DetailsResolved(top)) return;
            List<DetailsFold.Block> enclosing = DetailsEnclosing(top);
            if (enclosing.Count == 0) return;
            int caret, start, end;
            ReadActive(out caret, out start, out end);
            foreach (DetailsFold.Block block in enclosing) {
                if (!DetailsDepthAllowed(block) || DetailsHeadingConflict(block)) continue;
                if (DetailsIsExpanded(block)) continue;
                if (BlockActive(block.Summary.LineNumber + 1, block.Closer.LineNumber, caret, start, end)) {
                    RememberDetails(block, true);
                    continue;
                }
                if (DetailsInstalled(block)) break;
                DocumentLine anchor = AnchorLine(caretLine);
                int anchorNumber = anchor == null || anchor.IsDeleted ? 0 : anchor.LineNumber;
                int postAnchor = anchorNumber;
                bool snapSummaryTop = false;
                if (anchorNumber > block.Summary.LineNumber && anchorNumber <= block.Closer.LineNumber) {
                    int below = block.Closer.LineNumber < Document.LineCount ? block.Closer.LineNumber + 1 : 0;
                    if (below > 0 && View.GetVisualLine(below) != null) {
                        anchorNumber = below;
                        postAnchor = below;
                    } else {
                        postAnchor = block.Summary.LineNumber;
                        snapSummaryTop = true;
                    }
                }
                bool adjust = snapSummaryTop || (anchorNumber > 0 && block.Summary.LineNumber < anchorNumber);
                double before = snapSummaryTop ? 0 : (adjust ? View.GetVisualTopByDocumentLine(anchorNumber) - View.VerticalOffset : 0);
                detailsSeen = true;
                InstallDetails(block);
                RedrawDetails(block);
                if (adjust && !FoldAnchorPending) {
                    View.EnsureVisualLines();
                    double after = View.GetVisualTopByDocumentLine(postAnchor) - View.VerticalOffset;
                    if (Math.Abs(after - before) > 0.5) {
                        scrolling = true;
                        try { MainWindow.ScrollVerticalPreservingHold(Editor, View.VerticalOffset + (after - before)); }
                        finally { scrolling = false; }
                    }
                }
                break;
            }
        }
        internal void PrepareDetails(DocumentLine summary, LineInfo info) {
            if (info.SummaryStart < 0) { ReleaseDetailsBelow(summary); return; }
            detailsSeen = true;
            info.Details = new DetailsFold.Block();
            DetailsFold.Block block;
            if ((detailsRedraw != null && detailsRedraw.Contains(summary)) || info.HtmlDetailDepth == 0 ||
                !DetailsResolved(summary) || !DetailsFold.TryFindBlockFromSummary(Document, summary, DetailsLiteralLine, out block) ||
                !DetailsDepthAllowed(block)) {
                ReleaseDetailsBelow(summary);
                return;
            }
            info.Details = block;
            if (DetailsIsExpanded(block) || DetailsHeadingConflict(block)) { ReleaseDetailsBelow(summary); return; }
            int caret, start, end;
            ReadActive(out caret, out start, out end);
            if (BlockActive(summary.LineNumber + 1, block.Closer.LineNumber, caret, start, end)) {
                RememberDetails(block, true);
                ReleaseDetailsBelow(summary);
                return;
            }
            if (DetailsInstalled(block)) return;
            InstallDetails(block);
        }
        internal bool IsDetailsCollapsedLine(DocumentLine line) { return DetailsCovering(line) != null; }
        DetailsSection DetailsCovering(DocumentLine line) {
            if (detailsIndex == null || line == null || line.IsDeleted) return null;
            int target = line.LineNumber;
            return (DetailsSection)FoldInterval.Overlap(detailsIndex, target, target, true, null);
        }
        internal bool IsMarkInCollapsedSection(DocumentLine line) {
            if (IsUserCollapsedLine(line)) return true;
            if (disposed || Document == null || line == null || line.IsDeleted) return false;
            if (IsLineInUnrenderedHeadingFold(line)) return true;
            if (blocks.HasResolvedBefore(line.LineNumber + 1)) {
                if (!HtmlHas(blocks.Before(line.LineNumber), HtmlDetails)) return false;
            } else if (!DetailsFold.HasNearbyOpener(Document, line)) {
                return false;
            }
            if (!blocks.TryEnsure(Math.Min(Document.LineCount, line.LineNumber + HtmlLineLimit), int.MaxValue)) return false;
            if (!HtmlHas(blocks.Before(line.LineNumber), HtmlDetails)) return false;
            foreach (DetailsFold.Block block in DetailsEnclosing(line)) {
                if (!DetailsDepthAllowed(block) || DetailsHeadingConflict(block)) continue;
                if (!DetailsIsExpanded(block)) return true;
            }
            return false;
        }
        bool IsLineInUnrenderedHeadingFold(DocumentLine line) {
            if (!HeadingFold.HasAny(Document)) return false;
            int target = line.LineNumber;
            foreach (DocumentLine host in HeadingFold.OrderedSnapshot(Document)) {
                if (host.LineNumber >= target) break;
                if (headingSections.ContainsKey(host)) continue;
                int level = HeadingLevelForCommand(host);
                if (level == 0) continue;
                DocumentLine start, end;
                if (HeadingStructure.TryFindSectionRange(Document, host, level, !IsHeadingLine(ShortText(Document, host)),
                    l => false, HeadingLevelForCommand, out start, out end) &&
                    start.LineNumber <= target && target <= end.LineNumber && !CrossesDetails(host, end)) return true;
            }
            return false;
        }
        void RedrawDetails(DetailsFold.Block block) {
            View.Redraw(block.Summary.Offset, block.Closer.EndOffset - block.Summary.Offset);
        }
        void ExpandDetails(DetailsSection fold, DocumentLine target = null) {
            if (target != null) ReleaseRenderedFoldsCovering(fold.Block.Summary, target);
            RememberDetails(fold.Block, true);
            ReleaseDetailsBelow(fold.Block.Summary);
            if (target != null && blocks.TryEnsure(fold.CloserAnchor.Line, HtmlLineLimit + 1))
                foreach (DetailsFold.Block child in DetailsFold.EnclosingChildren(Document, fold.Block, target, DetailsLiteralLine)) {
                    ReleaseDetailsBelow(child.Summary);
                    RememberDetails(child, true);
                }
            RedrawDetails(fold.Block);
            QueueHeadingRestore();
        }
        void EnsureDetailsExpandedAt() {
            if (detailsSections == null || detailsSections.Count == 0) return;
            int caret, start, end;
            ReadActive(out caret, out start, out end);
            DocumentLine target = Document.GetLineByNumber(caret);
            DetailsSection fold;
            while ((fold = DetailsCovering(target)) != null) ExpandDetails(fold, target);
            if (start == 0 || detailsSections.Count == 0) return;
            if (start == end) {
                target = Document.GetLineByNumber(start);
                while ((fold = DetailsCovering(target)) != null) ExpandDetails(fold, target);
                return;
            }
            var hits = new List<FoldInterval>();
            DetailsSection.Overlap(detailsIndex, start, end, true, hits);
            foreach (DetailsSection section in hits) ExpandDetails(section);
        }
        internal bool HasFoldedTail(DocumentLine line, LineInfo info) {
            return (info.Header && HideDelimiter(line)) || (info.Setext && HideDelimiter(line)) ||
                HeadingFoldBelow(line) != null || DetailsBelow(line) != null || ReferenceBelow(line) != null || MathBelow(line) != null;
        }
        bool IsFoldHostTailOffset(Point docPoint, int offset, out DocumentLine line) {
            line = null;
            if (!View.VisualLinesValid) return false;
            VisualLine visual = View.GetVisualLineFromVisualTop(docPoint.Y);
            if (visual == null || visual.IsDisposed) return false;
            DocumentLine first = visual.FirstDocumentLine;
            if (first == null || first.IsDeleted) return false;
            LineInfo info = Info(first);
            if ((info.Table || info.Header) && info.Cells != null && info.Cells.Count > 0) return false;
            if (MathBelow(first) != null) return false;
            if (!HasFoldedTail(first, info) || offset <= first.EndOffset) return false;
            line = first;
            return true;
        }
        int ClampFoldHostTailOffset(Point docPoint, int offset) {
            DocumentLine line;
            return IsFoldHostTailOffset(docPoint, offset, out line) ? line.EndOffset : offset;
        }
        bool PlaceFoldHostTailCaret(Point point, bool extend) {
            if (!View.VisualLinesValid) return false;
            Point docPoint = point + View.ScrollOffset;
            var pos = View.GetPosition(docPoint);
            if (!pos.HasValue) return false;
            DocumentLine line;
            if (!IsFoldHostTailOffset(docPoint, Document.GetOffset(pos.Value.Location), out line)) return false;
            var caret = Editor.TextArea.Caret;
            ICSharpCode.AvalonEdit.TextViewPosition before = caret.Position;
            caret.Offset = line.EndOffset;
            if (extend) Editor.TextArea.Selection = Editor.TextArea.Selection.StartSelectionOrSetEndpoint(before, caret.Position);
            else Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, line.EndOffset, line.EndOffset);
            Editor.TextArea.Focus();
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        void DetailsArrowNavigation(object sender, ExecutedRoutedEventArgs e) {
            if (e.Handled || disposed || Options.Busy || e.Parameter != null || Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
            bool down = e.Command == EditingCommands.MoveDownByLine || e.Command == EditingCommands.SelectDownByLine;
            bool up = e.Command == EditingCommands.MoveUpByLine || e.Command == EditingCommands.SelectUpByLine;
            bool right = e.Command == EditingCommands.MoveRightByCharacter || e.Command == EditingCommands.SelectRightByCharacter;
            bool left = e.Command == EditingCommands.MoveLeftByCharacter || e.Command == EditingCommands.SelectLeftByCharacter;
            bool lineEnd = e.Command == EditingCommands.MoveToLineEnd || e.Command == EditingCommands.SelectToLineEnd;
            bool wordRight = e.Command == EditingCommands.MoveRightByWord || e.Command == EditingCommands.SelectRightByWord;
            if (!down && !up && !right && !left && !lineEnd && !wordRight) return;
            var caret = Editor.TextArea.Caret;
            if (caret.Line < 1 || caret.Line > Document.LineCount) return;
            DocumentLine line = Document.GetLineByNumber(caret.Line);
            if (lineEnd || wordRight) {
                LineInfo info = Info(line);
                if ((info.Table || info.Header) && info.Cells != null && info.Cells.Count > 0) return;
                if (!HasFoldedTail(line, info)) return;
                VisualLine hostVisual = View.GetOrConstructVisualLine(line);
                if (hostVisual == null || hostVisual.IsDisposed || hostVisual.TextLines.Count == 0) return;
                int hostCol = caret.VisualColumn;
                bool extend = e.Command == EditingCommands.SelectToLineEnd || e.Command == EditingCommands.SelectRightByWord;
                if (lineEnd) {
                    var hostRow = hostVisual.GetTextLine(hostCol, caret.Position.IsAtEndOfLine);
                    if (hostRow != hostVisual.TextLines[hostVisual.TextLines.Count - 1]) return;
                    ICSharpCode.AvalonEdit.TextViewPosition before = caret.Position;
                    int target = line.EndOffset;
                    caret.Offset = target;
                    if (extend) Editor.TextArea.Selection = Editor.TextArea.Selection.StartSelectionOrSetEndpoint(before, caret.Position);
                    else Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, target, target);
                    SafeBringCaretToView(Editor.TextArea);
                    e.Handled = true;
                    return;
                }
                int nextWord = hostVisual.GetNextCaretPosition(hostCol, LogicalDirection.Forward, CaretPositioningMode.WordStart, false);
                if (nextWord >= 0 && hostVisual.FirstDocumentLine.Offset + hostVisual.GetRelativeOffset(nextWord) <= line.EndOffset) return;
                ICSharpCode.AvalonEdit.TextViewPosition prevPos = caret.Position;
                int endCol = hostVisual.GetVisualColumn(line.Length);
                bool atEnd = caret.Offset >= line.EndOffset || OnlyInvisibleBetween(hostVisual, hostCol, endCol);
                if (!atEnd) {
                    int target = line.EndOffset;
                    caret.Offset = target;
                    if (extend) Editor.TextArea.Selection = Editor.TextArea.Selection.StartSelectionOrSetEndpoint(prevPos, caret.Position);
                    else Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, target, target);
                    SafeBringCaretToView(Editor.TextArea);
                    e.Handled = true;
                    return;
                }
                DetailsSection wordFold = null;
                HeadingSection headingFold;
                if ((headingSections.TryGetValue(line, out headingFold) ||
                    detailsSections != null && detailsSections.TryGetValue(line, out wordFold)) && line.NextLine != null) {
                    DocumentLine body = ExpandArrowFold(line, headingFold, wordFold);
                    caret.Offset = body.Offset;
                    if (extend) Editor.TextArea.Selection = Editor.TextArea.Selection.StartSelectionOrSetEndpoint(prevPos, caret.Position);
                    else Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, body.Offset, body.Offset);
                    SafeBringCaretToView(Editor.TextArea);
                    e.Handled = true;
                }
                return;
            }
            DetailsSection fold = null;
            HeadingSection heading = null;
            if (down || right) {
                if (!headingSections.TryGetValue(line, out heading) &&
                    (detailsSections == null || !detailsSections.TryGetValue(line, out fold) || !fold.Section.IsCollapsed)) return;
            } else {
                heading = HeadingCovering(line.PreviousLine);
                fold = DetailsCovering(line.PreviousLine);
                if (fold == null && heading == null && (!left || line.PreviousLine == null || caret.Offset == line.Offset)) return;
            }
            VisualLine visual = View.GetOrConstructVisualLine(line);
            int column = caret.VisualColumn;
            var row = visual.GetTextLine(column, caret.Position.IsAtEndOfLine);
            if (down && row != visual.TextLines[visual.TextLines.Count - 1] || up && row != visual.TextLines[0]) return;
            if (right || down && heading != null) {
                if (right) {
                    if (e.Command == EditingCommands.MoveRightByCharacter && !Editor.TextArea.Selection.IsEmpty) return;
                    if (caret.Offset < line.EndOffset) {
                        int next = visual.GetNextCaretPosition(column, LogicalDirection.Forward, CaretPositioningMode.Normal, false);
                        if (next >= 0 && (visual.FirstDocumentLine.Offset + visual.GetRelativeOffset(next) < line.EndOffset || !OnlyInvisibleBetween(visual, column, next))) return;
                    }
                }
                ICSharpCode.AvalonEdit.TextViewPosition previous = caret.Position;
                caret.Offset = ExpandArrowFold(line, heading, fold).Offset;
                if (e.Command == EditingCommands.SelectRightByCharacter || e.Command == EditingCommands.SelectDownByLine)
                    Editor.TextArea.Selection = Editor.TextArea.Selection.StartSelectionOrSetEndpoint(previous, caret.Position);
                else Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, caret.Offset, caret.Offset);
                SafeBringCaretToView(Editor.TextArea);
                e.Handled = true;
                return;
            }
            if (left) {
                if (caret.Offset != line.Offset && !OnlyInvisibleBetween(visual, 0, column)) return;
                if (e.Command == EditingCommands.MoveLeftByCharacter && !Editor.TextArea.Selection.IsEmpty) return;
                var previous = caret.Position;
                if (heading != null) ExpandHeading(heading); else if (fold != null) ExpandDetails(fold);
                caret.Offset = line.PreviousLine.EndOffset;
                if (e.Command == EditingCommands.SelectLeftByCharacter)
                    Editor.TextArea.Selection = Editor.TextArea.Selection.StartSelectionOrSetEndpoint(previous, caret.Position);
                SafeBringCaretToView(Editor.TextArea);
                e.Handled = true;
                return;
            }
            if (heading != null) ExpandHeading(heading); else ExpandDetails(fold);
        }
        DocumentLine ExpandArrowFold(DocumentLine line, HeadingSection heading, DetailsSection details) {
            if (heading == null) { ExpandDetails(details); return line.NextLine; }
            ExpandHeading(heading);
            if (Info(line).Setext && HideDelimiter(line)) PrepareDelimiter(line, true);
            return FirstExpandedBodyLine(line);
        }
        static bool OnlyInvisibleBetween(VisualLine visual, int fromColumn, int toColumn) {
            bool saw = false;
            foreach (VisualLineElement element in visual.Elements) {
                int end = element.VisualColumn + element.VisualLength;
                if (end <= fromColumn || element.VisualColumn >= toColumn) continue;
                if (element is StrutElement && element.DocumentLength == 0) continue;
                if (!(element is InvisibleElement)) return false;
                saw = true;
            }
            return saw;
        }
        bool DetailsHit(Point point, out DetailsFold.Block block) {
            return DetailsHit(point, (Keyboard.Modifiers & ModifierKeys.Control) != 0, (Keyboard.Modifiers & ModifierKeys.Shift) != 0, out block);
        }
        internal bool DetailsHit(Point point, bool ctrl, bool shift, out DetailsFold.Block block) {
            block = new DetailsFold.Block();
            if (!detailsSeen || disposed || Options.Busy || !View.VisualLinesValid || point.X < 0 || point.X >= View.ActualWidth ||
                point.Y < 0 || point.Y >= View.ActualHeight) return false;
            Point documentPoint = point + View.ScrollOffset;
            VisualLine line = View.GetVisualLineFromVisualTop(documentPoint.Y);
            if (line == null || line.IsDisposed) return false;
            foreach (VisualLineElement element in line.Elements) {
                var triangle = element as DetailsToggleElement;
                if (triangle == null) continue;
                if (!triangle.Hit(line, documentPoint)) {
                    bool readOnly = IsReadOnlySurface;
                    if (shift || (!readOnly && !ctrl)) return false;
                    int contentEnd = line.VisualLength;
                    for (int ei = line.Elements.Count - 1; ei >= 0; ei--) {
                        if (line.Elements[ei] is FillElement) contentEnd = line.Elements[ei].VisualColumn;
                        else break;
                    }
                    double topY = line.VisualTop;
                    int colStart = 0;
                    bool inText = false;
                    foreach (TextLine tl in line.TextLines) {
                        double nextY = topY + tl.Height;
                        if (documentPoint.Y >= topY && documentPoint.Y < nextY) {
                            int lineEnd = Math.Min(colStart + Math.Max(0, tl.Length - tl.NewlineLength), contentEnd);
                            int leftCol = triangle.VisualColumn >= colStart && triangle.VisualColumn < lineEnd ? triangle.VisualColumn : colStart;
                            if (lineEnd > leftCol) {
                                double rowLeft = line.GetTextLineVisualXPosition(tl, leftCol);
                                double rowRight = line.GetTextLineVisualXPosition(tl, lineEnd);
                                inText = documentPoint.X >= rowLeft && documentPoint.X <= rowRight;
                            }
                            break;
                        }
                        topY = nextY;
                        colStart += tl.Length;
                    }
                    if (!inText) return false;
                    int offset = LinkHitOffset(point);
                    if (offset >= 0 && LinkAt(offset) != null) return false;
                }
                block = triangle.Block;
                return true;
            }
            return false;
        }
        internal bool ToggleDetailsAt(Point point) {
            return ToggleDetailsAt(point, (Keyboard.Modifiers & ModifierKeys.Control) != 0, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        }
        internal bool ToggleDetailsAt(Point point, bool ctrl) {
            return ToggleDetailsAt(point, ctrl, false);
        }
        internal bool ToggleDetailsAt(Point point, bool ctrl, bool shift) {
            DetailsFold.Block block;
            if (!DetailsHit(point, ctrl, shift, out block)) return false;
            bool expanded = DetailsIsExpanded(block);
            if (expanded) {
                int caret, start, end;
                ReadActive(out caret, out start, out end);
                if (BlockActive(block.Summary.LineNumber + 1, block.Closer.LineNumber, caret, start, end))
                    Editor.Select(block.Summary.EndOffset, 0);
            }
            RememberDetails(block, !expanded);
            ReleaseDetailsBelow(block.Summary);
            RedrawDetails(block);
            if (!expanded) QueueHeadingRestore();
            return true;
        }
        void DetailsBeforeEdit(DocumentLine first, DocumentLine last, bool lineBreak, bool whole) {
            if (whole) { ResetDetailsLayout(); return; }
            if (!detailsSeen) return;
            int from = first.LineNumber, to = last.LineNumber, after = lineBreak ? 1 : 0;
            if (detailsIndex != null) {
                var affected = new List<FoldInterval>();
                DetailsSection.Overlap(detailsIndex, from - after, to + 1, false, affected);
                foreach (DetailsSection fold in affected) {
                    ReleaseDetailsBelow(fold.Block.Summary);
                    QueueDetailsRedraw(fold.Block.Summary);
                }
            }
            foreach (VisualLine visual in visible) {
                if (visual.IsDisposed) continue;
                DocumentLine host = visual.FirstDocumentLine;
                if (host.IsDeleted || host.LineNumber < from - HtmlLineLimit - after || host.LineNumber > to + HtmlLineLimit) continue;
                LineInfo info;
                if (lines.TryGetValue(host, out info) && info.SummaryStart >= 0) QueueDetailsRedraw(host);
            }
        }
        void QueueDetailsRedraw(DocumentLine host) {
            if (detailsRedraw == null) detailsRedraw = new HashSet<DocumentLine>();
            detailsRedraw.Add(host);
        }
        void CheckDetailsRange(int first, bool local) {
            int limit = Math.Min(Document.LineCount, first + HtmlLineLimit);
            var affected = new List<FoldInterval>();
            DetailsSection.Overlap(detailsIndex, first, limit, false, affected);
            if (local && affected.Count > 0) blocks.TryEnsure(limit, HtmlLineLimit + 1);
            foreach (DetailsSection fold in affected) {
                DocumentLine host = fold.Block.Summary;
                bool resolved = !host.IsDeleted && !fold.Block.Opener.IsDeleted && !fold.Block.Closer.IsDeleted &&
                    blocks.HasResolvedBefore(fold.CloserAnchor.Line + 1);
                if (resolved && fold.Section.IsCollapsed) {
                    BlockState hostState = fold.Block.Opener == host ? blocks.After(host.LineNumber) : blocks.Before(host.LineNumber);
                    if (!DetailsLiteralLine(host) && !DetailsLiteralLine(fold.Block.Opener) && !DetailsLiteralLine(fold.Block.Closer) &&
                        HtmlHas(hostState, HtmlDetails)) continue;
                }
                ReleaseDetailsBelow(host);
                lines.Remove(host);
                if (host.IsDeleted) continue;
                if (local && resolved) QueueDetailsRedraw(host);
                else View.Redraw(host.Offset, host.Length);
            }
            TextAnchor next = DetailsSection.NextOpener(detailsIndex, limit);
            if (next != null && (detailsCheckFrom == null || next.Offset < detailsCheckFrom.Offset)) detailsCheckFrom = next;
            if (detailsCheckQueued || detailsCheckFrom == null) return;
            detailsCheckQueued = true;
            View.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(ContinueDetailsCheck));
        }
        void ContinueDetailsCheck() {
            detailsCheckQueued = false;
            if (disposed || Editor.Document != Document || detailsCheckFrom == null || detailsIndex == null) return;
            int first = detailsCheckFrom.Line;
            detailsCheckFrom = null;
            CheckDetailsRange(first, false);
        }
        void DetailsAfterEdit(int first, bool structural) {
            if (structural && detailsIndex != null) CheckDetailsRange(first, true);
            if (detailsRedraw == null) return;
            var redraw = detailsRedraw;
            detailsRedraw = null;
            foreach (DocumentLine host in redraw) {
                if (host.IsDeleted) continue;
                lines.Remove(host);
                if (blocks.TryEnsure(host.LineNumber, HtmlLineLimit + 1)) PrepareDetails(host, Info(host));
                View.Redraw(host.Offset, host.Length);
            }
            detailsTopSeen = null; detailsTopSeenOffset = Double.NaN;
        }
    }
}
}
