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
    internal const int Threshold = 16384, WindowChars = 4096, Margin = 512;
    internal const int MaxHorizontalWindowChars = WindowChars * 2;
    // WPF text layout rejects cumulative row widths above int.MaxValue / 600 DIPs, including both folds and the visible text.
    internal const double MaxFoldWidth = 1000000, MaxFoldHeight = 1000000;

    internal static IDisposable Attach(SourceEditor editor) {
        if (editor == null) throw new ArgumentNullException("editor");
        return new Session(editor);
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SourceEditor, Session> liveSessions =
        new System.Runtime.CompilerServices.ConditionalWeakTable<SourceEditor, Session>();

    internal static Session Find(SourceEditor editor) {
        Session session;
        return editor != null && liveSessions.TryGetValue(editor, out session) && !session.IsDisposed ? session : null;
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

    internal struct WindowRange {
        internal readonly int Start, End;

        internal WindowRange(TextDocument document, DocumentLine line, int start, int end = -1, int limit = MaxHorizontalWindowChars) {
            int length = line.Length;
            if (end <= Math.Max(0, start) || start >= length) {
                start = Math.Max(0, Math.Min(length - WindowChars, start));
                end = Math.Min(length, start + WindowChars);
            } else {
                start = Math.Max(0, start);
                end = Math.Min(length, end);
            }
            if (SplitsPair(document, line, start)) start--;
            if (SplitsPair(document, line, end)) end++;
            if (end - start > limit && end == length) {
                start = end - limit;
                if (SplitsPair(document, line, start)) start++;
            } else if (end - start > limit) {
                end = start + limit;
                if (SplitsPair(document, line, end)) end--;
            }
            Start = start;
            End = end;
        }
        internal static bool SplitsPair(TextDocument document, DocumentLine line, int at) {
            return at > 0 && at < line.Length && char.IsLowSurrogate(document.GetCharAt(line.Offset + at))
                && char.IsHighSurrogate(document.GetCharAt(line.Offset + at - 1));
        }
        internal bool Contains(int caret) { return Start <= caret && caret <= End; }
        internal bool Same(WindowRange other) { return Start == other.Start && End == other.End; }
    }

    internal sealed class LineWindow {
        internal DocumentLine Line;
        internal WindowRange Range;
        internal int Start { get { return Range.Start; } }
        internal int End { get { return Range.End; } }
        internal double CharsPerRow, RowHeight, Width, FontSize, CharWidth;
        internal Typeface Typeface;
        internal bool Horizontal;
    }

    internal abstract class Fold : VisualLineElement {
        internal readonly bool Prefix;
        internal readonly double EstimatedWidth, EstimatedHeight;
        readonly double descent;

        protected Fold(int columns, int length, bool prefix, double width, double height, double descent) : base(columns, length) {
            Prefix = prefix;
            EstimatedWidth = width;
            EstimatedHeight = height;
            this.descent = descent;
        }
        internal int ObjectColumn { get { return VisualColumn + (Prefix ? 0 : VisualLength - 1); } }
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            if (startVisualColumn != ObjectColumn) return new TextEndOfLine(1);
            return new SpacerRun(TextRunProperties, EstimatedWidth, EstimatedHeight, EstimatedHeight - descent, LineBreakCondition.BreakDesired);
        }
    }

    internal sealed class FoldElement : Fold {
        internal FoldElement(int length, bool prefix, double height, double descent) : base(2, length, prefix, 0, height, descent) { }
    }

    internal sealed class HFoldElement : Fold {
        internal HFoldElement(int length, bool prefix, double width, double height, double descent) : base(1, length, prefix, width, height, descent) { }
    }

    sealed class SpacerRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly TextEmbeddedObjectMetrics metrics;
        readonly Rect bounds;
        readonly LineBreakCondition breaks;

        internal SpacerRun(TextRunProperties properties, double width, double height, double baseline, LineBreakCondition breaks) {
            this.properties = properties;
            metrics = new TextEmbeddedObjectMetrics(width, height, Math.Max(0, baseline));
            bounds = width == 0 ? Rect.Empty : new Rect(0, 0, width, height);
            this.breaks = breaks;
        }
        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return breaks; } }
        public override LineBreakCondition BreakAfter { get { return breaks; } }
        public override bool HasFixedSize { get { return true; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) { return metrics; }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return bounds; }
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) { }
    }

    internal sealed class StrutElement : VisualLineElement {
        readonly double height;
        readonly bool lineEmpty;

        internal StrutElement(double height, bool lineEmpty) : base(1, 0) { this.height = height; this.lineEmpty = lineEmpty; }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override bool HandlesLineBorders { get { return true; } }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) {
            if (!lineEmpty) return -1;
            if (direction == LogicalDirection.Forward) return visualColumn < VisualColumn ? VisualColumn : -1;
            return visualColumn > VisualColumn ? VisualColumn : -1;
        }

        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            return new SpacerRun(TextRunProperties, 0, height, height * 0.8, LineBreakCondition.BreakRestrained);
        }
    }

    internal sealed class StrutGenerator : VisualLineElementGenerator {
        readonly Session session;
        internal StrutGenerator(Session session) { this.session = session; }
        public override int GetFirstInterestedOffset(int startOffset) {
            int offset = CurrentContext.VisualLine.FirstDocumentLine.Offset;
            return session.FlatHeight && startOffset <= offset ? offset : -1;
        }
        public override VisualLineElement ConstructElement(int offset) {
            if (!session.FlatHeight) return null;
            DocumentLine line = CurrentContext.VisualLine.FirstDocumentLine;
            return new StrutElement(session.RestoreLineHeight, line.Length == 0);
        }
    }

    internal sealed class WindowGenerator : VisualLineElementGenerator {
        readonly Session session;
        LineWindow current;
        internal WindowGenerator(Session session) { this.session = session; }
        public override void StartGeneration(ITextRunConstructionContext context) {
            base.StartGeneration(context);
            current = session.ForGeneration(context.VisualLine.FirstDocumentLine);
        }

        public override void FinishGeneration() { current = null; base.FinishGeneration(); }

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
            double size = current.Horizontal ? length * current.CharWidth : Math.Ceiling(length / current.CharsPerRow) * current.RowHeight;
            double limit = current.Horizontal ? MaxFoldWidth : MaxFoldHeight;
            size = Session.IsFinite(size) ? Math.Max(1, Math.Min(limit, size)) : limit;
            if (current.Horizontal) return new HFoldElement(length, prefix, size, session.HorizontalLineHeight, session.HorizontalDescent);
            return new FoldElement(length, prefix, size, session.HorizontalDescent);
        }
    }

    internal sealed class Session : IDisposable {
        readonly SourceEditor editor;
        readonly WindowGenerator generator;
        readonly StrutGenerator struts;
        readonly DependencyPropertyDescriptor lineHeightDescriptor;
        readonly Dictionary<DocumentLine, LineWindow> windows = new Dictionary<DocumentLine, LineWindow>();
        readonly LinkedList<DocumentLine> cacheOrder = new LinkedList<DocumentLine>();
        TextDocument document;
        DispatcherOperation pending;
        LineWindow changingWindow;
        int changingStart, changingEnd;
        bool changingTail;
#if PROBES
        internal int VerticalRebuilds, HorizontalRebuilds;
#endif
        bool disposed, busy, deferredLayout, deferredCaretSync, confirmCaret, lastWrap;
        const int MaxHorizontalPasses = 6;
        int horizontalPasses;
        double lastCaretY = double.NaN;
        double restoreLineHeight;
        bool flatHeight, previewOwnsHeight, settingLineHeight;

        internal TextView View { get { return editor.TextArea.TextView; } }
        internal bool IsAttached { get { return !disposed && View.ElementGenerators.Contains(generator); } }
        internal bool IsDisposed { get { return disposed; } }
        internal SourceEditor Editor { get { return editor; } }
        internal bool FlatHeight { get { return flatHeight && !disposed; } }
        internal double RestoreLineHeight { get { return restoreLineHeight; } }
        internal double HorizontalLineHeight { get { return View.LineHeight > 0 ? View.LineHeight : View.DefaultLineHeight; } }
        internal double HorizontalDescent { get { return Math.Max(0, View.DefaultLineHeight - View.DefaultBaseline); } }

        internal Session(SourceEditor editor) {
            this.editor = editor;
            restoreLineHeight = View.LineHeight;
            generator = new WindowGenerator(this);
            struts = new StrutGenerator(this);
            BringToFront();
            lineHeightDescriptor = DependencyPropertyDescriptor.FromProperty(TextView.LineHeightProperty, typeof(TextView));
            if (lineHeightDescriptor != null) lineHeightDescriptor.AddValueChanged(View, LineHeightChanged);
            editor.DocumentChanged += DocumentReplaced;
            editor.TextArea.Caret.PositionChanged += CaretChanged;
            editor.TextArea.TextEntering += CaretChanged;
            editor.PreviewMouseDown += PreviewMouse;
            editor.PreviewMouseMove += PreviewMouse;
            CommandManager.AddPreviewExecutedHandler(editor, PreviewExecuted);
            View.VisualLinesChanged += LayoutChanged;
            View.ScrollOffsetChanged += ScrollChanged;
            liveSessions.Add(editor, this);
            DocumentReplaced(null, EventArgs.Empty);
        }

        internal void PreviewActivated() { flatHeight = false; previewOwnsHeight = true; ResetWindows(); }
        internal void PreviewDeactivated() {
            if (disposed || !previewOwnsHeight) return;
            previewOwnsHeight = false;
            if (double.IsNaN(View.LineHeight) && !double.IsNaN(restoreLineHeight)) SetLineHeight(restoreLineHeight);
            ResetWindows();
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
            if (disposed || settingLineHeight || double.IsNaN(View.LineHeight)) return;
            restoreLineHeight = View.LineHeight;
            ResetWindows();
            if (flatHeight) SetLineHeight(double.NaN);
        }

        void SetLineHeight(double value) {
            bool previous = settingLineHeight;
            settingLineHeight = true;
            try { View.LineHeight = value; } finally { settingLineHeight = previous; }
        }

        void ResetWindows() {
            windows.Clear(); cacheOrder.Clear();
            horizontalPasses = 0;
            lastWrap = editor.WordWrap;
        }
        void Forget(DocumentLine line) { windows.Remove(line); cacheOrder.Remove(line); }
        void PruneWindows() {
            List<DocumentLine> stale = null;
            foreach (DocumentLine line in cacheOrder)
                if (line.IsDeleted || line.Length <= Threshold) { if (stale == null) stale = new List<DocumentLine>(); stale.Add(line); }
            if (stale != null) foreach (DocumentLine line in stale) Forget(line);
        }
        LineWindow Cached(DocumentLine line) {
            LineWindow state;
            return line.Length > Threshold && windows.TryGetValue(line, out state) ? state : null;
        }
        LineWindow Cached(int number) {
            return document == null || number < 1 || number > document.LineCount ? null : Cached(document.GetLineByNumber(number));
        }
        internal int WindowStart(int lineNumber) { var state = Cached(lineNumber); return state == null ? -1 : state.Start; }
        internal int WindowEnd(int lineNumber) { var state = Cached(lineNumber); return state == null ? -1 : state.End; }

        void TrackDocument(TextDocument next) {
            if (document != null) {
                document.Changing -= DocumentChanging;
                document.Changed -= DocumentChanged;
                document.UpdateFinished -= DocumentUpdateFinished;
            }
            document = next;
            ResetWindows();
            changingWindow = null;
            lastCaretY = double.NaN;
            deferredLayout = deferredCaretSync = confirmCaret = false;
            if (flatHeight) { flatHeight = false; SetLineHeight(restoreLineHeight); }
            if (document != null) {
                document.Changing += DocumentChanging;
                document.Changed += DocumentChanged;
                document.UpdateFinished += DocumentUpdateFinished;
            }
        }

        bool DocumentCurrent() { return !disposed && document != null && Object.ReferenceEquals(document, editor.Document); }
        bool ReadyForCaretLayout(bool deferCaret) {
            if (!DocumentCurrent()) return false;
            if (document.IsInUpdate) { deferredCaretSync |= deferCaret; return false; }
            int line = editor.TextArea.Caret.Line;
            return line >= 1 && line <= document.LineCount;
        }

        void DocumentUpdateFinished(object sender, EventArgs e) { if (deferredLayout || deferredCaretSync) QueueLayout(); }
        void DocumentReplaced(object sender, EventArgs e) { TrackDocument(editor.Document); QueueLayout(); }

        void DocumentChanging(object sender, DocumentChangeEventArgs e) {
            DocumentLine line = document.GetLineByOffset(e.Offset);
            changingWindow = Cached(line);
            changingTail = e.Offset + e.RemovalLength == line.EndOffset && (changingWindow != null ? changingWindow.End == line.Length
                : line.Length > 0 && line.Length <= Threshold && line.Length - e.RemovalLength + e.InsertionLength > Threshold
                && editor.CaretOffset == line.EndOffset);
            if (changingTail && !editor.WordWrap && editor.CaretOffset == line.EndOffset) QueueLayout(true);
            if (changingWindow == null || changingTail) return;
            changingStart = e.GetNewOffset(line.Offset + changingWindow.Start, AnchorMovementType.BeforeInsertion);
            changingEnd = e.GetNewOffset(line.Offset + changingWindow.End, AnchorMovementType.BeforeInsertion);
        }

        void DocumentChanged(object sender, DocumentChangeEventArgs e) {
            horizontalPasses = 0;
            LineWindow state = changingWindow;
            changingWindow = null;
            if (state == null && !changingTail) { if (windows.Count > 0 && e.RemovalLength > 0) QueueLayout(); return; }
            DocumentLine line = state == null ? document.GetLineByOffset(e.Offset) : state.Line;
            if (line.IsDeleted || line.Length <= Threshold) { Forget(line); return; }
            if (state == null) {
                if (line.EndOffset == e.Offset + e.InsertionLength) CurrentWindow(line, line.Length);
            } else if (changingTail || (!state.Horizontal && changingEnd == line.EndOffset)) {
                int width = state.Horizontal ? Math.Max(WindowChars, state.End - state.Start) : VerticalCapacity(state);
                state.Range = new WindowRange(document, line, line.Length - width, line.Length, width);
            } else {
                state.Range = state.Horizontal ? new WindowRange(document, line, changingStart - line.Offset, changingEnd - line.Offset)
                    : Starting(state, line, changingStart - line.Offset);
            }
        }

        internal LineWindow ForGeneration(DocumentLine line) {
            return DocumentCurrent() && line != null && !line.IsDeleted && line.Length > Threshold ? CurrentWindow(line) : null;
        }
        int CaretAt(DocumentLine line) { return editor.TextArea.Caret.Line == line.LineNumber ? editor.TextArea.Caret.Column - 1 : -1; }

        LineWindow CurrentWindow(DocumentLine line, int target = -1) {
            if (lastWrap != editor.WordWrap) ResetWindows();
            LineWindow state = Cached(line);
            if (state == null) {
                if (cacheOrder.Count >= 64) Forget(cacheOrder.First.Value);
                if (target < 0) target = Math.Max(0, CaretAt(line));
                double width = View.ActualWidth > 1 ? View.ActualWidth : Math.Max(100, editor.ActualWidth);
                double space = Math.Max(1, View.WideSpaceWidth);
                state = new LineWindow { Line = line, Horizontal = !lastWrap, RowHeight = View.DefaultLineHeight,
                    CharsPerRow = Math.Max(8, width / space), CharWidth = space };
                state.Range = Centered(state, line, target);
                windows.Add(line, state);
                cacheOrder.AddLast(line);
            }
            return state;
        }

        void CaretChanged(object sender, EventArgs e) { if (!busy) SyncCaret(false); }
        void SyncCaret(bool confirm) {
            if (!ReadyForCaretLayout(true)) return;
            DocumentLine line = document.GetLineByNumber(editor.TextArea.Caret.Line);
            LineWindow state = ForGeneration(line);
            if (state != null) {
                int at = CaretAt(line);
                double shown = confirm ? Screen(state, at) : 0;
                bool move = !state.Range.Contains(at) || (state.Start > 0 && at - state.Start < Margin)
                    || (state.End < line.Length && state.End - at < Margin);
                if (move || (confirm && !(shown >= 0 && shown <= Viewport))) {
                    double screen = TargetScreen(state, at);
                    Rebuild(state, move ? Around(state, at, screen) : state.Range, at, screen);
                    if (!confirm && !state.Horizontal) QueueLayout(true);
                }
            }
            RememberCaret();
        }

        internal bool RevealRange(int start, int length) {
            if (busy || length < 0 || !ReadyForCaretLayout(true)) return false;
            if (start < 0 || start > document.TextLength || (length > 0 && start == document.TextLength)) return false;
            DocumentLine line = document.GetLineByOffset(start);
            LineWindow state = ForGeneration(line);
            if (state == null) return false;
            if (state.Horizontal) deferredCaretSync = confirmCaret = false;
            int beginning = Math.Min(start - line.Offset, line.Length);
            int finish = beginning + Math.Min(Math.Max(1, length), line.Length - beginning);
            int anchor = finish - beginning == length && editor.CaretOffset - start == length ? finish : beginning;
            double inset = state.Horizontal ? HorizontalInset : 0;
            double first = Screen(state, beginning), last = Screen(state, finish);
            if (Math.Min(first, last) >= inset && Math.Max(first, last) <= Viewport - inset) return true;
            double screen = TargetScreen(state, anchor);
            WindowRange range = Around(state, anchor, screen);
            if (state.Horizontal && finish - beginning <= MaxHorizontalWindowChars) {
                int padding = Math.Min(Margin, (MaxHorizontalWindowChars - (finish - beginning)) / 2);
                range = new WindowRange(document, line, beginning - padding, finish + Math.Min(padding, line.Length - finish));
            } else if (!state.Horizontal && finish - beginning <= VerticalCapacity(state) && (range.Start > beginning || range.End < finish))
                range = Starting(state, line, range.Start > beginning ? beginning : finish - VerticalCapacity(state));
            Rebuild(state, range, anchor, screen, anchor == beginning ? finish : beginning);
            if (!state.Horizontal) QueueLayout(true);
            return true;
        }

        internal bool InRealWindow(int offset) {
            if (!DocumentCurrent() || offset < 0 || offset >= document.TextLength) return true;
            DocumentLine line = document.GetLineByOffset(offset);
            LineWindow state = Cached(line);
            int relative = offset - line.Offset;
            return state == null || (relative >= state.Start && (relative < state.End || state.End == line.Length));
        }

        internal void AppendRealSpans(int start, int end, List<int> spans) {
            if (!DocumentCurrent()) { AppendSpan(spans, start, end); return; }
            end = Math.Min(end, document.TextLength);
            int at = Math.Max(0, start);
            while (at < end) {
                DocumentLine line = document.GetLineByOffset(at);
                int stop = Math.Min(end, line.Offset + line.TotalLength);
                int realFrom = at, realTo = stop;
                LineWindow state = Cached(line);
                if (state != null) {
                    realFrom = Math.Max(at, line.Offset + state.Start);
                    if (state.End < line.Length) realTo = Math.Min(realTo, line.Offset + state.End);
                }
                AppendSpan(spans, realFrom, realTo);
                if (stop <= at) break;
                at = stop;
            }
        }

        static void AppendSpan(List<int> spans, int from, int to) {
            if (to <= from) return;
            int count = spans.Count;
            if (count >= 2 && spans[count - 1] == from) { spans[count - 1] = to; return; }
            spans.Add(from); spans.Add(to);
        }

        const double HorizontalInset = 40;
        IScrollInfo Scroll { get { return (IScrollInfo)View; } }
        double Viewport { get { return Math.Max(1, editor.WordWrap ? Scroll.ViewportHeight : Scroll.ViewportWidth); } }
        double Origin { get { return editor.WordWrap ? View.VerticalOffset : View.HorizontalOffset; } }
        double Axis(Point point) { return editor.WordWrap ? point.Y : point.X; }
        internal static bool IsFinite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }

        double Position(VisualLine visual, int relative) {
            return Axis(visual.GetVisualPosition(visual.GetVisualColumn(relative), VisualYPosition.LineMiddle));
        }

        double Screen(LineWindow state, int relative) {
            if (!state.Range.Contains(relative)) return double.NaN;
            VisualLine visual = View.GetVisualLine(state.Line.LineNumber);
            return visual == null || visual.IsDisposed ? double.NaN : Position(visual, relative) - Origin;
        }

        double TargetScreen(LineWindow state, int at) {
            double screen = Screen(state, at), size = Viewport;
            if (state.Horizontal) return screen >= HorizontalInset && screen <= size - HorizontalInset ? screen : size / 2;
            if (!IsFinite(screen)) screen = lastCaretY;
            if (!(screen >= 0 && screen <= size)) return size / 2;
            double inset = state.RowHeight * (1 + Margin / state.CharsPerRow);
            return inset * 2 < size ? Math.Max(inset, Math.Min(size - inset, screen)) : screen;
        }

        WindowRange Around(LineWindow state, int at, double screen) {
            double bias = state.Horizontal ? 0 : (Viewport / 2 - screen) * state.CharsPerRow / state.RowHeight;
            int room = VerticalCapacity(state) / 2 - Margin;
            return Centered(state, state.Line, at + (int)Math.Round(Math.Max(-room, Math.Min(room, bias))));
        }

        int VerticalCapacity(LineWindow state) {
            if (state.Horizontal) return WindowChars;
            double height = Scroll.ViewportHeight;
            if (!IsFinite(height) || height <= 1 || !(state.RowHeight > 0) || !(state.CharsPerRow > 0)) return WindowChars;
            double needed = Math.Ceiling(height / state.RowHeight + 1) * state.CharsPerRow;
            if (!(needed > WindowChars)) return WindowChars;
            return (int)Math.Min(MaxHorizontalWindowChars, Math.Ceiling(needed) + 2 * Margin);
        }

        WindowRange Starting(LineWindow state, DocumentLine line, int start) {
            int capacity = VerticalCapacity(state);
            if (capacity <= WindowChars) return new WindowRange(document, line, start);
            capacity = Math.Min(capacity, line.Length);
            start = Math.Max(0, Math.Min(line.Length - capacity, start));
            return new WindowRange(document, line, start, start + capacity);
        }

        WindowRange Centered(LineWindow state, DocumentLine line, int center) {
            return Starting(state, line, center - VerticalCapacity(state) / 2);
        }

        void RememberCaret() {
            if (!editor.WordWrap || !View.VisualLinesValid || !ReadyForCaretLayout(true)) return;
            VisualLine visual = View.GetVisualLine(editor.TextArea.Caret.Line);
            if (visual == null || visual.IsDisposed) return;
            LineWindow state = Cached(visual.FirstDocumentLine);
            int relative = editor.TextArea.Caret.Column - 1;
            if (state == null || state.Range.Contains(relative)) lastCaretY = Position(visual, relative) - Origin;
        }

        void Install(LineWindow state, WindowRange range) {
#if PROBES
            if (state.Horizontal) HorizontalRebuilds++; else VerticalRebuilds++;
#endif
            state.Range = range;
            View.Redraw(state.Line.Offset, state.Line.Length);
        }

        void Rebuild(LineWindow state, WindowRange range, int anchor, double screen, int opposite = -1) {
            if (!DocumentCurrent() || document.IsInUpdate || state.Line.IsDeleted) return;
            bool previousBusy = busy;
            busy = true;
            try {
                Install(state, range);
                VisualLine visual = View.GetOrConstructVisualLine(state.Line);
                double position = Position(visual, Math.Max(range.Start, Math.Min(range.End, anchor)));
                double offset = position - screen;
                if (state.Horizontal && range.Contains(opposite)) {
                    double other = Position(visual, opposite);
                    double min = Math.Max(position, other) - Viewport + HorizontalInset;
                    double max = Math.Min(position, other) - HorizontalInset;
                    if (min <= max) offset = Math.Max(min, Math.Min(max, offset));
                }
                if (state.Horizontal && opposite >= 0) {
                    double left = Position(visual, range.Start), right = Position(visual, range.End) - Viewport;
                    if (left <= right) offset = Math.Max(left, Math.Min(right, offset));
                }
                if (state.Horizontal) Scroll.SetHorizontalOffset(Math.Max(0, offset));
                else Scroll.SetVerticalOffset(Math.Max(0, offset));
                View.EnsureVisualLines();
            } finally { busy = previousBusy; }
        }

        void LayoutChanged(object sender, EventArgs e) { QueueLayout(); }
        void ScrollChanged(object sender, EventArgs e) { if (!busy) horizontalPasses = 0; QueueLayout(); }

        void QueueLayout(bool confirm = false) {
            confirmCaret |= confirm;
            if (disposed || pending != null) return;
            // AvalonEdit raises VisualLinesChanged during MeasureOverride, where redraw and visual-line construction are unsafe.
            pending = View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                pending = null;
                ProcessLayout();
            }));
        }

        static Fold FoldIn(VisualLine visual, int first, int count) {
            foreach (VisualLineElement element in visual.Elements) {
                Fold fold = element as Fold;
                if (fold != null && fold.ObjectColumn >= first && fold.ObjectColumn < first + count) return fold;
            }
            return null;
        }

        static FoldElement FoldOnRow(VisualLine visual, TextLine row) {
            return FoldIn(visual, visual.GetTextLineVisualStartColumn(row), row.Length) as FoldElement;
        }
        static int ColumnAtX(VisualLine visual, double x) {
            TextLine row = visual.TextLines[0];
            CharacterHit hit = row.GetCharacterHitFromDistance(Math.Max(0, Math.Min(row.WidthIncludingTrailingWhitespace, x)));
            return Math.Max(0, Math.Min(visual.VisualLength, hit.FirstCharacterIndex));
        }
        internal static HFoldElement FoldAtX(VisualLine visual, double x) {
            return visual.TextLines.Count == 0 ? null : FoldIn(visual, ColumnAtX(visual, x), 1) as HFoldElement;
        }

        static double Distance(TextLine row, int column) {
            return row.GetDistanceFromCharacterHit(new CharacterHit(Math.Min(column, row.Length), 0));
        }

        int OffsetAt(VisualLine visual, double location, out double screen, bool foldOnly = false) {
            screen = location - Origin;
            double start, size;
            Fold fold;
            if (editor.WordWrap) {
                TextLine row = visual.GetTextLineByVisualYPosition(location);
                fold = FoldOnRow(visual, row);
                if (fold == null) {
                    if (foldOnly) return -1;
                    screen = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle) - Origin;
                    return visual.GetRelativeOffset(visual.GetVisualColumn(new Point(0, location), false));
                }
                start = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineTop);
                size = row.Height;
            } else {
                TextLine row = visual.TextLines[0];
                int column = ColumnAtX(visual, location);
                fold = FoldIn(visual, column, 1) as HFoldElement;
                if (fold == null) return foldOnly ? -1 : visual.GetRelativeOffset(column);
                start = Distance(row, column);
                size = Distance(row, column + 1) - start;
            }
            double fraction = Math.Max(0, Math.Min(1, (location - start) / Math.Max(1, size)));
            int at = fold.RelativeTextOffset + (int)Math.Round(fraction * fold.DocumentLength);
            return WindowRange.SplitsPair(document, visual.FirstDocumentLine, at) ? at - 1 : at;
        }

        bool MeasureWindow(LineWindow state, VisualLine visual) {
            var face = new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch);
            bool fresh = !face.Equals(state.Typeface) || state.FontSize != editor.FontSize || Math.Abs(state.Width - View.ActualWidth) > 0.5;
            if (!fresh && !state.Horizontal) return false;
            if (fresh && state.Typeface != null) horizontalPasses = 0;
            state.Typeface = face;
            state.FontSize = editor.FontSize;
            state.Width = View.ActualWidth;
            int first = visual.GetVisualColumn(state.Start), end = visual.GetVisualColumn(state.End);
            if (state.Horizontal) {
                TextLine text = visual.TextLines[0];
                double measured = (Distance(text, end) - Distance(text, first)) / (state.End - state.Start);
                if (!IsFinite(measured) || measured <= 0) return false;
                bool redraw = fresh && Math.Abs(state.CharWidth - measured) > state.CharWidth * 0.01;
                state.CharWidth = measured;
                return redraw;
            }
            int column = 0, chars = 0, rows = 0;
            double height = 0;
            foreach (TextLine row in visual.TextLines) {
                int next = column + row.Length;
                if (column >= first && next <= end && row.NewlineLength == 0 && FoldIn(visual, column, row.Length) == null) {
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
            return Math.Abs(oldChars - state.CharsPerRow) > 0.01 || Math.Abs(oldHeight - state.RowHeight) > 0.01;
        }

        void ProcessLayout() {
            if (busy || !DocumentCurrent()) return;
            if (document.IsInUpdate) { deferredLayout = true; return; }
            if (lastWrap != editor.WordWrap) ResetWindows();
            PruneWindows();
            bool flat = lastWrap && !previewOwnsHeight && windows.Count != 0 && document.TextLength > Threshold && !double.IsNaN(restoreLineHeight);
            if (flat != flatHeight) {
                flatHeight = flat;
                SetLineHeight(flat ? double.NaN : restoreLineHeight);
                QueueLayout(flat);
                return;
            }
            deferredLayout = false;
            busy = true;
            try {
                View.EnsureVisualLines();
                if (deferredCaretSync || confirmCaret) {
                    bool confirm = confirmCaret;
                    deferredCaretSync = confirmCaret = false;
                    SyncCaret(confirm);
                    if (!DocumentCurrent() || document.IsInUpdate) { deferredLayout = true; return; }
                }
                LayoutVisible();
                RememberCaret();
            } finally { busy = false; }
        }

        void LayoutVisible() {
            double origin = Origin, viewport = Viewport, screen = 0;
            List<LineWindow> changed = null;
            LineWindow owner = null;
            int anchor = 0;
            bool caretOwned = false, ownerIsCaret = false;
            foreach (VisualLine visual in View.VisualLines) {
                DocumentLine line = visual.FirstDocumentLine;
                if (visual.IsDisposed || line.IsDeleted || line.Length <= Threshold || visual.TextLines.Count == 0) continue;
                double first = lastWrap ? Math.Max(origin, visual.VisualTop) : origin;
                double last = Math.Min(origin + viewport, lastWrap ? visual.VisualTop + visual.Height : visual.TextLines[0].WidthIncludingTrailingWhitespace);
                if (first >= last) continue;
                LineWindow state = CurrentWindow(line);
                bool metrics = MeasureWindow(state, visual), owns = false;
                WindowRange range = state.Range;
                int caret = CaretAt(line), at;
                if (state.Horizontal) {
                    if (horizontalPasses >= MaxHorizontalPasses) return;
                    double ignored;
                    at = OffsetAt(visual, first, out ignored);
                    int right = OffsetAt(visual, last - 0.01, out ignored);
                    owns = at <= caret && caret <= right;
                    if (owns) caretOwned = true;
                    if (at < state.Start || right > state.End) {
                        int from = at - Margin, to = right + Math.Min(Margin, line.Length - right);
                        if (owns) {
                            from = Math.Min(from, caret - WindowChars / 2);
                            to = Math.Max(to, caret + Math.Min(WindowChars / 2, line.Length - caret));
                        }
                        range = new WindowRange(document, line, from, to);
                    }
                } else {
                    bool folded = FoldOnRow(visual, visual.GetTextLineByVisualYPosition(first + 0.01)) != null
                        || FoldOnRow(visual, visual.GetTextLineByVisualYPosition(last - 0.01)) != null;
                    if (!folded && !metrics) continue;
                    at = OffsetAt(visual, (first + last) / 2, out screen);
                    if (folded) {
                        range = Centered(state, line, at);
                        bool fits = (state.End - state.Start) * state.RowHeight / state.CharsPerRow >= last - first;
                        double hysteresis = Math.Min(Margin, state.CharsPerRow * 2);
                        if (fits && state.Range.Contains(at) && Math.Abs(range.Start - state.Start) < hysteresis) range = state.Range;
                    }
                    double y = Screen(state, caret);
                    if (y >= 0 && y <= viewport && (!folded || !range.Contains(caret))) {
                        range = state.Range; at = caret; screen = y;
                    }
                }
                if (!metrics && state.Range.Same(range)) continue;
                state.Range = range;
                if (owner == null || owns) {
                    owner = state;
                    ownerIsCaret = owns;
                    if (state.Horizontal && owns) {
                        anchor = caret;
                        double caretScreen = Position(visual, caret) - origin;
                        screen = caretScreen >= HorizontalInset && caretScreen <= viewport - HorizontalInset ? caretScreen : viewport / 2;
                    } else {
                        anchor = at;
                    }
                }
                if (!state.Horizontal) break;
                if (changed == null) changed = new List<LineWindow>();
                changed.Add(state);
            }
            if (owner == null) { horizontalPasses = 0; return; }
            if (changed != null) {
                horizontalPasses++;
                if (caretOwned && !ownerIsCaret) {
                    foreach (LineWindow state in changed) Install(state, state.Range);
                    View.EnsureVisualLines();
                    return;
                }
                foreach (LineWindow state in changed) if (state != owner) Install(state, state.Range);
            }
            Rebuild(owner, owner.Range, anchor, screen);
        }

        void PreviewMouse(object sender, MouseEventArgs e) {
            var down = e as MouseButtonEventArgs;
            if (e.Handled || (down == null ? e.LeftButton != MouseButtonState.Pressed : down.ChangedButton != MouseButton.Left)) return;
            UnfoldMouse(e.GetPosition(View));
        }
        void UnfoldMouse(Point point) {
            if (busy || !DocumentCurrent() || point.X < 0 || point.Y < 0
                || point.X >= View.ActualWidth || point.Y >= View.ActualHeight) return;
            if (document.IsInUpdate) { deferredCaretSync = true; return; }
            View.EnsureVisualLines();
            double y = point.Y + View.VerticalOffset;
            VisualLine visual = View.GetVisualLineFromVisualTop(y);
            if (visual == null || visual.FirstDocumentLine.Length <= Threshold || visual.TextLines.Count == 0) return;
            if (y < visual.VisualTop || y >= visual.VisualTop + visual.Height) return;
            double screen;
            int relative = OffsetAt(visual, Axis(point) + Origin, out screen, true);
            if (relative < 0) return;
            LineWindow state = CurrentWindow(visual.FirstDocumentLine);
            Rebuild(state, Centered(state, state.Line, relative), relative, screen);
        }

        void PreviewExecuted(object sender, ExecutedRoutedEventArgs e) {
            if (busy || e.Handled || !ReadyForCaretLayout(true)) return;
            SyncCaret(false);
            ICommand c = e.Command;
            bool page = c == EditingCommands.MoveUpByPage || c == EditingCommands.MoveDownByPage
                || c == EditingCommands.SelectUpByPage || c == EditingCommands.SelectDownByPage;
            if (page || c == EditingCommands.MoveUpByLine || c == EditingCommands.MoveDownByLine
                || c == EditingCommands.SelectUpByLine || c == EditingCommands.SelectDownByLine) {
                bool up = c == EditingCommands.MoveUpByLine || c == EditingCommands.SelectUpByLine
                    || c == EditingCommands.MoveUpByPage || c == EditingCommands.SelectUpByPage;
                bool select = c == EditingCommands.SelectUpByLine || c == EditingCommands.SelectDownByLine
                    || c == EditingCommands.SelectUpByPage || c == EditingCommands.SelectDownByPage;
                if (editor.WordWrap) NavigateVertical(e, up ? -1 : 1, page, select);
                else NavigateUnwrapped(e, up ? -1 : 1, page, select);
                return;
            }
            bool forward = c == EditingCommands.MoveRightByWord || c == EditingCommands.SelectRightByWord;
            if (!forward && c != EditingCommands.MoveLeftByWord && c != EditingCommands.SelectLeftByWord) return;
            DocumentLine line = document.GetLineByNumber(editor.TextArea.Caret.Line);
            if (line.Length <= Threshold) return;
            LineWindow state = CurrentWindow(line);
            if (editor.FlowDirection == FlowDirection.RightToLeft) forward = !forward;
            int target = TextUtilities.GetNextCaretPosition(document, editor.CaretOffset,
                forward ? LogicalDirection.Forward : LogicalDirection.Backward, CaretPositioningMode.WordStart);
            if (target < line.Offset || target > line.EndOffset || state.Range.Contains(target - line.Offset)) return;
            double screen = editor.WordWrap && IsFinite(lastCaretY) ? lastCaretY : Viewport / 2;
            Rebuild(state, Centered(state, line, target - line.Offset), target - line.Offset, screen);
            MoveCaret(new TextViewPosition(document.GetLocation(target)), c == EditingCommands.SelectLeftByWord || c == EditingCommands.SelectRightByWord, double.NaN);
            e.Handled = true;
        }

        void NavigateUnwrapped(ExecutedRoutedEventArgs e, int direction, bool page, bool select) {
            if (!ReadyForCaretLayout(false)) return;
            TextArea area = editor.TextArea;
            View.EnsureVisualLines();
            TextViewPosition current = area.Caret.Position;
            VisualLine visual = View.GetOrConstructVisualLine(document.GetLineByNumber(current.Line));
            TextLine row = visual.GetTextLine(current.VisualColumn, current.IsAtEndOfLine);
            double x = area.Caret.DesiredXPos;
            if (!IsFinite(x)) x = visual.GetTextLineVisualXPosition(row, current.VisualColumn);
            DocumentLine target;
            if (page) {
                double y = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle) + direction * Math.Max(1, Scroll.ViewportHeight);
                target = View.GetDocumentLineByVisualTop(Math.Max(0, y));
            } else target = direction < 0 ? visual.FirstDocumentLine.PreviousLine : visual.LastDocumentLine.NextLine;
            if (target == null || target.LineNumber == current.Line || target.Length <= Threshold) return;
            visual = View.GetOrConstructVisualLine(target);
            if (visual.TextLines.Count == 0) return;
            double screen;
            int relative = OffsetAt(visual, x, out screen, true);
            if (relative < 0) return;
            if (!(screen >= HorizontalInset && screen <= Viewport - HorizontalInset)) screen = Viewport / 2;
            LineWindow state = CurrentWindow(target);
            Rebuild(state, Centered(state, target, relative), relative, screen);
            MoveCaret(new TextViewPosition(document.GetLocation(target.Offset + relative)), select, x);
            QueueLayout(true);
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
            if (!IsFinite(x)) x = visual.GetTextLineVisualXPosition(row, current.VisualColumn);
            double y = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle) + direction * Viewport;
            if (page) {
                visual = View.GetOrConstructVisualLine(View.GetDocumentLineByVisualTop(Math.Max(0, y)));
                row = visual.GetTextLineByVisualYPosition(y);
            } else {
                int index = visual.TextLines.IndexOf(row) + direction;
                if (index < 0 || index >= visual.TextLines.Count) {
                    DocumentLine neighbor = direction < 0 ? visual.FirstDocumentLine.PreviousLine : visual.LastDocumentLine.NextLine;
                    if (neighbor == null) return;
                    visual = View.GetOrConstructVisualLine(neighbor);
                    index = direction < 0 ? visual.TextLines.Count - 1 : 0;
                }
                row = visual.TextLines[index];
            }
            if (FoldOnRow(visual, row) == null) return;
            LineWindow state = CurrentWindow(visual.FirstDocumentLine);
            if (!page) y = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineTop)
                + (direction < 0 ? row.Height - state.RowHeight / 2 : state.RowHeight / 2);
            double screenY;
            int relative = OffsetAt(visual, y, out screenY);
            if (screenY < 0 || screenY > Viewport)
                screenY = Math.Max(state.RowHeight / 2, Math.Min(Viewport - state.RowHeight / 2,
                    IsFinite(lastCaretY) ? lastCaretY : Viewport / 2));
            Rebuild(state, Around(state, relative, screenY), relative, screenY);
            visual = View.GetOrConstructVisualLine(state.Line);
            row = visual.GetTextLine(visual.GetVisualColumn(relative));
            int column = visual.GetVisualColumn(row, x, false), rowStart = visual.GetTextLineVisualStartColumn(row);
            if (column >= rowStart + row.Length && column <= visual.VisualLength) column = Math.Max(rowStart, rowStart + row.Length - 1);
            if (column <= visual.VisualLength && WindowRange.SplitsPair(document, state.Line, visual.GetRelativeOffset(column))) column--;
            MoveCaret(visual.GetTextViewPosition(column), select, x);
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
            editor.DocumentChanged -= DocumentReplaced;
            editor.TextArea.Caret.PositionChanged -= CaretChanged;
            editor.TextArea.TextEntering -= CaretChanged;
            editor.PreviewMouseDown -= PreviewMouse;
            editor.PreviewMouseMove -= PreviewMouse;
            CommandManager.RemovePreviewExecutedHandler(editor, PreviewExecuted);
            View.VisualLinesChanged -= LayoutChanged;
            View.ScrollOffsetChanged -= ScrollChanged;
            View.ElementGenerators.Remove(generator);
            View.ElementGenerators.Remove(struts);
            if (lineHeightDescriptor != null) lineHeightDescriptor.RemoveValueChanged(View, LineHeightChanged);
            TrackDocument(null);
        }
    }
}
}
