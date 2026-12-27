using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Utils;

namespace MDNote {
internal static partial class MarkdownLivePreview {
    internal sealed partial class Session {
        internal Rect DrawnTableCaret { get { return tableCaretRect; } }
        Rect tableCaretRect = Rect.Empty;
        TableCaretLayer tableCaretLayer;
        bool tableCaretUpdating;
        DispatcherOperation tableCaretWork;
        Action refreshTableCaret;
        Vector tableCaretScroll;
        Brush tableCaretStockBrush;
        bool tableCaretStockHidden;
        DependencyPropertyDescriptor tableCaretForeground;
        DependencyPropertyDescriptor tableCaretViewForeground;
        DispatcherOperation tableCaretReassertWork;
        bool tableCaretLayoutOnce;
        static readonly Brush TableCaretHiddenBrush = Brushes.Transparent;

        bool tableWidthPending, tableWidthDisarmQueued, tableScrollHeld;
        int tableWidthToken;
        double tableScrollFloor;
        LineInfo gridInput;
        ConditionalWeakTable<LineInfo, RowLayout> formattedRows;
        WeakReference lastRawTableRow;
        internal void HoldTableWidthScroll() {
            if (disposed || tableScrollHeld || tables.Count == 0 || !View.VisualLinesValid || !Editor.WordWrap ||
                Editor.VerticalScrollBarVisibility != ScrollBarVisibility.Auto || Editor.ViewportHeight <= 0 ||
                Editor.ExtentHeight <= Editor.ViewportHeight || Document.IsInUpdate) return;
            foreach (VisualLine line in visible) {
                if (line.IsDisposed) continue;
                var strut = StrutOf(line);
                if (strut == null || strut.Layout == null) continue;
                TableLayout table = strut.Layout.Table;
                if (table.Dirty || table.PendingRemeasure || table.NeedsFull || table.Start.IsDeleted ||
                    table.SampleEnd == null || table.SampleEnd.IsDeleted || table.Rows < 3) continue;
                int body = Math.Min(table.Rows - 2, table.SampleEnd.LineNumber - table.Start.LineNumber - 1);
                double floor = body * (2 * TableRowPad);
                if (floor <= Editor.ActualHeight) continue;
                tableScrollFloor = floor;
                tableScrollHeld = true;
                Document.Changing += TableWidthContentChanging;
                Editor.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
                return;
            }
        }
        void TableWidthContentChanging(object sender, DocumentChangeEventArgs e) { ReleaseTableWidthScroll(); }
        internal void ReleaseTableWidthScroll() {
            if (!tableScrollHeld) return;
            tableScrollHeld = false;
            Document.Changing -= TableWidthContentChanging;
            if (Editor.VerticalScrollBarVisibility == ScrollBarVisibility.Visible)
                Editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        internal void PrepareTableWidthChange() {
            if (disposed || tableWidthPending || tables.Count == 0 || !Editor.WordWrap) return;
            tableWidthPending = true;
            int token = ++tableWidthToken;
            View.SizeChanged -= ViewSizeChanged;
            View.SizeChanged += TableViewportChanged;
            if (!tableWidthDisarmQueued) {
                tableWidthDisarmQueued = true;
                View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { DisarmTableWidthChange(token); }));
            }
        }
        void DisarmTableWidthChange(int token) {
            tableWidthDisarmQueued = false;
            if (disposed || !tableWidthPending) return;
            if (token != tableWidthToken) {
                int current = tableWidthToken;
                tableWidthDisarmQueued = true;
                View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { DisarmTableWidthChange(current); }));
                return;
            }
            tableWidthPending = false;
            View.SizeChanged -= TableViewportChanged;
            View.SizeChanged += ViewSizeChanged;
        }
        void TableViewportChanged(object sender, SizeChangedEventArgs e) {
            if (disposed || !e.WidthChanged) return;
            View.SizeChanged -= TableViewportChanged;
            View.SizeChanged += ViewSizeChanged;
            tableWidthPending = false;
            if (!View.VisualLinesValid || Document.IsInUpdate || tables.Count == 0 || Editor.ImeBusy) {
                ViewSizeChanged(sender, e);
                return;
            }
            lastRowParagraphWidth = 0;
            if (widthRedraw != null) { widthRedraw.Abort(); widthRedraw = null; }
            EnsureFormatter();
            foreach (VisualLine line in visible) {
                if (line.IsDisposed) continue;
                if (!ReuseTableVisual(line)) View.Redraw(line);
            }
        }
        bool ReuseTableVisual(VisualLine line) {
            TableRowElement element = LiveTableSelectionLayer.RenderedRow(line);
            if (element == null || line.FirstDocumentLine.IsDeleted) return false;
            RowLayout drawn = element.Row;
            LineInfo info;
            if (!TableRowElement.RowAligned(line, drawn) || !lines.TryGetValue(line.FirstDocumentLine, out info) ||
                info != element.Info || info.Row != drawn || RawWithInfo(line.FirstDocumentLine, info)) return false;
            if (drawn.ParagraphWidth > 0 && Math.Max(1, Math.Max(40, drawn.ParagraphWidth) - drawn.Indent) < RowBaseWidth(drawn.Indent) - .5) return false;
            return ResizeTableGrid(info, drawn);
        }
        bool SameRowContent(LineInfo info, RowLayout drawn) {
            return !drawn.Raw && !drawn.Table.HasImages && drawn.Version == drawn.Table.Version &&
                info.TableStart == drawn.Table.Start && info.ImeCell < 0 && info.LeadCell < 0 &&
                Object.ReferenceEquals(drawn.Source, info.Text) && drawn.MathKey == info.MathTouchKey &&
                drawn.ImeKey == info.ImeKey && drawn.LeadCell == info.LeadCell && drawn.ImeLead == info.ImeLead &&
                drawn.FormattingMode == FormatterMode && drawn.Table == FindTable(info.TableStart);
        }
        RowLayout NewTableGrid(LineInfo info, TableLayout table) {
            if (gridInput == null) gridInput = new LineInfo { Table = true, Cells = new List<Cell>() };
            gridInput.Text = info.Text;
            gridInput.TableIndent = info.TableIndent;
            gridInput.MathTouchKey = info.MathTouchKey;
            gridInput.ImeKey = info.ImeKey;
            gridInput.ImeLead = info.ImeLead;
            RowLayout next = new RowLayout(gridInput, table, this, false);
            gridInput.Text = gridInput.MathTouchKey = gridInput.ImeKey = null;
            return next;
        }
        bool ResizeTableGrid(LineInfo info, RowLayout drawn) {
            if (!SameRowContent(info, drawn)) return false;
            RowLayout next = NewTableGrid(info, drawn.Table);
            if (next.Widths.Length != drawn.Widths.Length || next.Indent != drawn.Indent) return false;
            bool sameGrid = true;
            for (int i = 0; i < next.Widths.Length; i++) {
                CellText text = drawn.Texts[i];
                List<CellSlice> slices = drawn.Slices[i];
                if (text != null && (text.HasImage || text.HasMath || text.ImeLength > 0 ||
                    text.Default != CellDefaults[info.Header ? 1 : 0])) return false;
                if (next.Widths[i] != drawn.Widths[i]) {
                    if (text != null && (text.Pads != null || text.Breaks != null || slices.Count != 1 ||
                        slices[0].Length != text.Text.Length || slices[0].Width > next.Widths[i] - next.Padding * 2 - 1)) return false;
                    sameGrid = false;
                }
                if (next.Align[i] != drawn.Align[i]) sameGrid = false;
                next.Texts[i] = text;
                next.Slices[i] = slices;
            }
            if (sameGrid) {
                drawn.ViewWidth = next.ViewWidth;
                drawn.BaseWidth = next.BaseWidth;
                return true;
            }
            next.PhysicalRows = drawn.PhysicalRows;
            next.RefreshHasShades();
            info.Row = next;
            return false;
        }
        static bool SameTableDecorations(LineInfo a, LineInfo b) {
            if (a.Styles.Count != b.Styles.Count || a.Replacements.Count != b.Replacements.Count) return false;
            for (int i = 0; i < a.Styles.Count; i++) {
                StyledPart x = a.Styles[i], y = b.Styles[i];
                if (x.Start != y.Start || x.Length != y.Length || x.Style != y.Style ||
                    x.Color != y.Color || x.Size != y.Size || x.SizeEm != y.SizeEm) return false;
            }
            for (int i = 0; i < a.Replacements.Count; i++) {
                Replacement x = a.Replacements[i], y = b.Replacements[i];
                if (x.Kind != ReplacementKind.Hidden || y.Kind != x.Kind || x.PadEm != 0 || y.PadEm != 0 ||
                    x.Start != y.Start || x.Length != y.Length) return false;
            }
            return true;
        }
        bool ReuseAdjacentTableCells(LineInfo info, DocumentLine neighbor) {
            LineInfo other;
            if (neighbor == null || !lines.TryGetValue(neighbor, out other) || other.Header || other.Row == null ||
                other.TableStart != info.TableStart || other.TableIndent != info.TableIndent || other.ImeCell >= 0 ||
                other.LeadCell >= 0 || other.MathTouchKey != null || !SameRowContent(other, other.Row)) return false;
            RowLayout prior = other.Row;
            TableLayout table = prior.Table;
            if (table.PendingRemeasure || table.Dirty || table.NeedsFull || info.Cells.Count != prior.Texts.Length ||
                prior.BaseWidth != RowBaseWidth(prior.Indent) || prior.ViewWidth != View.ActualWidth ||
                !SameTableDecorations(info, other)) return false;
            bool shared = false;
            for (int c = 0; c < prior.Texts.Length; c++) {
                Cell cell = info.Cells[c];
                CellText text = prior.Texts[c];
                if (text == null || text.Default != CellDefaults[0] || text.ImeLength != 0 || text.HasImage || text.HasMath) return false;
                if (text.Plain) {
                    if (!PlainCell(info, cell)) return false;
                } else {
                    if (cell.Start != text.SourceStart || cell.End - cell.Start != text.SourceLength ||
                        String.CompareOrdinal(info.Text, cell.Start, text.Source, cell.Start, text.SourceLength) != 0) return false;
                    shared = true;
                }
            }
            if (!shared) return false;
            EnsureFormatter();
            if (table.Version != prior.Version) return false;
            RowLayout next = NewTableGrid(info, table);
            if (next.Widths != prior.Widths) return false;
            for (int c = 0; c < next.Texts.Length; c++) {
                Cell cell = info.Cells[c];
                CellText text = prior.Texts[c];
                if (!text.Plain || cell.Start == text.SourceStart && cell.End - cell.Start == text.SourceLength &&
                    String.CompareOrdinal(info.Text, cell.Start, text.Source, cell.Start, text.SourceLength) == 0) {
                    next.Texts[c] = text;
                    next.Slices[c] = prior.Slices[c];
                } else {
                    double width = Math.Max(1, next.Widths[c] - next.Padding * 2 - 1);
                    next.Texts[c] = new CellText(info, cell, this, false, width);
                    next.Slices[c] = FormatCell(info, cell, next.Texts[c], table, width, true, null);
                }
                next.PhysicalRows = Math.Max(next.PhysicalRows, next.Slices[c].Count);
            }
            next.RefreshHasShades();
            info.Row = next;
            return true;
        }

        void AttachTableCaret() {
            if (tableCaretLayer != null) return;
            tableCaretLayer = new TableCaretLayer(this);
            View.InsertLayer(tableCaretLayer, KnownLayer.Caret, LayerInsertionPosition.Above);
            Editor.TextArea.Caret.PositionChanged += TableCaretCaretChanged;
            Editor.TextArea.Caret.Refreshed += TableCaretRefreshed;
            Editor.TextArea.SelectionChanged += TableCaretSelectionChanged;
            Editor.TextArea.IsKeyboardFocusWithinChanged += TableCaretFocusChanged;
            View.ScrollOffsetChanged += TableCaretScrollChanged;
            View.VisualLinesChanged += TableCaretViewChanged;
            tableCaretForeground = DependencyPropertyDescriptor.FromProperty(Control.ForegroundProperty, typeof(SourceEditor));
            if (tableCaretForeground != null) tableCaretForeground.AddValueChanged(Editor, TableCaretForegroundChanged);
            tableCaretViewForeground = DependencyPropertyDescriptor.FromProperty(TextBlock.ForegroundProperty, typeof(TextView));
            if (tableCaretViewForeground != null) tableCaretViewForeground.AddValueChanged(View, TableCaretForegroundChanged);
            // AvalonEdit's CaretBrush is a plain field; reassigning it raises no notification.
            Editor.LayoutUpdated += TableCaretLayoutUpdated;
            tableCaretScroll = View.ScrollOffset;
            QueueTableCaretUpdate();
        }

        void DetachTableCaret() {
            ReleaseTableWidthScroll();
            if (tableWidthPending) { View.SizeChanged -= TableViewportChanged; tableWidthPending = false; }
            Editor.TextArea.Caret.PositionChanged -= TableCaretCaretChanged;
            Editor.TextArea.Caret.Refreshed -= TableCaretRefreshed;
            Editor.TextArea.SelectionChanged -= TableCaretSelectionChanged;
            Editor.TextArea.IsKeyboardFocusWithinChanged -= TableCaretFocusChanged;
            View.ScrollOffsetChanged -= TableCaretScrollChanged;
            View.VisualLinesChanged -= TableCaretViewChanged;
            Editor.LayoutUpdated -= TableCaretLayoutUpdated;
            if (tableCaretLayoutOnce) { Editor.LayoutUpdated -= TableCaretLayoutUpdatedOnce; tableCaretLayoutOnce = false; }
            if (tableCaretForeground != null) { tableCaretForeground.RemoveValueChanged(Editor, TableCaretForegroundChanged); tableCaretForeground = null; }
            if (tableCaretViewForeground != null) { tableCaretViewForeground.RemoveValueChanged(View, TableCaretForegroundChanged); tableCaretViewForeground = null; }
            if (tableCaretReassertWork != null) { tableCaretReassertWork.Abort(); tableCaretReassertWork = null; }
            if (tableCaretWork != null) { tableCaretWork.Abort(); tableCaretWork = null; }
            if (tableCaretLayer != null) {
                UIElementCollection layers = View.Layers;
                int index = layers.IndexOf(tableCaretLayer);
                if (index >= 0) layers.RemoveAt(index);
                tableCaretLayer.Dispose();
                tableCaretLayer = null;
            }
            tableCaretRect = Rect.Empty;
            ShowStockTableCaret();
        }

        void TableCaretCaretChanged(object sender, EventArgs e) { QueueTableCaretUpdate(); }
        void TableCaretSelectionChanged(object sender, EventArgs e) { QueueTableCaretUpdate(); }
        void TableCaretViewChanged(object sender, EventArgs e) { QueueTableCaretUpdate(); }
        void TableCaretFocusChanged(object sender, DependencyPropertyChangedEventArgs e) {
            if (tableCaretLayer != null) tableCaretLayer.FocusChanged(TableCaretFocused);
        }
        void TableCaretScrollChanged(object sender, EventArgs e) { ShiftTableCaretForScroll(); QueueTableCaretUpdate(); }

        void ShiftTableCaretForScroll() {
            Vector now = View.ScrollOffset;
            double dx = now.X - tableCaretScroll.X, dy = now.Y - tableCaretScroll.Y;
            tableCaretScroll = now;
            if (tableCaretRect.IsEmpty || (dx == 0 && dy == 0)) return;
            tableCaretRect = new Rect(tableCaretRect.X - dx, tableCaretRect.Y - dy, tableCaretRect.Width, tableCaretRect.Height);
            if (tableCaretLayer != null) tableCaretLayer.ShiftCaret();
        }

        void TableCaretForegroundChanged(object sender, EventArgs e) { ScheduleTableCaretReassert(); }
        void TableCaretLayoutUpdated(object sender, EventArgs e) {
            if (tableScrollHeld && (!Editor.IsVisible || !Editor.WordWrap || Editor.ActualHeight >= tableScrollFloor ||
                Editor.ExtentHeight <= Editor.ViewportHeight))
                ReleaseTableWidthScroll();
            if (TableCaretStockNeedsHide()) ScheduleTableCaretReassert();
        }

        bool TableCaretStockNeedsHide() {
            if (disposed || tableCaretRect.IsEmpty || Editor.TextArea == null) return false;
            return !ReferenceEquals(Editor.TextArea.Caret.CaretBrush, TableCaretHiddenBrush);
        }

        void ScheduleTableCaretReassert() {
            if (disposed || tableCaretReassertWork != null || tableCaretRect.IsEmpty) return;
            tableCaretReassertWork = Editor.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate {
                tableCaretReassertWork = null;
                ReassertStockTableCaret();
            }));
        }

        void QueueTableCaretAfterLayout() {
            if (disposed || tableCaretLayoutOnce) return;
            tableCaretLayoutOnce = true;
            Editor.LayoutUpdated += TableCaretLayoutUpdatedOnce;
        }
        void TableCaretLayoutUpdatedOnce(object sender, EventArgs e) {
            if (tableCaretLayoutOnce) { Editor.LayoutUpdated -= TableCaretLayoutUpdatedOnce; tableCaretLayoutOnce = false; }
            QueueTableCaretUpdate();
        }

        void QueueTableCaretUpdate() {
            if (disposed || tableCaretWork != null) return;
            if (refreshTableCaret == null) refreshTableCaret = RefreshTableCaret;
            tableCaretWork = Editor.Dispatcher.BeginInvoke(DispatcherPriority.Render, refreshTableCaret);
        }
        void RefreshTableCaret() {
            tableCaretWork = null;
            UpdateTableCaret();
        }

        void UpdateTableCaret() {
            if (disposed || tableCaretUpdating || Document.IsInUpdate) return;
            tableCaretUpdating = true;
            Rect rect;
            bool pending;
            try { rect = ComputeTableCaretRect(out pending); }
            catch (Exception) {
                rect = Rect.Empty;
                pending = false;
            }
            finally { tableCaretUpdating = false; }
            tableCaretScroll = View.ScrollOffset;
            if (pending) {
                if (!tableCaretRect.IsEmpty) {
                    HideStockTableCaret();
                    if (tableCaretLayer != null) tableCaretLayer.SetCaret(tableCaretRect);
                }
                QueueTableCaretAfterLayout();
                return;
            }
            tableCaretRect = rect;
            MeasureTableCaretPaint();
            if (rect.IsEmpty) ShowStockTableCaret(); else HideStockTableCaret();
            if (tableCaretLayer != null) tableCaretLayer.SetCaret(rect);
        }

        double tableCaretPaintDx, tableCaretPaintHeight = -1;
        internal Rect TableCaretPainted() {
            Rect rect = tableCaretRect;
            if (rect.IsEmpty) return rect;
            double height = tableCaretPaintHeight > 0 ? tableCaretPaintHeight : rect.Height;
            return new Rect(rect.X + tableCaretPaintDx, rect.Bottom - height, rect.Width, height);
        }
        void MeasureTableCaretPaint() {
            tableCaretPaintDx = 0; tableCaretPaintHeight = -1;
            if (tableCaretRect.IsEmpty) return;
            double pending = Editor.PendingImeSize();
            if (pending < 6) return;
            double size; Typeface face;
            try { LiveCompositionGeometry.Position(Editor, out size, out face); } catch (Exception) { return; }
            if (size < 4 || face == null) return;
            tableCaretPaintHeight = pending * face.FontFamily.LineSpacing;
        }

        DocumentLine imeRowLine;

        internal void NoteRowIme(DocumentLine line, LineInfo info, bool raw) {
            ReadRowComposition(line, info, raw);
            RowLayout previous = info.Row;
            if (info.Delimiter || disposed || info.ImeCell >= 0 || info.LeadCell >= 0) return;
            if (raw && (previous == null || !previous.Raw)) {
                if (previous != null && SameRowContent(info, previous)) {
                    if (formattedRows == null) formattedRows = new ConditionalWeakTable<LineInfo, RowLayout>();
                    formattedRows.Remove(info);
                    formattedRows.Add(info, previous);
                }
                var seed = lastRawTableRow == null ? null : lastRawTableRow.Target as RowLayout;
                if (seed != null && seed.Table.Start == info.TableStart && seed.Version == seed.Table.Version &&
                    seed.Table == FindTable(info.TableStart) && !Object.ReferenceEquals(info.Text, seed.Source) &&
                    seed != previousRow && !Document.IsInUpdate && !Editor.ImeBusy) info.Row = seed;
                return;
            }
            if (previous == null) {
                if (!info.Header && info.Styles.Count != 0 && info.Cells != null && info.MathTouchKey == null &&
                    !Document.IsInUpdate && !Editor.ImeBusy && !ReuseAdjacentTableCells(info, line.PreviousLine))
                    ReuseAdjacentTableCells(info, line.NextLine);
                return;
            }
            if (previous.Raw && !raw) {
                if (previous.ImeKey == null && previous.LeadCell < 0) {
                    if (lastRawTableRow == null) lastRawTableRow = new WeakReference(previous);
                    else lastRawTableRow.Target = previous;
                }
                RowLayout saved;
                if (formattedRows == null || !formattedRows.TryGetValue(info, out saved)) return;
                formattedRows.Remove(info);
                if (SameRowContent(info, saved)) info.Row = saved;
            } else if (tableWidthPending && !raw && !Document.IsInUpdate && !Editor.ImeBusy &&
                (previous.BaseWidth != RowBaseWidth(previous.Indent) || previous.ViewWidth != View.ActualWidth)) {
                EnsureFormatter();
                ResizeTableGrid(info, previous);
            }
        }
        void ReadRowComposition(DocumentLine line, LineInfo info, bool raw) {
            info.ImeText = null; info.ImeKey = null; info.ImeAttrs = null; info.ImeCell = -1; info.ImeLead = 0; info.LeadCell = -1;
            if (info.Delimiter || info.Cells == null || info.Cells.Count == 0) return;
            if (disposed || Editor.Document != Document) return;
            if (line.LineNumber != Editor.TextArea.Caret.Line) return;
            string text = Editor.ImeCompositionText;
            if (String.IsNullOrEmpty(text) && (raw || Editor.SelectionLength != 0)) return;
            int relative = Editor.CaretOffset - line.Offset;
            if (relative < 0 || relative > line.Length) return;
            int at;
            int cell = ImeCellOf(info, relative, out at);
            if (cell < 0) return;
            if (String.IsNullOrEmpty(text)) {
                int spaces = ImeLeadOf(info.Text, at, relative);
                if (spaces > 0) { info.LeadCell = cell; info.ImeAt = at; info.ImeLead = spaces; }
                return;
            }
            info.ImeText = text; info.ImeAttrs = Editor.ImeCompositionAttrs; info.ImeCell = cell; info.ImeAt = at;
            info.ImeLead = ImeLeadOf(info.Text, at, relative);
            info.ImeKey = ImeKeyOf(info);
            imeRowLine = line;
        }

        static int ImeCellOf(LineInfo info, int relative, out int at) {
            return TableCellContaining(info, info.Cells == null ? 0 : info.Cells.Count, relative, out at);
        }
        static int TableCellContaining(LineInfo info, int count, int relative, out int at) {
            List<Cell> cells = info.Cells;
            at = relative;
            if (count == 0) return -1;
            if (relative < cells[0].Start) { at = cells[0].Start; return 0; }
            for (int c = 0; c < count; c++) {
                if (relative < cells[c].Start) {
                    int pipe = cells[c - 1].End;
                    while (pipe < cells[c].Start && pipe < info.Text.Length && info.Text[pipe] != '|') pipe++;
                    if (relative <= pipe) { at = cells[c - 1].End; return c - 1; }
                    at = cells[c].Start; return c;
                }
                if (relative > cells[c].End) continue;
                return c;
            }
            at = cells[count - 1].End;
            return count - 1;
        }

        internal static int ImeLeadOf(string text, int at, int relative) {
            if (text == null || relative <= at || at < 0 || relative > text.Length) return 0;
            for (int k = at; k < relative; k++) if (text[k] != ' ' && text[k] != '\t') return 0;
            return relative - at;
        }

        string ImeKeyOf(LineInfo info) {
            var key = new System.Text.StringBuilder();
            key.Append(info.ImeCell).Append('|').Append(info.ImeAt).Append('|').Append(info.ImeLead).Append('|').Append(info.ImeText).Append('|');
            if (info.ImeAttrs != null) foreach (byte b in info.ImeAttrs) key.Append((char)('0' + (b & 7)));
            key.Append('|');
            var ask = Editor.PendingImeStyle;
            ImePendingStyle style = null;
            if (ask != null) { try { style = ask(); } catch (Exception) { style = null; } }
            if (style != null) {
                key.Append(style.Bold ? 'B' : '-').Append(style.Italic ? 'I' : '-').Append(style.Strike ? 'S' : '-')
                    .Append(style.Highlight ? 'H' : '-').Append(style.Code ? 'C' : '-').Append(style.Underline ? 'U' : '-')
                    .Append(style.NoBold ? 'b' : '-').Append(style.NoItalic ? 'i' : '-').Append(style.NoStrike ? 's' : '-')
                    .Append(style.NoHighlight ? 'h' : '-').Append(style.NoCode ? 'c' : '-').Append(style.NoUnderline ? 'u' : '-')
                    .Append(style.NoColor ? 'f' : '-').Append(style.NoSize ? 'z' : '-').Append(style.Size);
                if (style.Color != null) key.Append(style.Color.ToString());
            }
            return key.ToString();
        }

        void ImeStringChangedInTable() {
            if (disposed || Editor.Document != Document) return;
            string text = Editor.ImeCompositionText;
            int offset = Math.Max(0, Math.Min(Editor.CaretOffset, Document.TextLength));
            DocumentLine line = Document.GetLineByOffset(offset);
            DocumentLine old = imeRowLine;
            if (old != null && !Object.ReferenceEquals(old, line)) {
                imeRowLine = null;
                if (!old.IsDeleted) View.Redraw(old);
            }
            if (String.IsNullOrEmpty(text)) { imeRowLine = null; return; }
            LineInfo info = Info(line);
            if (!info.Table || info.Delimiter || info.Cells == null || info.Cells.Count == 0 || info.TableStart == null) return;
            TableLayout table = FindTable(info.TableStart);
            if (table == null || table.Start.IsDeleted) return;
            if (GrowTypingColumn(info, table, line, info.Cells)) { table.Version++; RedrawTable(table); }
        }

        internal bool CompositionStartRect(out Rect rect) { return CompositionCharacterRect(0, out rect); }

        internal bool CompositionCharacterRect(int charPos, out Rect rect, bool synchronous = false) {
            rect = Rect.Empty;
            if (disposed || tableCaretUpdating || String.IsNullOrEmpty(Editor.ImeCompositionText)) return false;
            bool pending;
            tableCaretUpdating = true;
            try { rect = ComputeTableCaretRect(out pending, 1, charPos, synchronous); } catch (Exception) { rect = Rect.Empty; }
            finally { tableCaretUpdating = false; }
            return !rect.IsEmpty;
        }

        internal bool ImeCompositionSpan(out Rect span, out double target) {
            span = Rect.Empty; target = 0;
            Rect start;
            string text = Editor.ImeCompositionText;
            if (String.IsNullOrEmpty(text) || !CompositionStartRect(out start)) return false;
            bool pending;
            Rect end, hot = Rect.Empty;
            CompositionCharacterRect(text.Length, out end);
            try {
                if (end.IsEmpty) end = ComputeTableCaretRect(out pending, 0);
                hot = ComputeTableCaretRect(out pending, 2);
            } catch (Exception) { }
            if (!hot.IsEmpty && hot.Y != start.Y) start = hot;
            double width = !end.IsEmpty && end.Y == start.Y && end.X > start.X ? end.X - start.X : Math.Max(1, start.Width);
            double cellLeft, cellRight;
            if (!end.IsEmpty && end.Y != start.Y && CaretCellHorizontal(out cellLeft, out cellRight))
                width = Math.Max(1, cellRight - start.X);
            span = new Rect(start.X, start.Y, width, start.Height);
            if (!hot.IsEmpty && hot.Y == start.Y && hot.X >= start.X) target = hot.X - start.X;
            return true;
        }
        void TableCaretRefreshed(object sender, EventArgs e) { QueueTableCaretUpdate(); }

        Rect ComputeTableCaretRect(out bool pending) { return ComputeTableCaretRect(out pending, 0); }

        Rect ComputeTableCaretRect(out bool pending, int anchor, int charPos = 0, bool synchronous = false) {
            pending = false;
            if (!View.VisualLinesValid && !synchronous) { pending = true; return Rect.Empty; }
            TextArea area = Editor.TextArea;
            if (area == null || Document == null || area.Document != Document || Document.IsInUpdate) return Rect.Empty;
            int offset = area.Caret.Offset;
            if (offset < 0 || offset > Document.TextLength) return Rect.Empty;
            DocumentLine line = Document.GetLineByOffset(offset);
            if (line == null) return Rect.Empty;
            LineInfo info = Info(line);
            if (!info.Table || info.Delimiter || info.Cells == null || info.Cells.Count == 0) return Rect.Empty;
            if (!synchronous && info.Row == null) return Rect.Empty;
            VisualLine visual = View.GetOrConstructVisualLine(line);
            if (visual == null || visual.IsDisposed) return Rect.Empty;
            TableRowElement element = LiveTableSelectionLayer.RenderedRow(visual);
            if (element == null) return Rect.Empty;
            if (!Object.ReferenceEquals(element.Info, info)) info = Info(line);
            if (info.Row == null) return Rect.Empty;
            if (!TableRowElement.RowAligned(visual, info.Row)) return Rect.Empty;
            int relative = offset - line.Offset;
            int cell, textIndex;
            if (!TableCellForOffset(info, element, relative, out cell, out textIndex)) return Rect.Empty;
            bool atWrapEnd = element.IsSoftWrapEnd(relative) && TableCaretAtWrapEnd(area.Caret);
            if (anchor == 0) {
                CellText own = info.Row.Texts != null && cell < info.Row.Texts.Length ? info.Row.Texts[cell] : null;
                if (own != null && own.ImeLength > 0 && textIndex == own.ImeStart) textIndex = own.ImeStart + own.ImeLength;
            }
            if (anchor != 0) {
                CellText drawn = info.Row.Texts != null && cell < info.Row.Texts.Length ? info.Row.Texts[cell] : null;
                if (drawn == null || drawn.ImeLength <= 0) return Rect.Empty;
                textIndex = drawn.ImeStart;
                if (anchor == 1) textIndex += Math.Max(0, Math.Min(charPos, drawn.ImeLength));
                if (anchor == 2) {
                    byte[] attrs = Editor.ImeCompositionAttrs;
                    if (attrs != null) for (int i = 0; i < attrs.Length && i < drawn.ImeLength; i++) if (attrs[i] == 1 || attrs[i] == 3) { textIndex += i; break; }
                }
                atWrapEnd = false;
            }
            if (info.Row.Texts[cell] == null) return Rect.Empty;
            int slice = TableCaretSlice(info.Row, cell, textIndex, atWrapEnd);
            if (slice < 0) return Rect.Empty;
            int column = element.SliceStartColumn(cell, slice);
            if (column < 0) return Rect.Empty;
            CellSlice part = info.Row.Slices[cell][slice];
            int within = Math.Max(0, Math.Min(part.Length, textIndex - part.Start));
            TextLine ownLine = visual.GetTextLine(column);
            double x = visual.GetTextLineVisualXPosition(ownLine, column + within) - View.HorizontalOffset;
            Rect box = TableCellBox(visual, cell);
            if (box.IsEmpty || box.Width <= 0) return Rect.Empty;
            double top = visual.GetTextLineVisualYPosition(ownLine, VisualYPosition.TextTop) - View.VerticalOffset;
            double bottom = visual.GetTextLineVisualYPosition(ownLine, VisualYPosition.TextBottom) - View.VerticalOffset;
            if (bottom - top < 1) {
                top = visual.GetTextLineVisualYPosition(ownLine, VisualYPosition.LineTop) - View.VerticalOffset;
                bottom = visual.GetTextLineVisualYPosition(ownLine, VisualYPosition.LineBottom) - View.VerticalOffset;
            }
            double height = bottom - top;
            if (height < 1) height = 1;
            double width = SystemParameters.CaretWidth;
            if (width < 1) width = 1;
            double caretX = x < box.Left ? box.Left : x;
            double limit = box.Right - width;
            if (limit < box.Left) limit = box.Left;
            if (caretX > limit) caretX = limit;
            return new Rect(caretX, top, width, height);
        }

        // Reading AvalonEdit's Caret.Position can reassign the caret offset while a caret listener is running.
        static System.Reflection.PropertyInfo tableCaretRawPosition;
        static bool tableCaretRawPositionChecked;
        static bool TableCaretAtWrapEnd(Caret caret) {
            if (caret == null) return false;
            if (!tableCaretRawPositionChecked) {
                tableCaretRawPositionChecked = true;
                tableCaretRawPosition = typeof(Caret).GetProperty("NonValidatedPosition", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            }
            if (tableCaretRawPosition == null) return false;
            try {
                object value = tableCaretRawPosition.GetValue(caret, null);
                if (value == null) return false;
                return ((TextViewPosition)value).IsAtEndOfLine;
            } catch (Exception) { return false; }
        }

        bool TableCellForOffset(LineInfo info, TableRowElement element, int relative, out int cell, out int textIndex) {
            int count = info.Cells != null && info.Row != null && info.Row.Texts != null ? Math.Min(info.Cells.Count, info.Row.Texts.Length) : 0;
            int at;
            cell = TableCellContaining(info, count, relative, out at);
            if (cell < 0) { textIndex = -1; return false; }
            textIndex = at == relative ? element.TextIndexOf(cell, relative) : -1;
            if (textIndex < 0) textIndex = relative <= info.Cells[cell].Start ? 0 : TableCaretTextLength(info, cell);
            return true;
        }

        static int TableCaretTextLength(LineInfo info, int cell) {
            RowLayout row = info.Row;
            CellText text = row == null || row.Texts == null || cell < 0 || cell >= row.Texts.Length ? null : row.Texts[cell];
            return text == null ? 0 : text.Text.Length;
        }

        static int TableCaretSlice(RowLayout row, int cell, int textIndex, bool atWrapEnd) {
            if (row == null || row.Slices == null || cell < 0 || cell >= row.Slices.Length) return -1;
            List<CellSlice> slices = row.Slices[cell];
            if (slices == null || slices.Count == 0) return -1;
            for (int r = 0; r < slices.Count; r++) {
                int start = slices[r].Start, inside = start + slices[r].Length;
                if (textIndex >= start && textIndex < inside) return r;
                if (textIndex == inside) {
                    bool boundary = r + 1 < slices.Count && slices[r + 1].Start == inside;
                    if (!boundary) return r;
                    return atWrapEnd ? r : r + 1;
                }
            }
            return slices.Count - 1;
        }

        void HideStockTableCaret() {
            if (disposed || Editor.TextArea == null) return;
            Caret caret = Editor.TextArea.Caret;
            Brush current = caret.CaretBrush;
            if (ReferenceEquals(current, TableCaretHiddenBrush)) return;
            tableCaretStockBrush = current;
            tableCaretStockHidden = true;
            caret.CaretBrush = TableCaretHiddenBrush;
        }

        void ShowStockTableCaret() {
            if (!tableCaretStockHidden) return;
            if (Editor.TextArea != null) {
                Brush current = Editor.TextArea.Caret.CaretBrush;
                if (!ReferenceEquals(current, TableCaretHiddenBrush)) tableCaretStockBrush = current;
            }
            tableCaretStockHidden = false;
            Brush brush = tableCaretStockBrush;
            tableCaretStockBrush = null;
            Editor.TextArea.Caret.CaretBrush = brush;
        }

        void ReassertStockTableCaret() {
            if (disposed || tableCaretRect.IsEmpty || Editor.TextArea == null) return;
            HideStockTableCaret();
            if (tableCaretLayer != null) tableCaretLayer.InvalidateVisual();
        }

        internal bool TableCaretFocused { get { return !disposed && Editor.TextArea.IsKeyboardFocusWithin; } }

#if PROBES
        internal bool TableCaretBlinkRunning { get { return tableCaretLayer != null && tableCaretLayer.BlinkRunning; } }
        internal void UpdateTableCaretNowForProbe() { UpdateTableCaret(); }
#endif

        internal Brush TableCaretInk() {
            Brush brush = tableCaretStockBrush;
            if (brush == null) brush = View.GetValue(TextBlock.ForegroundProperty) as Brush;
            if (brush == null) brush = Editor.Foreground;
            if (brush == null) brush = Brushes.Black;
            return brush;
        }

        sealed class TableCaretLayer : FrameworkElement {
            readonly Session session;
            readonly DispatcherTimer blinkTimer = new DispatcherTimer();
            bool blink = true;
            bool drawing;
            internal TableCaretLayer(Session session) {
                this.session = session;
                IsHitTestVisible = false;
                Focusable = false;
                blinkTimer.Tick += BlinkTick;
            }
            void BlinkTick(object sender, EventArgs e) { blink = !blink; InvalidateVisual(); }
            internal bool BlinkRunning { get { return blinkTimer.IsEnabled; } }
            internal void SetCaret(Rect rect) {
                if (!drawing && rect.IsEmpty) return;
                drawing = !rect.IsEmpty;
                blink = true;
                if (!session.TableCaretFocused) { if (blinkTimer.IsEnabled) blinkTimer.Stop(); return; }
                if (!drawing) blinkTimer.Stop();
                else StartBlink();
                InvalidateVisual();
            }
            internal void ShiftCaret() {
                if (!drawing) drawing = !session.DrawnTableCaret.IsEmpty;
                if (session.TableCaretFocused) InvalidateVisual();
            }
            void StartBlink() {
                blinkTimer.Stop();
                if (!session.TableCaretFocused) return;
                int milliseconds = GetCaretBlinkTime();
                if (milliseconds <= 0) return;
                blinkTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
                blinkTimer.Start();
            }
            internal void FocusChanged(bool focused) {
                if (!drawing) { InvalidateVisual(); return; }
                if (focused) { blink = true; StartBlink(); }
                else blinkTimer.Stop();
                InvalidateVisual();
            }
            internal void Dispose() { blinkTimer.Stop(); blinkTimer.Tick -= BlinkTick; }
            protected override void OnRender(DrawingContext drawingContext) {
                base.OnRender(drawingContext);
                if (session.TableCaretStockNeedsHide()) session.ScheduleTableCaretReassert();
                if (!drawing || !blink) return;
                Rect rect = session.TableCaretPainted();
                if (rect.IsEmpty || !session.TableCaretFocused) return;
                Brush ink = session.TableCaretInk();
                if (ink == null) return;
                drawingContext.DrawRectangle(ink, null, PixelSnapHelpers.Round(rect, PixelSnapHelpers.GetPixelSize(this)));
            }
            [DllImport("user32.dll")] static extern int GetCaretBlinkTime();
        }
    }
}
}
