using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Xml;
namespace MDNote {
internal sealed class SvgTheme {
    internal Dictionary<string, string> Vars = new Dictionary<string, string>();
    internal string FontFamily;
    internal double PixelsPerDip = 1.0;
}
static class SvgToWpf {
    internal const int MaxElements = 5000;
    internal const int MaxDepth = 64;
    static readonly XmlReaderSettings ReaderSettings = new XmlReaderSettings {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = true,
        IgnoreComments = true, IgnoreProcessingInstructions = true
    };
    internal static XmlReader OpenReader(string svg) {
        return XmlReader.Create(new StringReader(svg), ReaderSettings);
    }
    static bool IsText(XmlNodeType type) {
        return type == XmlNodeType.Text || type == XmlNodeType.CDATA ||
            type == XmlNodeType.Whitespace || type == XmlNodeType.SignificantWhitespace;
    }
#if PROBES
    internal static int DiagLastElements, DiagLastSkipped;
#endif

    sealed class TooManyException : Exception { }

    enum Op { Shape, Label, Push, Pop }
    struct DrawCmd {
        internal Op Kind;
        internal int Fill, Pen, Corner;
        internal Geometry Geometry;
        internal TextCollector Label;
        internal Scalar Opacity;
        internal MatrixTransform Transform;
    }
    struct Css {
        internal string Name, Raw;
    }
    struct Scalar : IEquatable<Scalar> {
        internal int Slot;
        internal double Constant;
        public static implicit operator Scalar(double number) { return new Scalar { Constant = number }; }
        internal double Get(Palette p) { return Slot == 0 ? Constant : p.Numbers[Slot]; }
        internal bool IsOne { get { return Slot == 0 && Constant == 1; } }
        public bool Equals(Scalar other) { return Slot == other.Slot && Constant.Equals(other.Constant); }
        public override int GetHashCode() { return Slot ^ Constant.GetHashCode(); }
    }
    struct Metric : IEquatable<Metric> {
        internal int Value;
        internal bool Opacity;
        internal Scalar Fallback, Factor;
        public bool Equals(Metric other) {
            return Value == other.Value && Opacity == other.Opacity && Fallback.Equals(other.Fallback) && Factor.Equals(other.Factor);
        }
        public override int GetHashCode() { return Value ^ Fallback.GetHashCode() ^ Factor.GetHashCode() ^ (Opacity ? 1 : 0); }
    }
    struct FontStep {
        internal int Parent, Value;
        internal string Name;
    }
    struct Corner {
        internal Scalar X, Y;
        internal RectangleGeometry Rect;
    }
    sealed class Template {
        internal readonly string Source;
        internal readonly Lazy<string> CompileOnce;
        internal double Width, Height;
        internal Scalar Opacity;
        internal MatrixTransform Transform;
        internal DrawCmd[] Commands;
        internal readonly List<Css> Values = new List<Css> { new Css() };
        internal readonly List<Metric> Metrics = new List<Metric> { new Metric() };
        internal readonly List<FontStep> Fonts = new List<FontStep> { new FontStep() };
        internal readonly List<PaintKey> Paints = new List<PaintKey> { new PaintKey() };
        internal readonly List<PenKey> Pens = new List<PenKey> { new PenKey() };
        internal readonly List<Corner> Corners = new List<Corner> { new Corner() };
        internal int Depth;
        internal bool DynamicGeometry;
        internal long Bytes;
        internal int Elements;
#if PROBES
        internal int Skipped;
#endif
        volatile Palette first, second;
        internal Template(string svg, int version) {
            Source = svg;
            CompileOnce = new Lazy<string>(delegate {
                try {
                    string error = Compile(this);
                    if (error == null) KeepTemplate(this, version);
                    return error;
                } finally {
                    lock (templates) if (version == generation) compiling.Remove(Source);
                }
            });
        }
        internal Palette Bind(SvgTheme theme) {
            Palette p = first;
            if (p != null && p.Matches(theme)) return p;
            Palette other = second;
            if (other != null && other.Matches(theme)) return other;
            other = new Palette(this, theme);
            if (other.KeyBytes <= 2L * Source.Length) {
                second = p;
                first = other;
            }
            return other;
        }
    }
    const int TemplateLimit = 128;
    const long TemplateBudget = 8L * 1024 * 1024;
    static readonly Dictionary<string, LinkedListNode<Template>> templates = new Dictionary<string, LinkedListNode<Template>>(StringComparer.Ordinal);
    static readonly Dictionary<string, Template> compiling = new Dictionary<string, Template>(StringComparer.Ordinal);
    static readonly LinkedList<Template> recent = new LinkedList<Template>();
    static long templateBytes;
    static int generation;

    internal static void ClearTemplates() {
        lock (templates) {
            templates.Clear();
            compiling.Clear();
            recent.Clear();
            templateBytes = 0;
            generation++;
        }
    }
    static Template FindTemplate(string svg) {
        lock (templates) {
            if (recent.First != null && object.ReferenceEquals(recent.First.Value.Source, svg)) return recent.First.Value;
            LinkedListNode<Template> node;
            if (templates.TryGetValue(svg, out node)) {
                if (node != recent.First) { recent.Remove(node); recent.AddFirst(node); }
                return node.Value;
            }
            Template t;
            if (!compiling.TryGetValue(svg, out t)) compiling.Add(svg, t = new Template(svg, generation));
            return t;
        }
    }
    static void KeepTemplate(Template t, int version) {
        t.Bytes += 6L * t.Source.Length + (t.DynamicGeometry ? 192L : 64L) * t.Commands.Length + 48L * t.Values.Count +
            64L * t.Metrics.Count + 96L * t.Fonts.Count + 320L * t.Paints.Count + 640L * t.Pens.Count + 512L * t.Corners.Count;
        if (t.Bytes > TemplateBudget) return;
        lock (templates) {
            if (generation != version) return;
            while (recent.Count >= TemplateLimit || templateBytes + t.Bytes > TemplateBudget) {
                Template last = recent.Last.Value;
                templateBytes -= last.Bytes;
                templates.Remove(last.Source);
                recent.RemoveLast();
            }
            templates.Add(t.Source, recent.AddFirst(t));
            templateBytes += t.Bytes;
        }
    }

    sealed class Ctx {
        internal readonly Template Target;
        internal readonly List<DrawCmd> Commands = new List<DrawCmd>();
        internal readonly List<KeyValuePair<string, string>> Declarations = new List<KeyValuePair<string, string>>();
        internal readonly Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.Ordinal);
        internal readonly Dictionary<Metric, int> Metrics = new Dictionary<Metric, int>();
        internal readonly Dictionary<PaintKey, int> Paints = new Dictionary<PaintKey, int>();
        internal readonly Dictionary<PenKey, int> Pens = new Dictionary<PenKey, int>();
        internal int Depth, Scoped;
        internal Ctx(Template t) { Target = t; }
        internal void Unscope(int mark) {
            if (Scoped <= mark) return;
            while (Scoped > mark) {
                Scoped--;
                Target.Values.Add(new Css { Name = string.Empty });
            }
            if (Values.Count > 0) Values.Clear();
        }
        internal void Skip() {
#if PROBES
            Target.Skipped++;
#endif
        }
        internal int Value(string raw) {
            if (raw == null) return 0;
            int slot;
            if (!Values.TryGetValue(raw, out slot)) {
                slot = Target.Values.Count;
                Values.Add(raw, slot);
                Target.Values.Add(new Css { Raw = raw });
            }
            return slot;
        }
        internal Scalar Number(string raw, Scalar fallback, bool opacity = false) {
            if (!raw.StartsWith("var(", StringComparison.Ordinal)) {
                double n = opacity ? OpacityValue(raw) : Num(raw, double.NaN);
                return double.IsNaN(n) ? fallback : (Scalar)n;
            }
            return Intern(new Metric { Value = Value(raw), Fallback = fallback, Opacity = opacity });
        }
        internal Scalar Product(Scalar a, Scalar b) {
            if (a.IsOne) return b;
            if (b.IsOne) return a;
            if (a.Slot == 0 && b.Slot == 0) return a.Constant * b.Constant;
            return Intern(new Metric { Fallback = a, Factor = b });
        }
        Scalar Intern(Metric metric) {
            int slot;
            if (!Metrics.TryGetValue(metric, out slot)) {
                slot = Target.Metrics.Count;
                Target.Metrics.Add(metric);
                Metrics.Add(metric, slot);
            }
            return new Scalar { Slot = slot };
        }
        internal void Push(Scalar opacity, Matrix matrix) {
            if (++Depth > Target.Depth) Target.Depth = Depth;
            Commands.Add(new DrawCmd { Kind = Op.Push, Opacity = opacity,
                Transform = matrix.IsIdentity ? null : Frozen(new MatrixTransform(matrix)) });
        }
        internal void Pop() {
            Depth--;
            Commands.Add(new DrawCmd { Kind = Op.Pop });
        }
    }

    struct Frame {
        internal SvgStyle Style;
        internal Matrix Matrix;
        internal bool Pushed;
        internal Scalar Opacity;
        internal int Mark;
        internal bool Scoped;
    }

    internal static Drawing Convert(string svg, SvgTheme theme, out double width, out double height, out string error) {
        width = 0; height = 0; error = null;
#if PROBES
        DiagLastElements = 0; DiagLastSkipped = 0;
#endif
        Template t = null;
        int skipped = 0;
        try {
            if (string.IsNullOrWhiteSpace(svg)) { error = "empty svg"; return null; }
            t = FindTemplate(svg);
            error = t.CompileOnce.Value;
            if (error != null) return null;
            if (theme == null) theme = new SvgTheme();
            Drawing drawing = Replay(t, t.Bind(theme), IsFinitePositive(theme.PixelsPerDip) ? theme.PixelsPerDip : 1, ref skipped);
            width = t.Width;
            height = t.Height;
            return drawing;
        } catch (TooManyException) {
            error = "too many elements";
            return null;
        } catch (Exception ex) {
            error = ex.GetType().Name + ": " + ex.Message;
            return null;
        } finally {
#if PROBES
            DiagLastElements = t == null ? 0 : t.Elements;
            DiagLastSkipped = t == null ? 0 : t.Skipped + skipped;
#endif
        }
    }

    static string Compile(Template t) {
        Ctx ctx = new Ctx(t);
        using (XmlReader reader = OpenReader(t.Source)) {
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "svg") return "no svg root";
            t.Elements = 1;
            SvgStyle rootStyle = ApplyAttributes(reader, new SvgStyle(), ctx, out t.Opacity);
            double x, y, w, h;
            bool view = ParseViewBox(reader.GetAttribute("viewBox"), out x, out y, out w, out h);
            t.Width = AttrNum(reader, "width", double.NaN);
            t.Height = AttrNum(reader, "height", double.NaN);
            if (!IsFinitePositive(t.Width)) t.Width = view ? w : 0;
            if (!IsFinitePositive(t.Height)) t.Height = view ? h : 0;
            if (!IsFinitePositive(t.Width) || !IsFinitePositive(t.Height)) return "no size";
            double sx = view ? t.Width / w : 1, sy = view ? t.Height / h : 1;
            if (!IsFinitePositive(sx)) sx = 1;
            if (!IsFinitePositive(sy)) sy = 1;
            if (view && (x != 0 || y != 0 || sx != 1 || sy != 1)) {
                Matrix fit = new Matrix(sx, 0, 0, sy, -x * sx, -y * sy);
                if (!IsFinite(fit.OffsetX) || !IsFinite(fit.OffsetY)) return "bad viewBox";
                t.Transform = Frozen(new MatrixTransform(fit));
            }
            Walk(reader, rootStyle, ctx);
        }
        t.Commands = ctx.Commands.ToArray();
        if (!t.DynamicGeometry) t.Commands = Pack(t, null);
        return null;
    }

    struct Layer {
        internal DrawingCollection Parent;
        internal double Opacity;
        internal MatrixTransform Transform;
    }
    static DrawingGroup Group(DrawingCollection children, double opacity, MatrixTransform transform) {
        DrawingGroup group = new DrawingGroup { Children = children };
        if (opacity < 1) group.Opacity = opacity;
        if (transform != null) group.Transform = transform;
        return group;
    }
    static Drawing Replay(Template t, Palette p, double dip, ref int skipped) {
        Layer[] stack = t.Depth == 0 ? null : new Layer[t.Depth];
        DrawingCollection target = t.Depth == 0 ? new DrawingCollection(p.Commands.Length) : new DrawingCollection();
        Dictionary<string, Typeface[]> faces = null;
        int depth = 0;
        foreach (DrawCmd cmd in p.Commands) {
            switch (cmd.Kind) {
                case Op.Shape:
                    Brush fill = p.Brushes[cmd.Fill];
                    Pen pen = p.Pens[cmd.Pen];
                    if (fill != null || pen != null)
                        target.Add(new GeometryDrawing(fill, pen, cmd.Geometry));
                    break;
                case Op.Label:
                    try { cmd.Label.Emit(target, p, dip, ref faces); }
                    catch (Exception) { skipped++; }
                    break;
                case Op.Push:
                    stack[depth++] = new Layer { Parent = target, Opacity = cmd.Opacity.Get(p), Transform = cmd.Transform };
                    target = new DrawingCollection();
                    break;
                case Op.Pop:
                    Layer layer = stack[--depth];
                    if (target.Count != 0) layer.Parent.Add(Group(target, layer.Opacity, layer.Transform));
                    target = layer.Parent;
                    break;
            }
        }
        return Frozen(Group(target, t.Opacity.Get(p), t.Transform));
    }
    static T Frozen<T>(T value) where T : Freezable { if (!value.IsFrozen) value.Freeze(); return value; }

    static double AttrNum(XmlReader el, string name, double fallback) { return Num(el.GetAttribute(name), fallback); }

    static double Num(string text, double fallback) {
        if (text == null) return fallback;
        string value = text.Trim();
        if (value.EndsWith("px", StringComparison.OrdinalIgnoreCase)) value = value.Substring(0, value.Length - 2).Trim();
        if (value.Length == 0 || value[value.Length - 1] == '%') return fallback;
        int index = 0;
        double result;
        return ReadNumber(value, ref index, out result) && index == value.Length ? result : fallback;
    }

    internal static bool IsFinite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
    internal static bool IsFinitePositive(double v) { return IsFinite(v) && v > 0; }

    static bool ReadNumber(string text, ref int i, out double value) {
        value = 0;
        int start = i;
        if (i == text.Length) return false;
        bool negative = text[i] == '-';
        if (negative || text[i] == '+') i++;
        int digits = 0;
        bool fraction = false, simple = true;
        double divisor = 1;
        while (i < text.Length) {
            char c = text[i];
            if (c >= '0' && c <= '9') {
                if (++digits <= 15) {
                    value = value * 10 + (c - '0');
                    if (fraction) divisor *= 10;
                }
                i++;
            } else if (c == '.') {
                if (fraction) simple = false;
                fraction = true;
                i++;
            } else if ((c == 'e' || c == 'E') && i > start) {
                simple = false;
                i++;
                if (i < text.Length && (text[i] == '-' || text[i] == '+')) i++;
            } else break;
        }
        if (digits == 0) return false;
        if (!simple || digits > 15)
            return double.TryParse(text.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && IsFinite(value);
        if (fraction) value /= divisor;
        if (negative) value = -value;
        return true;
    }

    static bool NextNumber(string text, ref int i, out double value) {
        while (i < text.Length) {
            char c = text[i];
            if (c == '-' || c == '+' || c == '.' || (c >= '0' && c <= '9')) {
                if (ReadNumber(text, ref i, out value)) return true;
            } else i++;
        }
        value = 0;
        return false;
    }

    static List<double> ParseNumbers(string text) {
        List<double> list = new List<double>();
        int i = 0;
        double value;
        while (NextNumber(text, ref i, out value)) list.Add(value);
        return list;
    }

    static bool ParseViewBox(string text, out double x, out double y, out double width, out double height) {
        x = 0; y = 0; width = 0; height = 0;
        if (text == null) return false;
        int i = 0;
        double vx, vy, w, h;
        if (!NextNumber(text, ref i, out vx) || !NextNumber(text, ref i, out vy) ||
            !NextNumber(text, ref i, out w) || !NextNumber(text, ref i, out h)) return false;
        x = vx; y = vy; width = w; height = h;
        return width > 0 && height > 0;
    }

    static bool PathNumber(string data, ref int i, bool comma, out double value) {
        while (i < data.Length && char.IsWhiteSpace(data[i])) i++;
        if (comma && i < data.Length && data[i] == ',') {
            i++;
            while (i < data.Length && char.IsWhiteSpace(data[i])) i++;
        }
        return ReadNumber(data, ref i, out value);
    }

    static bool PathPoint(string data, ref int i, bool comma, out Point point) {
        double x, y;
        point = new Point();
        if (!PathNumber(data, ref i, comma, out x) || !PathNumber(data, ref i, true, out y)) return false;
        point = new Point(x, y);
        return true;
    }

    static Geometry SimplePath(string data) {
        int i = 0, end = data.Length;
        while (i < end && char.IsWhiteSpace(data[i])) i++;
        if (i == end || data[i++] != 'M') return null;
        while (end > i && char.IsWhiteSpace(data[end - 1])) end--;
        bool close = data[end - 1] == 'Z' || data[end - 1] == 'z';
        if (close) end--;
        Point p;
        if (!PathPoint(data, ref i, false, out p)) return null;
        StreamGeometry geometry = new StreamGeometry();
        using (StreamGeometryContext path = geometry.Open()) {
            path.BeginFigure(p, true, close);
            char command = 'L';
            while (i < end) {
                while (i < end && char.IsWhiteSpace(data[i])) i++;
                if (i == end) break;
                bool repeat = !char.IsLetter(data[i]);
                if (!repeat) command = data[i++];
                if (command != 'L' && command != 'C' && command != 'Q') return null;
                if (!PathPoint(data, ref i, repeat, out p)) return null;
                if (command == 'L') path.LineTo(p, true, false);
                else {
                    Point q, r;
                    if (!PathPoint(data, ref i, true, out q)) return null;
                    if (command == 'Q') path.QuadraticBezierTo(p, q, true, false);
                    else {
                        if (!PathPoint(data, ref i, true, out r)) return null;
                        path.BezierTo(p, q, r, true, false);
                    }
                }
            }
        }
        return geometry;
    }

    static Matrix ParseTransform(string text) {
        Matrix matrix = Matrix.Identity;
        if (text == null) return matrix;
        int i = 0;
        while (i < text.Length) {
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == ',')) i++;
            int nameStart = i;
            while (i < text.Length && char.IsLetter(text[i])) i++;
            if (i == nameStart) { i++; continue; }
            string name = text.Substring(nameStart, i - nameStart);
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length || text[i] != '(') continue;
            int open = i;
            int depth = 0;
            while (i < text.Length) {
                if (text[i] == '(') depth++;
                else if (text[i] == ')') { depth--; if (depth == 0) break; }
                i++;
            }
            if (i >= text.Length) break;
            string inside = text.Substring(open + 1, i - open - 1);
            i++;
            List<double> v = ParseNumbers(inside);
            Matrix op;
            if (name == "translate") {
                op = new Matrix(1, 0, 0, 1, v.Count > 0 ? v[0] : 0, v.Count > 1 ? v[1] : 0);
            } else if (name == "scale") {
                double sx = v.Count > 0 ? v[0] : 1;
                double sy = v.Count > 1 ? v[1] : sx;
                op = new Matrix(sx, 0, 0, sy, 0, 0);
            } else if (name == "rotate") {
                double degrees = v.Count > 0 ? v[0] : 0;
                double radians = degrees * Math.PI / 180.0;
                double cos = Math.Cos(radians);
                double sin = Math.Sin(radians);
                if (v.Count >= 3) {
                    double cx = v[1], cy = v[2];
                    op = new Matrix(cos, sin, -sin, cos, cx - cos * cx + sin * cy, cy - sin * cx - cos * cy);
                } else {
                    op = new Matrix(cos, sin, -sin, cos, 0, 0);
                }
            } else if (name == "matrix") {
                if (v.Count < 6) continue;
                op = new Matrix(v[0], v[1], v[2], v[3], v[4], v[5]);
            } else {
                continue;
            }
            matrix = Matrix.Multiply(op, matrix);
        }
        return matrix;
    }

    static Matrix NestedSvgMatrix(XmlReader el) {
        double vbX, vbY, vbWidth, vbHeight;
        if (!ParseViewBox(el.GetAttribute("viewBox"), out vbX, out vbY, out vbWidth, out vbHeight)) return Matrix.Identity;
        double width = AttrNum(el, "width", 0);
        double height = AttrNum(el, "height", 0);
        if (!IsFinitePositive(width) || !IsFinitePositive(height)) return Matrix.Identity;
        double scaleX = width / vbWidth;
        double scaleY = height / vbHeight;
        double offsetX = AttrNum(el, "x", 0) - vbX * scaleX;
        double offsetY = AttrNum(el, "y", 0) - vbY * scaleY;
        if (!IsFinitePositive(scaleX) || !IsFinitePositive(scaleY) || !IsFinite(offsetX) || !IsFinite(offsetY)) return Matrix.Identity;
        return new Matrix(scaleX, 0, 0, scaleY, offsetX, offsetY);
    }

    sealed class Resolver {
        internal SvgTheme Theme;
        internal readonly Dictionary<string, string> Props = new Dictionary<string, string>();
        internal readonly Dictionary<string, Color> Colors = new Dictionary<string, Color>();
        internal readonly Dictionary<int, SolidColorBrush> Brushes = new Dictionary<int, SolidColorBrush>();
    }
    sealed class Palette {
        internal readonly Brush[] Brushes;
        internal readonly Pen[] Pens;
        internal readonly FontData[] Fonts;
        internal readonly double[] Numbers;
        internal readonly DrawCmd[] Commands;
        internal readonly long KeyBytes;
        readonly string family;
        readonly KeyValuePair<string, string>[] overrides;
        readonly IEqualityComparer<string> comparer;

        internal bool Matches(SvgTheme theme) {
            if (family != theme.FontFamily) return false;
            if (theme.Vars == null || overrides == null) return theme.Vars == null && overrides == null;
            if (overrides.Length != theme.Vars.Count || comparer != theme.Vars.Comparer) return false;
            foreach (var pair in overrides) {
                string value;
                if (!theme.Vars.TryGetValue(pair.Key, out value) || value != pair.Value) return false;
            }
            return true;
        }
        internal Palette(Template t, SvgTheme theme) {
            family = theme.FontFamily;
            if (family != null) KeyBytes = 2L * family.Length;
            if (theme.Vars != null) {
                comparer = theme.Vars.Comparer;
                overrides = new KeyValuePair<string, string>[theme.Vars.Count];
                int n = 0;
                foreach (var pair in theme.Vars) {
                    overrides[n++] = pair;
                    KeyBytes += 16L + 2L * pair.Key.Length + (pair.Value == null ? 0 : 2L * pair.Value.Length);
                }
            }
            var ctx = new Resolver { Theme = theme };
            var scopes = new List<KeyValuePair<string, string>>();
            string[] values = new string[t.Values.Count];
            for (int i = 1; i < values.Length; i++) {
                Css css = t.Values[i];
                if (css.Name == null) values[i] = ResolveValue(css.Raw, ctx, 0);
                else if (css.Raw != null) {
                    string previous;
                    ctx.Props.TryGetValue(css.Name, out previous);
                    scopes.Add(new KeyValuePair<string, string>(css.Name, previous));
                    ctx.Props[css.Name] = css.Raw;
                } else {
                    KeyValuePair<string, string> saved = scopes[scopes.Count - 1];
                    scopes.RemoveAt(scopes.Count - 1);
                    if (saved.Value == null) ctx.Props.Remove(saved.Key);
                    else ctx.Props[saved.Key] = saved.Value;
                }
            }
            Numbers = new double[t.Metrics.Count];
            for (int i = 1; i < Numbers.Length; i++) {
                Metric m = t.Metrics[i];
                double fallback = m.Fallback.Get(this);
                if (m.Value == 0) Numbers[i] = fallback * m.Factor.Get(this);
                else if (m.Opacity) {
                    double opacity = OpacityValue(values[m.Value]);
                    Numbers[i] = double.IsNaN(opacity) ? fallback : opacity;
                } else Numbers[i] = Num(values[m.Value], fallback);
            }
            Fonts = new FontData[t.Fonts.Count];
            Fonts[0].FontSize = 16;
            for (int i = 1; i < Fonts.Length; i++) {
                FontStep step = t.Fonts[i];
                FontData font = Fonts[step.Parent];
                string value = values[step.Value];
                if (value != null) {
                    switch (step.Name) {
                        case "font-size": font.FontSize = Num(value, font.FontSize); break;
                        case "font-weight": font.Bold = IsBold(value); break;
                        case "font-style": font.Italic = IsItalic(value); break;
                        case "font-family": font.FontFamily = StripQuotes(value); break;
                        case "font": ApplyFontShorthand(value, ref font); break;
                    }
                }
                Fonts[i] = font;
            }
            Brushes = new Brush[t.Paints.Count];
            for (int i = 1; i < Brushes.Length; i++) {
                PaintKey key = t.Paints[i];
                Brushes[i] = MakeBrush(values[key.Paint], key.Opacity.Get(this), values[key.Current], ctx);
            }
            Pens = new Pen[t.Pens.Count];
            for (int i = 1; i < Pens.Length; i++) {
                PenKey key = t.Pens[i];
                Pens[i] = MakePen(key, Brushes[key.Brush], key.Width.Get(this));
            }
            Commands = t.DynamicGeometry ? Pack(t, this) : t.Commands;
        }
    }
    static string ResolveValue(string raw, Resolver ctx, int depth) {
        if (raw == null) return null;
        string value = raw.Trim();
        if (depth > 8 || value.Length == 0) return null;
        if (!value.StartsWith("var(", StringComparison.Ordinal)) return value;
        string resolved;
        int close = value.LastIndexOf(')');
        if (close < 5) return null;
        string inner = value.Substring(4, close - 4);
        string name = inner;
        string fallback = null;
        int comma = FindTopLevelComma(inner);
        if (comma >= 0) { name = inner.Substring(0, comma); fallback = inner.Substring(comma + 1); }
        name = name.Trim();
        if (name.Length == 0) return null;
        if (name == "--pele-font" && ctx.Theme.FontFamily != null && ctx.Theme.FontFamily.Length > 0) resolved = ctx.Theme.FontFamily;
        else if (ctx.Theme.Vars != null && ctx.Theme.Vars.ContainsKey(name)) resolved = ctx.Theme.Vars[name];
        else if (ctx.Props.ContainsKey(name)) resolved = ctx.Props[name];
        else resolved = fallback;
        return ResolveValue(resolved, ctx, depth + 1);
    }

    static int FindTopLevelComma(string text) {
        int depth = 0;
        for (int i = 0; i < text.Length; i++) {
            if (text[i] == '(') depth++;
            else if (text[i] == ')') depth--;
            else if (text[i] == ',' && depth == 0) return i;
        }
        return -1;
    }

    static bool ResolveColor(string raw, string current, Resolver ctx, out Color color) {
        color = default(Color);
        string value = raw;
        if (string.Equals(value, "currentcolor", StringComparison.OrdinalIgnoreCase)) value = current;
        if (string.IsNullOrEmpty(value) || value.Equals("currentcolor", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("transparent", StringComparison.OrdinalIgnoreCase) || value.Equals("none", StringComparison.OrdinalIgnoreCase)) return false;
        if (ctx.Colors.TryGetValue(value, out color)) return true;
        if (!TryColorLiteral(value.ToLowerInvariant(), out color)) return false;
        ctx.Colors[value] = color;
        return true;
    }

    static bool TryColorLiteral(string text, out Color color) {
        color = Colors.Black;
        if (text.Length == 0) return false;
        if (text[0] == '#') {
            string hex = text.Substring(1);
            if (hex.Length == 3 || hex.Length == 4) {
                StringBuilder expanded = new StringBuilder();
                for (int i = 0; i < hex.Length; i++) expanded.Append(hex[i]).Append(hex[i]);
                hex = expanded.ToString();
            }
            if (hex.Length == 6) hex = "ff" + hex;
            else if (hex.Length == 8) hex = hex.Substring(6, 2) + hex.Substring(0, 6);
            if (hex.Length != 8) return false;
            uint argb;
            if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out argb)) return false;
            color = new Color { A = (byte)(argb >> 24), R = (byte)((argb >> 16) & 255), G = (byte)((argb >> 8) & 255), B = (byte)(argb & 255) };
            return true;
        }
        if (text.StartsWith("rgb(", StringComparison.Ordinal) || text.StartsWith("rgba(", StringComparison.Ordinal)) {
            int open = text.IndexOf('(');
            int close = text.LastIndexOf(')');
            if (close <= open) return false;
            string inner = text.Substring(open + 1, close - open - 1).Replace('/', ' ');
            string[] parts = inner.Split(new char[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            List<double> values = new List<double>();
            foreach (string part in parts) {
                bool percent = part.EndsWith("%", StringComparison.Ordinal);
                string token = percent ? part.Substring(0, part.Length - 1) : part;
                double number;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out number) || !IsFinite(number)) return false;
                values.Add(percent ? number * 2.55 : number);
            }
            if (values.Count < 3) return false;
            byte alpha = 255;
            if (values.Count > 3) alpha = (byte)Clamp(values[3] <= 1 ? values[3] * 255 : values[3], 0, 255);
            color = new Color { A = alpha, R = (byte)Clamp(values[0], 0, 255), G = (byte)Clamp(values[1], 0, 255), B = (byte)Clamp(values[2], 0, 255) };
            return true;
        }
        try {
            object converted = ColorConverter.ConvertFromString(text);
            if (converted is Color) { color = (Color)converted; return true; }
        } catch (Exception) { }
        return false;
    }

    static double Clamp(double value, double min, double max) { return value < min ? min : (value > max ? max : value); }

    struct FontData {
        internal double FontSize;
        internal bool Bold, Italic;
        internal string FontFamily;
    }
    sealed class SvgStyle {
        internal string Fill = "#000000";
        internal string Stroke = "none";
        internal Scalar StrokeWidth = 1;
        internal string LineCap = "butt";
        internal string LineJoin = "miter";
        internal string DashArray;
        internal Scalar FillOpacity = 1;
        internal Scalar StrokeOpacity = 1;
        internal int Font;
        internal string Anchor = "start";
        internal string Color = "#000000";
        internal bool Underline;
        internal SvgStyle Copy() { return (SvgStyle)MemberwiseClone(); }
    }

    static void ParseDeclarations(string text, Ctx ctx) {
        ctx.Declarations.Clear();
        if (text == null) return;
        string[] parts = text.Split(';');
        foreach (string part in parts) {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            string name = part.Substring(0, colon).Trim().ToLowerInvariant();
            string value = part.Substring(colon + 1).Trim();
            if (name.Length == 0 || value.Length == 0) continue;
            ctx.Declarations.Add(new KeyValuePair<string, string>(name, value));
            if (name.StartsWith("--", StringComparison.Ordinal)) {
                ctx.Target.Values.Add(new Css { Name = name, Raw = value });
                ctx.Scoped++;
                if (ctx.Values.Count > 0) ctx.Values.Clear();
            }
        }
    }

    static string StyleProperty(Ctx ctx, string name) {
        for (int i = ctx.Declarations.Count - 1; i >= 0; i--)
            if (ctx.Declarations[i].Key == name) return ctx.Declarations[i].Value;
        return null;
    }

    static double OpacityValue(string value) {
        if (value == null) return double.NaN;
        bool percent = value.EndsWith("%", StringComparison.Ordinal);
        if (percent) value = value.Substring(0, value.Length - 1).Trim();
        double number;
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) || !IsFinite(number)) return double.NaN;
        return Clamp(percent ? number / 100 : number, 0, 1);
    }

    static SvgStyle ApplyAttributes(XmlReader el, SvgStyle inherited, Ctx ctx, out Scalar opacity) {
        SvgStyle style = inherited;
        opacity = 1;
        string styleText = el.GetAttribute("style");
        ParseDeclarations(styleText, ctx);
        if (el.MoveToFirstAttribute()) {
            do {
                string name = el.Name;
                switch (name) {
                    case "opacity": opacity = ctx.Number(el.Value.Trim(), 1, true); break;
                    case "fill": case "stroke": case "stroke-width": case "stroke-linecap":
                    case "stroke-linejoin": case "stroke-dasharray": case "fill-opacity": case "stroke-opacity":
                    case "font-size": case "font-weight": case "font-style": case "font-family":
                    case "text-anchor": case "color": case "text-decoration":
                        if (style == inherited) style = inherited.Copy();
                        ApplyPresentation(name, el.Value, style, ctx);
                        break;
                }
            } while (el.MoveToNextAttribute());
            el.MoveToElement();
        }
        foreach (KeyValuePair<string, string> pair in ctx.Declarations) {
            if (pair.Key.StartsWith("--", StringComparison.Ordinal)) continue;
            if (pair.Key == "opacity") { opacity = ctx.Number(pair.Value, opacity, true); continue; }
            if (style == inherited) style = inherited.Copy();
            ApplyPresentation(pair.Key, pair.Value, style, ctx);
        }
        if (ctx.Declarations.Count == 0 && styleText != null && IsItalic(styleText)) {
            if (style == inherited) style = inherited.Copy();
            ApplyPresentation("font-style", styleText, style, ctx);
        }
        return style;
    }

    static void ApplyPresentation(string name, string raw, SvgStyle style, Ctx ctx) {
        if (name == null || raw == null) return;
        string value = raw.Trim();
        if (value.Length == 0) return;
        switch (name) {
            case "fill": style.Fill = value; break;
            case "stroke": style.Stroke = value; break;
            case "stroke-width": style.StrokeWidth = ctx.Number(value, style.StrokeWidth); break;
            case "stroke-linecap": style.LineCap = value.ToLowerInvariant(); break;
            case "stroke-linejoin": style.LineJoin = value.ToLowerInvariant(); break;
            case "stroke-dasharray": style.DashArray = value; break;
            case "fill-opacity": style.FillOpacity = ctx.Number(value, style.FillOpacity, true); break;
            case "stroke-opacity": style.StrokeOpacity = ctx.Number(value, style.StrokeOpacity, true); break;
            case "font-size": case "font-weight": case "font-style": case "font-family": case "font":
                ctx.Target.Fonts.Add(new FontStep { Name = name, Parent = style.Font, Value = ctx.Value(value) });
                style.Font = ctx.Target.Fonts.Count - 1;
                break;
            case "text-anchor": style.Anchor = value.ToLowerInvariant(); break;
            case "color": style.Color = value; break;
            case "text-decoration": style.Underline = value.IndexOf("underline", StringComparison.OrdinalIgnoreCase) >= 0; break;
            default: break;
        }
    }

    static bool IsBold(string value) {
        string lower = value.Trim().ToLowerInvariant();
        if (lower == "bold" || lower == "bolder") return true;
        if (lower == "normal" || lower == "lighter") return false;
        double weight;
        if (double.TryParse(lower, NumberStyles.Float, CultureInfo.InvariantCulture, out weight)) return weight >= 600;
        return false;
    }

    static bool IsItalic(string value) {
        string lower = value.Trim().ToLowerInvariant();
        return lower == "italic" || lower == "oblique";
    }

    static string StripQuotes(string value) {
        if (value == null) return null;
        return value.Replace("\"", string.Empty).Replace("'", string.Empty).Trim();
    }

    static void ApplyFontShorthand(string value, ref FontData style) {
        string[] tokens = value.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        int sizeIndex = -1;
        double size = double.NaN;
        for (int i = 0; i < tokens.Length; i++) {
            double parsed;
            bool unit;
            if (!TryFontSizeToken(tokens[i], out parsed, out unit)) continue;
            if (!unit && parsed >= 100 && parsed <= 900 && parsed % 100 == 0 && HasFontSizeToken(tokens, i + 1)) continue;
            sizeIndex = i;
            size = parsed;
            break;
        }
        if (sizeIndex < 0 || !IsFinitePositive(size)) return;
        style.FontSize = size;
        StringBuilder family = new StringBuilder();
        for (int i = sizeIndex + 1; i < tokens.Length; i++) {
            if (family.Length > 0) family.Append(' ');
            family.Append(tokens[i]);
        }
        if (family.Length > 0) style.FontFamily = StripQuotes(family.ToString());
        for (int i = 0; i < sizeIndex; i++) {
            string token = tokens[i].ToLowerInvariant();
            if (token == "italic" || token == "oblique") style.Italic = true;
            else if (token == "bold" || token == "bolder") style.Bold = true;
            else if (token == "normal") { style.Bold = false; style.Italic = false; }
            else {
                double weight;
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out weight) && IsFinite(weight)) style.Bold = weight >= 600;
            }
        }
    }

    static bool TryFontSizeToken(string token, out double size, out bool unit) {
        size = 0;
        unit = false;
        int slash = token.IndexOf('/');
        if (slash >= 0) { token = token.Substring(0, slash); unit = true; }
        if (token.EndsWith("px", StringComparison.OrdinalIgnoreCase)) { token = token.Substring(0, token.Length - 2); unit = true; }
        return token.Length > 0 && double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out size);
    }

    static bool HasFontSizeToken(string[] tokens, int from) {
        for (int i = from; i < tokens.Length; i++) {
            double size;
            bool unit;
            if (TryFontSizeToken(tokens[i], out size, out unit)) return true;
        }
        return false;
    }

    static readonly string[] BadFamilyNames = new string[] { "system-ui", "-apple-system", "ui-sans-serif", "ui-serif", "ui-monospace", "sans-serif", "serif", "monospace", "cursive", "fantasy" };

    static string PickFontFamily(FontData style) {
        if (style.FontFamily == null) return "Segoe UI";
        string[] parts = style.FontFamily.Split(',');
        foreach (string part in parts) {
            string name = StripQuotes(part);
            if (name.Length == 0) continue;
            bool bad = false;
            foreach (string candidate in BadFamilyNames) { if (string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase)) { bad = true; break; } }
            if (bad) continue;
            return name;
        }
        return "Segoe UI";
    }

    struct PaintKey : IEquatable<PaintKey> {
        internal int Paint, Current;
        internal Scalar Opacity;
        public bool Equals(PaintKey other) {
            return Paint == other.Paint && Current == other.Current && Opacity.Equals(other.Opacity);
        }
        public override int GetHashCode() { return Paint ^ (Current << 12) ^ Opacity.GetHashCode(); }
    }
    static int PaintSlot(string paint, Scalar opacity, SvgStyle style, Ctx ctx) {
        if (paint == "none" || opacity.Slot == 0 && opacity.Constant <= 0) return 0;
        var key = new PaintKey { Paint = ctx.Value(paint), Current = ctx.Value(style.Color), Opacity = opacity };
        int slot;
        if (!ctx.Paints.TryGetValue(key, out slot)) {
            slot = ctx.Target.Paints.Count;
            ctx.Paints.Add(key, slot);
            ctx.Target.Paints.Add(key);
        }
        return slot;
    }
    struct PenKey : IEquatable<PenKey> {
        internal int Brush;
        internal Scalar Width;
        internal PenLineCap Cap;
        internal PenLineJoin Join;
        internal string Dash;
        public bool Equals(PenKey other) {
            return Brush == other.Brush && Width.Equals(other.Width) && Cap == other.Cap && Join == other.Join && Dash == other.Dash;
        }
        public override bool Equals(object obj) { return obj is PenKey && Equals((PenKey)obj); }
        public override int GetHashCode() {
            return Brush.GetHashCode() ^ Width.GetHashCode() ^ ((int)Cap << 4) ^ (int)Join ^ (Dash == null ? 0 : Dash.GetHashCode());
        }
    }

    static int PenSlot(SvgStyle style, Ctx ctx) {
        if (style.StrokeWidth.Slot == 0 && !IsFinitePositive(style.StrokeWidth.Constant)) return 0;
        int brush = PaintSlot(style.Stroke, style.StrokeOpacity, style, ctx);
        if (brush == 0) return 0;
        PenKey key = new PenKey { Brush = brush, Width = style.StrokeWidth, Cap = MapCap(style.LineCap), Join = MapJoin(style.LineJoin), Dash = style.DashArray };
        int slot;
        if (!ctx.Pens.TryGetValue(key, out slot)) {
            slot = ctx.Target.Pens.Count;
            ctx.Pens.Add(key, slot);
            ctx.Target.Pens.Add(key);
        }
        return slot;
    }
    static Pen MakePen(PenKey key, Brush brush, double thickness) {
        if (brush == null || !IsFinitePositive(thickness)) return null;
        Pen pen = new Pen(brush, thickness);
        pen.StartLineCap = key.Cap;
        pen.EndLineCap = key.Cap;
        pen.DashCap = key.Cap;
        pen.LineJoin = key.Join;
        pen.MiterLimit = 4;
        if (key.Dash != null) {
            string dash = key.Dash.Trim();
            if (dash != "none" && dash.Length > 0) {
                List<double> numbers = ParseNumbers(dash);
                List<double> dashes = new List<double>();
                for (int i = 0; i < numbers.Count; i++) {
                    double part = numbers[i] / thickness;
                    if (!IsFinite(part) || part < 0) { dashes.Clear(); break; }
                    dashes.Add(part);
                }
                if (dashes.Count == 1) dashes.Add(dashes[0]);
                if (dashes.Count > 0) {
                    bool allZero = true;
                    for (int i = 0; i < dashes.Count; i++) if (dashes[i] > 0) { allZero = false; break; }
                    if (!allZero) pen.DashStyle = new DashStyle(dashes, 0);
                }
            }
        }
        return Frozen(pen);
    }

    static PenLineCap MapCap(string cap) {
        if (cap == "round") return PenLineCap.Round;
        if (cap == "square") return PenLineCap.Square;
        return PenLineCap.Flat;
    }

    static PenLineJoin MapJoin(string join) {
        if (join == "round") return PenLineJoin.Round;
        if (join == "bevel") return PenLineJoin.Bevel;
        return PenLineJoin.Miter;
    }

    static SolidColorBrush MakeBrush(string paint, double opacity, string current, Resolver ctx) {
        Color color;
        if (!ResolveColor(paint, current, ctx, out color)) return null;
        double alpha = color.A;
        if (opacity < 1) alpha *= Clamp(opacity, 0, 1);
        if (alpha <= 0) return null;
        byte a = (byte)Clamp(alpha, 0, 255);
        int key = (a << 24) | (color.R << 16) | (color.G << 8) | color.B;
        SolidColorBrush brush;
        if (ctx.Brushes.TryGetValue(key, out brush)) return brush;
        brush = Frozen(new SolidColorBrush(new Color { A = a, R = color.R, G = color.G, B = color.B }));
        ctx.Brushes[key] = brush;
        return brush;
    }

    static void Walk(XmlReader reader, SvgStyle rootStyle, Ctx ctx) {
        Frame[] frames = new Frame[MaxDepth + 2];
        frames[0] = new Frame { Style = rootStyle, Matrix = Matrix.Identity };
        TextCollector text = null;
        int ignored = -1;
        while (reader.Read()) {
            int depth = reader.Depth;
            XmlNodeType type = reader.NodeType;
            if (depth == 0) continue;
            if (ignored >= 0) {
                if (depth == ignored && type == XmlNodeType.EndElement) ignored = -1;
                continue;
            }
            if (type == XmlNodeType.Element) {
                bool empty = reader.IsEmptyElement;
                if (text == null && depth - 1 > MaxDepth) { if (!empty) ignored = depth; continue; }
                if (++ctx.Target.Elements > MaxElements) throw new TooManyException();
                if (text != null && depth - text.Depth > MaxDepth) { if (!empty) ignored = depth; continue; }
                if (depth == frames.Length) Array.Resize(ref frames, text.Depth + MaxDepth + 1);
                Frame parent = frames[depth - 1];
                string name = reader.LocalName;
                int mark = ctx.Scoped;
                bool open = false;
                try {
                    Scalar opacity;
                    if (text != null) {
                        if (name == "tspan") {
                            text.Flush(parent, ctx);
                            SvgStyle style = ApplyAttributes(reader, parent.Style, ctx, out opacity);
                            text.Move(reader);
                            if (!empty) {
                                frames[depth] = new Frame { Style = style, Opacity = ctx.Product(parent.Opacity, opacity), Mark = mark, Scoped = true };
                                open = true;
                            }
                            continue;
                        }
                    } else if (name == "g" || name == "svg" || name == "text") {
                        SvgStyle style = ApplyAttributes(reader, parent.Style, ctx, out opacity);
                        if (empty) {
                            if (name == "text") ctx.Skip();
                            continue;
                        }
                        Matrix matrix = ParseTransform(reader.GetAttribute("transform"));
                        if (name == "svg") matrix = Matrix.Multiply(NestedSvgMatrix(reader), matrix);
                        matrix.Append(parent.Matrix);
                        bool push = !opacity.IsOne || matrix.M11 != 1 || matrix.M22 != 1 || matrix.M12 != 0 || matrix.M21 != 0;
                        Matrix flat = push ? Matrix.Identity : matrix;
                        if (name == "text") text = new TextCollector(reader, flat.OffsetX, flat.OffsetY);
                        if (push) ctx.Push(opacity, matrix);
                        frames[depth] = new Frame { Style = style, Matrix = flat, Pushed = push, Opacity = 1, Mark = mark, Scoped = true };
                        open = true;
                        continue;
                    } else if (name == "rect" || name == "circle" || name == "ellipse" || name == "polygon" ||
                        name == "polyline" || name == "line" || name == "path") {
                        DrawShape(reader, parent, ctx);
                    } else if (name != "title" && name != "desc") ctx.Skip();
                } catch (XmlException) { throw; }
                catch (Exception) { ctx.Skip(); }
                finally { if (!open) ctx.Unscope(mark); }
                if (!empty) ignored = depth;
            } else if (type == XmlNodeType.EndElement) {
                Frame frame = frames[depth];
                try {
                    if (text != null) {
                        text.Flush(frame, ctx);
                        if (depth != text.Depth) continue;
                        TextCollector complete = text;
                        text = null;
                        if (!complete.Compile(ctx)) ctx.Skip();
                    }
                } catch (Exception) { ctx.Skip(); }
                finally {
                    if (frame.Scoped) ctx.Unscope(frame.Mark);
                    if (frame.Pushed) ctx.Pop();
                }
            } else if (text != null && IsText(type)) text.Append(reader.Value);
        }
    }

    static void DrawShape(XmlReader el, Frame parent, Ctx ctx) {
        Scalar opacity;
        SvgStyle style = ApplyAttributes(el, parent.Style, ctx, out opacity);
        int corner;
        Geometry geometry = BuildGeometry(el, ctx, out corner);
        if (geometry == null) { ctx.Skip(); return; }
        Matrix matrix = ParseTransform(el.GetAttribute("transform"));
        matrix.Append(parent.Matrix);
        if (!matrix.IsIdentity) {
            if (geometry.IsFrozen) geometry = (Geometry)geometry.Clone();
            geometry.Transform = new MatrixTransform(matrix);
        }
        Frozen(geometry);
        int fill = el.LocalName == "line" ? 0 : PaintSlot(style.Fill, style.FillOpacity, style, ctx);
        int pen = PenSlot(style, ctx);
        if (fill == 0 && pen == 0) return;
        ctx.Target.Bytes += 256;
        var cmd = new DrawCmd { Kind = Op.Shape, Geometry = geometry, Corner = corner, Fill = fill, Pen = pen };
        if (corner != 0 || ctx.Target.Pens[pen].Width.Slot != 0) ctx.Target.DynamicGeometry = true;
        if (!opacity.IsOne) ctx.Push(opacity, Matrix.Identity);
        ctx.Commands.Add(cmd);
        if (!opacity.IsOne) ctx.Pop();
    }

    static DrawCmd[] Pack(Template t, Palette p) {
        DrawCmd[] commands = p == null ? t.Commands : new DrawCmd[t.Commands.Length];
        int count = 0;
        Rect bounds = Rect.Empty;
        for (int i = 0; i < t.Commands.Length; i++) {
            DrawCmd cmd = t.Commands[i];
            if (cmd.Kind == Op.Shape) {
                if (cmd.Corner != 0) {
                    Corner corner = t.Corners[cmd.Corner];
                    RectangleGeometry rect = Round(corner.Rect.Rect, corner.X.Get(p), corner.Y.Get(p));
                    if (corner.Rect.Transform != null) rect.Transform = corner.Rect.Transform;
                    cmd.Geometry = Frozen(rect);
                }
                if (count > 0 && Merge(ref commands[count - 1], cmd, t.Pens[cmd.Pen], p, ref bounds)) continue;
            }
            commands[count++] = cmd;
        }
        if (count != commands.Length) Array.Resize(ref commands, count);
        foreach (DrawCmd cmd in commands)
            if (cmd.Geometry != null && !cmd.Geometry.IsFrozen) cmd.Geometry.Freeze();
        return commands;
    }
    static bool Nonzero(Geometry geometry) {
        StreamGeometry stream = geometry as StreamGeometry;
        if (stream != null) return stream.FillRule == FillRule.Nonzero;
        PathGeometry path = geometry as PathGeometry;
        return path != null && path.FillRule == FillRule.Nonzero;
    }
    static bool Merge(ref DrawCmd last, DrawCmd cmd, PenKey pen, Palette p, ref Rect batchBounds) {
        if (last.Kind != Op.Shape || last.Fill != cmd.Fill || last.Pen != cmd.Pen) return false;
        if (cmd.Fill != 0 && (Nonzero(last.Geometry) || Nonzero(cmd.Geometry))) return false;
        GeometryGroup batch = last.Geometry as GeometryGroup;
        Rect bounds = batch == null ? last.Geometry.Bounds : batchBounds;
        Rect next = cmd.Geometry.Bounds;
        if (bounds.IsEmpty || next.IsEmpty) return false;
        Rect padded = next;
        double margin = Math.Max(0, pen.Width.Get(p)) * (pen.Join == PenLineJoin.Miter ? 4 : 2);
        if (!IsFinite(margin)) return false;
        padded.Inflate(margin, margin);
        if (bounds.IntersectsWith(padded)) return false;
        if (batch == null) {
            batch = new GeometryGroup();
            batch.Children.Add(last.Geometry);
            last.Geometry = batch;
        }
        batch.Children.Add(cmd.Geometry);
        bounds.Union(next);
        batchBounds = bounds;
        return true;
    }

    static RectangleGeometry Round(Rect rect, double rx, double ry) {
        if (double.IsNaN(rx) && double.IsNaN(ry)) return new RectangleGeometry(rect);
        if (double.IsNaN(rx)) rx = ry;
        if (double.IsNaN(ry)) ry = rx;
        return new RectangleGeometry(rect, Clamp(rx, 0, rect.Width / 2), Clamp(ry, 0, rect.Height / 2));
    }
    static Geometry BuildGeometry(XmlReader el, Ctx ctx, out int corner) {
        corner = 0;
        string name = el.LocalName;
        if (name == "rect") {
            double x = AttrNum(el, "x", 0);
            double y = AttrNum(el, "y", 0);
            double width = AttrNum(el, "width", 0);
            double height = AttrNum(el, "height", 0);
            if (!(width > 0) || !(height > 0)) return null;
            Scalar rx = AttrNum(el, "rx", double.NaN);
            Scalar ry = AttrNum(el, "ry", double.NaN);
            string styleRadius = StyleProperty(ctx, "rx");
            if (styleRadius != null) rx = ctx.Number(styleRadius, rx);
            string styleRadiusY = StyleProperty(ctx, "ry");
            if (styleRadiusY != null) ry = ctx.Number(styleRadiusY, ry);
            Rect rect = new Rect(x, y, width, height);
            if (rx.Slot == 0 && ry.Slot == 0) return Round(rect, rx.Constant, ry.Constant);
            RectangleGeometry shape = new RectangleGeometry(rect);
            corner = ctx.Target.Corners.Count;
            ctx.Target.Corners.Add(new Corner { X = rx, Y = ry, Rect = shape });
            return shape;
        }
        if (name == "circle") {
            double r = AttrNum(el, "r", 0);
            if (!(r > 0)) return null;
            return new EllipseGeometry(new Point(AttrNum(el, "cx", 0), AttrNum(el, "cy", 0)), r, r);
        }
        if (name == "ellipse") {
            double rx = AttrNum(el, "rx", 0);
            double ry = AttrNum(el, "ry", 0);
            if (!(rx > 0) || !(ry > 0)) return null;
            return new EllipseGeometry(new Point(AttrNum(el, "cx", 0), AttrNum(el, "cy", 0)), rx, ry);
        }
        if (name == "line") {
            return new LineGeometry(new Point(AttrNum(el, "x1", 0), AttrNum(el, "y1", 0)),
                new Point(AttrNum(el, "x2", 0), AttrNum(el, "y2", 0)));
        }
        if (name == "polygon" || name == "polyline") {
            string points = el.GetAttribute("points");
            int i = 0;
            double x, y, nextX, nextY;
            if (points == null || !NextNumber(points, ref i, out x) || !NextNumber(points, ref i, out y) ||
                !NextNumber(points, ref i, out nextX) || !NextNumber(points, ref i, out nextY)) return null;
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open()) {
                context.BeginFigure(new Point(x, y), name == "polygon", name == "polygon");
                do { context.LineTo(new Point(nextX, nextY), true, false); }
                while (NextNumber(points, ref i, out nextX) && NextNumber(points, ref i, out nextY));
            }
            return geometry;
        }
        if (name == "path") {
            string data = el.GetAttribute("d");
            if (string.IsNullOrWhiteSpace(data)) return null;
            try {
                return SimplePath(data) ?? Geometry.Parse(data);
            } catch (Exception) {
                return null;
            }
        }
        return null;
    }

    sealed class TextCollector {
        readonly List<TextRun> runs = new List<TextRun>();
        readonly double anchorX, anchorY, dx, dy, translateX, translateY;
        volatile Layout cached;
        internal readonly int Depth;
        string plain;
        StringBuilder parts;
        double X = double.NaN, Y = double.NaN, Dx, Dy;
        internal TextCollector(XmlReader el, double tx, double ty) {
            Depth = el.Depth;
            translateX = tx; translateY = ty;
            anchorX = AttrNum(el, "x", double.NaN);
            anchorY = AttrNum(el, "y", double.NaN);
            dx = AttrNum(el, "dx", 0);
            dy = AttrNum(el, "dy", double.NaN);
        }
        internal void Move(XmlReader el) {
            double x = AttrNum(el, "x", double.NaN), y = AttrNum(el, "y", double.NaN);
            if (!double.IsNaN(x)) X = x;
            if (!double.IsNaN(y)) Y = y;
            Dx += AttrNum(el, "dx", 0);
            Dy += AttrNum(el, "dy", 0);
        }
        internal void Append(string value) {
            if (value.Length == 0) return;
            if (plain == null) { plain = value; return; }
            if (parts == null) parts = new StringBuilder(plain);
            parts.Append(value);
        }
        internal void Flush(Frame frame, Ctx ctx) {
            if (plain == null) return;
            runs.Add(new TextRun(parts == null ? plain : parts.ToString(), X, Y, Dx, Dy, frame.Style, frame.Opacity) {
                Fill = PaintSlot(frame.Style.Fill, frame.Style.FillOpacity, frame.Style, ctx)
            });
            plain = null;
            parts = null;
            X = Y = double.NaN;
            Dx = Dy = 0;
        }
        internal bool Compile(Ctx ctx) {
            PruneWhitespaceRuns(runs);
            if (runs.Count == 0) return false;
            foreach (TextRun run in runs)
                ctx.Target.Bytes += 640L + 32L * run.Text.Length;
            ctx.Commands.Add(new DrawCmd { Kind = Op.Label, Label = this });
            return true;
        }
        bool Matches(Layout layout, Palette p, double dip) {
            if (layout == null || layout.Dip != dip) return false;
            for (int i = 0; i < runs.Count; i++) {
                FontData old = layout.Parts[i].Font, font = p.Fonts[runs[i].Style.Font];
                if (old.FontSize != font.FontSize || old.Bold != font.Bold || old.Italic != font.Italic ||
                    old.FontFamily != font.FontFamily) return false;
            }
            return true;
        }
        internal void Emit(DrawingCollection target, Palette p, double dip, ref Dictionary<string, Typeface[]> faces) {
            Layout layout = cached;
            if (!Matches(layout, p, dip)) {
                if (faces == null) faces = new Dictionary<string, Typeface[]>();
                layout = Shape(p, dip, faces);
                cached = layout;
            }
            for (int i = 0; i < runs.Count; i++) {
                TextRun run = runs[i];
                Brush brush = p.Brushes[run.Fill];
                Part part = layout.Parts[i];
                if (brush == null || !IsFinite(part.X) || !IsFinite(part.Y)) continue;
                double opacity = run.Opacity.Get(p);
                DrawingGroup wrapper = opacity < 1 || part.Glyphs == null ? new DrawingGroup() : null;
                if (part.Glyphs == null) {
                    if (faces == null) faces = new Dictionary<string, Typeface[]>();
                    FormattedText formatted = Format(run.Text, part.Font, dip, faces, brush);
                    if (formatted == null) continue;
                    if (run.Style.Underline) formatted.SetTextDecorations(TextDecorations.Underline);
                    using (DrawingContext dc = wrapper.Open()) dc.DrawText(formatted, new Point(part.X, part.Y));
                } else {
                    DrawingCollection output = wrapper == null ? target : wrapper.Children;
                    foreach (GlyphRun glyph in part.Glyphs) output.Add(new GlyphRunDrawing(brush, glyph));
                }
                if (wrapper != null) {
                    if (opacity < 1) wrapper.Opacity = opacity;
                    target.Add(wrapper);
                }
            }
        }
        Layout Shape(Palette p, double dip, Dictionary<string, Typeface[]> faces) {
            Part[] parts = new Part[runs.Count];
            FormattedText[] formatted = new FormattedText[runs.Count];
            int first = 0;
            double x = double.IsNaN(anchorX) ? 0 : anchorX;
            double y = double.IsNaN(anchorY) ? 0 : anchorY;
            for (int i = 0; i < runs.Count; i++) {
                TextRun run = runs[i];
                if (i > 0 && (run.HasX || run.HasY)) {
                    ApplyAnchor(parts, first, i - 1);
                    first = i;
                }
                if (run.HasX) x = run.X;
                if (run.HasY) y = run.Y;
                x += run.Dx;
                y += run.Dy;
                if (i == 0) {
                    x += dx;
                    if (!double.IsNaN(dy)) y += dy;
                }
                FontData font = p.Fonts[run.Style.Font];
                FormattedText text = Format(run.Text, font, dip, faces, Brushes.Black);
                formatted[i] = text;
                double width = text == null ? 0 : text.WidthIncludingTrailingWhitespace;
                parts[i] = new Part { Font = font, X = x, Y = y - (text == null ? 0 : text.Baseline), Width = width };
                x += width;
            }
            ApplyAnchor(parts, first, runs.Count - 1);
            for (int i = 0; i < parts.Length; i++) {
                parts[i].X += translateX;
                parts[i].Y += translateY;
                if (formatted[i] == null || runs[i].Style.Underline || !IsFinite(parts[i].X) || !IsFinite(parts[i].Y)) continue;
                DrawingGroup shaped = new DrawingGroup();
                using (DrawingContext dc = shaped.Open()) dc.DrawText(formatted[i], new Point(parts[i].X, parts[i].Y));
                DrawingCollection children = shaped.Children;
                GlyphRun[] glyphs = new GlyphRun[children.Count];
                for (int j = 0; j < glyphs.Length; j++) {
                    GlyphRunDrawing glyph = children[j] as GlyphRunDrawing;
                    if (glyph == null || glyph.GlyphRun == null || glyph.ForegroundBrush != Brushes.Black) { glyphs = null; break; }
                    glyphs[j] = glyph.GlyphRun;
                }
                parts[i].Glyphs = glyphs;
            }
            return new Layout { Dip = dip, Parts = parts };
        }
        void ApplyAnchor(Part[] parts, int first, int last) {
            string anchor = runs[first].Style.Anchor;
            if (anchor != "middle" && anchor != "end") return;
            double total = parts[last].X + parts[last].Width - parts[first].X;
            double shift = anchor == "middle" ? -total / 2 : -total;
            for (int i = first; i <= last; i++) parts[i].X += shift;
        }
    }

    static void PruneWhitespaceRuns(List<TextRun> runs) {
        for (int i = runs.Count - 1; i >= 0; i--) {
            TextRun run = runs[i];
            if (run.Text.Trim().Length != 0) continue;
            TextRun next = i + 1 < runs.Count ? runs[i + 1] : null;
            if (next == null || next.HasX || next.HasY || next.Dy != 0) { runs.RemoveAt(i); continue; }
            run.Text = " ";
        }
        while (runs.Count > 0 && runs[0].Text.Trim().Length == 0) runs.RemoveAt(0);
    }

    sealed class Layout {
        internal double Dip;
        internal Part[] Parts;
    }
    struct Part {
        internal FontData Font;
        internal double X, Y, Width;
        internal GlyphRun[] Glyphs;
    }

    sealed class TextRun {
        internal string Text;
        internal double X, Y, Dx, Dy;
        internal Scalar Opacity;
        internal int Fill;
        internal bool HasX, HasY;
        internal SvgStyle Style;
        internal TextRun(string text, double x, double y, double dx, double dy, SvgStyle style, Scalar opacity) {
            Text = text; X = x; Y = y; Dx = dx; Dy = dy; Style = style; Opacity = opacity;
            HasX = !double.IsNaN(x); HasY = !double.IsNaN(y);
        }
    }

    static Typeface Face(FontData style, Dictionary<string, Typeface[]> cache, bool fallback) {
        string key = fallback ? string.Empty : style.FontFamily ?? string.Empty;
        Typeface[] faces;
        if (!cache.TryGetValue(key, out faces)) cache[key] = faces = new Typeface[4];
        int index = (style.Italic ? 1 : 0) | (style.Bold ? 2 : 0);
        if (faces[index] == null) {
            FontStyle fontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal;
            FontWeight weight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
            string family = fallback ? "Segoe UI" : PickFontFamily(style);
            faces[index] = new Typeface(new FontFamily(family), fontStyle, weight, FontStretches.Normal);
        }
        return faces[index];
    }

    static FormattedText Format(string text, FontData font, double dip, Dictionary<string, Typeface[]> faces, Brush brush) {
        double size = IsFinitePositive(font.FontSize) ? font.FontSize : 16;
        try {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Face(font, faces, false), size, brush, null, TextFormattingMode.Ideal, dip);
        } catch (Exception) {
            try {
                return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Face(font, faces, true), size, brush, null, TextFormattingMode.Ideal, dip);
            } catch (Exception) { return null; }
        }
    }
}
}
