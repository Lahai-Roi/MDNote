using System;
using System.Collections.Generic;
using System.ComponentModel;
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
        Vector tableCaretScroll;
        Brush tableCaretStockBrush;
        bool tableCaretStockHidden;
        DependencyPropertyDescriptor tableCaretForeground;
        DependencyPropertyDescriptor tableCaretViewForeground;
        DispatcherOperation tableCaretReassertWork;
        bool tableCaretLayoutOnce;
        static readonly Brush TableCaretHiddenBrush = Brushes.Transparent;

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
            tableCaretWork = Editor.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate {
                tableCaretWork = null;
                UpdateTableCaret();
            }));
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
            info.ImeText = null; info.ImeKey = null; info.ImeAttrs = null; info.ImeCell = -1; info.ImeLead = 0; info.LeadCell = -1;
            if (info.Delimiter || info.Cells == null || info.Cells.Count == 0) return;
            if (disposed || Editor.Document != Document) return;
            int caret = Editor.CaretOffset;
            if (caret < line.Offset || caret > line.EndOffset) return;
            string text = Editor.ImeCompositionText;
            int at;
            int cell = ImeCellOf(info, caret - line.Offset, out at);
            if (cell < 0) return;
            if (String.IsNullOrEmpty(text)) {
                if (raw) return;
                int spaces = Editor.SelectionLength == 0 ? ImeLeadOf(info.Text, at, caret - line.Offset) : 0;
                if (spaces > 0) { info.LeadCell = cell; info.ImeAt = at; info.ImeLead = spaces; }
                return;
            }
            info.ImeText = text; info.ImeAttrs = Editor.ImeCompositionAttrs; info.ImeCell = cell; info.ImeAt = at;
            info.ImeLead = ImeLeadOf(info.Text, at, caret - line.Offset);
            info.ImeKey = ImeKeyOf(info);
            imeRowLine = line;
        }

        static int ImeCellOf(LineInfo info, int relative, out int at) {
            List<Cell> cells = info.Cells;
            at = relative;
            if (cells == null || cells.Count == 0) return -1;
            if (relative < cells[0].Start) { at = cells[0].Start; return 0; }
            for (int c = 0; c < cells.Count; c++) {
                if (relative < cells[c].Start) break;
                if (relative > cells[c].End) continue;
                return c;
            }
            for (int c = 0; c + 1 < cells.Count; c++) {
                if (relative >= cells[c + 1].Start) continue;
                string text = info.Text;
                int pipe = cells[c].End;
                while (pipe < cells[c + 1].Start && pipe < text.Length && text[pipe] != '|') pipe++;
                if (relative <= pipe) { at = cells[c].End; return c; }
                at = cells[c + 1].Start; return c + 1;
            }
            at = cells[cells.Count - 1].End;
            return cells.Count - 1;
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
            info = Info(line);
            if (info.Row == null) return Rect.Empty;
            TableRowElement element = null;
            foreach (VisualLineElement candidate in visual.Elements) { element = candidate as TableRowElement; if (element != null) break; }
            if (element == null || !TableRowElement.RowAligned(visual, info.Row)) return Rect.Empty;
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
            double x, rowTop, rowBottom;
            if (!CellGeometry(line, cell, textIndex, atWrapEnd, out x, out rowTop, out rowBottom)) return Rect.Empty;
            Rect box = TableCellBox(visual, cell);
            if (box.IsEmpty || box.Width <= 0) return Rect.Empty;
            double top = rowTop, bottom = rowBottom;
            int slice = TableCaretSlice(info.Row, cell, textIndex, atWrapEnd);
            if (slice >= 0) {
                int column = element.SliceStartColumn(cell, slice);
                if (column >= 0) {
                    TextLine own = visual.GetTextLine(column);
                    top = visual.GetTextLineVisualYPosition(own, VisualYPosition.TextTop) - View.VerticalOffset;
                    bottom = visual.GetTextLineVisualYPosition(own, VisualYPosition.TextBottom) - View.VerticalOffset;
                }
            }
            double height = bottom - top;
            if (height < 1) { top = rowTop; bottom = rowBottom; height = bottom - top; }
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
            cell = -1; textIndex = -1;
            List<Cell> cells = info.Cells;
            if (cells == null || cells.Count == 0) return false;
            int count = info.Row != null && info.Row.Texts != null ? Math.Min(cells.Count, info.Row.Texts.Length) : 0;
            if (count == 0) return false;
            if (relative < cells[0].Start) { cell = 0; textIndex = 0; return true; }
            for (int c = 0; c < count; c++) {
                if (relative < cells[c].Start) break;
                if (relative > cells[c].End) continue;
                int at = element.TextIndexOf(c, relative);
                if (at < 0) at = relative <= cells[c].Start ? 0 : TableCaretTextLength(info, c);
                cell = c; textIndex = Math.Max(0, at); return true;
            }
            for (int c = 0; c + 1 < count; c++) {
                if (relative >= cells[c + 1].Start) continue;
                string text = info.Text;
                int pipe = cells[c].End;
                while (pipe < cells[c + 1].Start && pipe < text.Length && text[pipe] != '|') pipe++;
                if (relative <= pipe) { cell = c; textIndex = TableCaretTextLength(info, c); }
                else { cell = c + 1; textIndex = 0; }
                return true;
            }
            cell = count - 1;
            textIndex = TableCaretTextLength(info, cell);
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
                drawing = !rect.IsEmpty;
                blink = true;
                if (!drawing) blinkTimer.Stop();
                else StartBlink();
                InvalidateVisual();
            }
            internal void ShiftCaret() {
                if (!drawing) drawing = !session.DrawnTableCaret.IsEmpty;
                InvalidateVisual();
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
