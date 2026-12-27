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

    internal static bool PrepareAnchor(SourceEditor editor, int offset, double screenY) {
        Session session = Find(editor);
        return session != null && session.PrepareVerticalAnchor(offset, screenY);
    }

    internal static bool PrepareHorizontalAnchor(SourceEditor editor, int offset) {
        Session session = Find(editor);
        return session != null && session.PrepareSideAnchor(offset);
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
        internal LinkedListNode<DocumentLine> CacheNode;
        internal WindowRange Range;
        internal int Start { get { return Range.Start; } }
        internal int End { get { return Range.End; } }
        internal double CharsPerRow, RowHeight, Width, FontSize, CharWidth, LocalCharWidth;
        internal double FoldCharsPerRow, FoldRowHeight;
        internal int Extra, MeasuredStart, MeasuredEnd;
        internal Typeface Typeface, MeasuredRunTypeface;
        internal double MeasuredRunSize;
        internal bool Horizontal, MeasuredValid;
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
        internal LineWindow Current { get { return current; } }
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
            double size = current.Horizontal ? length * current.CharWidth : Math.Ceiling(length / current.FoldCharsPerRow) * current.FoldRowHeight;
            double limit = current.Horizontal ? MaxFoldWidth : MaxFoldHeight;
            size = Session.IsFinite(size) ? Math.Max(1, Math.Min(limit, size)) : limit;
            if (current.Horizontal) return new HFoldElement(length, prefix, size, session.HorizontalLineHeight, session.HorizontalDescent);
            return new FoldElement(length, prefix, size, session.HorizontalDescent);
        }
    }

    sealed class WindowCharacters : VisualLineElementGenerator {
        internal readonly VisualLineElementGenerator Original;
        readonly WindowGenerator window;
        int next, end;
        DocumentLine bounded;

        internal WindowCharacters(VisualLineElementGenerator original, WindowGenerator window) {
            Original = original;
            this.window = window;
        }
        public override void StartGeneration(ITextRunConstructionContext context) {
            base.StartGeneration(context);
            Original.StartGeneration(context);
            LineWindow state = window.Current;
            bounded = state == null ? null : state.Line;
            if (bounded == null) return;
            next = state.Line.Offset + state.Start;
            end = state.Line.Offset + state.End;
        }
        public override int GetFirstInterestedOffset(int startOffset) {
            if (bounded == null || CurrentContext.VisualLine.LastDocumentLine != bounded)
                return Original.GetFirstInterestedOffset(startOffset);
            int start = Math.Max(startOffset, next);
            if (start >= end) return -1;
            var options = CurrentContext.TextView.Options;
            bool spaces = options.ShowSpaces, tabs = options.ShowTabs, controls = options.ShowBoxForControlCharacters;
            var text = CurrentContext.GetText(start, end - start);
            int stop = text.Offset + end - start;
            for (int i = text.Offset; i < stop; i++) {
                char c = text.Text[i];
                if (c == ' ' ? spaces : c == '\t' ? tabs : controls && char.IsControl(c))
                    return next = start + (i - text.Offset);
            }
            next = end;
            return -1;
        }
        public override VisualLineElement ConstructElement(int offset) { return Original.ConstructElement(offset); }
        public override void FinishGeneration() { bounded = null; Original.FinishGeneration(); base.FinishGeneration(); }
    }

    internal sealed class Session : IDisposable, IVisualLineTransformer {
        readonly SourceEditor editor;
        readonly WindowGenerator generator;
        readonly StrutGenerator struts;
        WindowCharacters characters;
        readonly DependencyPropertyDescriptor lineHeightDescriptor;
        readonly Action layoutCallback;
        readonly Dictionary<DocumentLine, LineWindow> windows = new Dictionary<DocumentLine, LineWindow>();
        readonly LinkedList<DocumentLine> cacheOrder = new LinkedList<DocumentLine>();
        readonly List<int> foldEdges = new List<int>();
        bool edgesValid;
        TextDocument document;
        DispatcherOperation pending;
        LineWindow changingWindow;
        int changingStart, changingEnd;
        bool changingTail;
#if PROBES
        internal int VerticalRebuilds, HorizontalRebuilds;
#endif
        bool disposed, busy, deferredLayout, deferredCaretSync, confirmCaret, lastWrap;
        internal const int MaxHorizontalPasses = 6;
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
            layoutCallback = ProcessLayout;
            restoreLineHeight = View.LineHeight;
            generator = new WindowGenerator(this);
            struts = new StrutGenerator(this);
            BringToFront();
            View.OptionChanged += CharacterOptionsChanged;
            View.LineTransformers.Add(this);
            lineHeightDescriptor = DependencyPropertyDescriptor.FromProperty(TextView.LineHeightProperty, typeof(TextView));
            if (lineHeightDescriptor != null) lineHeightDescriptor.AddValueChanged(View, LineHeightChanged);
            editor.DocumentChanged += DocumentReplaced;
            editor.CompositionStateUpdated += CompositionStateUpdated;
            editor.TextArea.Caret.PositionChanged += CaretChanged;
            editor.TextArea.TextEntering += TextEntering;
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
            var items = View.ElementGenerators;
            if (items.Count < 2 || items[0] != generator || items[1] != struts) {
                items.Remove(generator);
                items.Remove(struts);
                items.Insert(0, generator);
                items.Insert(1, struts);
            }
            BindCharacters();
        }

        void CharacterOptionsChanged(object sender, PropertyChangedEventArgs e) {
            string name = e.PropertyName;
            if (!string.IsNullOrEmpty(name) && name != "ShowSpaces" && name != "ShowTabs" && name != "ShowBoxForControlCharacters") return;
            var options = View.Options;
            if (!options.ShowSpaces && !options.ShowTabs && !options.ShowBoxForControlCharacters) UnbindCharacters();
            else BindCharacters();
        }

        void BindCharacters() {
            var items = View.ElementGenerators;
            for (int i = 0; i < items.Count; i++) {
                if (items[i].GetType().FullName != "ICSharpCode.AvalonEdit.Rendering.SingleCharacterElementGenerator") continue;
                var original = items[i];
                if (characters != null) items.Remove(characters);
                characters = new WindowCharacters(original, generator);
                int index = items.IndexOf(original);
                items.RemoveAt(index);
                items.Insert(index, characters);
                return;
            }
        }

        void UnbindCharacters() {
            if (characters == null) return;
            var items = View.ElementGenerators;
            int index = items.IndexOf(characters);
            if (index >= 0) {
                var options = View.Options;
                items.RemoveAt(index);
                if (options.ShowSpaces || options.ShowTabs || options.ShowBoxForControlCharacters)
                    items.Insert(index, characters.Original);
            }
            characters = null;
        }

        void IVisualLineTransformer.Transform(ITextRunConstructionContext context, IList<VisualLineElement> elements) {
            DocumentLine line = context.VisualLine.FirstDocumentLine;
            if (line.Length <= Threshold || !lastWrap || !DocumentCurrent()) return;
            LineWindow state = Cached(line);
            if (state == null || state.Horizontal || !(state.CharsPerRow > 0 && state.CharsPerRow < line.Length)) return;
            int stride = (int)Math.Ceiling(state.CharsPerRow);
            if (stride >= state.End - state.Start) return;
            var text = context.GetText(line.Offset + state.Start, state.End - state.Start);
            int origin = text.Offset - state.Start;
            for (int i = 0; i < elements.Count; i++) {
                VisualLineElement element = elements[i];
                if (element.DocumentLength <= stride || element.GetType() != typeof(VisualLineText)) continue;
                if (element.RelativeTextOffset < state.Start || element.RelativeTextOffset + element.DocumentLength > state.End) continue;
                int start = origin + element.RelativeTextOffset, end = start + element.DocumentLength;
                int at = start + stride;
                while (at < end) {
                    int space = text.Text.IndexOf(' ', at - 1, end - at);
                    if (space < 0) break;
                    if (char.IsLetterOrDigit(text.Text[space + 1])) {
                        element.Split(element.VisualColumn + (space + 1 - start), elements, i);
                        break;
                    }
                    at = space + 2;
                }
            }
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
            edgesValid = false;
            horizontalPasses = 0;
            lastWrap = editor.WordWrap;
        }
        void Forget(DocumentLine line) {
            LineWindow state;
            if (!windows.TryGetValue(line, out state)) return;
            windows.Remove(line);
            cacheOrder.Remove(state.CacheNode);
            edgesValid = false;
        }
        void TrimWindows(int incoming) {
            if (cacheOrder.Count + incoming <= 64 || !View.VisualLinesValid) return;
            var visuals = View.VisualLines;
            int cap = Math.Max(64, visuals.Count + 16);
            if (cacheOrder.Count + incoming <= cap) return;
            var keep = new HashSet<DocumentLine>();
            foreach (VisualLine visual in visuals) keep.Add(visual.FirstDocumentLine);
            int caret = editor.TextArea.Caret.Line;
            var node = cacheOrder.First;
            while (node != null && cacheOrder.Count + incoming > cap) {
                DocumentLine line = node.Value;
                node = node.Next;
                if (!keep.Contains(line) && (line.IsDeleted || line.LineNumber != caret)) Forget(line);
            }
        }
        void SetRange(LineWindow state, WindowRange range) { state.Range = range; edgesValid = false; }
        bool Alive(DocumentLine line) {
            return document != null && line != null && !line.IsDeleted
                && line.LineNumber >= 1 && line.LineNumber <= document.LineCount
                && Object.ReferenceEquals(document.GetLineByNumber(line.LineNumber), line);
        }
        void PruneWindows() {
            List<DocumentLine> stale = null;
            foreach (DocumentLine line in cacheOrder)
                if (!Alive(line) || line.Length <= Threshold) { if (stale == null) stale = new List<DocumentLine>(); stale.Add(line); }
            if (stale != null) foreach (DocumentLine line in stale) Forget(line);
            TrimWindows(0);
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
#if PROBES
        internal int WindowExtra(int lineNumber) { var state = Cached(lineNumber); return state == null ? -1 : state.Extra; }
#endif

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
            edgesValid = false;
            horizontalPasses = 0;
            LineWindow state = changingWindow;
            changingWindow = null;
            if (e.Offset == 0 && e.RemovalLength > 0 && e.InsertionLength == document.TextLength && windows.Count > 0) {
                ResetWindows();
                QueueLayout();
                return;
            }
            if (state == null && !changingTail) { if (windows.Count > 0 && e.RemovalLength > 0) QueueLayout(); return; }
            DocumentLine line = state == null ? document.GetLineByOffset(e.Offset) : state.Line;
            if (!Alive(line) || line.Length <= Threshold) { Forget(line); return; }
            if (state == null) {
                if (line.EndOffset == e.Offset + e.InsertionLength) CurrentWindow(line, line.Length);
            } else if (changingTail || (!state.Horizontal && changingEnd == line.EndOffset)) {
                int width = state.Horizontal ? Math.Max(HorizontalCapacity(state), state.End - state.Start) : VerticalCapacity(state, true);
                SetRange(state, new WindowRange(document, line, line.Length - width, line.Length, width));
            } else {
                SetRange(state, state.Horizontal ? new WindowRange(document, line, changingStart - line.Offset, changingEnd - line.Offset)
                    : Starting(line, changingStart - line.Offset, VerticalCapacity(state, state.Start == 0)));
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
                TrimWindows(1);
                if (target < 0) target = Math.Max(0, CaretAt(line));
                double width = View.ActualWidth > 1 ? View.ActualWidth : Math.Max(100, editor.ActualWidth);
                double space = Math.Max(1, View.WideSpaceWidth);
                state = new LineWindow { Line = line, Horizontal = !lastWrap, RowHeight = View.DefaultLineHeight,
                    CharsPerRow = Math.Max(8, width / space), CharWidth = space, LocalCharWidth = space };
                state.FoldCharsPerRow = state.CharsPerRow;
                state.FoldRowHeight = state.RowHeight;
                SetRange(state, Centered(state, line, target));
                windows.Add(line, state);
                state.CacheNode = cacheOrder.AddLast(line);
            } else if (state.CacheNode != cacheOrder.Last) {
                cacheOrder.Remove(state.CacheNode);
                cacheOrder.AddLast(state.CacheNode);
            }
            return state;
        }

        void CaretChanged(object sender, EventArgs e) { if (!busy) SyncCaret(false); }
        void TextEntering(object sender, EventArgs e) { if (!busy) SyncCaret(false, false); }
        void CompositionStateUpdated(bool composing) { if (composing && !busy) SyncCaret(true, false); }
        void SyncCaret(bool confirm, bool remember = true) {
            if (!ReadyForCaretLayout(true)) return;
            DocumentLine line = document.GetLineByNumber(editor.TextArea.Caret.Line);
            LineWindow state = line.Length > Threshold ? CurrentWindow(line) : null;
            if (state != null) {
                int at = CaretAt(line);
                bool move = !state.Range.Contains(at) || (state.Start > 0 && at - state.Start < Margin)
                    || (state.End < line.Length && state.End - at < Margin);
                if (confirm && !move && !View.VisualLinesValid) {
                    bool previousBusy = busy;
                    busy = true;
                    try { View.EnsureVisualLines(); }
                    finally { busy = previousBusy; }
                }
                double shown = confirm && !move ? Screen(state, at) : 0;
                if (move || (confirm && !(shown >= 0 && shown <= Viewport))) {
                    double screen = TargetScreen(state, at);
                    Rebuild(state, move ? Around(state, at, screen) : state.Range, at, screen);
                    if (!confirm && !state.Horizontal) QueueLayout(true);
                    remember = true;
                }
            }
            if (remember && !busy) RememberCaret();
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
            bool bothReal = state.Range.Contains(beginning) && state.Range.Contains(finish);
            if (bothReal) {
                double inset = state.Horizontal ? HorizontalInset : 0;
                double first = Screen(state, beginning), last = Screen(state, finish);
                if (Math.Min(first, last) >= inset && Math.Max(first, last) <= Viewport - inset) return true;
            }
            double screen = TargetScreen(state, anchor);
            WindowRange range;
            if (state.Horizontal && bothReal) range = state.Range;
            else if (state.Horizontal && finish - beginning <= MaxHorizontalWindowChars) {
                int padding = Math.Min(Margin, (MaxHorizontalWindowChars - (finish - beginning)) / 2);
                range = new WindowRange(document, line, beginning - padding, finish + Math.Min(padding, line.Length - finish));
            } else {
                range = Around(state, anchor, screen);
                if (!state.Horizontal && (range.Start > beginning || range.End < finish)) {
                    int width = range.End - range.Start;
                    if (finish - beginning > width) width = BaseVerticalCapacity(state, true);
                    if (finish - beginning <= width)
                        range = Starting(line, range.Start > beginning ? beginning : finish - width, width);
                }
            }
            Rebuild(state, range, anchor, screen, anchor == beginning ? finish : beginning);
            if (!state.Horizontal) QueueLayout(true);
            return true;
        }

        internal bool PrepareVerticalAnchor(int offset, double screenY) {
            if (busy || !editor.WordWrap || !DocumentCurrent() || document.IsInUpdate) return false;
            if (offset < 0 || offset > document.TextLength) return false;
            DocumentLine line = document.GetLineByOffset(offset);
            if (line.Length <= Threshold) return false;
            int relative = Math.Max(0, Math.Min(line.Length, offset - line.Offset));
            if (lastWrap != editor.WordWrap) ResetWindows();
            bool hadState = Cached(line) != null;
            LineWindow state = CurrentWindow(line, relative);
            bool inReal = offset < document.TextLength ? InRealWindow(offset) : (relative >= state.Start && state.End == line.Length);
            if (hadState && inReal) return false;
            double viewport = Viewport;
            double clamped = IsFinite(screenY) ? Math.Max(0, Math.Min(viewport, screenY)) : viewport / 2;
            WindowRange range = Around(state, relative, clamped);
            bool previousBusy = busy;
            busy = true;
            try {
                Install(state, range);
                View.EnsureVisualLines();
            } finally { busy = previousBusy; }
            return true;
        }

        internal bool PrepareSideAnchor(int offset) {
            if (busy || editor.WordWrap || !DocumentCurrent() || document.IsInUpdate) return false;
            if (offset < 0 || offset > document.TextLength) return false;
            DocumentLine line = document.GetLineByOffset(offset);
            if (line.Length <= Threshold) return false;
            int relative = Math.Max(0, Math.Min(line.Length, offset - line.Offset));
            if (lastWrap != editor.WordWrap) ResetWindows();
            bool hadState = Cached(line) != null;
            LineWindow state = CurrentWindow(line, relative);
            bool inReal = offset < document.TextLength ? InRealWindow(offset) : (relative >= state.Start && state.End == line.Length);
            if (hadState && inReal) return false;
            WindowRange range = Centered(state, line, relative);
            bool previousBusy = busy;
            busy = true;
            try {
                Install(state, range);
                View.EnsureVisualLines();
            } finally { busy = previousBusy; }
            return true;
        }

        int FirstEdgeAfter(int offset) {
            if (!edgesValid || document.IsInUpdate) {
                foldEdges.Clear();
                foreach (LineWindow state in windows.Values) {
                    DocumentLine line = state.Line;
                    if (!Alive(line) || line.Length <= Threshold) continue;
                    int start = line.Offset;
                    if (state.Start > 0) {
                        foldEdges.Add(start);
                        foldEdges.Add(start + Math.Min(line.TotalLength, state.Start));
                    }
                    if (state.End < line.Length) {
                        foldEdges.Add(start + state.End);
                        foldEdges.Add(start + line.TotalLength);
                    }
                }
                foldEdges.Sort();
                edgesValid = !document.IsInUpdate;
            }
            int left = 0, right = foldEdges.Count;
            while (left < right) {
                int mid = (left + right) / 2;
                if (foldEdges[mid] <= offset) left = mid + 1;
                else right = mid;
            }
            return left;
        }

        internal bool InRealWindow(int offset) {
            if (!DocumentCurrent() || offset < 0 || offset >= document.TextLength || windows.Count == 0) return true;
            if (!document.IsInUpdate) return (FirstEdgeAfter(offset) & 1) == 0;
            DocumentLine line = document.GetLineByOffset(offset);
            LineWindow state = Cached(line);
            int relative = offset - line.Offset;
            return state == null || (relative >= state.Start && (relative < state.End || state.End == line.Length));
        }

        internal void AppendRealSpans(int start, int end, List<int> spans) {
            if (!DocumentCurrent()) { AppendSpan(spans, start, end); return; }
            end = Math.Min(end, document.TextLength);
            int at = Math.Max(0, start);
            if (at >= end) return;
            int i = FirstEdgeAfter(at);
            if ((i & 1) != 0) at = foldEdges[i++];
            for (; i < foldEdges.Count && foldEdges[i] < end; i += 2) {
                AppendSpan(spans, at, foldEdges[i]);
                at = foldEdges[i + 1];
            }
            AppendSpan(spans, at, end);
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
            int column = visual.GetVisualColumn(relative);
            TextLine row = visual.GetTextLine(column);
            return editor.WordWrap ? visual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle)
                : visual.GetTextLineVisualXPosition(row, column);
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
            if (state.Horizontal) return Centered(state, state.Line, at);
            double bias = (Viewport / 2 - screen) * state.CharsPerRow / state.RowHeight;
            int room = BaseVerticalCapacity(state, false) / 2 - Margin;
            double center = at + Math.Round(Math.Max(-room, Math.Min(room, bias)));
            return Centered(state, state.Line, (int)Math.Max(0, Math.Min(state.Line.Length, center)));
        }

        int BaseVerticalCapacity(LineWindow state, bool edge) {
            double height = Scroll.ViewportHeight;
            if (!IsFinite(height) || height <= 1 || !(state.RowHeight > 0) || !(state.CharsPerRow > 0)) return WindowChars;
            double rows = Math.Ceiling(height / state.RowHeight) + (edge ? 2 : 1);
            double needed = Math.Ceiling(rows * state.CharsPerRow);
            return needed > WindowChars ? (int)Math.Min(state.Line.Length, needed + (edge ? 2 * Margin : 0)) : WindowChars;
        }

        int VerticalCapacity(LineWindow state, bool edge) {
            return (int)Math.Min(state.Line.Length, (long)BaseVerticalCapacity(state, edge) + state.Extra);
        }

        int HorizontalCapacity(LineWindow state) {
            double width = Scroll.ViewportWidth;
            double charWidth = state.LocalCharWidth > 0 ? state.LocalCharWidth : state.CharWidth;
            if (!IsFinite(width) || width <= 1 || !(charWidth > 0)) return WindowChars;
            return (int)Math.Min(WindowChars, 2 * Margin + Math.Ceiling(width / charWidth));
        }

        WindowRange Starting(DocumentLine line, int start, int capacity) {
            start = Math.Max(0, Math.Min(line.Length - capacity, start));
            return new WindowRange(document, line, start, start + capacity, capacity <= WindowChars ? MaxHorizontalWindowChars : capacity);
        }

        WindowRange Centered(LineWindow state, DocumentLine line, int center) {
            int capacity = state.Horizontal ? HorizontalCapacity(state) : BaseVerticalCapacity(state, true);
            if (!state.Horizontal && center > capacity / 2 && line.Length - center > capacity - capacity / 2)
                capacity = BaseVerticalCapacity(state, false);
            return Starting(line, center - capacity / 2, capacity);
        }

        void RememberCaret() {
            if (!editor.WordWrap || !View.VisualLinesValid || !ReadyForCaretLayout(true)) return;
            VisualLine visual = View.GetVisualLine(editor.TextArea.Caret.Line);
            if (visual == null || visual.IsDisposed) return;
            LineWindow state = Cached(visual.FirstDocumentLine);
            int relative = editor.TextArea.Caret.Column - 1;
            if (state == null || state.Range.Contains(relative)) lastCaretY = Position(visual, relative) - Origin;
        }

        void UpdateExtra(LineWindow state, WindowRange range) {
            int basis = BaseVerticalCapacity(state, range.Start == 0 || range.End == state.Line.Length);
            state.Extra = (int)Math.Min(4L * basis, Math.Max(0, range.End - range.Start - basis));
        }

        void Install(LineWindow state, WindowRange range) {
#if PROBES
            if (state.Horizontal) HorizontalRebuilds++; else VerticalRebuilds++;
#endif
            if (!state.Horizontal) UpdateExtra(state, range);
            SetRange(state, range);
            View.Redraw(state.Line.Offset, state.Line.Length);
        }

        static bool ShowsRange(VisualLine visual, LineWindow state) {
            if (visual == null || visual.IsDisposed || visual.FirstDocumentLine != state.Line) return false;
            Fold prefix = EdgeFold(visual, true), suffix = EdgeFold(visual, false);
            return (prefix == null ? state.Start == 0 : prefix.DocumentLength == state.Start && (prefix is HFoldElement) == state.Horizontal)
                && (suffix == null ? state.End == state.Line.Length
                    : suffix.DocumentLength == state.Line.Length - state.End && (suffix is HFoldElement) == state.Horizontal);
        }

        double FitVerticalOffset(LineWindow state, VisualLine visual, double position, double offset) {
            Fold first = EdgeFold(visual, true), last = EdgeFold(visual, false);
            double low = first == null ? 0 : visual.GetTextLineVisualYPosition(visual.GetTextLine(first.ObjectColumn), VisualYPosition.LineBottom);
            double high = last == null ? double.PositiveInfinity
                : visual.GetTextLineVisualYPosition(visual.GetTextLine(last.ObjectColumn), VisualYPosition.LineTop) - Viewport;
            if (low > high) return offset;
            double fit = Math.Max(low, Math.Min(high, offset));
            return Math.Abs(fit - offset) <= state.RowHeight && position >= fit && position <= fit + Viewport ? fit : offset;
        }

        void Rebuild(LineWindow state, WindowRange range, int anchor, double screen, int opposite = -1, bool force = false) {
            if (!DocumentCurrent() || document.IsInUpdate || !Alive(state.Line)) return;
            bool previousBusy = busy;
            busy = true;
            try {
                VisualLine visual = !force && state.Range.Same(range) && View.VisualLinesValid
                    ? View.GetVisualLine(state.Line.LineNumber) : null;
                if (!ShowsRange(visual, state)) {
                    Install(state, range);
                    visual = View.GetOrConstructVisualLine(state.Line);
                    if (!state.Horizontal && MeasureWindow(state, visual)) {
                        Install(state, range);
                        visual = View.GetOrConstructVisualLine(state.Line);
                    }
                }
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
                else Scroll.SetVerticalOffset(Math.Max(0, FitVerticalOffset(state, visual, position, offset)));
                if (!View.VisualLinesValid) View.EnsureVisualLines();
            } finally { busy = previousBusy; }
        }

        void LayoutChanged(object sender, EventArgs e) { QueueLayout(); }
        void ScrollChanged(object sender, EventArgs e) { if (!busy) horizontalPasses = 0; QueueLayout(); }

        void QueueLayout(bool confirm = false) {
            confirmCaret |= confirm;
            if (disposed || pending != null) return;
            // AvalonEdit raises VisualLinesChanged during MeasureOverride, where redraw and visual-line construction are unsafe.
            pending = View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, layoutCallback);
        }

        static Fold EdgeFold(VisualLine visual, bool prefix) {
            var elements = visual.Elements;
            int step = prefix ? 1 : -1;
            for (int i = prefix ? 0 : elements.Count - 1; i >= 0 && i < elements.Count; i += step) {
                VisualLineElement element = elements[i];
                if (element.DocumentLength == 0 || element.RelativeTextOffset >= visual.FirstDocumentLine.Length) continue;
                Fold fold = element as Fold;
                return fold != null && fold.Prefix == prefix ? fold : null;
            }
            return null;
        }

        static Fold FoldIn(VisualLine visual, int first, int count) {
            Fold fold = EdgeFold(visual, true);
            if (fold != null && fold.ObjectColumn >= first && fold.ObjectColumn < first + count) return fold;
            fold = EdgeFold(visual, false);
            return fold != null && fold.ObjectColumn >= first && fold.ObjectColumn < first + count ? fold : null;
        }

        static FoldElement FoldOnRow(VisualLine visual, TextLine row) {
            return FoldIn(visual, visual.GetTextLineVisualStartColumn(row), row.Length) as FoldElement;
        }
        static double FoldShown(VisualLine visual, bool prefix, double first, double last) {
            if (first >= last) return 0;
            FoldElement fold = EdgeFold(visual, prefix) as FoldElement;
            if (fold == null) return 0;
            TextLine row = visual.GetTextLine(fold.ObjectColumn);
            if (row != visual.GetTextLineByVisualYPosition(prefix ? first + 0.01 : last - 0.01)) return 0;
            return prefix ? Math.Min(last, visual.GetTextLineVisualYPosition(row, VisualYPosition.LineBottom)) - first
                : last - Math.Max(first, visual.GetTextLineVisualYPosition(row, VisualYPosition.LineTop));
        }
        static int CharsToFill(LineWindow state, VisualLine visual, double height, int start, int end) {
            if (height <= 0) return 0;
            double chars = state.CharsPerRow, rowHeight = state.RowHeight;
            MeasureRows(visual, visual.GetVisualColumn(start), visual.GetVisualColumn(end), ref chars, ref rowHeight);
            return (int)Math.Min(state.Line.Length, Math.Ceiling((height / rowHeight + 1) * chars));
        }
        void FillViewport(LineWindow state, int anchor, double screen) {
            DocumentLine line = state.Line;
            while (DocumentCurrent() && !document.IsInUpdate && Alive(line)) {
                VisualLine visual = View.GetVisualLine(line.LineNumber);
                if (visual == null || visual.IsDisposed || visual.TextLines.Count == 0) return;
                double origin = Origin, first = Math.Max(origin, visual.VisualTop), last = Math.Min(origin + Viewport, visual.VisualTop + visual.Height);
                double above = FoldShown(visual, true, first, last), below = FoldShown(visual, false, first, last);
                if (above <= 0 && below <= 0) return;
                int pivot = Math.Max(state.Start, Math.Min(state.End, anchor));
                int before = Math.Min(state.Start, CharsToFill(state, visual, above, state.Start, pivot));
                int after = Math.Min(line.Length - state.End, CharsToFill(state, visual, below, pivot, state.End));
                WindowRange next = new WindowRange(document, line, state.Start - before, state.End + after, line.Length);
                if (next.Same(state.Range)) return;
                Rebuild(state, next, anchor, screen);
            }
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
            if (!ShowsRange(visual, state) || visual.TextLines.Count == 0) return false;
            var elements = visual.Elements;
            int index = 0;
            while (index < elements.Count && (elements[index] is Fold || elements[index].DocumentLength == 0)) index++;
            if (index == elements.Count) return false;
            var run = elements[index].TextRunProperties;
            if (run == null) return false;
            Typeface face = state.Typeface;
            bool sameFace = face != null && face.FontFamily.Equals(editor.FontFamily) && face.Style == editor.FontStyle
                && face.Weight == editor.FontWeight && face.Stretch == editor.FontStretch;
            bool sameEditor = sameFace && state.FontSize == editor.FontSize && Math.Abs(state.Width - View.ActualWidth) <= 0.5;
            bool scaleChanged = !state.MeasuredValid || !sameEditor || !Object.Equals(run.Typeface, state.MeasuredRunTypeface)
                || run.FontRenderingEmSize != state.MeasuredRunSize;
            if (!scaleChanged && Math.Abs(state.Start - state.MeasuredStart) < Margin
                && Math.Abs(state.End - state.MeasuredEnd) < Margin) return false;
            state.MeasuredValid = false;
            int first = visual.GetVisualColumn(state.Start), end = visual.GetVisualColumn(state.End);
            bool redraw;
            if (state.Horizontal) {
                TextLine text = visual.TextLines[0];
                double measured = (Distance(text, end) - Distance(text, first)) / (state.End - state.Start);
                if (!IsFinite(measured) || measured <= 0) return false;
                state.LocalCharWidth = measured;
                redraw = scaleChanged && Math.Abs(state.CharWidth - measured) > state.CharWidth * 0.01;
                if (scaleChanged) state.CharWidth = measured;
            } else {
                double oldChars = state.CharsPerRow, oldHeight = state.RowHeight;
                if (!MeasureRows(visual, first, end, ref state.CharsPerRow, ref state.RowHeight)) return false;
                redraw = scaleChanged && (Math.Abs(state.FoldCharsPerRow - state.CharsPerRow) > 0.01 ||
                    Math.Abs(state.FoldRowHeight - state.RowHeight) > 0.01);
                if (scaleChanged) {
                    state.FoldCharsPerRow = state.CharsPerRow;
                    state.FoldRowHeight = state.RowHeight;
                } else if (Math.Abs(oldChars - state.CharsPerRow) > 0.01 || Math.Abs(oldHeight - state.RowHeight) > 0.01)
                    UpdateExtra(state, state.Range);
            }
            if (!sameEditor) {
                state.Extra = 0;
                if (face != null) horizontalPasses = 0;
            }
            if (!sameFace) state.Typeface = new Typeface(editor.FontFamily, editor.FontStyle, editor.FontWeight, editor.FontStretch);
            state.FontSize = editor.FontSize;
            state.Width = View.ActualWidth;
            state.MeasuredStart = state.Start;
            state.MeasuredEnd = state.End;
            state.MeasuredRunTypeface = run.Typeface;
            state.MeasuredRunSize = run.FontRenderingEmSize;
            state.MeasuredValid = true;
            return redraw;
        }

        static int RowOffset(VisualLine visual, int column, ref int index) {
            var elements = visual.Elements;
            while (index < elements.Count) {
                VisualLineElement element = elements[index];
                if (column < element.VisualColumn + element.VisualLength) return element.GetRelativeOffset(column);
                index++;
            }
            return visual.GetRelativeOffset(column);
        }

        static bool MeasureRows(VisualLine visual, int first, int end, ref double charsPerRow, ref double rowHeight) {
            int column = 0, chars = 0, rows = 0, index = 0;
            double height = 0;
            foreach (TextLine row in visual.TextLines) {
                if (column >= end) break;
                int next = column + row.Length;
                if (column >= first && next <= end && row.NewlineLength == 0) {
                    int at = RowOffset(visual, column, ref index);
                    int count = RowOffset(visual, next, ref index) - at;
                    if (count > 0) { chars += count; rows++; height += row.Height; }
                }
                column = next;
            }
            if (rows <= 0 || chars <= 0 || !IsFinite(height) || height <= 0) return false;
            charsPerRow = Math.Max(1, (double)chars / rows);
            rowHeight = height / rows;
            return true;
        }

        bool CaretVisibleInViewport() {
            if (!View.VisualLinesValid) return false;
            foreach (VisualLine visual in View.VisualLines) {
                if (visual.IsDisposed || visual.TextLines.Count == 0) continue;
                DocumentLine line = visual.FirstDocumentLine;
                if (line.IsDeleted) continue;
                int at = CaretAt(line);
                if (at < 0) continue;
                LineWindow state = Cached(line);
                if (state == null || !ShowsRange(visual, state) || !state.Range.Contains(at)
                    || (at == state.End && at < line.Length)) return false;
                double y = Position(visual, at) - Origin;
                return y >= 0 && y <= Viewport;
            }
            return false;
        }

        void ProcessLayout() {
            pending = null;
            if (busy || !DocumentCurrent()) return;
            if (document.IsInUpdate) { deferredLayout = true; return; }
            if (characters == null && (View.Options.ShowSpaces || View.Options.ShowTabs || View.Options.ShowBoxForControlCharacters))
                BindCharacters();
            if (lastWrap != editor.WordWrap) ResetWindows();
            PruneWindows();
            bool flat = lastWrap && !previewOwnsHeight && windows.Count != 0 && document.TextLength > Threshold && !double.IsNaN(restoreLineHeight);
            if (flat != flatHeight) {
                bool caretVisible = flat && CaretVisibleInViewport();
                flatHeight = flat;
                SetLineHeight(flat ? double.NaN : restoreLineHeight);
                QueueLayout(caretVisible);
                return;
            }
            deferredLayout = false;
            busy = true;
            try {
                if (!View.VisualLinesValid) View.EnsureVisualLines();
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
            bool caretOwned = false, ownerIsCaret = false, redraw = false;
            foreach (VisualLine visual in View.VisualLines) {
                DocumentLine line = visual.FirstDocumentLine;
                if (visual.IsDisposed || line.IsDeleted || line.Length <= Threshold || visual.TextLines.Count == 0) continue;
                double rowWidth = lastWrap ? 0 : visual.TextLines[0].WidthIncludingTrailingWhitespace;
                double first = lastWrap ? Math.Max(origin, visual.VisualTop) : origin;
                double last = Math.Min(origin + viewport, lastWrap ? visual.VisualTop + visual.Height : rowWidth);
                if (first >= last) continue;
                if (!lastWrap && horizontalPasses >= MaxHorizontalPasses) return;
                LineWindow state = CurrentWindow(line);
                bool metrics = MeasureWindow(state, visual), owns = false;
                WindowRange range = state.Range;
                int caret = CaretAt(line), at;
                double atScreen = 0;
                if (state.Horizontal) {
                    double ignored;
                    at = OffsetAt(visual, first, out atScreen);
                    int right = last >= rowWidth - 0.5 ? line.Length : OffsetAt(visual, last - 0.01, out ignored);
                    owns = at <= caret && caret <= right;
                    if (owns) caretOwned = true;
                    if (at < state.Start || right > state.End) {
                        int from = at - Margin, to = right + Math.Min(Margin, line.Length - right);
                        if (owns) {
                            int half = HorizontalCapacity(state) / 2;
                            from = Math.Min(from, caret - half);
                            to = Math.Max(to, caret + Math.Min(half, line.Length - caret));
                        }
                        double prefix = from * state.CharWidth;
                        if (prefix > first && prefix <= MaxFoldWidth) {
                            int left = (int)(first / state.CharWidth);
                            if (to - left <= MaxHorizontalWindowChars) from = left;
                        }
                        range = new WindowRange(document, line, from, to);
                    }
                } else {
                    bool folded = FoldShown(visual, true, first, last) > 0 || FoldShown(visual, false, first, last) > 0;
                    if (!folded && !metrics) continue;
                    at = OffsetAt(visual, (first + last) / 2, out screen);
                    double y = Screen(state, caret);
                    bool visibleCaret = y >= 0 && y <= viewport;
                    if (folded && (metrics || !visibleCaret || !state.Range.Contains(at))) range = Centered(state, line, at);
                    if (visibleCaret && (range.Same(state.Range) || !range.Contains(caret))) {
                        range = state.Range; at = caret; screen = y;
                    }
                }
                bool changedRange = metrics || !state.Range.Same(range);
                if (state.Horizontal && !changedRange) continue;
                if (changedRange) SetRange(state, range);
                if (owner == null || owns) {
                    owner = state;
                    redraw = changedRange;
                    ownerIsCaret = owns;
                    if (state.Horizontal && owns) {
                        anchor = caret;
                        double caretScreen = Position(visual, caret) - origin;
                        screen = caretScreen >= HorizontalInset && caretScreen <= viewport - HorizontalInset ? caretScreen : viewport / 2;
                    } else {
                        anchor = at;
                        if (state.Horizontal) screen = atScreen;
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
            if (redraw) Rebuild(owner, owner.Range, anchor, screen, force: true);
            if (!owner.Horizontal) FillViewport(owner, anchor, screen);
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
            if (rowStart + row.Length < visual.VisualLength && column >= rowStart + row.Length && column <= visual.VisualLength)
                column = Math.Max(rowStart, rowStart + row.Length - 1);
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
            editor.CompositionStateUpdated -= CompositionStateUpdated;
            editor.TextArea.Caret.PositionChanged -= CaretChanged;
            editor.TextArea.TextEntering -= TextEntering;
            editor.PreviewMouseDown -= PreviewMouse;
            editor.PreviewMouseMove -= PreviewMouse;
            CommandManager.RemovePreviewExecutedHandler(editor, PreviewExecuted);
            View.VisualLinesChanged -= LayoutChanged;
            View.ScrollOffsetChanged -= ScrollChanged;
            View.OptionChanged -= CharacterOptionsChanged;
            View.LineTransformers.Remove(this);
            UnbindCharacters();
            View.ElementGenerators.Remove(generator);
            View.ElementGenerators.Remove(struts);
            if (lineHeightDescriptor != null) lineHeightDescriptor.RemoveValueChanged(View, LineHeightChanged);
            TrackDocument(null);
        }
    }
}
}
