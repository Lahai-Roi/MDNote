using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
internal static class LongLineWindow {
    internal const int Threshold = 16384;
    internal const int WindowChars = 4096;
    internal const int MaxHorizontalWindowChars = WindowChars * 2;
    internal const int Margin = 512;
    // WPF text layout rejects cumulative row widths above int.MaxValue / 600 DIPs, including both folds and the visible text.
    internal const double MaxFoldWidth = 1000000;
    internal const double MaxFoldHeight = 1000000;

    internal static IDisposable Attach(SourceEditor editor) {
        if (editor == null) throw new ArgumentNullException("editor");
        return new Session(editor);
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SourceEditor, Session> liveSessions =
        new System.Runtime.CompilerServices.ConditionalWeakTable<SourceEditor, Session>();

    internal static Session Find(SourceEditor editor) {
        if (editor == null) return null;
        Session session;
        return liveSessions.TryGetValue(editor, out session) && !session.IsDisposed ? session : null;
    }

    internal static bool IsRealOffset(SourceEditor editor, int offset) {
        Session session = Find(editor);
        return session == null || session.InRealWindow(offset);
    }

    internal static void RealSpans(SourceEditor editor, int start, int end, List<int> spans) {
        spans.Clear();
        if (end <= start) return;
        Session session = Find(editor);
        if (session == null) { spans.Add(start); spans.Add(end); return; }
        session.AppendRealSpans(start, end, spans);
    }

    internal static bool Reveal(SourceEditor editor, int start, int length) {
        Session session = Find(editor);
        return session != null && session.RevealRange(start, length);
    }

    internal sealed class LineWindow {
        internal DocumentLine Line;
        internal int Start;
        internal int End;
        internal double CharsPerRow;
        internal double RowHeight;
        internal bool Measured;
        internal double Width;
        internal double FontSize;
        internal Typeface Typeface;
        internal bool Horizontal;
        internal double CharWidth;
        internal bool HorizontalMeasured;
    }

    internal sealed class FoldElement : VisualLineElement {
        internal readonly bool Prefix;
        internal readonly double EstimatedHeight;
        readonly double descent;

        internal FoldElement(int length, bool prefix, double height, double descent)
            : base(2, length) {
            Prefix = prefix;
            EstimatedHeight = height;
            this.descent = descent;
        }

        internal int ObjectColumn { get { return VisualColumn + (Prefix ? 0 : 1); } }

        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            if (startVisualColumn == ObjectColumn)
                return new FoldRun(TextRunProperties, EstimatedHeight, descent);
            return new TextEndOfLine(1);
        }
    }

    sealed class FoldRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly double height;
        readonly double baseline;

        internal FoldRun(TextRunProperties properties, double height, double descent) {
            this.properties = properties;
            this.height = height;
            baseline = Math.Max(0, height - descent);
        }

        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakDesired; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakDesired; } }
        public override bool HasFixedSize { get { return true; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(0, height, baseline);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return Rect.Empty; }
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) { }
    }

    internal sealed class HFoldElement : VisualLineElement {
        internal readonly bool Prefix;
        internal readonly double EstimatedWidth;
        readonly double height;
        readonly double descent;

        internal HFoldElement(int length, bool prefix, double width, double height, double descent)
            : base(1, length) {
            Prefix = prefix;
            EstimatedWidth = width;
            this.height = height;
            this.descent = descent;
        }

        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            return new HFoldRun(TextRunProperties, EstimatedWidth, height, descent);
        }
    }

    sealed class HFoldRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly double width;
        readonly double height;
        readonly double baseline;

        internal HFoldRun(TextRunProperties properties, double width, double height, double descent) {
            this.properties = properties;
            this.width = width;
            this.height = height;
            baseline = Math.Max(0, height - descent);
        }

        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakDesired; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakDesired; } }
        public override bool HasFixedSize { get { return true; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(width, height, baseline);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return new Rect(0, 0, width, height); }
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) { }
    }

    internal sealed class StrutElement : VisualLineElement {
        readonly double height;
        readonly bool lineEmpty;

        internal StrutElement(double height, bool lineEmpty) : base(1, 0) {
            this.height = height;
            this.lineEmpty = lineEmpty;
        }

        public override bool IsWhitespace(int visualColumn) { return true; }
        public override bool HandlesLineBorders { get { return true; } }

        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) {
            if (!lineEmpty) return -1;
            if (direction == LogicalDirection.Forward) return visualColumn < VisualColumn ? VisualColumn : -1;
            return visualColumn > VisualColumn ? VisualColumn : -1;
        }

        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            return new StrutRun(TextRunProperties, height);
        }
    }

    sealed class StrutRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly double height;
        readonly double baseline;

        internal StrutRun(TextRunProperties properties, double height) {
            this.properties = properties;
            this.height = height;
            baseline = Math.Max(0, height * 0.8);
        }

        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakPossible; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakPossible; } }
        public override bool HasFixedSize { get { return true; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(0, height, baseline);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return Rect.Empty; }
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) { }
    }

    sealed class StrutGenerator : VisualLineElementGenerator {
        readonly Session session;

        internal StrutGenerator(Session session) { this.session = session; }

        public override int GetFirstInterestedOffset(int startOffset) {
            if (!session.FlatHeight) return -1;
            int offset = CurrentContext.VisualLine.FirstDocumentLine.Offset;
            return startOffset <= offset ? offset : -1;
        }

        public override VisualLineElement ConstructElement(int offset) {
            if (!session.FlatHeight) return null;
            DocumentLine line = CurrentContext.VisualLine.FirstDocumentLine;
            return new StrutElement(session.RestoreLineHeight, line.Length == 0);
        }
    }

    sealed class WindowGenerator : VisualLineElementGenerator {
        readonly Session session;
        LineWindow current;

        internal WindowGenerator(Session session) { this.session = session; }

        public override void StartGeneration(ITextRunConstructionContext context) {
            base.StartGeneration(context);
            current = session.ForGeneration(context.VisualLine.FirstDocumentLine);
        }

        public override void FinishGeneration() {
            current = null;
            base.FinishGeneration();
        }

        public override int GetFirstInterestedOffset(int startOffset) {
            if (current == null) return -1;
            int offset = current.Line.Offset;
            if (current.Start > 0 && startOffset <= offset) return offset;
            int suffix = offset + current.End;
            return current.End < current.Line.Length && startOffset <= suffix ? suffix : -1;
        }

        public override VisualLineElement ConstructElement(int offset) {
            if (current == null) return null;
            bool prefix = offset == current.Line.Offset && current.Start > 0;
            int length = prefix ? current.Start : current.Line.Length - current.End;
            if (length <= 0) return null;
            if (current.Horizontal) {
                double width = length * current.CharWidth;
                if (double.IsNaN(width) || double.IsInfinity(width) || width > MaxFoldWidth) width = MaxFoldWidth;
                if (width < 1) width = 1;
                return new HFoldElement(length, prefix, width, session.HorizontalLineHeight, session.HorizontalDescent);
            }
            double rows = Math.Max(1, Math.Ceiling(length / current.CharsPerRow));
            double descent = Math.Max(0, session.View.DefaultLineHeight - session.View.DefaultBaseline);
            double minHeight = Session.IsFinite(current.RowHeight) && current.RowHeight > 1 ? current.RowHeight : 1;
            double height = rows * current.RowHeight;
            if (!Session.IsFinite(height) || height > MaxFoldHeight) height = MaxFoldHeight;
            if (height < minHeight) height = minHeight;
            return new FoldElement(length, prefix, height, descent);
        }
    }

    internal sealed class Session : IDisposable {
        readonly SourceEditor editor;
        readonly WindowGenerator generator;
        readonly StrutGenerator struts;
        readonly DependencyPropertyDescriptor lineHeightDescriptor;
        readonly Dictionary<DocumentLine, LineWindow> windows = new Dictionary<DocumentLine, LineWindow>();
        readonly Queue<DocumentLine> cacheOrder = new Queue<DocumentLine>();
        TextDocument document;
        DispatcherOperation pending;
        DispatcherOperation revealConfirm;
        LineWindow changingWindow;
        int changingStart;
        int changingEnd;
        bool changingAppendAtEnd;
#if PROBES
        internal int VerticalRebuilds;
        internal int HorizontalRebuilds;
#endif
        bool disposed;
        bool busy;
        bool deferredLayout;
        bool deferredCaretSync;
        bool lastWrap;
        const int MaxHorizontalPasses = 6;
        int horizontalPasses;
        double horizontalPassWidth;
        double horizontalPassFontSize;
        FontFamily horizontalPassFamily;
        double lastCaretY = double.NaN;
        bool revealImmediate;
        bool forceReveal;
        double restoreLineHeight;
        bool flatHeight;
        bool flatPending;
        bool previewOwnsHeight;
        bool settingLineHeight;
        bool sampleValid;
        double sampleWidth;
        double sampleFontSize;
        Typeface sampleTypeface;

        internal TextView View { get { return editor.TextArea.TextView; } }
        internal bool IsAttached { get { return !disposed && View.ElementGenerators.Contains(generator); } }
        internal bool IsDisposed { get { return disposed; } }
        internal SourceEditor Editor { get { return editor; } }
        internal bool FlatHeight { get { return flatHeight && !disposed; } }
        internal double RestoreLineHeight { get { return restoreLineHeight; } }
        internal double HorizontalLineHeight {
            get {
                double height = View.LineHeight;
                return double.IsNaN(height) || height <= 0 ? View.DefaultLineHeight : height;
            }
        }
        internal double HorizontalDescent { get { return Math.Max(0, View.DefaultLineHeight - View.DefaultBaseline); } }

        internal Session(SourceEditor editor) {
            this.editor = editor;
            lastWrap = editor.WordWrap;
            restoreLineHeight = View.LineHeight;
            generator = new WindowGenerator(this);
            struts = new StrutGenerator(this);
            View.ElementGenerators.Insert(0, generator);
            View.ElementGenerators.Insert(1, struts);
            lineHeightDescriptor = DependencyPropertyDescriptor.FromProperty(TextView.LineHeightProperty, typeof(TextView));
            if (lineHeightDescriptor != null) lineHeightDescriptor.AddValueChanged(View, LineHeightChanged);
            editor.DocumentChanged += DocumentReplaced;
            editor.TextArea.Caret.PositionChanged += CaretChanged;
            editor.TextArea.TextEntering += TextEntering;
            editor.PreviewMouseDown += MouseDown;
            editor.PreviewMouseMove += MouseMove;
            CommandManager.AddPreviewExecutedHandler(editor, PreviewExecuted);
            View.VisualLinesChanged += LayoutChanged;
            View.ScrollOffsetChanged += ScrollChanged;
            liveSessions.Add(editor, this);
            TrackDocument();
            QueueLayout();
        }

        internal void PreviewActivated() {
            flatHeight = false;
            flatPending = false;
            previewOwnsHeight = true;
            windows.Clear();
            cacheOrder.Clear();
        }

        internal void PreviewDeactivated() {
            if (disposed || !previewOwnsHeight) return;
            previewOwnsHeight = false;
            if (double.IsNaN(View.LineHeight) && !double.IsNaN(restoreLineHeight)) SetLineHeight(restoreLineHeight);
            windows.Clear();
            cacheOrder.Clear();
            View.Redraw();
            QueueLayout();
        }

        internal void BringToFront() {
            if (disposed) return;
            View.ElementGenerators.Remove(generator);
            View.ElementGenerators.Remove(struts);
            View.ElementGenerators.Insert(0, generator);
            View.ElementGenerators.Insert(1, struts);
        }

        void LineHeightChanged(object sender, EventArgs e) {
            if (disposed || settingLineHeight) return;
            double value = View.LineHeight;
            if (double.IsNaN(value)) return;
            restoreLineHeight = value;
            windows.Clear();
            cacheOrder.Clear();
            if (flatHeight) SetLineHeight(double.NaN);
        }

        void SetLineHeight(double value) {
            bool previous = settingLineHeight;
            settingLineHeight = true;
            try { View.LineHeight = value; } finally { settingLineHeight = previous; }
        }

        internal int WindowStart(int lineNumber) {
            if (document == null || lineNumber < 1 || lineNumber > document.LineCount) return -1;
            LineWindow state;
            return windows.TryGetValue(document.GetLineByNumber(lineNumber), out state) ? state.Start : -1;
        }

        internal int WindowEnd(int lineNumber) {
            if (document == null || lineNumber < 1 || lineNumber > document.LineCount) return -1;
            LineWindow state;
            return windows.TryGetValue(document.GetLineByNumber(lineNumber), out state) ? state.End : -1;
        }

        void TrackDocument() {
            if (document != null) {
                document.Changing -= DocumentChanging;
                document.Changed -= DocumentChanged;
                document.UpdateFinished -= DocumentUpdateFinished;
            }
            document = editor.Document;
            windows.Clear();
            cacheOrder.Clear();
            changingWindow = null;
            lastCaretY = double.NaN;
            horizontalPasses = 0;
            if (flatHeight && !previewOwnsHeight) {
                flatHeight = false;
                flatPending = false;
                SetLineHeight(restoreLineHeight);
            }
            if (document != null) {
                document.Changing += DocumentChanging;
                document.Changed += DocumentChanged;
                document.UpdateFinished += DocumentUpdateFinished;
            }
        }

        bool DocumentCurrent() {
            return !disposed && document != null && Object.ReferenceEquals(document, editor.Document);
        }

        bool ReadyForCaretLayout(bool deferCaret) {
            if (!DocumentCurrent()) return false;
            if (document.IsInUpdate) {
                if (deferCaret) deferredCaretSync = true;
                return false;
            }
            int line = editor.TextArea.Caret.Line;
            return line >= 1 && line <= document.LineCount;
        }

        bool CanRebuild(LineWindow state) {
            return DocumentCurrent() && !document.IsInUpdate && state != null && state.Line != null && !state.Line.IsDeleted;
        }

        void DocumentUpdateFinished(object sender, EventArgs e) {
            if (deferredLayout || deferredCaretSync) QueueLayout();
        }

        void DocumentReplaced(object sender, EventArgs e) { TrackDocument(); QueueLayout(); }

        void DocumentChanging(object sender, DocumentChangeEventArgs e) {
            changingWindow = null;
            DocumentLine line = document.GetLineByOffset(e.Offset);
            LineWindow state;
            if (windows.TryGetValue(line, out state)) {
                changingWindow = state;
                changingStart = e.GetNewOffset(line.Offset + state.Start, AnchorMovementType.BeforeInsertion);
                changingAppendAtEnd = state.End == line.Length && e.Offset == line.EndOffset
                    && e.RemovalLength == 0 && e.InsertionLength > 0;
                changingEnd = e.GetNewOffset(line.Offset + state.End, changingAppendAtEnd
                    ? AnchorMovementType.AfterInsertion : AnchorMovementType.BeforeInsertion);
            }
        }

        void DocumentChanged(object sender, DocumentChangeEventArgs e) {
            horizontalPasses = 0;
            if (changingWindow != null && !changingWindow.Line.IsDeleted) {
                int start = changingStart - changingWindow.Line.Offset;
                int end = changingEnd - changingWindow.Line.Offset;
                if (changingAppendAtEnd) {
                    int width = changingWindow.Horizontal ? Math.Max(WindowChars, changingWindow.End - changingWindow.Start) : WindowChars;
                    end = Math.Min(end, changingWindow.Line.Length);
                    start = Math.Max(start, end - width);
                }
                if (changingWindow.Horizontal) {
                    SetBounds(changingWindow, start, end);
                } else {
                    SetBounds(changingWindow, start);
                }
            }
            changingWindow = null;
        }

        internal LineWindow ForGeneration(DocumentLine line) {
            if (!DocumentCurrent() || line == null || line.IsDeleted || line.Length <= Threshold) return null;
            return CurrentWindow(line);
        }

        LineWindow CurrentWindow(DocumentLine line) {
            if (lastWrap != editor.WordWrap) {
                lastWrap = editor.WordWrap;
                windows.Clear();
                cacheOrder.Clear();
                horizontalPasses = 0;
            }
            return editor.WordWrap ? GetWindow(line) : GetHorizontalWindow(line);
        }

        LineWindow GetWindow(DocumentLine line) {
            LineWindow state;
            if (windows.TryGetValue(line, out state)) {
                SetBounds(state, state.Start);
                return state;
            }
            while (windows.Count >= 64 && cacheOrder.Count > 0) windows.Remove(cacheOrder.Dequeue());
            state = new LineWindow();
            state.Line = line;
            double width = View.ActualWidth > 1 ? View.ActualWidth : Math.Max(100, editor.ActualWidth);
            state.CharsPerRow = Math.Max(8, width / Math.Max(1, View.WideSpaceWidth));
            state.RowHeight = View.DefaultLineHeight;
            int target = editor.TextArea.Caret.Line == line.LineNumber ? editor.TextArea.Caret.Column - 1 : 0;
            SetBounds(state, target - WindowChars / 2);
            windows.Add(line, state);
            cacheOrder.Enqueue(line);
            if (!flatHeight && !flatPending && !previewOwnsHeight && !double.IsNaN(restoreLineHeight)) flatPending = true;
            return state;
        }

        LineWindow GetHorizontalWindow(DocumentLine line) {
            LineWindow state;
            if (windows.TryGetValue(line, out state)) {
                EnsureHorizontalMetrics(state);
                SetBounds(state, state.Start, state.End);
                return state;
            }
            while (windows.Count >= 64 && cacheOrder.Count > 0) windows.Remove(cacheOrder.Dequeue());
            state = new LineWindow();
            state.Line = line;
            state.Horizontal = true;
            EnsureHorizontalMetrics(state);
            int target = editor.TextArea.Caret.Line == line.LineNumber ? editor.TextArea.Caret.Column - 1 : 0;
            SetBounds(state, target - WindowChars / 2);
            windows.Add(line, state);
            cacheOrder.Enqueue(line);
            return state;
        }

        Typeface Face() {
            return new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch);
        }

        void EnsureHorizontalMetrics(LineWindow state) {
            Typeface face = Face();
            if (state.HorizontalMeasured && state.FontSize == editor.FontSize && face.Equals(state.Typeface)) return;
            state.CharWidth = SampleCharWidth(face);
            state.HorizontalMeasured = true;
            state.FontSize = editor.FontSize;
            state.Typeface = face;
            state.RowHeight = View.DefaultLineHeight;
            state.Width = View.ActualWidth;
        }

        double SampleCharWidth(Typeface face) {
            if (sampleValid && sampleFontSize == editor.FontSize && face.Equals(sampleTypeface)) return sampleWidth;
            const string sample = "가나다라마바사아자차카타파하 ABCDEFGHIJKLMNOPQRSTUVWXYZ abcdefghijklmnopqrstuvwxyz 0123456789 .,-";
            double pixels = 1.0;
            try { pixels = VisualTreeHelper.GetDpi(View).PixelsPerDip; } catch (Exception) { }
            if (double.IsNaN(pixels) || pixels <= 0) pixels = 1.0;
            double width = double.NaN;
            try {
                var text = new FormattedText(sample, System.Globalization.CultureInfo.CurrentCulture, View.FlowDirection,
                    face, editor.FontSize, Brushes.Black, null, TextOptions.GetTextFormattingMode(View), pixels);
                width = text.WidthIncludingTrailingWhitespace / sample.Length;
            } catch (Exception) { }
            if (!Finite(width) || width <= 0) {
                double wide = View.WideSpaceWidth;
                width = wide > 1 ? wide : Math.Max(1, editor.FontSize * 0.6);
            }
            sampleWidth = width;
            sampleFontSize = editor.FontSize;
            sampleTypeface = face;
            sampleValid = true;
            return width;
        }

        void SetBounds(LineWindow state, int start) {
            int length = state.Line.Length;
            state.Start = Math.Max(0, Math.Min(Math.Max(0, length - WindowChars), start));
            if (state.Start > 0 && state.Start < length && char.IsLowSurrogate(document.GetCharAt(state.Line.Offset + state.Start))
                && char.IsHighSurrogate(document.GetCharAt(state.Line.Offset + state.Start - 1))) state.Start--;
            state.End = Math.Min(length, state.Start + WindowChars);
            if (state.End > 0 && state.End < length && char.IsHighSurrogate(document.GetCharAt(state.Line.Offset + state.End - 1))
                && char.IsLowSurrogate(document.GetCharAt(state.Line.Offset + state.End))) state.End++;
        }

        void SetBounds(LineWindow state, int start, int end) {
            ClampHorizontalBounds(state, start, end, out start, out end);
            state.Start = start;
            state.End = end;
        }

        void ClampHorizontalBounds(LineWindow state, int start, int end, out int clampedStart, out int clampedEnd) {
            int length = state.Line.Length;
            start = Math.Max(0, Math.Min(start, length));
            if (start > 0 && start < length && char.IsLowSurrogate(document.GetCharAt(state.Line.Offset + start))
                && char.IsHighSurrogate(document.GetCharAt(state.Line.Offset + start - 1))) start--;
            int limit = start + Math.Min(length - start, MaxHorizontalWindowChars);
            end = Math.Max(start, Math.Min(end, limit));
            if (end > start && end < length && char.IsHighSurrogate(document.GetCharAt(state.Line.Offset + end - 1))
                && char.IsLowSurrogate(document.GetCharAt(state.Line.Offset + end))) end += end < limit ? 1 : -1;
            clampedStart = start;
            clampedEnd = end;
        }

        static bool RealOffset(LineWindow state, int relative) {
            return relative >= state.Start && relative <= state.End;
        }

        void CaretChanged(object sender, EventArgs e) {
            if (busy || !ReadyForCaretLayout(true)) return;
            DocumentLine line = document.GetLineByNumber(editor.TextArea.Caret.Line);
            if (line.Length > Threshold) {
                int relative = editor.TextArea.Caret.Column - 1;
                if (!editor.WordWrap) {
                    HorizontalCaretChanged(line, relative);
                    return;
                }
                LineWindow state = CurrentWindow(line);
                bool edge = !RealOffset(state, relative)
                    || (state.Start > 0 && relative - state.Start < Margin)
                    || (state.End < line.Length && state.End - relative < Margin);
                if (edge) {
                    VisualLine visual = View.GetVisualLine(line.LineNumber);
                    double screenY = Finite(lastCaretY) ? lastCaretY : ViewportHeight() / 2;
                    if (visual != null && !visual.IsDisposed && RealOffset(state, relative))
                        screenY = visual.GetVisualPosition(visual.GetVisualColumn(relative), VisualYPosition.LineMiddle).Y - View.VerticalOffset;
                    if (!Finite(screenY) || screenY < 0 || screenY > ViewportHeight()) screenY = ViewportHeight() / 2;
                    screenY = ClampScreenY(state, screenY);
                    Rebuild(state, StartForAnchor(state, relative, screenY), relative, screenY);
                    revealImmediate = true;
                    QueueRevealConfirm();
                }
            }
            RememberCaret();
        }

        void HorizontalCaretChanged(DocumentLine line, int relative) {
            LineWindow state = CurrentWindow(line);
            bool edge = !RealOffset(state, relative)
                || (state.Start > 0 && relative - state.Start < Margin)
                || (state.End < line.Length && state.End - relative < Margin);
            if (edge) {
                double screenX = HorizontalCaretX(state, relative);
                if (!Finite(screenX) || screenX < HorizontalInset() || screenX > ViewportWidth() - HorizontalInset())
                    screenX = ViewportWidth() / 2;
                RebuildHorizontal(state, relative - WindowChars / 2, relative, screenX);
                revealImmediate = true;
            }
            RememberCaret();
        }

        internal bool RevealRange(int start, int length) {
            if (busy || length < 0 || !ReadyForCaretLayout(true)) return false;
            if (start < 0 || start > document.TextLength || (length > 0 && start == document.TextLength)) return false;
            DocumentLine line = document.GetLineByOffset(start);
            if (line.Length <= Threshold) return false;
            int beginning = Math.Min(start - line.Offset, line.Length);
            int finish = beginning + Math.Min(Math.Max(1, length), line.Length - beginning);
            if (!editor.WordWrap) {
                int anchor = finish - beginning == length && editor.CaretOffset - start == length ? finish : beginning;
                RevealHorizontalRange(line, beginning, finish, anchor);
                return true;
            }
            LineWindow state = CurrentWindow(line);
            VisualLine visual = View.GetVisualLine(line.LineNumber);
            if (visual != null && !visual.IsDisposed && Covered(state, beginning, finish)) {
                int column = visual.GetVisualColumn(beginning);
                double shown = visual.GetVisualPosition(column, VisualYPosition.LineMiddle).Y - View.VerticalOffset;
                if (shown >= 0 && shown <= ViewportHeight()) return true;
            }
            double screenY = ClampScreenY(state, Finite(lastCaretY) ? lastCaretY : ViewportHeight() / 2);
            int target = StartForAnchor(state, beginning, screenY);
            if (finish + Margin - target > WindowChars) target = Math.Max(beginning - Margin, finish + Margin - WindowChars);
            Rebuild(state, target, beginning, screenY);
            revealImmediate = true;
            QueueRevealConfirm();
            return true;
        }

        void RevealHorizontalRange(DocumentLine line, int beginning, int finish, int anchor) {
            LineWindow state = CurrentWindow(line);
            double width = ViewportWidth(), inset = HorizontalInset();
            double target = HorizontalCaretX(state, anchor);
            if (!Finite(target) || target < inset || target > width - inset) target = width / 2;
            int from = Math.Max(0, beginning - Margin), to = finish + Math.Min(Margin, line.Length - finish);
            if (to - from > MaxHorizontalWindowChars) {
                RebuildHorizontal(state, anchor - WindowChars / 2, anchor, target);
            } else {
                if (Covered(state, beginning, finish)) {
                    double first = HorizontalCaretX(state, beginning), last = HorizontalCaretX(state, finish);
                    if (Math.Min(first, last) >= inset && Math.Max(first, last) <= width - inset) return;
                }
                RebuildHorizontalRange(state, from, to, anchor, target, anchor == beginning ? finish : beginning);
            }
            revealImmediate = true;
        }

        static bool Covered(LineWindow state, int beginning, int finish) {
            return beginning >= state.Start && finish <= state.End;
        }

        internal bool InRealWindow(int offset) {
            if (!DocumentCurrent() || offset < 0 || offset >= document.TextLength) return true;
            DocumentLine line = document.GetLineByOffset(offset);
            if (line.Length <= Threshold) return true;
            LineWindow state;
            if (!windows.TryGetValue(line, out state)) return true;
            int relative = offset - line.Offset;
            return relative >= state.Start && relative < state.End;
        }

        internal void AppendRealSpans(int start, int end, List<int> spans) {
            if (!DocumentCurrent()) { AppendSpan(spans, start, end); return; }
            end = Math.Min(end, document.TextLength);
            int at = Math.Max(0, start);
            while (at < end) {
                DocumentLine line = document.GetLineByOffset(at);
                int contentEnd = line.EndOffset;
                int stop = Math.Min(end, contentEnd + line.DelimiterLength);
                int realFrom = at, realTo = Math.Min(end, contentEnd);
                bool realBreak = true;
                LineWindow state;
                if (line.Length > Threshold && windows.TryGetValue(line, out state)) {
                    realFrom = Math.Max(at, line.Offset + state.Start);
                    realTo = Math.Min(realTo, line.Offset + state.End);
                    realBreak = state.End >= line.Length;
                }
                AppendSpan(spans, realFrom, realTo);
                if (realBreak && stop > contentEnd) AppendSpan(spans, Math.Max(at, contentEnd), stop);
                if (stop <= at) break;
                at = stop;
            }
        }

        static void AppendSpan(List<int> spans, int from, int to) {
            if (to <= from) return;
            int count = spans.Count;
            if (count >= 2 && spans[count - 1] == from) { spans[count - 1] = to; return; }
            spans.Add(from);
            spans.Add(to);
        }

        double ClampScreenY(LineWindow state, double screenY) {
            double inset = Margin * state.RowHeight / state.CharsPerRow + state.RowHeight;
            if (inset * 2 < ViewportHeight()) screenY = Math.Max(inset, Math.Min(ViewportHeight() - inset, screenY));
            return screenY;
        }

        bool CaretOnScreen(LineWindow state, VisualLine visual) {
            int relative = editor.TextArea.Caret.Column - 1;
            if (!RealOffset(state, relative)) return false;
            if (visual == null || visual.IsDisposed) return false;
            Point position = visual.GetVisualPosition(visual.GetVisualColumn(relative), VisualYPosition.LineMiddle);
            return position.X >= View.HorizontalOffset && position.X <= View.HorizontalOffset + ViewportWidth()
                && position.Y >= View.VerticalOffset && position.Y <= View.VerticalOffset + ViewportHeight();
        }

        double HorizontalCaretX(LineWindow state, int relative) {
            if (!RealOffset(state, relative)) return double.NaN;
            VisualLine visual = View.GetVisualLine(state.Line.LineNumber);
            if (visual == null || visual.IsDisposed) return double.NaN;
            return visual.GetVisualPosition(visual.GetVisualColumn(relative), VisualYPosition.LineMiddle).X - View.HorizontalOffset;
        }

        double ViewportWidth() { return Math.Max(1, ((IScrollInfo)View).ViewportWidth); }
        static double HorizontalInset() { return 40; }

        void RebuildHorizontal(LineWindow state, int start, int anchor, double screenX) {
            if (!CanRebuild(state)) return;
            bool previousBusy = busy;
            busy = true;
            try {
#if PROBES
                HorizontalRebuilds++;
#endif
                SetBounds(state, start);
                RebuildHorizontalCore(state, anchor, screenX);
            } finally { busy = previousBusy; }
        }

        void RebuildHorizontalRange(LineWindow state, int start, int end, int anchor, double screenX, int oppositeEdge = -1, bool layoutPass = false, bool keepOffset = false) {
            if (!CanRebuild(state)) return;
            bool previousBusy = busy;
            busy = true;
            try {
#if PROBES
                HorizontalRebuilds++;
#endif
                SetBounds(state, start, end);
                RebuildHorizontalCore(state, anchor, screenX, oppositeEdge, layoutPass, keepOffset);
            } finally { busy = previousBusy; }
        }

        void RebuildHorizontalCore(LineWindow state, int anchor, double screenX, int oppositeEdge = -1, bool layoutPass = false, bool keepOffset = false) {
            if (!CanRebuild(state)) return;
            View.Redraw(state.Line.Offset, state.Line.Length);
            if (keepOffset) {
                View.EnsureVisualLines();
                return;
            }
            VisualLine visual = View.GetOrConstructVisualLine(state.Line);
            int column = visual.GetVisualColumn(Math.Max(state.Start, Math.Min(state.End, anchor)));
            double newX = visual.GetVisualPosition(column, VisualYPosition.LineMiddle).X;
            double offset = newX - screenX;
            if (oppositeEdge >= 0 && RealOffset(state, oppositeEdge)) {
                double otherX = visual.GetVisualPosition(visual.GetVisualColumn(oppositeEdge), VisualYPosition.LineMiddle).X;
                double min = Math.Max(newX, otherX) - ViewportWidth() + HorizontalInset();
                double max = Math.Min(newX, otherX) - HorizontalInset();
                if (min <= max) offset = Math.Max(min, Math.Min(max, offset));
            }
            ((IScrollInfo)View).SetHorizontalOffset(Math.Max(0, offset));
            View.EnsureVisualLines();
        }

        static int ColumnAtX(VisualLine visual, double x) {
            if (visual.TextLines.Count == 0) return 0;
            TextLine row = visual.TextLines[0];
            double width = row.WidthIncludingTrailingWhitespace;
            if (x < 0) x = 0;
            if (x > width) x = width;
            CharacterHit hit = row.GetCharacterHitFromDistance(x);
            return Math.Max(0, Math.Min(visual.VisualLength, hit.FirstCharacterIndex));
        }

        internal static HFoldElement FoldAtX(VisualLine visual, double x) {
            return FoldAtColumn(visual, ColumnAtX(visual, x));
        }

        static HFoldElement FoldAtColumn(VisualLine visual, int column) {
            foreach (VisualLineElement element in visual.Elements) {
                HFoldElement fold = element as HFoldElement;
                if (fold != null && column >= fold.VisualColumn && column < fold.VisualColumn + fold.VisualLength) return fold;
            }
            return null;
        }

        static int WindowCharAtX(VisualLine visual, double x) {
            int column = ColumnAtX(visual, x);
            HFoldElement fold = FoldAtColumn(visual, column);
            if (fold != null) return OffsetAtX(visual, fold, x);
            return Math.Max(0, visual.GetRelativeOffset(column));
        }

        static int OffsetAtX(VisualLine visual, HFoldElement fold, double x) {
            TextLine row = visual.TextLines[0];
            int startColumn = Math.Min(fold.VisualColumn, row.Length);
            int endColumn = Math.Min(fold.VisualColumn + 1, row.Length);
            double left = row.GetDistanceFromCharacterHit(new CharacterHit(startColumn, 0));
            double right = row.GetDistanceFromCharacterHit(new CharacterHit(endColumn, 0));
            double fraction = (x - left) / Math.Max(1, right - left);
            if (fraction < 0) fraction = 0;
            if (fraction > 1) fraction = 1;
            return fold.RelativeTextOffset + (int)Math.Round(fraction * fold.DocumentLength);
        }

        bool MeasureHorizontalWindow(LineWindow state, VisualLine visual) {
            int chars = state.End - state.Start;
            if (chars <= 0 || visual.TextLines.Count == 0) return false;
            TextLine row = visual.TextLines[0];
            int first = Math.Min(visual.GetVisualColumn(state.Start), row.Length);
            int last = Math.Min(visual.GetVisualColumn(state.End), row.Length);
            double width = row.GetDistanceFromCharacterHit(new CharacterHit(last, 0))
                - row.GetDistanceFromCharacterHit(new CharacterHit(first, 0));
            double measured = width / chars;
            if (!Finite(measured) || measured <= 0) return false;
            double old = state.CharWidth;
            state.CharWidth = measured;
            state.HorizontalMeasured = true;
            return old > 0 && Math.Abs(old - measured) > old * 0.01;
        }

        double ViewportHeight() { return Math.Max(1, ((IScrollInfo)View).ViewportHeight); }
        static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        internal static bool IsFinite(double value) { return Finite(value); }

        void RememberCaret() {
            if (!View.VisualLinesValid || !ReadyForCaretLayout(true)) return;
            VisualLine visual = View.GetVisualLine(editor.TextArea.Caret.Line);
            if (visual == null || visual.IsDisposed) return;
            LineWindow state;
            int relative = editor.TextArea.Caret.Column - 1;
            if (windows.TryGetValue(visual.FirstDocumentLine, out state) && !RealOffset(state, relative)) return;
            lastCaretY = visual.GetVisualPosition(visual.GetVisualColumn(relative), VisualYPosition.LineMiddle).Y - View.VerticalOffset;
        }

        int StartForAnchor(LineWindow state, int relative, double screenY) {
            double bias = (ViewportHeight() / 2 - screenY) * state.CharsPerRow / state.RowHeight;
            int start = relative - WindowChars / 2 + (int)Math.Round(bias);
            return Math.Max(relative - WindowChars + Margin, Math.Min(relative - Margin, start));
        }

        void Rebuild(LineWindow state, int start, int anchor, double screenY) {
            if (!CanRebuild(state)) return;
            bool previousBusy = busy;
            busy = true;
            try {
#if PROBES
                VerticalRebuilds++;
#endif
                SetBounds(state, start);
                View.Redraw(state.Line.Offset, state.Line.Length);
                VisualLine visual = View.GetOrConstructVisualLine(state.Line);
                int column = visual.GetVisualColumn(Math.Max(state.Start, Math.Min(state.End, anchor)));
                double newY = visual.GetVisualPosition(column, VisualYPosition.LineMiddle).Y;
                ((IScrollInfo)View).SetVerticalOffset(Math.Max(0, newY - screenY));
                View.EnsureVisualLines();
            } finally { busy = previousBusy; }
        }

        void QueueRevealConfirm() {
            if (disposed || revealConfirm != null) return;
            revealConfirm = View.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate {
                revealConfirm = null;
                if (!disposed) ConfirmVerticalReveal();
            }));
        }

        void ConfirmVerticalReveal() {
            if (busy || !editor.WordWrap || !ReadyForCaretLayout(true)) return;
            DocumentLine line = document.GetLineByNumber(editor.TextArea.Caret.Line);
            if (line.Length <= Threshold) return;
            LineWindow state = CurrentWindow(line);
            int relative = editor.TextArea.Caret.Column - 1;
            VisualLine visual = View.GetVisualLine(line.LineNumber);
            if (CaretOnScreen(state, visual)) return;
            double screenY = ClampScreenY(state, Finite(lastCaretY) ? lastCaretY : ViewportHeight() / 2);
            Rebuild(state, StartForAnchor(state, relative, screenY), relative, screenY);
        }

        void LayoutChanged(object sender, EventArgs e) { QueueLayout(); }

        void ScrollChanged(object sender, EventArgs e) {
            if (!busy && !disposed) {
                horizontalPasses = 0;
                if (revealImmediate) forceReveal = true;
            }
            QueueLayout();
        }

        void QueueLayout() {
            if (disposed || pending != null) return;
            // AvalonEdit raises VisualLinesChanged during MeasureOverride, where redraw and visual-line construction are unsafe.
            pending = View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                pending = null;
                if (!disposed) ProcessLayout();
            }));
        }

        static FoldElement FoldOnRow(VisualLine visual, TextLine row) {
            int first = visual.GetTextLineVisualStartColumn(row);
            int end = first + row.Length;
            foreach (VisualLineElement element in visual.Elements) {
                FoldElement fold = element as FoldElement;
                if (fold != null && fold.ObjectColumn >= first && fold.ObjectColumn < end) return fold;
            }
            return null;
        }

        static FoldElement FoldAtY(VisualLine visual, double y) {
            if (y < visual.VisualTop || y >= visual.VisualTop + visual.Height) return null;
            return FoldOnRow(visual, visual.GetTextLineByVisualYPosition(y));
        }

        int OffsetAtY(VisualLine visual, double y, out double screenY) {
            TextLine row = visual.GetTextLineByVisualYPosition(y);
            FoldElement fold = FoldOnRow(visual, row);
            if (fold != null) {
                double top = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineTop);
                double fraction = Math.Max(0, Math.Min(1, (y - top) / Math.Max(1, row.Height)));
                screenY = y - View.VerticalOffset;
                return fold.RelativeTextOffset + (int)Math.Round(fraction * fold.DocumentLength);
            }
            TextViewPosition position = visual.GetTextViewPosition(new Point(0, y), false);
            screenY = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle) - View.VerticalOffset;
            return document.GetOffset(position.Location) - visual.FirstDocumentLine.Offset;
        }

        bool NeedsMetrics(LineWindow state) {
            return !state.Measured || Math.Abs(state.Width - View.ActualWidth) > 0.5
                || state.FontSize != editor.FontSize
                || !new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch).Equals(state.Typeface);
        }

        bool MeasureWindow(LineWindow state, VisualLine visual) {
            int first = visual.GetVisualColumn(state.Start), end = visual.GetVisualColumn(state.End);
            int column = 0, chars = 0, rows = 0;
            double height = 0;
            foreach (TextLine row in visual.TextLines) {
                int next = column + row.Length;
                if (column >= first && next <= end && row.NewlineLength == 0 && FoldOnRow(visual, row) == null) {
                    int count = visual.GetRelativeOffset(next) - visual.GetRelativeOffset(column);
                    if (count > 0) { chars += count; rows++; height += row.Height; }
                }
                column = next;
            }
            double oldChars = state.CharsPerRow, oldHeight = state.RowHeight;
            if (rows > 0 && chars > 0) {
                state.CharsPerRow = Math.Max(1, (double)chars / rows);
                state.RowHeight = height / rows;
            }
            state.Measured = true;
            state.Width = View.ActualWidth;
            state.FontSize = editor.FontSize;
            state.Typeface = new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch);
            return Math.Abs(oldChars - state.CharsPerRow) > 0.01 || Math.Abs(oldHeight - state.RowHeight) > 0.01;
        }

        void ProcessLayout() {
            if (disposed || busy) return;
            if (!DocumentCurrent()) {
                TrackDocument();
                QueueLayout();
                return;
            }
            if (document.IsInUpdate) { deferredLayout = true; return; }
            if (lastWrap != editor.WordWrap) {
                lastWrap = editor.WordWrap;
                windows.Clear();
                cacheOrder.Clear();
                horizontalPasses = 0;
            }
            if (UpdateHeightMode()) return;
            deferredLayout = false;
            if (deferredCaretSync) {
                deferredCaretSync = false;
                if (DocumentCurrent() && !document.IsInUpdate) CaretChanged(null, EventArgs.Empty);
                if (!DocumentCurrent() || document.IsInUpdate) { deferredLayout = true; return; }
            }
            busy = true;
            try {
                if (editor.WordWrap) ProcessVerticalLayout(); else ProcessHorizontalLayout();
            } finally {
                busy = false;
                revealImmediate = false;
                forceReveal = false;
            }
        }

        bool UpdateHeightMode() {
            if (disposed) return false;
            if (previewOwnsHeight) { flatPending = false; return false; }
            if (!editor.WordWrap) {
                flatPending = false;
                if (!flatHeight) return false;
                flatHeight = false;
                SetLineHeight(restoreLineHeight);
                windows.Clear();
                cacheOrder.Clear();
                return true;
            }
            if (!flatPending || flatHeight || double.IsNaN(restoreLineHeight)) return false;
            flatPending = false;
            flatHeight = true;
            SetLineHeight(double.NaN);
            windows.Clear();
            cacheOrder.Clear();
            return true;
        }

        void ProcessVerticalLayout() {
            View.EnsureVisualLines();
            var visible = new List<VisualLine>(View.VisualLines);
            double top = View.VerticalOffset, bottom = top + ViewportHeight();
            foreach (VisualLine visual in visible) {
                DocumentLine line = visual.FirstDocumentLine;
                if (visual.IsDisposed || line.IsDeleted || line.Length <= Threshold) continue;
                LineWindow state = GetWindow(line);
                double firstY = Math.Max(top, visual.VisualTop);
                double lastY = Math.Min(bottom, visual.VisualTop + visual.Height);
                if (lastY <= firstY) continue;
                bool foldedEdge = FoldAtY(visual, firstY + 0.01) != null || FoldAtY(visual, lastY - 0.01) != null;
                if (foldedEdge && forceReveal && editor.TextArea.Caret.Line == line.LineNumber) {
                    forceReveal = false;
                    if (!CaretOnScreen(state, visual)) {
                        int caretRelative = editor.TextArea.Caret.Column - 1;
                        double revealY = ClampScreenY(state, Finite(lastCaretY) ? lastCaretY : ViewportHeight() / 2);
                        Rebuild(state, StartForAnchor(state, caretRelative, revealY), caretRelative, revealY);
                        break;
                    }
                }
                bool metrics = NeedsMetrics(state);
                if (!foldedEdge && !metrics) continue;
                double screenY;
                int anchor = OffsetAtY(visual, (firstY + lastY) / 2, out screenY);
                if (metrics && !foldedEdge && editor.TextArea.Caret.Line == line.LineNumber) {
                    int caret = editor.TextArea.Caret.Column - 1;
                    if (RealOffset(state, caret)) {
                        double caretY = visual.GetVisualPosition(visual.GetVisualColumn(caret), VisualYPosition.LineMiddle).Y - top;
                        if (caretY >= 0 && caretY <= ViewportHeight()) { anchor = caret; screenY = caretY; }
                    }
                }
                bool changedMetrics = metrics && MeasureWindow(state, visual);
                int start = state.Start;
                if (foldedEdge) {
                    int centered = Math.Max(0, Math.Min(line.Length - WindowChars, anchor - WindowChars / 2));
                    bool fitsViewport = (state.End - state.Start) * state.RowHeight / state.CharsPerRow >= lastY - firstY;
                    double hysteresis = fitsViewport ? Math.Min(Margin, state.CharsPerRow * 2) : Margin;
                    if (!RealOffset(state, anchor) || Math.Abs(centered - start) >= hysteresis) start = centered;
                }
                if (changedMetrics || start != state.Start) {
                    Rebuild(state, start, anchor, screenY);
                    break;
                }
            }
            RememberCaret();
        }

        void ProcessHorizontalLayout() {
            if (!DocumentCurrent()) return;
            if (document.IsInUpdate) { deferredLayout = true; return; }
            View.EnsureVisualLines();
            var visible = new List<VisualLine>(View.VisualLines);
            double left = View.HorizontalOffset, viewport = ViewportWidth(), right = left + viewport;
            if (horizontalPasses > 0 && (viewport != horizontalPassWidth || editor.FontSize != horizontalPassFontSize
                || !Object.ReferenceEquals(editor.FontFamily, horizontalPassFamily))) horizontalPasses = 0;
            var plans = new List<HorizontalPlan>();
            foreach (VisualLine visual in visible) {
                DocumentLine line = visual.FirstDocumentLine;
                if (visual.IsDisposed || line.IsDeleted || line.Length <= Threshold) continue;
                if (visual.TextLines.Count == 0 || left >= visual.TextLines[0].WidthIncludingTrailingWhitespace) continue;
                LineWindow state = GetHorizontalWindow(line);
                MeasureHorizontalWindow(state, visual);
                int visStart = WindowCharAtX(visual, left);
                int visEnd = WindowCharAtX(visual, Math.Max(left, right - 0.01));
                if (visStart >= state.Start && visEnd <= state.End) continue;
                int caret = editor.TextArea.Caret.Line == line.LineNumber ? editor.TextArea.Caret.Column - 1 : -1;
                int start = visStart - Margin, end = visEnd + Margin;
                if (caret >= visStart && caret <= visEnd) {
                    start = Math.Min(start, caret - WindowChars / 2);
                    end = Math.Max(end, caret + WindowChars / 2);
                }
                if (start < 0) start = 0;
                if (start > line.Length) start = line.Length;
                if (end > line.Length) end = line.Length;
                if (end < start) end = start;
                int clampedStart, clampedEnd;
                ClampHorizontalBounds(state, start, end, out clampedStart, out clampedEnd);
                if (clampedStart == state.Start && clampedEnd == state.End) continue;
                plans.Add(new HorizontalPlan { State = state, Start = start, End = end, Anchor = visStart, OwnsCaret = caret >= visStart && caret <= visEnd });
            }
            if (plans.Count == 0) horizontalPasses = 0;
            else if (horizontalPasses < MaxHorizontalPasses) {
                if (horizontalPasses == 0) {
                    horizontalPassWidth = viewport;
                    horizontalPassFontSize = editor.FontSize;
                    horizontalPassFamily = editor.FontFamily;
                }
                horizontalPasses++;
                int primary = 0;
                for (int i = 0; i < plans.Count; i++) if (plans[i].OwnsCaret) { primary = i; break; }
                for (int i = 0; i < plans.Count; i++) {
                    HorizontalPlan plan = plans[i];
                    if (i == primary) continue;
                    RebuildHorizontalRange(plan.State, plan.Start, plan.End, plan.Anchor, 0, -1, true, true);
                }
                HorizontalPlan owner = plans[primary];
                RebuildHorizontalRange(owner.State, owner.Start, owner.End, owner.Anchor, 0, -1, true);
            }
            RememberCaret();
        }

        sealed class HorizontalPlan {
            internal LineWindow State;
            internal int Start, End, Anchor;
            internal bool OwnsCaret;
        }

        void TextEntering(object sender, TextCompositionEventArgs e) { CaretChanged(sender, EventArgs.Empty); }

        void MouseDown(object sender, MouseButtonEventArgs e) {
            if (e.ChangedButton == MouseButton.Left && !e.Handled) UnfoldMouse(e.GetPosition(View));
        }

        void MouseMove(object sender, MouseEventArgs e) {
            if (e.LeftButton == MouseButtonState.Pressed && !e.Handled) UnfoldMouse(e.GetPosition(View));
        }

        void UnfoldMouse(Point point) {
            if (busy || !DocumentCurrent() || point.X < 0 || point.Y < 0
                || point.X >= View.ActualWidth || point.Y >= View.ActualHeight) return;
            if (document.IsInUpdate) { deferredCaretSync = true; return; }
            if (!editor.WordWrap) { UnfoldMouseHorizontal(point); return; }
            View.EnsureVisualLines();
            double y = point.Y + View.VerticalOffset;
            VisualLine visual = View.GetVisualLineFromVisualTop(y);
            if (visual == null || FoldAtY(visual, y) == null) return;
            double screenY;
            int relative = OffsetAtY(visual, y, out screenY);
            LineWindow state = CurrentWindow(visual.FirstDocumentLine);
            Rebuild(state, relative - WindowChars / 2, relative, screenY);
        }

        void UnfoldMouseHorizontal(Point point) {
            View.EnsureVisualLines();
            double x = point.X + View.HorizontalOffset;
            VisualLine visual = View.GetVisualLineFromVisualTop(point.Y + View.VerticalOffset);
            if (visual == null) return;
            HFoldElement fold = FoldAtX(visual, x);
            if (fold == null) return;
            int relative = OffsetAtX(visual, fold, x);
            LineWindow state = CurrentWindow(visual.FirstDocumentLine);
            RebuildHorizontal(state, relative - WindowChars / 2, relative, point.X);
        }

        static bool VerticalCommand(ICommand command, out int direction, out bool page, out bool select) {
            select = command == EditingCommands.SelectUpByLine || command == EditingCommands.SelectDownByLine
                || command == EditingCommands.SelectUpByPage || command == EditingCommands.SelectDownByPage;
            page = command == EditingCommands.MoveUpByPage || command == EditingCommands.MoveDownByPage
                || command == EditingCommands.SelectUpByPage || command == EditingCommands.SelectDownByPage;
            direction = command == EditingCommands.MoveUpByLine || command == EditingCommands.SelectUpByLine
                || command == EditingCommands.MoveUpByPage || command == EditingCommands.SelectUpByPage ? -1 : 1;
            return page || command == EditingCommands.MoveUpByLine || command == EditingCommands.MoveDownByLine
                || command == EditingCommands.SelectUpByLine || command == EditingCommands.SelectDownByLine;
        }

        void PreviewExecuted(object sender, ExecutedRoutedEventArgs e) {
            if (busy || e.Handled || !ReadyForCaretLayout(true)) return;
            CaretChanged(sender, EventArgs.Empty);
            if (!editor.WordWrap) return;
            int direction;
            bool page, select;
            if (VerticalCommand(e.Command, out direction, out page, out select)) {
                NavigateVertical(e, direction, page, select);
                return;
            }
            bool wordLeft = e.Command == EditingCommands.MoveLeftByWord || e.Command == EditingCommands.SelectLeftByWord;
            bool wordRight = e.Command == EditingCommands.MoveRightByWord || e.Command == EditingCommands.SelectRightByWord;
            if (!wordLeft && !wordRight) return;
            DocumentLine line = document.GetLineByNumber(editor.TextArea.Caret.Line);
            if (line.Length <= Threshold) return;
            LineWindow state = CurrentWindow(line);
            bool forward = wordRight;
            if (editor.FlowDirection == FlowDirection.RightToLeft) forward = !forward;
            int target = TextUtilities.GetNextCaretPosition(document, editor.CaretOffset,
                forward ? LogicalDirection.Forward : LogicalDirection.Backward, CaretPositioningMode.WordStart);
            if (target < line.Offset || target > line.EndOffset || RealOffset(state, target - line.Offset)) return;
            double screenY = Finite(lastCaretY) ? lastCaretY : ViewportHeight() / 2;
            Rebuild(state, target - line.Offset - WindowChars / 2, target - line.Offset, screenY);
            MoveCaret(new TextViewPosition(document.GetLocation(target)),
                e.Command == EditingCommands.SelectLeftByWord || e.Command == EditingCommands.SelectRightByWord, double.NaN);
            e.Handled = true;
        }

        void NavigateVertical(ExecutedRoutedEventArgs e, int direction, bool page, bool select) {
            if (!ReadyForCaretLayout(false)) return;
            TextArea area = editor.TextArea;
            View.EnsureVisualLines();
            TextViewPosition current = area.Caret.Position;
            VisualLine visual = View.GetOrConstructVisualLine(document.GetLineByNumber(current.Line));
            TextLine row = visual.GetTextLine(current.VisualColumn, current.IsAtEndOfLine);
            double x = area.Caret.DesiredXPos;
            if (!Finite(x)) x = visual.GetTextLineVisualXPosition(row, current.VisualColumn);
            VisualLine targetVisual = visual;
            TextLine targetRow;
            double y;
            if (page) {
                y = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle) + direction * ViewportHeight();
                DocumentLine targetLine = View.GetDocumentLineByVisualTop(Math.Max(0, y));
                targetVisual = View.GetOrConstructVisualLine(targetLine);
                targetRow = targetVisual.GetTextLineByVisualYPosition(y);
            } else {
                int index = visual.TextLines.IndexOf(row) + direction;
                if (index >= 0 && index < visual.TextLines.Count) {
                    targetRow = visual.TextLines[index];
                } else {
                    DocumentLine neighbor = direction < 0 ? visual.FirstDocumentLine.PreviousLine : visual.LastDocumentLine.NextLine;
                    if (neighbor == null) return;
                    targetVisual = View.GetOrConstructVisualLine(neighbor);
                    targetRow = targetVisual.TextLines[direction < 0 ? targetVisual.TextLines.Count - 1 : 0];
                }
                y = targetVisual.GetTextLineVisualYPosition(targetRow, VisualYPosition.LineMiddle);
            }
            FoldElement fold = FoldOnRow(targetVisual, targetRow);
            if (fold == null) return;
            LineWindow state = CurrentWindow(targetVisual.FirstDocumentLine);
            if (!page) {
                double rowTop = targetVisual.GetTextLineVisualYPosition(targetRow, VisualYPosition.LineTop);
                y = direction < 0 ? rowTop + targetRow.Height - state.RowHeight / 2 : rowTop + state.RowHeight / 2;
            }
            double screenY;
            int relative = OffsetAtY(targetVisual, y, out screenY);
            if (screenY < 0 || screenY > ViewportHeight())
                screenY = Math.Max(state.RowHeight / 2, Math.Min(ViewportHeight() - state.RowHeight / 2,
                    Finite(lastCaretY) ? lastCaretY : ViewportHeight() / 2));
            Rebuild(state, StartForAnchor(state, relative, screenY), relative, screenY);
            targetVisual = View.GetOrConstructVisualLine(state.Line);
            targetRow = targetVisual.GetTextLine(targetVisual.GetVisualColumn(relative));
            int column = targetVisual.GetVisualColumn(targetRow, x, false);
            int rowStart = targetVisual.GetTextLineVisualStartColumn(targetRow);
            if (column >= rowStart + targetRow.Length && column <= targetVisual.VisualLength)
                column = Math.Max(rowStart, rowStart + targetRow.Length - 1);
            MoveCaret(targetVisual.GetTextViewPosition(column), select, x);
            e.Handled = true;
        }

        void MoveCaret(TextViewPosition position, bool select, double desiredX) {
            TextArea area = editor.TextArea;
            int anchor = area.Selection.IsEmpty ? area.Caret.Offset : document.GetOffset(area.Selection.StartPosition.Location);
            bool previousBusy = busy;
            busy = true;
            try {
                area.Caret.Position = position;
                area.Caret.DesiredXPos = desiredX;
                if (select) area.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(area, anchor, area.Caret.Offset);
                else area.ClearSelection();
                MarkdownLivePreview.Session.SafeBringCaretToView(area);
            } finally { busy = previousBusy; }
            RememberCaret();
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            liveSessions.Remove(editor);
            if (pending != null) { pending.Abort(); pending = null; }
            if (revealConfirm != null) { revealConfirm.Abort(); revealConfirm = null; }
            editor.DocumentChanged -= DocumentReplaced;
            editor.TextArea.Caret.PositionChanged -= CaretChanged;
            editor.TextArea.TextEntering -= TextEntering;
            editor.PreviewMouseDown -= MouseDown;
            editor.PreviewMouseMove -= MouseMove;
            CommandManager.RemovePreviewExecutedHandler(editor, PreviewExecuted);
            View.VisualLinesChanged -= LayoutChanged;
            View.ScrollOffsetChanged -= ScrollChanged;
            if (document != null) {
                document.Changing -= DocumentChanging;
                document.Changed -= DocumentChanged;
                document.UpdateFinished -= DocumentUpdateFinished;
            }
            View.ElementGenerators.Remove(generator);
            View.ElementGenerators.Remove(struts);
            if (lineHeightDescriptor != null) lineHeightDescriptor.RemoveValueChanged(View, LineHeightChanged);
            if (flatHeight) { flatHeight = false; SetLineHeight(restoreLineHeight); }
            windows.Clear();
            cacheOrder.Clear();
            changingWindow = null;
            document = null;
        }
    }
}
}
