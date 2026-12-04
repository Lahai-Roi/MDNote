using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;

using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
internal sealed class LiveTableSelectionLayer : FrameworkElement {
    readonly TextArea textArea;
    readonly TextView textView;
    TextDocument subscribedDocument;
    UIElement replaced;
    bool disposed;

    internal static LiveTableSelectionLayer Install(TextArea area) {
        if (area == null) throw new ArgumentNullException("area");
        return new LiveTableSelectionLayer(area);
    }

    LiveTableSelectionLayer(TextArea area) {
        textArea = area;
        textView = area.TextView;
        IsHitTestVisible = false;
        Focusable = false;
        // WPF rejects replacing a visual through the layer indexer while the old child is connected.
        textView.InsertLayer(this, KnownLayer.Selection, LayerInsertionPosition.Above);
        replaced = DetachStockLayer();
        textView.ScrollOffsetChanged += Invalidate;
        textView.VisualLinesChanged += Invalidate;
        textArea.SelectionChanged += Invalidate;
        subscribedDocument = textView.Document;
        if (subscribedDocument != null) subscribedDocument.Changed += DocumentChanged;
    }

    UIElement DetachStockLayer() {
        UIElementCollection layers = textView.Layers;
        for (int i = 0; i < layers.Count; i++) {
            UIElement layer = layers[i];
            if (layer == null || Object.ReferenceEquals(layer, this)) continue;
            if (layer.GetType().Name != "SelectionLayer") continue;
            layers.RemoveAt(i);
            return layer;
        }
        return null;
    }

    void Invalidate(object sender, EventArgs e) {
        if (disposed) return;
        InvalidateVisual();
    }

    void DocumentChanged(object sender, DocumentChangeEventArgs e) {
        if (!disposed) InvalidateVisual();
    }

    internal void Dispose() {
        if (disposed) return;
        disposed = true;
        textView.ScrollOffsetChanged -= Invalidate;
        textView.VisualLinesChanged -= Invalidate;
        textArea.SelectionChanged -= Invalidate;
        if (subscribedDocument != null) { subscribedDocument.Changed -= DocumentChanged; subscribedDocument = null; }
        UIElementCollection layers = textView.Layers;
        int index = layers.IndexOf(this);
        if (index < 0) return;
        UIElement previous = replaced;
        replaced = null;
        if (previous != null) {
            layers.RemoveAt(index);
            layers.Insert(index, previous);
        } else {
            layers.RemoveAt(index);
        }
    }

    protected override void OnRender(DrawingContext drawingContext) {
        base.OnRender(drawingContext);
        if (disposed) return;
        TextView view = textView;
        IList<IBackgroundRenderer> renderers = view.BackgroundRenderers;
        for (int i = 0; i < renderers.Count; i++) {
            IBackgroundRenderer renderer = renderers[i];
            if (renderer != null && renderer.Layer == KnownLayer.Selection) renderer.Draw(view, drawingContext);
        }
        Selection selection = textArea.Selection;
        if (selection == null || selection.IsEmpty || view.Document == null) return;
        Brush brush = textArea.SelectionBrush;
        if (brush == null) return;
        List<List<Rect>> groups = CollectSelectionRectGroups(view, selection);
        if (groups.Count == 0) return;
        Pen border = textArea.SelectionBorder;
        for (int i = 0; i < groups.Count; i++) {
            BackgroundGeometryBuilder builder = new BackgroundGeometryBuilder();
            builder.AlignToWholePixels = true;
            builder.BorderThickness = border != null ? border.Thickness : 0;
            builder.CornerRadius = textArea.SelectionCornerRadius;
            List<Rect> rects = groups[i];
            for (int r = 0; r < rects.Count; r++) builder.AddRectangle(view, rects[r]);
            Geometry geometry = builder.CreateGeometry();
            if (geometry != null) drawingContext.DrawGeometry(brush, border, geometry);
        }
    }

    internal static List<List<Rect>> CollectSelectionRectGroups(TextView view, Selection selection) {
        var groups = new List<List<Rect>>();
        if (view == null || selection == null || selection.IsEmpty) return groups;
        if (view.Document == null || !view.VisualLinesValid) return groups;
        ReadOnlyCollection<VisualLine> lines = view.VisualLines;
        bool virtualSpace = selection.EnableVirtualSpace;
        var plain = new List<Rect>();
        foreach (SelectionSegment segment in selection.Segments) {
            if (segment == null) continue;
            CollectSegment(view, lines, segment, virtualSpace, plain, groups);
        }
        return groups;
    }

    static void CollectSegment(TextView view, ReadOnlyCollection<VisualLine> lines, SelectionSegment segment, bool virtualSpace, List<Rect> plain, List<List<Rect>> groups) {
        int documentLength = view.Document.TextLength;
        int segmentStart = Math.Max(0, Math.Min(documentLength, segment.StartOffset));
        int segmentEnd = Math.Max(0, Math.Min(documentLength, segment.EndOffset));
        if (segmentEnd < segmentStart) return;
        var touched = new List<VisualLine>();
        for (int i = 0; i < lines.Count; i++) {
            VisualLine line = lines[i];
            int lineStart = line.FirstDocumentLine.Offset;
            int lineEnd = line.LastDocumentLine.Offset + line.LastDocumentLine.Length;
            if (lineStart > segmentEnd) break;
            if (lineEnd < segmentStart) continue;
            touched.Add(line);
        }
        if (touched.Count == 0) return;
        foreach (Rect rect in BackgroundGeometryBuilder.GetRectsForSegment(view, segment, virtualSpace)) {
            double center = rect.Top + rect.Height / 2;
            VisualLine owner = null;
            for (int i = 0; i < touched.Count; i++) {
                double top = touched[i].VisualTop - view.VerticalOffset;
                if (center >= top - .5 && center <= top + touched[i].Height + .5) { owner = touched[i]; break; }
            }
            if (owner == null || RenderedRow(owner) == null) {
                if (plain.Count == 0) groups.Add(plain);
                plain.Add(rect);
            }
        }
        for (int i = 0; i < touched.Count; i++) {
            MarkdownLivePreview.TableRowElement row = RenderedRow(touched[i]);
            if (row == null) continue;
            AddRowGroups(view, touched[i], row, segmentStart, segmentEnd, groups);
        }
    }

    static MarkdownLivePreview.TableRowElement RenderedRow(VisualLine line) {
        ReadOnlyCollection<VisualLineElement> elements = line.Elements;
        for (int i = 0; i < elements.Count; i++) {
            MarkdownLivePreview.TableRowElement row = elements[i] as MarkdownLivePreview.TableRowElement;
            if (row != null) return row;
        }
        return null;
    }

    static void AddRowGroups(TextView view, VisualLine line, MarkdownLivePreview.TableRowElement row, int segmentStart, int segmentEnd, List<List<Rect>> groups) {
        MarkdownLivePreview.LineInfo info = row.Info;
        MarkdownLivePreview.RowLayout layout = row.Row;
        if (info == null || layout == null || info.Cells == null || info.Cells.Count == 0) return;
        int lineOffset = line.FirstDocumentLine.Offset;
        int elementStart = lineOffset + row.RelativeTextOffset;
        int elementEnd = elementStart + row.DocumentLength;
        int start = Math.Max(segmentStart, elementStart);
        int end = Math.Min(segmentEnd, elementEnd);
        if (end < start) return;
        Vector scroll = view.ScrollOffset;
        int cells = Math.Min(info.Cells.Count, layout.Texts.Length);
        for (int c = 0; c < cells; c++) {
            MarkdownLivePreview.Cell cell = info.Cells[c];
            if (cell.End <= cell.Start) continue;
            int from = Math.Max(start, lineOffset + cell.Start);
            int to = Math.Min(end, lineOffset + cell.End);
            if (to < from) continue;
            List<Rect> rects = CellRects(view, line, row, layout, c, cell.Start, from - lineOffset, to - lineOffset, scroll);
            if (rects.Count > 0) groups.Add(rects);
        }
    }

    static List<Rect> CellRects(TextView view, VisualLine line, MarkdownLivePreview.TableRowElement row, MarkdownLivePreview.RowLayout layout, int cell, int cellStart, int from, int to, Vector scroll) {
        var rects = new List<Rect>();
        List<MarkdownLivePreview.CellSlice> slices = layout.Slices[cell];
        MarkdownLivePreview.CellText text = layout.Texts[cell];
        if (slices == null || slices.Count == 0 || text == null) return rects;
        int textFrom = row.TextIndexOf(cell, from);
        if (textFrom < 0) textFrom = from <= cellStart ? 0 : text.Text.Length;
        int textTo = row.TextIndexOf(cell, to);
        if (textTo < 0) textTo = to <= cellStart ? 0 : text.Text.Length;
        int first = SliceForStart(slices, textFrom);
        int last = SliceForEnd(slices, textTo);
        if (last < first) last = first;
        for (int slice = first; slice <= last; slice++) {
            int sliceStart = slices[slice].Start;
            int sliceLength = slices[slice].Length;
            int withinStart = slice == first ? textFrom - sliceStart : 0;
            int withinEnd = slice == last ? textTo - sliceStart : sliceLength;
            if (withinStart < 0) withinStart = 0;
            if (withinStart > sliceLength) withinStart = sliceLength;
            if (withinEnd < 0) withinEnd = 0;
            if (withinEnd > sliceLength) withinEnd = sliceLength;
            if (withinEnd <= withinStart) continue;
            int column = row.SliceStartColumn(cell, slice);
            if (column < 0) continue;
            TextLine textLine = line.GetTextLine(column);
            double origin = line.GetTextLineVisualXPosition(textLine, line.GetTextLineVisualStartColumn(textLine)) - scroll.X;
            double left = origin + layout.Boundaries[cell];
            double right = origin + layout.Boundaries[cell + 1];
            double lineTop = line.GetTextLineVisualYPosition(textLine, VisualYPosition.LineTop) - scroll.Y;
            double lineBottom = line.GetTextLineVisualYPosition(textLine, VisualYPosition.LineBottom) - scroll.Y;
            foreach (Rect piece in BackgroundGeometryBuilder.GetRectsFromVisualSegment(view, line, column + withinStart, column + withinEnd)) {
                if (piece.Top < lineTop - .5 || piece.Bottom > lineBottom + .5) continue;
                double x0 = piece.Left < left ? left : piece.Left;
                double x1 = piece.Right > right ? right : piece.Right;
                if (x1 <= x0 + .01 || piece.Height <= 0) continue;
                rects.Add(new Rect(x0, piece.Top, x1 - x0, piece.Height));
            }
        }
        return rects;
    }

    static int SliceForStart(List<MarkdownLivePreview.CellSlice> slices, int textIndex) {
        for (int r = 0; r < slices.Count; r++) {
            int start = slices[r].Start;
            int inside = start + slices[r].Length;
            if (textIndex < inside) return r;
            if (textIndex == inside) {
                if (r + 1 < slices.Count && slices[r + 1].Start == inside) return r + 1;
                return r;
            }
        }
        return slices.Count - 1;
    }

    static int SliceForEnd(List<MarkdownLivePreview.CellSlice> slices, int textIndex) {
        for (int r = 0; r < slices.Count; r++) {
            if (textIndex <= slices[r].Start + slices[r].Length) return r;
            if (r + 1 < slices.Count && textIndex < slices[r + 1].Start) return r;
        }
        return slices.Count - 1;
    }
}
}
