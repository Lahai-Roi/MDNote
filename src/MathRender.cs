using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Rendering;
namespace MDNote {
internal sealed class MathVisual {
    internal Drawing Drawing;
    internal double Width, Ascent, Descent, OffsetX;
    internal bool Error;
    internal string Source, Message;
    internal double Height { get { return Ascent + Descent; } }
}
internal sealed class IdleEviction {
    readonly Action evict;
    readonly int seconds;
    System.Windows.Threading.DispatcherTimer timer;
    int used, armPending;
#if PROBES
    internal static int DiagEvictions;
#endif
    internal IdleEviction(Action evict, int seconds) { this.evict = evict; this.seconds = seconds; }
    internal bool Armed { get { return timer != null; } }
    internal void Touch() {
        Interlocked.Exchange(ref used, 1);
        Application app = Application.Current;
        if (app == null) return;
        var dispatcher = app.Dispatcher;
        if (dispatcher.CheckAccess()) { Arm(dispatcher); return; }
        if (Interlocked.CompareExchange(ref armPending, 1, 0) != 0) return;
        QueueArm(dispatcher);
    }
    void QueueArm(System.Windows.Threading.Dispatcher dispatcher) {
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate {
            try { Arm(dispatcher); }
            finally { Interlocked.Exchange(ref armPending, 0); }
        }));
    }
    void Arm(System.Windows.Threading.Dispatcher dispatcher) {
        if (timer != null) return;
        timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, dispatcher);
        timer.Interval = TimeSpan.FromSeconds(seconds);
        timer.Tick += Tick;
        timer.Start();
    }
    void Tick(object sender, EventArgs e) { CheckNow(); }
    internal bool CheckNow() {
        if (Interlocked.Exchange(ref used, 0) != 0) return false;
        if (timer != null) { timer.Stop(); timer.Tick -= Tick; timer = null; }
#if PROBES
        DiagEvictions++;
#endif
        try { evict(); } catch (Exception) { }
        return true;
    }
}
static class MathRender {
    internal const int BlockLines = 80;
    internal const int InlineLimit = 1000;
    internal const int SourceLimit = 2000;
#if PROBES
    internal static long DiagParses, DiagRenders, DiagCacheHits;
#endif
    internal static string LastError;
    internal static bool Seen;


    internal static bool IsDollarLine(string text) {
        if (text == null) return false;
        int p = 0;
        while (p < text.Length && p < 4 && text[p] == ' ') p++;
        if (p > 3 || p + 2 > text.Length || text[p] != '$' || text[p + 1] != '$') return false;
        for (int i = p + 2; i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return false;
        return true;
    }
    internal static bool IsMathFence(string text, out char fence, out int length) {
        fence = '\0'; length = 0;
        if (text == null) return false;
        int p = 0;
        while (p < text.Length && p < 4 && text[p] == ' ') p++;
        if (p > 3 || p >= text.Length || (text[p] != '`' && text[p] != '~')) return false;
        char marker = text[p];
        int start = p;
        while (p < text.Length && text[p] == marker) p++;
        if (p - start < 3) return false;
        if (!string.Equals(text.Substring(p).Trim(), "math", StringComparison.OrdinalIgnoreCase)) return false;
        fence = marker; length = p - start;
        return true;
    }
    internal static bool OneLineDisplay(string text, out string latex) {
        latex = null;
        if (text == null) return false;
        int p = 0;
        while (p < text.Length && p < 4 && text[p] == ' ') p++;
        if (p > 3 || p + 1 >= text.Length || text[p] != '$' || text[p + 1] != '$') return false;
        string body = text.Substring(p).TrimEnd(' ', '\t');
        if (body.Length < 5 || !body.EndsWith("$$", StringComparison.Ordinal)) return false;
        string inner = body.Substring(2, body.Length - 4);
        if (inner.IndexOf("$$", StringComparison.Ordinal) >= 0) return false;
        inner = inner.Trim();
        if (inner.Length == 0) return false;
        latex = inner;
        return true;
    }
    internal struct InlineMathScan {
        internal int From, Next, EventAt;
        internal byte Kind;
    }
    internal static int InlineEnd(string text, int open, ref int budget) {
        var scan = new InlineMathScan();
        return InlineEnd(text, open, ref budget, ref scan);
    }
    internal static int InlineEnd(string text, int open, ref int budget, ref InlineMathScan scan) {
        if (open + 1 >= text.Length) return -1;
        char next = text[open + 1];
        if (next == ' ' || next == '\t' || next == '$') return -1;
        int j = open + 1;
        if (scan.Kind != 0 && open > scan.From) {
            if (scan.Kind == 1 && open < scan.EventAt) return scan.EventAt;
            if (scan.Kind == 2 && open < scan.EventAt) return -1;
            if (scan.Kind == 3 && open < scan.Next) j = Math.Max(j, scan.Next);
        }
        scan.From = open;
        int stop = Math.Min(text.Length, open + 1 + InlineLimit);
        for (; j < stop; j++) {
            budget--;
            char c = text[j];
            if (c == '\\') { j++; continue; }
            if (c != '$') continue;
            if (j + 1 < text.Length && text[j + 1] == '$') {
                scan.Kind = 2;
                scan.EventAt = scan.Next = j;
                return -1;
            }
            char before = text[j - 1];
            if (before == ' ' || before == '\t') continue;
            if (j + 1 < text.Length && text[j + 1] >= '0' && text[j + 1] <= '9') continue;
            scan.Kind = 1;
            scan.EventAt = scan.Next = j;
            return j;
        }
        scan.Kind = 3;
        scan.Next = j;
        scan.EventAt = -1;
        return -1;
    }
    internal static bool LooksSafe(string latex) {
        if (string.IsNullOrWhiteSpace(latex) || latex.Length > SourceLimit) return false;
        int depth = 0;
        for (int i = 0; i < latex.Length; i++) {
            char c = latex[i];
            if (c == '\\') { i++; continue; }
            if (c == '{') { if (++depth > 40) return false; }
            else if (c == '}') depth--;
        }
        return true;
    }


    sealed class FormulaCache<TKey, T> where T : class {
        struct Entry { internal TKey Key; internal T Value; }
        readonly Dictionary<TKey, LinkedListNode<Entry>> index = new Dictionary<TKey, LinkedListNode<Entry>>();
        readonly LinkedList<Entry> order = new LinkedList<Entry>();
        readonly int capacity;
        internal FormulaCache(int capacity) { this.capacity = capacity; }
        internal int Count { get { return index.Count; } }
        internal void Clear() { index.Clear(); order.Clear(); }
        internal bool TryGet(TKey key, out T value) {
            LinkedListNode<Entry> node;
            if (!index.TryGetValue(key, out node)) { value = null; return false; }
            if (node != order.First) { order.Remove(node); order.AddFirst(node); }
            value = node.Value.Value;
            return true;
        }
        internal void Add(TKey key, T value) {
            var entry = new Entry { Key = key, Value = value };
            if (index.Count == capacity) {
                var node = order.Last;
                index.Remove(node.Value.Key);
                order.RemoveLast();
                node.Value = entry;
                order.AddFirst(node);
            } else order.AddFirst(entry);
            index.Add(key, order.First);
        }
    }
    struct VisualKey : IEquatable<VisualKey> {
        internal string Source, Family, Size;
        internal Color Ink;
        internal bool Display;
        public bool Equals(VisualKey other) {
            return Display == other.Display && Ink == other.Ink && Source == other.Source && Family == other.Family && Size == other.Size;
        }
        public override bool Equals(object other) { return other is VisualKey && Equals((VisualKey)other); }
        public override int GetHashCode() {
            unchecked {
                int rgba = Ink.A << 24 | Ink.R << 16 | Ink.G << 8 | Ink.B;
                int hash = (Source.GetHashCode() * 31 + Family.GetHashCode()) * 31 + Size.GetHashCode();
                return (hash * 31 + rgba) * 2 + (Display ? 1 : 0);
            }
        }
    }
    const int VisualCapacity = 600;
    static readonly FormulaCache<string, object> parsed = new FormulaCache<string, object>(1024);
    static readonly FormulaCache<double, string> sizes = new FormulaCache<double, string>(VisualCapacity);
    static readonly FormulaCache<VisualKey, MathVisual> visuals = new FormulaCache<VisualKey, MathVisual>(VisualCapacity);
    internal static int CachedVisuals { get { return visuals.Count; } }
    internal static void ClearCaches() { parsed.Clear(); sizes.Clear(); visuals.Clear(); }
    internal static readonly IdleEviction Idle = new IdleEviction(ClearCaches, 300);

    internal static bool Check(string latex) {
        Idle.Touch();
        return Formula(latex) != null;
    }
    static object Formula(string latex) {
        if (!LooksSafe(latex)) return null;
        object entry;
        if (parsed.TryGet(latex, out entry)) return entry;
        try {
#if PROBES
            DiagParses++;
#endif
            entry = MathEngine.Parse(latex);
        } catch (Exception ex) {
            entry = null;
            LastError = ex.GetType().Name + ": " + ex.Message;
        }
        parsed.Add(latex, entry);
        return entry;
    }
    static Color ColorOf(Brush brush) {
        SolidColorBrush solid = brush as SolidColorBrush;
        return solid == null ? Colors.Black : solid.Color;
    }
    internal static MathVisual Get(string latex, bool display, double size, Brush foreground, string family) {
        Idle.Touch();
        if (size < 4) size = 4;
        if (size > 200) size = 200;
        Color color = ColorOf(foreground);
        string sizeText;
        if (!sizes.TryGet(size, out sizeText)) {
            sizeText = size.ToString("0.##", CultureInfo.InvariantCulture);
            sizes.Add(size, sizeText);
        }
        var key = new VisualKey { Source = latex ?? String.Empty, Family = family ?? String.Empty, Size = sizeText, Ink = color, Display = display };
        MathVisual visual;
        if (visuals.TryGet(key, out visual)) {
#if PROBES
            DiagCacheHits++;
#endif
            return visual;
        }
        object formula = Formula(latex);
        if (formula == null) visual = new MathVisual { Error = true, Source = latex, Message = LastError };
        else {
            try {
#if PROBES
                DiagRenders++;
#endif
                visual = MathEngine.Build(formula, latex, display, size, color, family);
            } catch (Exception ex) {
                visual = new MathVisual { Error = true, Source = latex, Message = ex.GetType().Name + ": " + ex.Message };
                LastError = visual.Message;
            }
        }
        visuals.Add(key, visual);
        return visual;
    }


    internal static FrameworkElement CreatePicture(string latex, bool display, double size, Brush foreground, string family, out double ascent, out double descent) {
        ascent = descent = 0;
        MathVisual visual = Get(latex, display, size, foreground, family);
        if (visual.Error || visual.Drawing == null || visual.Width <= 0 || visual.Height <= 0) return null;
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, visual.Width, visual.Height))));
        var inner = new DrawingGroup();
        inner.Transform = new TranslateTransform(visual.OffsetX, 0);
        inner.Children.Add(visual.Drawing);
        group.Children.Add(inner);
        group.Freeze();
        var picture = new Image { Source = new DrawingImage(group), Width = visual.Width, Height = visual.Height, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Focusable = false };
        ascent = visual.Ascent; descent = visual.Descent;
        return picture;
    }
}

internal sealed class MathElement : VisualLineElement {
    readonly string latex, family;
    readonly bool display;
    readonly Func<double> available;
    internal MathElement(int documentLength, string latex, bool display, string family, Func<double> available) : base(1, documentLength) {
        this.latex = latex; this.display = display; this.family = family; this.available = available;
    }
    internal string Latex { get { return latex; } }
    internal bool Display { get { return display; } }
    internal MathVisual Picture() {
        TextRunProperties properties = TextRunProperties;
        return properties == null ? null : MathRender.Get(latex, display, properties.FontRenderingEmSize, properties.ForegroundBrush, family);
    }
    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
        TextRunProperties properties = TextRunProperties;
        MathVisual visual = MathRender.Get(latex, display, properties.FontRenderingEmSize, properties.ForegroundBrush, family);
        return new MathRun(properties, visual, display, available, DocumentLength);
    }
}
internal sealed class MathRun : TextEmbeddedObject {
    readonly TextRunProperties properties;
    readonly MathVisual visual;
    readonly bool display;
    readonly Func<double> available;
    readonly FormattedText fallback;
    double slot, scale = 1;
    internal MathRun(TextRunProperties properties, MathVisual visual, bool display, Func<double> available, int documentLength) {
        this.properties = properties; this.visual = visual; this.display = display; this.available = available;
        if (visual.Error) {
            fallback = new FormattedText((display ? "$$" : "$") + visual.Source + (display ? "$$" : "$"), properties.CultureInfo, FlowDirection.LeftToRight,
                properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush);
        }
    }
    internal static double FiniteNonNegative(double v) { return double.IsNaN(v) || double.IsInfinity(v) || v < 0 ? 0 : v; }
    internal static double AvailableRoom(double remainingParagraphWidth, double view) {
        if (double.IsNaN(remainingParagraphWidth) || double.IsPositiveInfinity(remainingParagraphWidth)) return view;
        if (remainingParagraphWidth <= 2) return 0;
        return Math.Min(remainingParagraphWidth - 2, view);
    }
    internal MathVisual Visual { get { return visual; } }
    internal double Slot { get { return slot; } }
    internal double Scale { get { return scale; } }
    public override int Length { get { return 1; } }
    public override TextRunProperties Properties { get { return properties; } }
    public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
    public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakDesired; } }
    public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakDesired; } }
    public override bool HasFixedSize { get { return false; } }
    public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
        if (fallback != null) {
            scale = 1;
            slot = fallback.WidthIncludingTrailingWhitespace;
            return new TextEmbeddedObjectMetrics(slot, fallback.Height, fallback.Baseline);
        }
        double view = FiniteNonNegative(available == null ? 0 : available());
        double room = display ? AvailableRoom(remainingParagraphWidth, view) : view;
        double vw = FiniteNonNegative(visual.Width);
        double s = vw > room && room > 8 ? room / vw : 1;
        scale = s > 0 && !double.IsNaN(s) && !double.IsInfinity(s) ? s : 1;
        double drawnWidth = FiniteNonNegative(vw * scale);
        slot = FiniteNonNegative(display && room > drawnWidth ? room : drawnWidth);
        return new TextEmbeddedObjectMetrics(slot, FiniteNonNegative(visual.Height * scale), FiniteNonNegative(visual.Ascent * scale));
    }
    public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
        if (fallback != null) return new Rect(0, 0, FiniteNonNegative(slot), FiniteNonNegative(fallback.Height));
        return new Rect(0, 0, FiniteNonNegative(slot), FiniteNonNegative(visual.Height * scale));
    }
    public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) {
        if (fallback != null) { drawingContext.DrawText(fallback, new Point(origin.X, origin.Y - fallback.Baseline)); return; }
        if (visual.Drawing == null) return;
        double x = origin.X + visual.OffsetX * scale + (display ? Math.Max(0, (slot - visual.Width * scale) / 2) : 0);
        drawingContext.PushTransform(new TranslateTransform(x, origin.Y - visual.Ascent * scale));
        if (scale != 1) drawingContext.PushTransform(new ScaleTransform(scale, scale));
        drawingContext.DrawDrawing(visual.Drawing);
        if (scale != 1) drawingContext.Pop();
        drawingContext.Pop();
    }
}

// Keep WpfMath/XamlMath references behind non-inlined entry points so missing assemblies throw inside the caller's try, not while JIT-compiling it.
static class MathEngine {
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static object Parse(string latex) {
        return WpfMath.Parsers.WpfTeXFormulaParser.Instance.Parse(latex, (string)null);
    }
    sealed class Capture : XamlMath.Rendering.IElementRenderer {
        internal XamlMath.Boxes.Box Root;
        public void RenderCharacter(XamlMath.CharInfo character, double x, double y, XamlMath.Rendering.IBrush foreground) { }
        public void RenderElement(XamlMath.Boxes.Box box, double x, double y) { if (Root == null) Root = box; }
        public void RenderLine(XamlMath.Rendering.Point start, XamlMath.Rendering.Point end, XamlMath.Rendering.IBrush foreground) { }
        public void RenderRectangle(XamlMath.Rendering.Rectangle rectangle, XamlMath.Rendering.IBrush foreground) { }
        public void RenderTransformed(XamlMath.Boxes.Box box, IEnumerable<XamlMath.Rendering.Transformations.Transformation> transformations, double x, double y) { }
        public void FinishRendering() { }
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static MathVisual Build(object parsed, string latex, bool display, double size, Color color, string family) {
        var formula = (XamlMath.TexFormula)parsed;
        double scale = display ? size * 1.3 : size * 1.15;
        Brush brush = new SolidColorBrush(color);
        brush.Freeze();
        XamlMath.TexEnvironment environment = WpfMath.Rendering.WpfTeXEnvironment.Create(
            display ? XamlMath.TexStyle.Display : XamlMath.TexStyle.Text, scale, string.IsNullOrEmpty(family) ? "Segoe UI" : family, brush, null);
        var capture = new Capture();
        XamlMath.Rendering.TeXFormulaExtensions.RenderTo(formula, capture, environment, 0.0, 0.0);
        var drawing = new DrawingVisual();
        using (DrawingContext context = drawing.RenderOpen())
            WpfMath.Rendering.WpfTeXFormulaExtensions.RenderTo(formula, context, environment, scale, 0.0, 0.0);
        Rect bounds = drawing.ContentBounds;
        double width = 0, ascent = 0, descent = 0;
        if (capture.Root != null) { width = capture.Root.Width * scale; ascent = capture.Root.Height * scale; descent = capture.Root.Depth * scale; }
        var visual = new MathVisual { Source = latex };
        double offsetX = 0, offsetY = 0;
        if (!bounds.IsEmpty) {
            offsetX = Math.Max(0, -bounds.Left);
            offsetY = Math.Max(0, -bounds.Top);
            if (capture.Root == null) { ascent = Math.Max(1, bounds.Bottom * 0.75); descent = Math.Max(0, bounds.Bottom - ascent); width = bounds.Right; }
            else descent = Math.Max(descent, bounds.Bottom - ascent);
            width = Math.Max(width, bounds.Right);
        }
        offsetX = MathRun.FiniteNonNegative(offsetX);
        offsetY = MathRun.FiniteNonNegative(offsetY);
        visual.OffsetX = offsetX;
        visual.Width = MathRun.FiniteNonNegative(width + offsetX);
        visual.Ascent = MathRun.FiniteNonNegative(ascent + offsetY);
        visual.Descent = MathRun.FiniteNonNegative(descent);
        DrawingGroup group = drawing.Drawing;
        if (offsetY > 0 && group != null) {
            var shifted = new DrawingGroup();
            shifted.Transform = new TranslateTransform(0, offsetY);
            shifted.Children.Add(group);
            group = shifted;
        }
        if (group != null) {
            try { group.Freeze(); } catch (InvalidOperationException) { }
        }
        visual.Drawing = group;
        return visual;
    }
}
}
