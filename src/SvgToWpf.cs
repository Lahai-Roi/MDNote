using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using TF = System.Windows.Media.TextFormatting;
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
    struct FontStep : IEquatable<FontStep> {
        internal int Parent, Value;
        internal string Name;
        public bool Equals(FontStep other) { return Parent == other.Parent && Value == other.Value && Name == other.Name; }
        public override int GetHashCode() { return (Parent << 16) ^ Value ^ (Name == null ? 0 : Name.GetHashCode()); }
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
        internal int Elements, LabelCount;
        internal volatile Dictionary<GlyphKey, Part> Labels;
        internal Dictionary<string, Geometry> Paths;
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
    static List<DrawCmd> spareCommands;
    static long templateBytes;
    static int generation;

    internal static void ClearTemplates() {
        Shaper.ClearFormatter();
        lock (templates) {
            templates.Clear();
            compiling.Clear();
            recent.Clear();
            spareCommands = null;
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
    static Dictionary<GlyphKey, Part> AdjacentLabels(Template owner) {
        lock (templates) {
            for (var node = recent.First; node != null; node = node.Next) {
                if (node.Value == owner) continue;
                var labels = node.Value.Labels;
                if (labels != null) return labels;
            }
            return null;
        }
    }
    static void KeepTemplate(Template t, int version) {
        t.Bytes += 6L * t.Source.Length + (t.DynamicGeometry ? 192L : 64L) * t.Commands.Length + 48L * t.Values.Count +
            64L * t.Metrics.Count + 96L * t.Fonts.Count + 320L * t.Paints.Count + 640L * t.Pens.Count + 512L * t.Corners.Count +
            192L * t.LabelCount;
        foreach (DrawCmd cmd in t.Commands) {
            if (cmd.Kind == Op.Shape) t.Bytes += 2L * 256;
            else if (cmd.Kind == Op.Push) t.Bytes += 2L * 512;
        }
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
        internal readonly List<DrawCmd> Commands;
        internal readonly List<KeyValuePair<string, string>> Declarations = new List<KeyValuePair<string, string>>();
        internal readonly Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.Ordinal);
        internal readonly Dictionary<Metric, int> Metrics = new Dictionary<Metric, int>();
        internal readonly Dictionary<FontStep, int> Fonts = new Dictionary<FontStep, int>();
        internal readonly Dictionary<PaintKey, int> Paints = new Dictionary<PaintKey, int>();
        internal readonly Dictionary<PenKey, int> Pens = new Dictionary<PenKey, int>();
        internal readonly Dictionary<string, Geometry> PreviousPaths;
        char[] token;
        internal int Depth, Scoped;
        internal Ctx(Template t, List<DrawCmd> commands, Dictionary<string, Geometry> previousPaths) {
            Target = t;
            Commands = commands;
            PreviousPaths = previousPaths;
        }
        int ReadToken(XmlReader reader) {
            if (token == null) token = new char[Math.Max(2, reader.Name.Length)];
            int count = 0;
            for (;;) {
                int n = reader.ReadValueChunk(token, count, token.Length - count);
                if (n == 0) return count;
                count += n;
                if (token.Length - count < 2) Array.Resize(ref token, token.Length * 2);
            }
        }
        internal string Attribute(XmlReader reader) {
            if (!reader.CanReadValueChunk || reader.NameTable == null) return reader.Value;
            int count = ReadToken(reader);
            return reader.NameTable.Add(token, 0, count);
        }
        internal double? Coordinate(XmlReader reader) {
            if (!reader.CanReadValueChunk) return Num(reader.Value, double.NaN);
            int length = ReadToken(reader);
            int at = 0;
            bool negative = length != 0 && token[0] == '-';
            if (negative || length != 0 && token[0] == '+') at++;
            double value = 0, divisor = 1;
            bool fraction = false;
            int digits = 0;
            for (; at < length; at++) {
                char c = token[at];
                if (c >= '0' && c <= '9') {
                    if (++digits > 15) break;
                    value = value * 10 + (c - '0');
                    if (fraction) divisor *= 10;
                } else if (!fraction && c == '.') fraction = true;
                else break;
            }
            if (digits == 0 || at != length) return Num(new string(token, 0, length), double.NaN);
            if (fraction) value /= divisor;
            return negative ? -value : value;
        }
        internal string Token(XmlNameTable table, string text, int start, int end, bool lower) {
            int count = end - start;
            if (token == null || token.Length < count) token = new char[Math.Max(2, count)];
            text.CopyTo(start, token, 0, count);
            if (lower) for (int i = 0; i < count; i++) {
                if (token[i] > 127) return text.Substring(start, count).ToLowerInvariant();
                if (token[i] >= 'A' && token[i] <= 'Z') token[i] = (char)(token[i] + 32);
            }
            return table.Add(token, 0, count);
        }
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
        internal int Font(int parent, string name, string value) {
            var step = new FontStep { Parent = parent, Name = name, Value = Value(value) };
            int slot;
            if (!Fonts.TryGetValue(step, out slot)) {
                slot = Target.Fonts.Count;
                Fonts.Add(step, slot);
                Target.Fonts.Add(step);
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
        List<DrawCmd> commands;
        Dictionary<string, Geometry> previousPaths;
        int version;
        lock (templates) {
            commands = spareCommands;
            spareCommands = null;
            version = generation;
            previousPaths = recent.First == null ? null : recent.First.Value.Paths;
        }
        var ctx = new Ctx(t, commands ?? new List<DrawCmd>(), previousPaths);
        try { return Compile(t, ctx); }
        finally {
            ctx.Commands.Clear();
            lock (templates) if (version == generation && spareCommands == null) spareCommands = ctx.Commands;
        }
    }

    static string Compile(Template t, Ctx ctx) {
        using (XmlReader reader = OpenReader(t.Source)) {
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "svg") return "no svg root";
            t.Elements = 1;
            Attributes attrs;
            SvgStyle rootStyle = ApplyAttributes(reader, SvgStyle.Default, ctx, out t.Opacity, out attrs);
            double x, y, w, h;
            bool view = ParseViewBox(attrs.ViewBox, out x, out y, out w, out h);
            t.Width = Num(attrs.Width, double.NaN);
            t.Height = Num(attrs.Height, double.NaN);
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
        internal int First, Skipped;
    }
    sealed class Ink {
        internal readonly double Dip;
        internal readonly int Last;
        internal readonly Drawing First;
        internal readonly Drawing[] More;

        internal Ink(double dip, int last, DrawingCollection children, int from) {
            Dip = dip;
            Last = last;
            if (children.Count == from) return;
            First = children[from++];
            if (from == children.Count) return;
            More = new Drawing[children.Count - from];
            for (int i = 0; i < More.Length; i++) More[i] = children[from + i];
        }
        internal void Append(DrawingCollection children) {
            if (First != null) children.Add(First);
            if (More != null) foreach (Drawing drawing in More) children.Add(drawing);
        }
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
        Shaper shaper = null;
        int depth = 0;
        try {
            DrawCmd[] commands = p.Commands;
            for (int i = 0; i < commands.Length; i++) {
                Op kind = commands[i].Kind;
                if (kind == Op.Shape) {
                    Drawing drawing = p.Shapes[i];
                    if (drawing != null) target.Add(drawing);
                    continue;
                }
                if (kind != Op.Pop) {
                    Ink ink = System.Threading.Volatile.Read(ref p.Components[i]);
                    if (ink != null && ink.Dip == dip) {
                        ink.Append(target);
                        i = ink.Last;
                        continue;
                    }
                }
                switch (kind) {
                    case Op.Label:
                        try {
                            int from = target.Count;
                            commands[i].Label.Emit(target, p, dip, ref shaper);
                            System.Threading.Volatile.Write(ref p.Components[i], new Ink(dip, i, target, from));
                        }
                        catch (Exception) { skipped++; }
                        break;
                    case Op.Push:
                        stack[depth++] = new Layer { Parent = target, First = i, Skipped = skipped,
                            Opacity = commands[i].Opacity.Get(p), Transform = commands[i].Transform };
                        target = new DrawingCollection();
                        break;
                    case Op.Pop:
                        Layer layer = stack[--depth];
                        int index = layer.Parent.Count;
                        if (target.Count != 0) layer.Parent.Add(Frozen(Group(target, layer.Opacity, layer.Transform)));
                        target = layer.Parent;
                        if (skipped == layer.Skipped)
                            System.Threading.Volatile.Write(ref p.Components[layer.First], new Ink(dip, i, target, index));
                        break;
                }
            }
            return Frozen(Group(target, t.Opacity.Get(p), t.Transform));
        } finally { if (shaper != null) shaper.Dispose(); }
    }
    static T Frozen<T>(T value) where T : Freezable { if (!value.IsFrozen) value.Freeze(); return value; }

    static double Num(double? number, double fallback) {
        return number.HasValue && !double.IsNaN(number.Value) ? number.Value : fallback;
    }
    static double Num(string text, double fallback) {
        if (text == null) return fallback;
        int index = 0, end = text.Length;
        TrimRange(text, ref index, ref end);
        if (end - index >= 2 && (text[end - 2] | 32) == 'p' && (text[end - 1] | 32) == 'x') {
            end -= 2;
            while (end > index && char.IsWhiteSpace(text[end - 1])) end--;
        }
        if (index == end || text[end - 1] == '%') return fallback;
        double result;
        return ReadNumber(text, ref index, out result) && index == end ? result : fallback;
    }
    static void TrimRange(string text, ref int first, ref int end) {
        while (first < end && char.IsWhiteSpace(text[first])) first++;
        while (end > first && char.IsWhiteSpace(text[end - 1])) end--;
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
        return NextNumber(text, ref i, text.Length, out value);
    }
    static bool NextNumber(string text, ref int i, int end, out double value) {
        while (i < end) {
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

    static bool PathPoint(string data, ref int i, bool comma, out Point point) {
        double x, y;
        point = new Point();
        if (!ReadPathNum(data, ref i, comma, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
        point = new Point(x, y);
        return true;
    }

    const int MaxSmoothOps = 50000;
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
                if (command == 'L') {
                    path.LineTo(p, true, false);
                } else {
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

    static void SkipPathWs(string data, ref int i) {
        while (i < data.Length && char.IsWhiteSpace(data[i])) i++;
    }

    static bool ReadPathNum(string data, ref int i, bool allowComma, out double value) {
        value = 0;
        SkipPathWs(data, ref i);
        if (allowComma && i < data.Length && data[i] == ',') {
            i++;
            SkipPathWs(data, ref i);
        }
        int start = i;
        if (i >= data.Length) return false;
        bool negative = data[i] == '-';
        if (data[i] == '+' || negative) i++;
        int digits = 0;
        double divisor = 1;
        while (i < data.Length && data[i] >= '0' && data[i] <= '9') {
            if (++digits <= 15) value = value * 10 + (data[i] - '0');
            i++;
        }
        if (i < data.Length && data[i] == '.') {
            i++;
            while (i < data.Length && data[i] >= '0' && data[i] <= '9') {
                if (++digits <= 15) { value = value * 10 + (data[i] - '0'); divisor *= 10; }
                i++;
            }
        }
        if (digits == 0) return false;
        if (i < data.Length && (data[i] == 'e' || data[i] == 'E')) {
            i++;
            if (i < data.Length && (data[i] == '+' || data[i] == '-')) i++;
            int expDigits = 0;
            while (i < data.Length && data[i] >= '0' && data[i] <= '9') { expDigits++; i++; }
            if (expDigits == 0) return false;
        } else if (digits <= 15) {
            if (divisor != 1) value /= divisor;
            if (negative) value = -value;
            return true;
        }
        return double.TryParse(data.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && IsFinite(value);
    }

    static bool ReadPathFlag(string data, ref int i, out int flag) {
        flag = 0;
        SkipPathWs(data, ref i);
        if (i < data.Length && data[i] == ',') {
            i++;
            SkipPathWs(data, ref i);
        }
        if (i >= data.Length || (data[i] != '0' && data[i] != '1')) return false;
        flag = data[i++] - '0';
        return true;
    }

    static double PathScalar(double value) {
        if (value == 0) return 0;
        double magnitude = Math.Abs(value);
        if (magnitude < 1e15) {
            if (value == Math.Truncate(value)) return value;
            for (double scale = 10; scale <= 1e15 && magnitude * scale < 1e15; scale *= 10) {
                if (Math.Round(value * scale) / scale == value) return value;
            }
        }
        return double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    static Point PathPosition(double x, double y, bool relative, Point origin) {
        Point result = new Point(PathScalar(x), PathScalar(y));
        if (relative) result.Offset(origin.X, origin.Y);
        return result;
    }
    static bool FigureClosed(string data, int i) {
        for (; i < data.Length; i++) {
            int command = data[i] | 32;
            if (command == 'm') return false;
            if (command == 'z') return true;
        }
        return false;
    }
    static Geometry ExpandSmoothQuadratic(string data) {
        var geometry = new StreamGeometry();
        using (StreamGeometryContext path = geometry.Open())
            if (!WriteSmoothPath(data, path)) return null;
        return geometry;
    }
    static bool WriteSmoothPath(string data, StreamGeometryContext path) {
        int i = 0, len = data.Length, ops = 0;
        double cx = 0, cy = 0, sx = 0, sy = 0, qcx = 0, qcy = 0;
        Point current = new Point(), start = current, cubic = current;
        char cmd = '\0', prevCmd = '\0';
        while (i < len) {
            SkipPathWs(data, ref i);
            if (i >= len) break;
            if (++ops > MaxSmoothOps) return false;
            char ch = data[i];
            bool explicitCmd = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z');
            if (explicitCmd) {
                cmd = ch;
                i++;
            } else if (cmd == '\0') return false;
            if (prevCmd == '\0' && cmd != 'M' && cmd != 'm') return false;
            if (cmd == 'Z' || cmd == 'z') {
                current = start;
                cx = sx;
                cy = sy;
                prevCmd = cmd;
                cmd = '\0';
                continue;
            }
            if ((prevCmd == 'Z' || prevCmd == 'z') && cmd != 'M' && cmd != 'm')
                path.BeginFigure(current, true, FigureClosed(data, i));
            bool allowComma = !explicitCmd;
            bool isRel = cmd >= 'a';
            if (cmd == 'M' || cmd == 'm') {
                double x, y;
                if (!ReadPathNum(data, ref i, allowComma, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
                if (isRel) { cx += x; cy += y; } else { cx = x; cy = y; }
                sx = cx;
                sy = cy;
                if (!IsFinite(cx) || !IsFinite(cy)) return false;
                current = start = PathPosition(x, y, isRel, current);
                path.BeginFigure(current, true, FigureClosed(data, i));
                prevCmd = cmd;
                cmd = isRel ? 'l' : 'L';
            } else if (cmd == 'L' || cmd == 'l') {
                double x, y;
                if (!ReadPathNum(data, ref i, allowComma, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
                if (isRel) { cx += x; cy += y; } else { cx = x; cy = y; }
                if (!IsFinite(cx) || !IsFinite(cy)) return false;
                current = PathPosition(x, y, isRel, current);
                path.LineTo(current, true, false);
                prevCmd = cmd;
            } else if (cmd == 'H' || cmd == 'h') {
                double x;
                if (!ReadPathNum(data, ref i, allowComma, out x)) return false;
                if (isRel) cx += x; else cx = x;
                if (!IsFinite(cx)) return false;
                current.X = isRel ? current.X + PathScalar(x) : PathScalar(x);
                path.LineTo(current, true, false);
                prevCmd = cmd;
            } else if (cmd == 'V' || cmd == 'v') {
                double y;
                if (!ReadPathNum(data, ref i, allowComma, out y)) return false;
                if (isRel) cy += y; else cy = y;
                if (!IsFinite(cy)) return false;
                current.Y = isRel ? current.Y + PathScalar(y) : PathScalar(y);
                path.LineTo(current, true, false);
                prevCmd = cmd;
            } else if (cmd == 'C' || cmd == 'c') {
                double x1, y1, x2, y2, x, y;
                if (!ReadPathNum(data, ref i, allowComma, out x1) || !ReadPathNum(data, ref i, true, out y1) ||
                    !ReadPathNum(data, ref i, true, out x2) || !ReadPathNum(data, ref i, true, out y2) ||
                    !ReadPathNum(data, ref i, true, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
                if (isRel) { cx += x; cy += y; } else { cx = x; cy = y; }
                if (!IsFinite(cx) || !IsFinite(cy)) return false;
                Point first = PathPosition(x1, y1, isRel, current);
                cubic = PathPosition(x2, y2, isRel, current);
                current = PathPosition(x, y, isRel, current);
                if (!IsFinite(first.X) || !IsFinite(first.Y) || !IsFinite(cubic.X) || !IsFinite(cubic.Y) || !IsFinite(current.X) || !IsFinite(current.Y)) return false;
                path.BezierTo(first, cubic, current, true, false);
                prevCmd = cmd;
            } else if (cmd == 'S' || cmd == 's') {
                double x2, y2, x, y;
                if (!ReadPathNum(data, ref i, allowComma, out x2) || !ReadPathNum(data, ref i, true, out y2) ||
                    !ReadPathNum(data, ref i, true, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
                if (isRel) { cx += x; cy += y; } else { cx = x; cy = y; }
                if (!IsFinite(cx) || !IsFinite(cy)) return false;
                bool reflected = prevCmd == 'C' || prevCmd == 'c' || prevCmd == 'S' || prevCmd == 's';
                Point first = reflected ? new Point(2 * current.X - cubic.X, 2 * current.Y - cubic.Y) : current;
                cubic = PathPosition(x2, y2, isRel, current);
                current = PathPosition(x, y, isRel, current);
                if (!IsFinite(first.X) || !IsFinite(first.Y) || !IsFinite(cubic.X) || !IsFinite(cubic.Y) || !IsFinite(current.X) || !IsFinite(current.Y)) return false;
                path.BezierTo(first, cubic, current, true, false);
                prevCmd = cmd;
            } else if (cmd == 'Q' || cmd == 'q') {
                double x1, y1, x, y;
                if (!ReadPathNum(data, ref i, allowComma, out x1) || !ReadPathNum(data, ref i, true, out y1) ||
                    !ReadPathNum(data, ref i, true, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
                if (isRel) { qcx = cx + x1; qcy = cy + y1; cx += x; cy += y; }
                else { qcx = x1; qcy = y1; cx = x; cy = y; }
                if (!IsFinite(qcx) || !IsFinite(qcy) || !IsFinite(cx) || !IsFinite(cy)) return false;
                Point control = PathPosition(x1, y1, isRel, current);
                current = PathPosition(x, y, isRel, current);
                path.QuadraticBezierTo(control, current, true, false);
                prevCmd = cmd;
            } else if (cmd == 'T' || cmd == 't') {
                double x, y;
                if (!ReadPathNum(data, ref i, allowComma, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
                bool prevQ = prevCmd == 'Q' || prevCmd == 'q' || prevCmd == 'T' || prevCmd == 't';
                double rcx = prevQ ? (2 * cx - qcx) : cx;
                double rcy = prevQ ? (2 * cy - qcy) : cy;
                double nx = isRel ? cx + x : x;
                double ny = isRel ? cy + y : y;
                if (!IsFinite(rcx) || !IsFinite(rcy) || !IsFinite(nx) || !IsFinite(ny)) return false;
                current = new Point(PathScalar(nx), PathScalar(ny));
                path.QuadraticBezierTo(new Point(PathScalar(rcx), PathScalar(rcy)), current, true, false);
                qcx = rcx;
                qcy = rcy;
                cx = nx;
                cy = ny;
                prevCmd = cmd;
            } else if (cmd == 'A' || cmd == 'a') {
                double rx, ry, rot, x, y;
                int large, sweep;
                if (!ReadPathNum(data, ref i, allowComma, out rx) || !ReadPathNum(data, ref i, true, out ry) ||
                    !ReadPathNum(data, ref i, true, out rot) ||
                    !ReadPathFlag(data, ref i, out large) || !ReadPathFlag(data, ref i, out sweep) ||
                    !ReadPathNum(data, ref i, true, out x) || !ReadPathNum(data, ref i, true, out y)) return false;
                if (isRel) { cx += x; cy += y; } else { cx = x; cy = y; }
                if (!IsFinite(cx) || !IsFinite(cy)) return false;
                current = PathPosition(x, y, isRel, current);
                path.ArcTo(current, new Size(Math.Abs(PathScalar(rx)), Math.Abs(PathScalar(ry))), PathScalar(rot), large != 0,
                    sweep != 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
                prevCmd = cmd;
            } else return false;
        }
        return true;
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
            int nameLength = i - nameStart;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length || text[i] != '(') continue;
            int at = i + 1, end = text.IndexOf(')', at);
            if (end < 0) break;
            if (text.IndexOf('(', at, end - at) >= 0) {
                int depth = 1;
                for (end = at; end < text.Length; end++) {
                    if (text[end] == '(') depth++;
                    else if (text[end] == ')' && --depth == 0) break;
                }
                if (end == text.Length) break;
            }
            i = end + 1;
            double a, b, c, d, e, f;
            Matrix op;
            if (nameLength == 9 && string.CompareOrdinal(text, nameStart, "translate", 0, nameLength) == 0) {
                NextNumber(text, ref at, end, out a);
                NextNumber(text, ref at, end, out b);
                op = new Matrix(1, 0, 0, 1, a, b);
            } else if (nameLength == 5 && string.CompareOrdinal(text, nameStart, "scale", 0, nameLength) == 0) {
                if (!NextNumber(text, ref at, end, out a)) a = 1;
                if (!NextNumber(text, ref at, end, out b)) b = a;
                op = new Matrix(a, 0, 0, b, 0, 0);
            } else if (nameLength == 6 && string.CompareOrdinal(text, nameStart, "rotate", 0, nameLength) == 0) {
                NextNumber(text, ref at, end, out a);
                double radians = a * Math.PI / 180.0;
                double cos = Math.Cos(radians);
                double sin = Math.Sin(radians);
                if (NextNumber(text, ref at, end, out b) && NextNumber(text, ref at, end, out c)) {
                    op = new Matrix(cos, sin, -sin, cos, b - cos * b + sin * c, c - sin * b - cos * c);
                } else {
                    op = new Matrix(cos, sin, -sin, cos, 0, 0);
                }
            } else if (nameLength == 6 && string.CompareOrdinal(text, nameStart, "matrix", 0, nameLength) == 0) {
                if (!NextNumber(text, ref at, end, out a) || !NextNumber(text, ref at, end, out b) ||
                    !NextNumber(text, ref at, end, out c) || !NextNumber(text, ref at, end, out d) ||
                    !NextNumber(text, ref at, end, out e) || !NextNumber(text, ref at, end, out f)) continue;
                op = new Matrix(a, b, c, d, e, f);
            } else {
                continue;
            }
            matrix = Matrix.Multiply(op, matrix);
        }
        return matrix;
    }

    static Matrix NestedSvgMatrix(ref Attributes attrs) {
        double vbX, vbY, vbWidth, vbHeight;
        if (!ParseViewBox(attrs.ViewBox, out vbX, out vbY, out vbWidth, out vbHeight)) return Matrix.Identity;
        double width = Num(attrs.Width, 0);
        double height = Num(attrs.Height, 0);
        if (!IsFinitePositive(width) || !IsFinitePositive(height)) return Matrix.Identity;
        double scaleX = width / vbWidth;
        double scaleY = height / vbHeight;
        double offsetX = Num(attrs.X, 0) - vbX * scaleX;
        double offsetY = Num(attrs.Y, 0) - vbY * scaleY;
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
        internal readonly Template Owner;
        internal readonly Brush[] Brushes;
        internal readonly Pen[] Pens;
        internal readonly FontData[] Fonts;
        internal readonly double[] Numbers;
        internal readonly DrawCmd[] Commands;
        internal readonly Drawing[] Shapes;
        internal readonly Ink[] Components;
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
            Owner = t;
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
                if (css.Name == null) values[i] = ResolveValue(css.Raw, ctx);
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
            Shapes = new Drawing[Commands.Length];
            for (int i = 0; i < Commands.Length; i++) {
                if (Commands[i].Kind != Op.Shape) {
                    if (Components == null) Components = new Ink[Commands.Length];
                    continue;
                }
                Brush fill = Brushes[Commands[i].Fill];
                Pen pen = Pens[Commands[i].Pen];
                if (fill != null || pen != null)
                    Shapes[i] = Frozen(new GeometryDrawing(fill, pen, Commands[i].Geometry));
            }
        }
    }
    static string ResolveValue(string raw, Resolver ctx) {
        if (raw == null) return null;
        int start = 0, end = raw.Length;
        for (int depth = 0; depth <= 8; depth++) {
            TrimRange(raw, ref start, ref end);
            if (end == start) return null;
            if (end - start >= 4 && string.Compare(raw, start, "url(", 0, 4, StringComparison.OrdinalIgnoreCase) == 0) {
                int closeUrl = FindClosingParen(raw, start + 3, end);
                if (closeUrl < 0) return null;
                start = closeUrl + 1;
                continue;
            }
            if (end - start < 4 || string.CompareOrdinal(raw, start, "var(", 0, 4) != 0)
                return start == 0 && end == raw.Length ? raw : raw.Substring(start, end - start);
            start += 4;
            int close = raw.LastIndexOf(')', end - 1, end - start);
            if (close <= start) return null;
            int comma = FindTopLevelComma(raw, start, close);
            int nameEnd = comma < 0 ? close : comma;
            TrimRange(raw, ref start, ref nameEnd);
            if (start == nameEnd) return null;
            string resolved = null;
            bool found = nameEnd - start == 11 && string.CompareOrdinal(raw, start, "--pele-font", 0, 11) == 0
                && !string.IsNullOrEmpty(ctx.Theme.FontFamily);
            if (found) resolved = ctx.Theme.FontFamily;
            else if (ctx.Props.Count != 0 || ctx.Theme.Vars != null && ctx.Theme.Vars.Count != 0) {
                string name = raw.Substring(start, nameEnd - start);
                found = ctx.Theme.Vars != null && ctx.Theme.Vars.TryGetValue(name, out resolved) ||
                    ctx.Props.TryGetValue(name, out resolved);
            }
            if (!found) {
                if (comma < 0) return null;
                start = comma + 1;
                end = close;
            } else {
                if (resolved == null) return null;
                raw = resolved;
                start = 0;
                end = raw.Length;
            }
        }
        return null;
    }

    static int FindTopLevelComma(string text, int start, int end) {
        int depth = 0;
        for (int i = start; i < end; i++) {
            if (text[i] == '(') depth++;
            else if (text[i] == ')') depth--;
            else if (text[i] == ',' && depth == 0) return i;
        }
        return -1;
    }

    static int FindClosingParen(string text, int openIndex, int end) {
        int depth = 0;
        char quote = '\0';
        for (int i = openIndex; i < end; i++) {
            char c = text[i];
            if (quote != '\0') {
                if (c == '\\' && i + 1 < end) i++;
                else if (c == quote) quote = '\0';
                continue;
            }
            if (c == '\'' || c == '"') quote = c;
            else if (c == '(') depth++;
            else if (c == ')') {
                depth--;
                if (depth == 0) return i;
            }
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
        if (!TryColorLiteral(value[0] == '#' ? value : LowerKeyword(value), out color)) return false;
        ctx.Colors[value] = color;
        return true;
    }

    static bool TryColorLiteral(string text, out Color color) {
        color = Colors.Black;
        if (text.Length == 0) return false;
        if (text[0] == '#') {
            int length = text.Length - 1;
            if (length != 3 && length != 4 && length != 6 && length != 8) return false;
            uint rgba = 0;
            for (int i = 1; i < text.Length; i++) {
                int c = text[i];
                if (c >= '0' && c <= '9') c -= '0';
                else {
                    c |= 32;
                    if (c < 'a' || c > 'f') return false;
                    c = c - 'a' + 10;
                }
                rgba = length <= 4 ? (rgba << 8) | (uint)(17 * c) : (rgba << 4) | (uint)c;
            }
            if (length == 3 || length == 6) rgba = (rgba << 8) | 255u;
            color = new Color { A = (byte)(rgba & 255), R = (byte)(rgba >> 24), G = (byte)((rgba >> 16) & 255), B = (byte)((rgba >> 8) & 255) };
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
        if (text.StartsWith("hsl(", StringComparison.Ordinal) || text.StartsWith("hsla(", StringComparison.Ordinal)) {
            return TryParseHsl(text, out color);
        }
        if (text == "rebeccapurple") {
            color = new Color { A = 255, R = 102, G = 51, B = 153 };
            return true;
        }
        string lookup = text.IndexOf("grey", StringComparison.Ordinal) >= 0 ? text.Replace("grey", "gray") : text;
        try {
            object converted = ColorConverter.ConvertFromString(lookup);
            if (converted is Color) { color = (Color)converted; return true; }
        } catch (Exception) { }
        return false;
    }

    static bool TryParseHsl(string text, out Color color) {
        color = Colors.Black;
        int open = text.IndexOf('(');
        int close = text.LastIndexOf(')');
        if (close <= open || close != text.Length - 1) return false;
        string inner = text.Substring(open + 1, close - open - 1).Replace('/', ' ');
        string[] parts = inner.Split(new char[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts.Length > 4) return false;
        string hToken = parts[0];
        double hFactor = 1.0;
        if (hToken.EndsWith("deg", StringComparison.Ordinal)) hToken = hToken.Substring(0, hToken.Length - 3);
        else if (hToken.EndsWith("turn", StringComparison.Ordinal)) { hToken = hToken.Substring(0, hToken.Length - 4); hFactor = 360.0; }
        else if (hToken.EndsWith("grad", StringComparison.Ordinal)) { hToken = hToken.Substring(0, hToken.Length - 4); hFactor = 0.9; }
        else if (hToken.EndsWith("rad", StringComparison.Ordinal)) { hToken = hToken.Substring(0, hToken.Length - 3); hFactor = 180.0 / Math.PI; }
        double h;
        if (!double.TryParse(hToken, NumberStyles.Float, CultureInfo.InvariantCulture, out h) || !IsFinite(h)) return false;
        h = (h * hFactor) % 360.0;
        if (h < 0) h += 360.0;
        string sToken = parts[1], lToken = parts[2];
        if (!sToken.EndsWith("%", StringComparison.Ordinal) || !lToken.EndsWith("%", StringComparison.Ordinal)) return false;
        double s, l;
        if (!double.TryParse(sToken.Substring(0, sToken.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out s) || !IsFinite(s)) return false;
        if (!double.TryParse(lToken.Substring(0, lToken.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out l) || !IsFinite(l)) return false;
        s = Clamp(s / 100.0, 0, 1);
        l = Clamp(l / 100.0, 0, 1);
        byte alpha = 255;
        if (parts.Length == 4) {
            string aToken = parts[3];
            bool percent = aToken.EndsWith("%", StringComparison.Ordinal);
            if (percent) aToken = aToken.Substring(0, aToken.Length - 1);
            double a;
            if (!double.TryParse(aToken, NumberStyles.Float, CultureInfo.InvariantCulture, out a) || !IsFinite(a)) return false;
            alpha = (byte)Clamp(Math.Round((percent ? a / 100.0 : a) * 255.0), 0, 255);
        }
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double hp = h / 60.0;
        double x = c * (1.0 - Math.Abs(hp % 2.0 - 1.0));
        double r1 = 0, g1 = 0, b1 = 0;
        if (hp < 1.0) { r1 = c; g1 = x; }
        else if (hp < 2.0) { r1 = x; g1 = c; }
        else if (hp < 3.0) { g1 = c; b1 = x; }
        else if (hp < 4.0) { g1 = x; b1 = c; }
        else if (hp < 5.0) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }
        double m = l - c * 0.5;
        color = new Color {
            A = alpha,
            R = (byte)Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            G = (byte)Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            B = (byte)Clamp(Math.Round((b1 + m) * 255.0), 0, 255)
        };
        return true;
    }

    static double Clamp(double value, double min, double max) { return value < min ? min : (value > max ? max : value); }

    struct FontData {
        internal double FontSize;
        internal bool Bold, Italic;
        internal string FontFamily;
    }
    struct Attributes {
        internal double? X, Y, Dx, Dy, Width, Height, Rx, Ry, Cx, Cy, R, X1, Y1, X2, Y2;
        internal string Points, Data, Transform, ViewBox;
    }
    struct SvgStyle {
        internal static readonly SvgStyle Default = new SvgStyle {
            Fill = "#000000", Stroke = "none", StrokeWidth = 1, LineCap = "butt", LineJoin = "miter",
            FillOpacity = 1, StrokeOpacity = 1, Anchor = "start", Color = "#000000"
        };
        internal string Fill, Stroke, LineCap, LineJoin, DashArray, Anchor, Color;
        internal Scalar StrokeWidth, FillOpacity, StrokeOpacity;
        internal int Font;
        internal bool Underline;
    }

    static void ParseDeclarations(string text, Ctx ctx, XmlNameTable table) {
        ctx.Declarations.Clear();
        if (text == null) return;
        int at = 0;
        while (at < text.Length) {
            int start = at, end = text.IndexOf(';', start);
            if (end < 0) end = text.Length;
            at = end + 1;
            int colon = text.IndexOf(':', start, end - start);
            if (colon <= start) continue;
            int first = colon + 1;
            TrimRange(text, ref start, ref colon);
            TrimRange(text, ref first, ref end);
            if (start == colon || first == end) continue;
            string name = ctx.Token(table, text, start, colon, true);
            string value = ctx.Token(table, text, first, end, false);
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
        int start = 0, end = percent ? value.Length - 1 : value.Length;
        TrimRange(value, ref start, ref end);
        double number;
        if (start == end || !ReadNumber(value, ref start, out number) || start != end) return double.NaN;
        return Clamp(percent ? number / 100 : number, 0, 1);
    }

    static SvgStyle ApplyAttributes(XmlReader el, SvgStyle style, Ctx ctx, out Scalar opacity, out Attributes attrs) {
        attrs = new Attributes();
        opacity = 1;
        string styleText = el.GetAttribute("style");
        ParseDeclarations(styleText, ctx, el.NameTable);
        if (el.MoveToFirstAttribute()) {
            do {
                string name = el.Name;
                switch (name) {
                    case "x": attrs.X = ctx.Coordinate(el); break;
                    case "y": attrs.Y = ctx.Coordinate(el); break;
                    case "dx": attrs.Dx = ctx.Coordinate(el); break;
                    case "dy": attrs.Dy = ctx.Coordinate(el); break;
                    case "width": attrs.Width = ctx.Coordinate(el); break;
                    case "height": attrs.Height = ctx.Coordinate(el); break;
                    case "rx": attrs.Rx = ctx.Coordinate(el); break;
                    case "ry": attrs.Ry = ctx.Coordinate(el); break;
                    case "cx": attrs.Cx = ctx.Coordinate(el); break;
                    case "cy": attrs.Cy = ctx.Coordinate(el); break;
                    case "r": attrs.R = ctx.Coordinate(el); break;
                    case "x1": attrs.X1 = ctx.Coordinate(el); break;
                    case "y1": attrs.Y1 = ctx.Coordinate(el); break;
                    case "x2": attrs.X2 = ctx.Coordinate(el); break;
                    case "y2": attrs.Y2 = ctx.Coordinate(el); break;
                    case "d": attrs.Data = ctx.Attribute(el); break;
                    case "points": attrs.Points = el.Value; break;
                    case "transform": attrs.Transform = el.Value; break;
                    case "viewBox": attrs.ViewBox = el.Value; break;
                    case "opacity": opacity = ctx.Number(ctx.Attribute(el).Trim(), 1, true); break;
                    case "fill": case "stroke": case "stroke-width": case "stroke-linecap":
                    case "stroke-linejoin": case "stroke-dasharray": case "fill-opacity": case "stroke-opacity":
                    case "font-size": case "font-weight": case "font-style": case "font-family":
                    case "text-anchor": case "color": case "text-decoration":
                        ApplyPresentation(name, ctx.Attribute(el), ref style, ctx);
                        break;
                }
            } while (el.MoveToNextAttribute());
            el.MoveToElement();
        }
        foreach (KeyValuePair<string, string> pair in ctx.Declarations) {
            if (pair.Key.StartsWith("--", StringComparison.Ordinal)) continue;
            if (pair.Key == "opacity") { opacity = ctx.Number(pair.Value, opacity, true); continue; }
            ApplyPresentation(pair.Key, pair.Value, ref style, ctx);
        }
        if (ctx.Declarations.Count == 0 && styleText != null && IsItalic(styleText)) {
            ApplyPresentation("font-style", styleText, ref style, ctx);
        }
        return style;
    }

    static void ApplyPresentation(string name, string raw, ref SvgStyle style, Ctx ctx) {
        if (name == null || raw == null) return;
        string value = raw.Trim();
        if (value.Length == 0) return;
        switch (name) {
            case "fill": style.Fill = value; break;
            case "stroke": style.Stroke = value; break;
            case "stroke-width": style.StrokeWidth = ctx.Number(value, style.StrokeWidth); break;
            case "stroke-linecap": style.LineCap = LowerKeyword(value); break;
            case "stroke-linejoin": style.LineJoin = LowerKeyword(value); break;
            case "stroke-dasharray": style.DashArray = value; break;
            case "fill-opacity": style.FillOpacity = ctx.Number(value, style.FillOpacity, true); break;
            case "stroke-opacity": style.StrokeOpacity = ctx.Number(value, style.StrokeOpacity, true); break;
            case "font-size": case "font-weight": case "font-style": case "font-family": case "font":
                style.Font = ctx.Font(style.Font, name, value);
                break;
            case "text-anchor": style.Anchor = LowerKeyword(value); break;
            case "color": style.Color = value; break;
            case "text-decoration": style.Underline = value.IndexOf("underline", StringComparison.OrdinalIgnoreCase) >= 0; break;
            default: break;
        }
    }

    static string LowerKeyword(string value) {
        for (int i = 0; i < value.Length; i++)
            if (value[i] > 127 || value[i] >= 'A' && value[i] <= 'Z') return value.ToLowerInvariant();
        return value;
    }

    static bool IsBold(string value) {
        string lower = LowerKeyword(value.Trim());
        if (lower == "bold" || lower == "bolder") return true;
        if (lower == "normal" || lower == "lighter") return false;
        double weight;
        if (double.TryParse(lower, NumberStyles.Float, CultureInfo.InvariantCulture, out weight)) return weight >= 600;
        return false;
    }

    static bool IsItalic(string value) {
        string lower = LowerKeyword(value.Trim());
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
    static int PaintSlot(string paint, Scalar opacity, string current, Ctx ctx) {
        if (paint == "none" || opacity.Slot == 0 && opacity.Constant <= 0) return 0;
        var key = new PaintKey { Paint = ctx.Value(paint), Current = ctx.Value(current), Opacity = opacity };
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

    static int PenSlot(ref SvgStyle style, Ctx ctx) {
        if (style.StrokeWidth.Slot == 0 && !IsFinitePositive(style.StrokeWidth.Constant)) return 0;
        int brush = PaintSlot(style.Stroke, style.StrokeOpacity, style.Color, ctx);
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
        Frame[] frames = new Frame[2];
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
                if (depth == frames.Length) Array.Resize(ref frames,
                    Math.Min(frames.Length * 2, text == null ? MaxDepth + 2 : text.Depth + MaxDepth + 1));
                int parent = depth - 1;
                string name = reader.LocalName;
                int mark = ctx.Scoped;
                bool open = false;
                try {
                    Scalar opacity;
                    Attributes attrs;
                    if (text != null) {
                        if (name == "tspan") {
                            text.Flush(ref frames[parent], ctx);
                            SvgStyle style = ApplyAttributes(reader, frames[parent].Style, ctx, out opacity, out attrs);
                            text.Move(ref attrs);
                            if (!empty) {
                                frames[depth] = new Frame { Style = style, Opacity = ctx.Product(frames[parent].Opacity, opacity), Mark = mark, Scoped = true };
                                open = true;
                            }
                            continue;
                        }
                    } else if (name == "g" || name == "svg" || name == "text") {
                        SvgStyle style = ApplyAttributes(reader, frames[parent].Style, ctx, out opacity, out attrs);
                        if (empty) {
                            if (name == "text") ctx.Skip();
                            continue;
                        }
                        Matrix matrix = ParseTransform(attrs.Transform);
                        if (name == "svg") matrix = Matrix.Multiply(NestedSvgMatrix(ref attrs), matrix);
                        matrix.Append(frames[parent].Matrix);
                        bool push = !opacity.IsOne || matrix.M11 != 1 || matrix.M22 != 1 || matrix.M12 != 0 || matrix.M21 != 0;
                        Matrix flat = push ? Matrix.Identity : matrix;
                        if (name == "text") text = new TextCollector(depth, ref attrs, flat.OffsetX, flat.OffsetY);
                        if (push) ctx.Push(opacity, matrix);
                        frames[depth] = new Frame { Style = style, Matrix = flat, Pushed = push, Opacity = 1, Mark = mark, Scoped = true };
                        open = true;
                        continue;
                    } else if (name == "rect" || name == "circle" || name == "ellipse" || name == "polygon" ||
                        name == "polyline" || name == "line" || name == "path") {
                        DrawShape(reader, ref frames[parent], ctx);
                    } else if (name != "title" && name != "desc") ctx.Skip();
                } catch (XmlException) { throw; }
                catch (Exception) { ctx.Skip(); }
                finally { if (!open) ctx.Unscope(mark); }
                if (!empty) ignored = depth;
            } else if (type == XmlNodeType.EndElement) {
                try {
                    if (text != null) {
                        text.Flush(ref frames[depth], ctx);
                        if (depth != text.Depth) continue;
                        TextCollector complete = text;
                        text = null;
                        if (!complete.Compile(ctx)) ctx.Skip();
                    }
                } catch (Exception) { ctx.Skip(); }
                finally {
                    if (frames[depth].Scoped) ctx.Unscope(frames[depth].Mark);
                    if (frames[depth].Pushed) ctx.Pop();
                }
            } else if (text != null && IsText(type)) text.Append(reader.Value);
        }
    }

    static void DrawShape(XmlReader el, ref Frame parent, Ctx ctx) {
        Scalar opacity;
        Attributes attrs;
        SvgStyle style = ApplyAttributes(el, parent.Style, ctx, out opacity, out attrs);
        int corner = 0;
        string key = el.LocalName == "path" ? attrs.Data : null;
        Geometry geometry = null;
        bool known = key != null && ctx.Target.Paths != null && ctx.Target.Paths.TryGetValue(key, out geometry);
        bool reused = known || key != null && ctx.PreviousPaths != null && ctx.PreviousPaths.TryGetValue(key, out geometry);
        if (!reused) geometry = BuildGeometry(el.LocalName, ref attrs, ctx, out corner);
        if (geometry == null) { ctx.Skip(); return; }
        Matrix matrix = ParseTransform(attrs.Transform);
        matrix.Append(parent.Matrix);
        if (reused ? (geometry.Transform == null ? Matrix.Identity : geometry.Transform.Value) != matrix : !matrix.IsIdentity) {
            if (geometry.IsFrozen) geometry = (Geometry)geometry.Clone();
            geometry.Transform = matrix.IsIdentity ? Transform.Identity : new MatrixTransform(matrix);
        }
        Frozen(geometry);
        if (key != null && !known) {
            if (ctx.Target.Paths == null) ctx.Target.Paths = new Dictionary<string, Geometry>(StringComparer.Ordinal);
            ctx.Target.Paths.Add(key, geometry);
            ctx.Target.Bytes += 2L * key.Length + 48;
        }
        int fill = el.LocalName == "line" ? 0 : PaintSlot(style.Fill, style.FillOpacity, style.Color, ctx);
        int pen = PenSlot(ref style, ctx);
        if (fill == 0 && pen == 0) {
            if (key != null && !known) ctx.Target.Bytes += 256;
            return;
        }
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
    static Geometry BuildGeometry(string name, ref Attributes attrs, Ctx ctx, out int corner) {
        corner = 0;
        if (name == "rect") {
            double x = Num(attrs.X, 0);
            double y = Num(attrs.Y, 0);
            double width = Num(attrs.Width, 0);
            double height = Num(attrs.Height, 0);
            if (!(width > 0) || !(height > 0)) return null;
            Scalar rx = Num(attrs.Rx, double.NaN);
            Scalar ry = Num(attrs.Ry, double.NaN);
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
            double r = Num(attrs.R, 0);
            if (!(r > 0)) return null;
            return new EllipseGeometry(new Point(Num(attrs.Cx, 0), Num(attrs.Cy, 0)), r, r);
        }
        if (name == "ellipse") {
            double rx = Num(attrs.Rx, 0);
            double ry = Num(attrs.Ry, 0);
            if (!(rx > 0) || !(ry > 0)) return null;
            return new EllipseGeometry(new Point(Num(attrs.Cx, 0), Num(attrs.Cy, 0)), rx, ry);
        }
        if (name == "line") {
            return new LineGeometry(new Point(Num(attrs.X1, 0), Num(attrs.Y1, 0)),
                new Point(Num(attrs.X2, 0), Num(attrs.Y2, 0)));
        }
        if (name == "polygon" || name == "polyline") {
            string points = attrs.Points;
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
            string data = attrs.Data;
            if (string.IsNullOrWhiteSpace(data)) return null;
            try {
                if (data.IndexOf('t') >= 0 || data.IndexOf('T') >= 0) return ExpandSmoothQuadratic(data);
                Geometry simple = SimplePath(data);
                if (simple != null) return simple;
                return Geometry.Parse(data);
            } catch (Exception) {
                return null;
            }
        }
        return null;
    }

    sealed class LabelProperties : TF.TextRunProperties {
        readonly Typeface face;
        readonly double size;
        internal LabelProperties(Typeface face, double size, double dip) {
            this.face = face;
            this.size = size;
            PixelsPerDip = dip;
        }
        public override Typeface Typeface { get { return face; } }
        public override double FontRenderingEmSize { get { return size; } }
        public override double FontHintingEmSize { get { return size; } }
        public override Brush ForegroundBrush { get { return Brushes.Black; } }
        public override Brush BackgroundBrush { get { return null; } }
        public override TextDecorationCollection TextDecorations { get { return null; } }
        public override TextEffectCollection TextEffects { get { return null; } }
        public override CultureInfo CultureInfo { get { return CultureInfo.InvariantCulture; } }
    }

    sealed class LabelParagraph : TF.TextParagraphProperties {
        readonly LabelProperties properties;
        readonly bool unwrapped;
        internal LabelParagraph(LabelProperties properties, bool unwrapped = false) {
            this.properties = properties;
            this.unwrapped = unwrapped;
        }
        public override FlowDirection FlowDirection { get { return FlowDirection.LeftToRight; } }
        public override TextAlignment TextAlignment { get { return TextAlignment.Left; } }
        public override double LineHeight { get { return 0; } }
        public override bool FirstLineInParagraph { get { return true; } }
        public override TF.TextRunProperties DefaultTextRunProperties { get { return properties; } }
        public override TextWrapping TextWrapping { get { return unwrapped ? TextWrapping.NoWrap : TextWrapping.WrapWithOverflow; } }
        public override TF.TextMarkerProperties TextMarkerProperties { get { return null; } }
        public override double Indent { get { return 0; } }
    }

    sealed class LabelSource : TF.TextSource {
        string text;
        TF.TextRunProperties properties;
        internal void Set(string text, TF.TextRunProperties properties, double dip) {
            this.text = text;
            this.properties = properties;
            PixelsPerDip = dip;
        }
        public override TF.TextRun GetTextRun(int index) {
            if (index >= text.Length) return new TF.TextEndOfParagraph(1);
            return new TF.TextCharacters(text, index, text.Length - index, properties);
        }
        public override TF.TextSpan<TF.CultureSpecificCharacterBufferRange> GetPrecedingText(int limit) {
            int count = Math.Min(limit, text.Length);
            return new TF.TextSpan<TF.CultureSpecificCharacterBufferRange>(count,
                new TF.CultureSpecificCharacterBufferRange(CultureInfo.InvariantCulture, new TF.CharacterBufferRange(text, 0, count)));
        }
        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) { return index; }
    }

    struct GlyphKey : IEquatable<GlyphKey> {
        internal string Value;
        internal FontData Font;
        internal double Dip;
        public bool Equals(GlyphKey other) {
            return Dip == other.Dip && Font.FontSize == other.Font.FontSize && Font.Bold == other.Font.Bold &&
                Font.Italic == other.Font.Italic && Value == other.Value && Font.FontFamily == other.Font.FontFamily;
        }
        public override bool Equals(object value) { return value is GlyphKey && Equals((GlyphKey)value); }
        public override int GetHashCode() {
            return Value.GetHashCode() ^ (Font.FontFamily == null ? 0 : Font.FontFamily.GetHashCode()) ^
                Font.FontSize.GetHashCode() ^ Dip.GetHashCode() ^ (Font.Bold ? 1 : 0) ^ (Font.Italic ? 2 : 0);
        }
    }

    sealed class Shaper : IDisposable {
        [ThreadStatic] static TF.TextFormatter spare;
        internal static void ClearFormatter() {
            if (spare != null) { spare.Dispose(); spare = null; }
        }
        struct Slot {
            internal int Font;
            internal string Text;
            internal LabelSource Source;
            internal TF.TextLine Line;
            internal FormattedText Formatted;
            internal double Width, Baseline;
        }
        readonly LabelParagraph[] paragraphs;
        DrawingGroup capture;
        readonly double dip;
        readonly Palette palette;
        readonly Dictionary<GlyphKey, Part> previous;
        Dictionary<GlyphKey, Part> labels;
        internal readonly Dictionary<string, Typeface[]> Faces = new Dictionary<string, Typeface[]>();
        TF.TextFormatter formatter;
        Slot[] slots;

        internal Shaper(Palette palette, double dip) {
            this.palette = palette;
            this.dip = dip;
            paragraphs = new LabelParagraph[palette.Fonts.Length];
            previous = AdjacentLabels(palette.Owner);
            if (palette.Owner.LabelCount > 1) ShapeLabels();
        }
        static bool PlainLabel(string text) {
            if (text.Length == 0 || text[0] == ' ' || text[text.Length - 1] == ' ') return false;
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                if (c < ' ' || c > '~' && !(c >= '\uAC00' && c <= '\uD7A3') && !(c >= '\u4E00' && c <= '\u9FFF')) return false;
            }
            return true;
        }
        void ShapeLabels() {
            List<string>[] groups = null;
            var commands = palette.Commands;
            for (int i = 0; i < commands.Length; i++) {
                if (commands[i].Kind != Op.Label) continue;
                TextRun run = commands[i].Label.Solo;
                if (run == null || run.Underline || !PlainLabel(run.Text)) continue;
                Part found;
                if (previous != null && Find(run.Text, palette.Fonts[run.Font], out found)) continue;
                if (groups == null) groups = new List<string>[palette.Fonts.Length];
                var group = groups[run.Font] ?? (groups[run.Font] = new List<string>());
                if (group.Count == 0 || group[group.Count - 1] != run.Text) group.Add(run.Text);
            }
            if (groups == null) return;
            for (int i = 0; i < groups.Length; i++) {
                if (groups[i] == null || groups[i].Count < 2) continue;
                try { ShapeGroup(i, groups[i]); }
                catch (Exception) { }
            }
        }
        void ShapeGroup(int font, List<string> values) {
            var source = new LabelSource();
            FontData data = palette.Fonts[font];
            GlyphTypeface face;
            if (!Face(data, Faces, false).TryGetGlyphTypeface(out face) || face.Symbol) return;
            double baseline;
            GlyphRun witness = null;
            using (var sample = FormatLine(font, values[0], source)) {
                if (sample == null) return;
                baseline = sample.Baseline;
                var sampleRuns = sample.GetIndexedGlyphRuns();
                if (sampleRuns == null) return;
                foreach (var entry in sampleRuns) {
                    if (witness != null) return;
                    witness = entry.GlyphRun;
                }
                if (witness == null) return;
            }
            string text = string.Join("\t", values);
            var properties = (LabelProperties)paragraphs[font].DefaultTextRunProperties;
            source.Set(text, properties, dip);
            using (var line = formatter.FormatLine(source, 0, 0, new LabelParagraph(properties, true), null)) {
                if (line.Length < text.Length || line.Baseline != baseline) return;
                var indexed = line.GetIndexedGlyphRuns();
                if (indexed == null) return;
                int index = 0, offset = 0;
                bool verified = false;
                foreach (var entry in indexed) {
                    int at = entry.TextSourceCharacterIndex;
                    while (index < values.Count && offset < at) offset += values[index++].Length + 1;
                    if (index >= values.Count) break;
                    string value = values[index];
                    if (offset != at || entry.TextSourceLength != value.Length) continue;
                    GlyphRun glyph = entry.GlyphRun;
                    if (glyph == null || glyph.BidiLevel != 0 || glyph.IsSideways || glyph.GlyphIndices.Count != value.Length ||
                        glyph.GlyphTypeface.FontUri != face.FontUri || glyph.GlyphTypeface.StyleSimulations != face.StyleSimulations ||
                        glyph.FontRenderingEmSize != properties.FontRenderingEmSize) continue;
                    double width = 0;
                    var advances = glyph.AdvanceWidths;
                    if (!verified && (index != 0 || witness.GlyphIndices.Count != glyph.GlyphIndices.Count)) return;
                    for (int j = 0; j < advances.Count; j++) {
                        if (!verified && (witness.GlyphIndices[j] != glyph.GlyphIndices[j] || witness.AdvanceWidths[j] != advances[j])) return;
                        width += advances[j];
                    }
                    verified = true;
                    if (!IsFinitePositive(width)) continue;
                    Keep(value, new Part { Font = data, Width = width, Baseline = baseline, Single = glyph, Batched = true });
                }
            }
        }
        internal bool Place(ref Part part) {
            if (!part.Batched) return false;
            GlyphRun g = part.Single;
            part.Batched = false;
            part.Shift = new Vector();
            try {
                part.Single = new GlyphRun(g.GlyphTypeface, g.BidiLevel, g.IsSideways, g.FontRenderingEmSize,
                    (float)dip, g.GlyphIndices, new Point(part.X, part.Y + part.Baseline),
                    g.AdvanceWidths, g.GlyphOffsets, g.Characters, g.DeviceFontName, g.ClusterMap, g.CaretStops, g.Language);
                return true;
            } catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
        internal bool Find(string value, FontData font, out Part part) {
            var key = new GlyphKey { Value = value, Font = font, Dip = dip };
            if (labels != null && labels.TryGetValue(key, out part)) return true;
            if (previous != null && previous.TryGetValue(key, out part)) {
                Keep(value, part);
                return true;
            }
            part = new Part();
            return false;
        }
        internal void Keep(string value, Part part) {
            if (part.Single == null && part.Glyphs == null) return;
            if (labels == null) labels = new Dictionary<GlyphKey, Part>(palette.Owner.LabelCount);
            labels[new GlyphKey { Value = value, Font = part.Font, Dip = dip }] = part;
        }
        internal void Begin(int count) {
            if (slots == null || slots.Length < count) Array.Resize(ref slots, count);
        }
        TF.TextLine FormatLine(int font, string value, LabelSource source) {
            FontData data = palette.Fonts[font];
            LabelParagraph paragraph = paragraphs[font];
            TF.TextLine line = null;
            try {
                FormattedText check = null;
                if (paragraph == null) {
                    check = Format(value, data, dip, Faces, Brushes.Black);
                    if (check == null) return null;
                    double size = IsFinitePositive(data.FontSize) ? data.FontSize : 16;
                    paragraph = new LabelParagraph(new LabelProperties(Face(data, Faces, false), size, dip));
                }
                if (formatter == null) {
                    formatter = spare ?? TF.TextFormatter.Create(TextFormattingMode.Ideal);
                    spare = null;
                }
                source.Set(value, paragraph.DefaultTextRunProperties, dip);
                line = formatter.FormatLine(source, 0, 0, paragraph, null);
                if (line.Length > value.Length || line.Length == value.Length && line.NewlineLength == 0) {
                    if (check == null) return line;
                    if (check.Baseline == line.Baseline && check.WidthIncludingTrailingWhitespace == line.WidthIncludingTrailingWhitespace) {
                        paragraphs[font] = paragraph;
                        return line;
                    }
                }
            } catch (Exception) { }
            if (line != null) line.Dispose();
            return null;
        }
        internal void Measure(int i, int font, string value, out double width, out double baseline) {
            Slot slot = slots[i];
            if (slot.Font != font || slot.Text != value) {
                if (slot.Line != null) slot.Line.Dispose();
                slots[i] = new Slot();
                slot = new Slot { Font = font, Text = value, Source = slot.Source ?? new LabelSource() };
                slot.Line = FormatLine(font, value, slot.Source);
                if (slot.Line != null) {
                    try {
                        slot.Width = slot.Line.WidthIncludingTrailingWhitespace;
                        slot.Baseline = slot.Line.Baseline;
                    } catch {
                        slot.Line.Dispose();
                        throw;
                    }
                } else {
                    slot.Formatted = Format(value, palette.Fonts[font], dip, Faces, Brushes.Black);
                    if (slot.Formatted != null) {
                        slot.Width = slot.Formatted.WidthIncludingTrailingWhitespace;
                        slot.Baseline = slot.Formatted.Baseline;
                    }
                }
                slots[i] = slot;
            }
            width = slot.Width;
            baseline = slot.Baseline;
        }
        internal GlyphRun[] Glyphs(int i, Point origin, out GlyphRun single) {
            single = null;
            Slot slot = slots[i];
            if (slot.Line == null && slot.Formatted == null) return null;
            if (capture == null) capture = new DrawingGroup();
            using (DrawingContext dc = capture.Open()) {
                if (slot.Line != null) slot.Line.Draw(dc, origin, TF.InvertAxes.None);
                else dc.DrawText(slot.Formatted, origin);
            }
            DrawingCollection children = capture.Children;
            if (children.Count == 1) {
                GlyphRunDrawing glyph = children[0] as GlyphRunDrawing;
                if (glyph != null && glyph.ForegroundBrush == Brushes.Black) single = glyph.GlyphRun;
                return null;
            }
            GlyphRun[] glyphs = new GlyphRun[children.Count];
            for (int j = 0; j < glyphs.Length; j++) {
                GlyphRunDrawing glyph = children[j] as GlyphRunDrawing;
                if (glyph == null || glyph.GlyphRun == null || glyph.ForegroundBrush != Brushes.Black) return null;
                glyphs[j] = glyph.GlyphRun;
            }
            return glyphs;
        }
        public void Dispose() {
            if (slots != null) foreach (Slot slot in slots) if (slot.Line != null) slot.Line.Dispose();
            if (formatter != null) {
                if (spare == null) spare = formatter;
                else formatter.Dispose();
            }
            if (labels != null) palette.Owner.Labels = labels;
        }
    }

    sealed class TextCollector {
        struct RunList {
            TextRun first;
            List<TextRun> list;
            internal int Count { get { return list != null ? list.Count : first == null ? 0 : 1; } }
            internal TextRun this[int index] { get { return list == null ? first : list[index]; } }
            internal void Add(TextRun run) {
                if (first == null) { first = run; return; }
                if (list == null) list = new List<TextRun> { first };
                list.Add(run);
            }
            internal void Prune() {
                if (list == null) {
                    if (first != null && string.IsNullOrWhiteSpace(first.Text)) first = null;
                } else {
                    PruneWhitespaceRuns(list);
                    first = null;
                }
            }
        }
        RunList runs;
        internal TextRun Solo { get { return runs.Count == 1 ? runs[0] : null; } }
        readonly double anchorX, anchorY, dx, dy, translateX, translateY;
        volatile Layout cached;
        internal readonly int Depth;
        string plain;
        StringBuilder parts;
        double X = double.NaN, Y = double.NaN, Dx, Dy;
        internal TextCollector(int depth, ref Attributes attrs, double tx, double ty) {
            Depth = depth;
            translateX = tx; translateY = ty;
            anchorX = Num(attrs.X, double.NaN);
            anchorY = Num(attrs.Y, double.NaN);
            dx = Num(attrs.Dx, 0);
            dy = Num(attrs.Dy, double.NaN);
        }
        internal void Move(ref Attributes attrs) {
            double x = Num(attrs.X, double.NaN), y = Num(attrs.Y, double.NaN);
            if (!double.IsNaN(x)) X = x;
            if (!double.IsNaN(y)) Y = y;
            Dx += Num(attrs.Dx, 0);
            Dy += Num(attrs.Dy, 0);
        }
        internal void Append(string value) {
            if (value.Length == 0) return;
            if (plain == null) { plain = value; return; }
            if (parts == null) parts = new StringBuilder(plain);
            parts.Append(value);
        }
        internal void Flush(ref Frame frame, Ctx ctx) {
            if (plain == null) return;
            runs.Add(new TextRun(parts == null ? plain : parts.ToString(), X, Y, Dx, Dy, ref frame.Style, frame.Opacity) {
                Fill = PaintSlot(frame.Style.Fill, frame.Style.FillOpacity, frame.Style.Color, ctx)
            });
            plain = null;
            parts = null;
            X = Y = double.NaN;
            Dx = Dy = 0;
        }
        internal bool Compile(Ctx ctx) {
            runs.Prune();
            if (runs.Count == 0) return false;
            ctx.Target.LabelCount += runs.Count;
            for (int i = 0; i < runs.Count; i++)
                ctx.Target.Bytes += 640L + 32L * runs[i].Text.Length + 2L * (256 + 32L * runs[i].Text.Length);
            ctx.Commands.Add(new DrawCmd { Kind = Op.Label, Label = this });
            return true;
        }
        bool Matches(Layout layout, Palette p, double dip) {
            if (layout == null || layout.Dip != dip) return false;
            for (int i = 0; i < runs.Count; i++) {
                FontData old = layout.Parts[i].Font, font = p.Fonts[runs[i].Font];
                if (old.FontSize != font.FontSize || old.Bold != font.Bold || old.Italic != font.Italic ||
                    old.FontFamily != font.FontFamily) return false;
            }
            return true;
        }
        internal void Emit(DrawingCollection target, Palette p, double dip, ref Shaper shaper) {
            Layout layout = cached;
            if (!Matches(layout, p, dip)) {
                if (shaper == null) shaper = new Shaper(p, dip);
                layout = Shape(p, dip, shaper);
                cached = layout;
            }
            for (int i = 0; i < runs.Count; i++) {
                TextRun run = runs[i];
                Brush brush = p.Brushes[run.Fill];
                Part part = layout.Parts[i];
                if (brush == null || !IsFinite(part.X) || !IsFinite(part.Y)) continue;
                double opacity = run.Opacity.Get(p);
                bool format = part.Single == null && part.Glyphs == null;
                bool moved = part.Shift.X != 0 || part.Shift.Y != 0;
                DrawingGroup wrapper = opacity < 1 || format || moved ? new DrawingGroup() : null;
                if (format) {
                    if (shaper == null) shaper = new Shaper(p, dip);
                    FormattedText formatted = Format(run.Text, part.Font, dip, shaper.Faces, brush);
                    if (formatted == null) continue;
                    if (run.Underline) formatted.SetTextDecorations(TextDecorations.Underline);
                    using (DrawingContext dc = wrapper.Open()) dc.DrawText(formatted, new Point(part.X, part.Y));
                } else {
                    DrawingCollection output = wrapper == null ? target : wrapper.Children;
                    if (part.Single != null) output.Add(Frozen(new GlyphRunDrawing(brush, part.Single)));
                    else foreach (GlyphRun glyph in part.Glyphs) output.Add(Frozen(new GlyphRunDrawing(brush, glyph)));
                }
                if (wrapper != null) {
                    if (moved) wrapper.Transform = new TranslateTransform(part.Shift.X, part.Shift.Y);
                    if (opacity < 1) wrapper.Opacity = opacity;
                    target.Add(Frozen(wrapper));
                }
            }
        }
        Layout Shape(Palette p, double dip, Shaper shaper) {
            Part[] parts = new Part[runs.Count];
            shaper.Begin(runs.Count);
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
                FontData font = p.Fonts[run.Font];
                Part part;
                if (!run.Underline && shaper.Find(run.Text, font, out part)) {
                    part.Shift = new Vector(part.X, part.Y);
                } else {
                    part = new Part { Font = font };
                    shaper.Measure(i, run.Font, run.Text, out part.Width, out part.Baseline);
                }
                part.X = x;
                part.Y = y - part.Baseline;
                parts[i] = part;
                x += part.Width;
            }
            ApplyAnchor(parts, first, runs.Count - 1);
            for (int i = 0; i < parts.Length; i++) {
                parts[i].X += translateX;
                parts[i].Y += translateY;
                if (runs[i].Underline || !IsFinite(parts[i].X) || !IsFinite(parts[i].Y)) continue;
                if (parts[i].Batched) {
                    if (shaper.Place(ref parts[i])) continue;
                    shaper.Measure(i, runs[i].Font, runs[i].Text, out parts[i].Width, out parts[i].Baseline);
                } else if (parts[i].Single != null || parts[i].Glyphs != null) {
                    Vector origin = parts[i].Shift;
                    Vector shift = new Vector(parts[i].X - origin.X, parts[i].Y - origin.Y);
                    if (origin.X + shift.X == parts[i].X && origin.Y + shift.Y == parts[i].Y) {
                        parts[i].Shift = shift;
                        continue;
                    }
                    parts[i].Shift = new Vector();
                    shaper.Measure(i, runs[i].Font, runs[i].Text, out parts[i].Width, out parts[i].Baseline);
                }
                parts[i].Glyphs = shaper.Glyphs(i, new Point(parts[i].X, parts[i].Y), out parts[i].Single);
                shaper.Keep(runs[i].Text, parts[i]);
            }
            return new Layout { Dip = dip, Parts = parts };
        }
        void ApplyAnchor(Part[] parts, int first, int last) {
            string anchor = runs[first].Anchor;
            if (anchor != "middle" && anchor != "end") return;
            double total = parts[last].X + parts[last].Width - parts[first].X;
            double shift = anchor == "middle" ? -total / 2 : -total;
            for (int i = first; i <= last; i++) parts[i].X += shift;
        }
    }

    static void PruneWhitespaceRuns(List<TextRun> runs) {
        for (int i = runs.Count - 1; i >= 0; i--) {
            TextRun run = runs[i];
            if (!string.IsNullOrWhiteSpace(run.Text)) continue;
            TextRun next = i + 1 < runs.Count ? runs[i + 1] : null;
            if (next == null || next.HasX || next.HasY || next.Dy != 0) { runs.RemoveAt(i); continue; }
            run.Text = " ";
        }
        while (runs.Count > 0 && string.IsNullOrWhiteSpace(runs[0].Text)) runs.RemoveAt(0);
    }

    sealed class Layout {
        internal double Dip;
        internal Part[] Parts;
    }
    struct Part {
        internal FontData Font;
        internal double X, Y, Width, Baseline;
        internal Vector Shift;
        internal bool Batched;
        internal GlyphRun Single;
        internal GlyphRun[] Glyphs;
    }

    sealed class TextRun {
        internal string Text;
        internal double X, Y, Dx, Dy;
        internal Scalar Opacity;
        internal int Fill, Font;
        internal string Anchor;
        internal bool HasX, HasY, Underline;
        internal TextRun(string text, double x, double y, double dx, double dy, ref SvgStyle style, Scalar opacity) {
            Text = text; X = x; Y = y; Dx = dx; Dy = dy; Opacity = opacity;
            Font = style.Font; Anchor = style.Anchor; Underline = style.Underline;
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
