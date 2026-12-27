using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
namespace MDNote {
static class MermaidOutput {
    internal const int RenderWaitMilliseconds = 3000;
    internal const double MaxDisplayWidth = 680;
    static readonly Names AllowedElements = new Names(
        "svg","g","text","tspan","path","rect","circle","ellipse","line","polyline","polygon","title","desc"
    );
    static readonly Names AllowedAttributes = new Names(
        "xmlns","viewBox","width","height","x","y","x1","y1","x2","y2","cx","cy","r","rx","ry","d","points",
        "transform","fill","stroke","stroke-width","stroke-dasharray","stroke-linecap","stroke-linejoin",
        "fill-opacity","stroke-opacity","opacity","text-anchor","dominant-baseline","font-size","font-weight",
        "font-style","font-family","class","dx","dy","style","baseline-shift","text-decoration"
    );

    internal static bool IsMermaidInfo(string info) {
        return string.Equals(Markdown.FirstLanguageWord(info), "mermaid", StringComparison.OrdinalIgnoreCase);
    }

    internal static int DocumentBudgetMilliseconds = 8000;
#if PROBES
    internal static int DiagDelayMilliseconds;
    internal static long DiagEngineCalls, DiagCacheHits, DiagBudgetSkips;
    internal static Action<string> DiagStyleDropped;
#endif
    static readonly object Sync = MermaidRender.Sync;
    [ThreadStatic] static int documentDepth;
    [ThreadStatic] static int documentSpent;
    internal struct DocumentScope { internal int Depth, Spent; }
    internal static DocumentScope SuspendDocument() { var s = new DocumentScope { Depth = documentDepth, Spent = documentSpent }; documentDepth = 0; documentSpent = 0; return s; }
    internal static void ResumeDocument(DocumentScope scope) { documentDepth = scope.Depth; documentSpent = scope.Spent; }
    internal static void BeginDocument() { if (documentDepth++ == 0) documentSpent = 0; }
    internal static void EndDocument() { if (documentDepth > 0) documentDepth--; }
    internal static void ClearCache() { MermaidRender.ClearOutput(); }
    internal static readonly IdleEviction Idle = new IdleEviction(ClearCache, 600);

    internal static string RenderSvg(string source, string fontFamily, double fontSize, out double width, out double height) {
        width = 0;
        height = 0;
        try {
            int firstCr;
            if (!MermaidRender.WithinSourceLimits(source, out firstCr) || string.IsNullOrWhiteSpace(source)) return null;
            Idle.Touch();
            if (MermaidEngine.Unavailable) return null;
            if (!SvgToWpf.IsFinitePositive(fontSize) || fontSize < 4) fontSize = 16;
            string family = string.IsNullOrEmpty(fontFamily) ? "Segoe UI" : fontFamily;
            source = MermaidRender.FenceSource(source, firstCr);
            string key = source + MermaidRender.Suffix(family, fontSize, 1.0);
            int wait = RenderWaitMilliseconds;
            bool scoped, owner;
            MermaidRender.Flight flight;
            lock (Sync) {
                string cached;
                if (MermaidRender.TryOutputLocked(key, out cached, out width, out height)) {
#if PROBES
                    System.Threading.Interlocked.Increment(ref DiagCacheHits);
#endif
                    return cached;
                }
                scoped = documentDepth > 0;
                if (scoped) {
                    int left = DocumentBudgetMilliseconds - documentSpent;
                    if (left <= 0) {
#if PROBES
                        System.Threading.Interlocked.Increment(ref DiagBudgetSkips);
#endif
                        return null;
                    }
                    if (left < wait) wait = left;
                }
                flight = MermaidRender.ClaimLocked(key, out owner);
            }
            int started = Environment.TickCount;
            MermaidResult result = null;
            try {
                if (!owner) {
                    MermaidRender.Promote(flight);
                    result = MermaidRender.WaitFor(flight, wait);
                    if (!MermaidRender.Cacheable(result)) return null;
#if PROBES
                    System.Threading.Interlocked.Increment(ref DiagCacheHits);
#endif
                    if (result.Error != null) return null;
                    width = result.Width;
                    height = result.Height;
                    return result.Svg;
                }
#if PROBES
                int delay = DiagDelayMilliseconds;
                if (delay > 0) {
                    if (delay > wait) delay = wait;
                    System.Threading.Thread.Sleep(delay);
                    wait -= delay;
                }
#endif
                if (wait > 0) {
#if PROBES
                    System.Threading.Interlocked.Increment(ref DiagEngineCalls);
#endif
                    result = MermaidEngine.RenderSync(source, family, fontSize, 1.0, wait);
                }
#if PROBES
                else if (scoped) System.Threading.Interlocked.Increment(ref DiagBudgetSkips);
#endif
            } finally {
                if (scoped) documentSpent += Math.Max(0, unchecked(Environment.TickCount - started));
                if (owner) MermaidRender.Complete(flight, result, false);
            }
            if (result == null || result.Error != null) return null;
            if (result.Svg == null || result.Svg.Length == 0) return null;
            width = result.Width;
            height = result.Height;
            return result.Svg;
        } catch (Exception) {
            width = 0;
            height = 0;
            return null;
        }
    }

    internal static FrameworkElement CreatePicture(string source, string fontFamily, double fontSize, bool dark) {
        try {
            double engineWidth, engineHeight;
            string svg = RenderSvg(source, fontFamily, fontSize, out engineWidth, out engineHeight);
            if (svg == null) return null;
            SvgTheme theme = dark ? DarkTheme() : new SvgTheme();
            if (!dark) theme.Vars["--pele-surface-alt"] = MermaidRender.LightSurfaceAlt;
            theme.FontFamily = string.IsNullOrEmpty(fontFamily) ? "Segoe UI" : fontFamily;
            theme.PixelsPerDip = 1.0;
            double convertedWidth, convertedHeight;
            string error;
            Drawing drawing = SvgToWpf.Convert(svg, theme, out convertedWidth, out convertedHeight, out error);
            if (drawing == null) return null;
            double width = SvgToWpf.IsFinitePositive(convertedWidth) ? convertedWidth : engineWidth;
            double height = SvgToWpf.IsFinitePositive(convertedHeight) ? convertedHeight : engineHeight;
            if (!SvgToWpf.IsFinitePositive(width) || !SvgToWpf.IsFinitePositive(height)) return null;
            if (width > MaxDisplayWidth) {
                height = height * (MaxDisplayWidth / width);
                width = MaxDisplayWidth;
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return new Image { Source = image, Stretch = Stretch.Uniform, Width = width, Height = height, Focusable = false };
        } catch (Exception) {
            return null;
        }
    }

    static SvgTheme DarkTheme() {
        SvgTheme theme = new SvgTheme();
        theme.Vars["--pele-bg"] = "#1e1e1e";
        theme.Vars["--pele-fg"] = "#e0e0e0";
        theme.Vars["--pele-muted"] = "#a0a0a0";
        theme.Vars["--pele-line"] = "#c8c8c8";
        theme.Vars["--pele-surface"] = "#3c3f44";
        theme.Vars["--pele-surface-alt"] = "#565a62";
        theme.Vars["--pele-border"] = "#7d7d7d";
        theme.Vars["--pele-accent"] = "#7aa2f7";
        return theme;
    }

    sealed class Atom {
        internal string Name, Closing, Empty, Attribute;
        internal int Index;
        internal ulong Bit;
        internal Atom Next;
        internal bool Text, Plain;
    }
    sealed class Names {
        readonly Atom[] buckets = new Atom[256];
        internal readonly int Count;
        static int Bucket(string text, int start, int length) {
            return (length * 71 + (text[start] | 32) * 23 + (text[start + length - 1] | 32)) & 255;
        }
        internal Names(params string[] words) {
            Count = words.Length;
            for (int i = 0; i < words.Length; i++) {
                string word = words[i];
                int slot = Bucket(word, 0, word.Length);
                buckets[slot] = new Atom { Name = word, Index = i, Attribute = " " + word + "=\"", Bit = 1UL << i, Next = buckets[slot],
                    Closing = "</" + word + ">", Empty = "></" + word + ">", Plain = word != "style" && word != "xmlns",
                    Text = word == "text" || word == "tspan" || word == "title" || word == "desc" };
            }
        }
        internal Atom Find(string text, int start, int length) {
            bool exact;
            return Find(text, start, length, out exact);
        }
        internal Atom Find(string text, int start, int length, out bool exact) {
            exact = false;
            if (length <= 0) return null;
            for (Atom atom = buckets[Bucket(text, start, length)]; atom != null; atom = atom.Next) {
                if (length != atom.Name.Length) continue;
                exact = length <= 2 ? text[start] == atom.Name[0] && (length == 1 || text[start + 1] == atom.Name[1]) :
                    string.CompareOrdinal(text, start, atom.Name, 0, length) == 0;
                if (exact ||
                    string.Compare(text, start, atom.Name, 0, length, StringComparison.OrdinalIgnoreCase) == 0) return atom;
            }
            return null;
        }
    }

    [ThreadStatic] static Sanitizer available;
    internal static string SanitizeSvg(string svg) {
        if (string.IsNullOrEmpty(svg)) return null;
        Sanitizer scanner = available ?? new Sanitizer();
        available = null;
        try { return scanner.Read(svg); }
        catch (XmlException) { return null; }
        finally {
            scanner.Reset();
            available = scanner;
        }
    }

    struct Tag {
        internal int Start, Local, End, Namespaces;
        internal Atom Element;
        internal bool Exact;
    }
    struct Binding {
        internal SvgSlice Prefix, Uri;
    }
    struct QualifiedName : IEquatable<QualifiedName> {
        internal SvgSlice Prefix, Local;
        public bool Equals(QualifiedName other) { return Prefix.Equals(other.Prefix) && Local.Equals(other.Local); }
        public override bool Equals(object other) { return other is QualifiedName && Equals((QualifiedName)other); }
        public override int GetHashCode() { return Prefix.GetHashCode() ^ Local.GetHashCode(); }
    }
    struct Part {
        internal string Text;
        internal int Start, End;
        internal bool Escape, Url, Script;
        internal SvgSlice Slice { get { return new SvgSlice(Text, Start, End); } }
    }
    struct SvgSlice : IEquatable<SvgSlice> {
        internal readonly string Text;
        internal readonly int Start, End;
        internal SvgSlice(string text, int start, int end) { Text = text; Start = start; End = end; }
        internal bool Is(string value) {
            return End - Start == value.Length && string.CompareOrdinal(Text, Start, value, 0, value.Length) == 0;
        }
        public bool Equals(SvgSlice other) {
            int length = End - Start;
            return length == other.End - other.Start && (length == 0 || string.CompareOrdinal(Text, Start, other.Text, other.Start, length) == 0);
        }
        public override bool Equals(object other) { return other is SvgSlice && Equals((SvgSlice)other); }
        public override int GetHashCode() {
            int hash = 0;
            for (int i = Start; i < End; i++) hash = unchecked(hash * 31 + Text[i]);
            return hash;
        }
    }
    sealed class SvgBuffer {
        char[] data;
        internal int Length;
        internal int Capacity { get { return data.Length; } }
        internal SvgBuffer(int capacity) { data = new char[capacity]; }
        void Grow(int count) {
            int required = checked(Length + count);
            Array.Resize(ref data, data.Length <= int.MaxValue / 2 ? Math.Max(required, data.Length * 2) : required);
        }
        internal SvgBuffer Append(string text, int from, int count) {
            if (count > data.Length - Length) Grow(count);
            text.CopyTo(from, data, Length, count);
            Length += count;
            return this;
        }
        internal SvgBuffer Append(string text) { return Append(text, 0, text.Length); }
        internal SvgBuffer Append(char value) {
            if (Length == data.Length) Grow(1);
            data[Length++] = value;
            return this;
        }
        internal void Repeat(int from, int count) {
            if (count > data.Length - Length) Grow(count);
            Array.Copy(data, from, data, Length, count);
            Length += count;
        }
        public override string ToString() { return new string(data, 0, Length); }
    }
    sealed class Sanitizer {
        const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
        const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
        struct StyleCopy {
            internal int Start, Length, Offset, Count;
            internal bool Unchanged;
        }
        struct AttributeRun {
            internal int Start, Length, Count;
            internal ulong Mask;
        }
        readonly Tag[] stack = new Tag[65];
        readonly StyleCopy[] styles = new StyleCopy[AllowedElements.Count];
        readonly List<Binding> bindings = new List<Binding>();
        readonly List<QualifiedName> qualified = new List<QualifiedName>();
        readonly HashSet<SvgSlice> unusual = new HashSet<SvgSlice>();
        readonly HashSet<QualifiedName> expanded = new HashSet<QualifiedName>();
        readonly Atom[] predicted = new Atom[AllowedElements.Count * AllowedAttributes.Count];
        readonly AttributeRun[] runs = new AttributeRun[AllowedElements.Count * AllowedAttributes.Count];
        StringBuilder decoded = new StringBuilder();
        SvgBuffer output;
        WeakReference<SvgBuffer> largeOutput;
#if PROBES
        readonly List<string> dropped = new List<string>();
#endif
        string source;
        int p, depth, elements, runStart, runEnd;

        SvgBuffer Write() {
            if (output == null) {
                if (largeOutput == null || !largeOutput.TryGetTarget(out output)) output = new SvgBuffer(source.Length);
                else output.Length = 0;
            }
            if (runStart != runEnd) {
                output.Append(source, runStart, runEnd - runStart);
                runStart = runEnd;
            }
            return output;
        }

        void Keep(int start, int end) {
            if (start == end) return;
            if (start != runEnd) {
                if (runStart != runEnd) Write();
                runStart = start;
            }
            runEnd = end;
        }

        internal void Reset() {
            source = null;
            p = depth = elements = runStart = runEnd = 0;
            Array.Clear(styles, 0, styles.Length);
            Array.Clear(runs, 0, runs.Length);
            if (output != null) {
                if (output.Capacity > 65536) {
                    if (largeOutput == null) largeOutput = new WeakReference<SvgBuffer>(output);
                    else largeOutput.SetTarget(output);
                    output = null;
                } else output.Length = 0;
            }
            if (decoded.Capacity > 65536) decoded = new StringBuilder();
            else decoded.Length = 0;
            bindings.Clear();
            qualified.Clear();
            unusual.Clear();
            expanded.Clear();
#if PROBES
            dropped.Clear();
#endif
        }

        internal string Read(string svg) {
            source = svg;
            while (p < svg.Length) {
                if (svg[p] != '<') {
                    if (depth == 0) { if (!Space()) return null; }
                    else if (!Text(false)) return null;
                    continue;
                }
                if (++p == svg.Length) return null;
                char c = svg[p];
                if (c == '/') {
                    if (depth == 0) return null;
                    Tag tag = stack[depth - 1];
                    int closing = p - 1;
                    p++;
                    int length = tag.End - tag.Start;
                    if (length > svg.Length - p || string.CompareOrdinal(svg, p, svg, tag.Start, length) != 0) return null;
                    p += length;
                    Space();
                    if (!Take('>')) return null;
                    Close(tag, closing);
                } else if (c == '!') {
                    p++;
                    if (Take("--")) {
                        int end = svg.IndexOf("--", p, StringComparison.Ordinal);
                        if (end < 0 || !Characters(end)) return null;
                        p = end + 2;
                        if (!Take('>')) return null;
                    } else if (depth == 0 || !Take("[CDATA[") || !Text(true)) return null;
                } else if (c == '?') {
                    if (!Instruction()) return null;
                } else if (!Open()) return null;
            }
            if (depth != 0 || elements == 0) return null;
#if PROBES
            Action<string> report = DiagStyleDropped;
            if (report != null) foreach (string declaration in dropped) report(declaration);
#endif
            if (output == null || output.Length == 0) return svg.Substring(runStart, runEnd - runStart);
            return Write().ToString();
        }

        bool Take(char c) {
            if (p >= source.Length || source[p] != c) return false;
            p++;
            return true;
        }
        bool Take(string token) {
            if (source.Length - p < token.Length || string.CompareOrdinal(source, p, token, 0, token.Length) != 0) return false;
            p += token.Length;
            return true;
        }
        static bool White(char c) { return c == ' ' || c == '\t' || c == '\n' || c == '\r'; }
        bool Space() {
            int start = p;
            while (p < source.Length && White(source[p])) p++;
            return p != start;
        }
        static bool Letter(char c) { int lower = c | 32; return lower >= 'a' && lower <= 'z'; }
        bool LocalName() {
            if (p >= source.Length) return false;
            string s = source;
            int start = p;
            char c = s[p];
            if (c != '_' && !Letter(c) && c < 128) return false;
            bool unicode = c >= 128;
            while (++p < s.Length) {
                c = s[p];
                if (Letter(c) || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_') continue;
                if (c < 128) break;
                unicode = true;
            }
            if (unicode) XmlConvert.VerifyNCName(s.Substring(start, p - start));
            return true;
        }
        bool Name(out int local) {
            local = p;
            if (!LocalName()) return false;
            if (!Take(':')) return true;
            local = p;
            return LocalName();
        }
        bool Characters(int end) {
            for (int i = p; i < end; i++) {
                char c = source[i];
                if (c < ' ' && !White(c)) return false;
                if (c >= '\ud800' && !XmlConvert.IsXmlChar(c) && !(char.IsHighSurrogate(c) && ++i < end && char.IsLowSurrogate(source[i]))) return false;
            }
            return true;
        }
        bool Instruction() {
            int start = ++p;
            if (!LocalName()) return false;
            if (p - start == 3 && string.Compare(source, start, "xml", 0, 3, StringComparison.OrdinalIgnoreCase) == 0) {
                if (start != 2 || string.CompareOrdinal(source, start, "xml", 0, 3) != 0) return false;
                return Declaration();
            }
            if (!Space()) return Take("?>");
            int end = source.IndexOf("?>", p, StringComparison.Ordinal);
            if (end < 0 || !Characters(end)) return false;
            p = end + 2;
            return true;
        }
        bool Declaration() {
            int field = 0;
            while (Space()) {
                if (field == 0 && Take("version")) field = 1;
                else if (field == 1 && Take("encoding")) field = 2;
                else if (field > 0 && field < 3 && Take("standalone")) field = 3;
                else break;
                Space();
                if (!Take('=')) return false;
                Space();
                if (p >= source.Length) return false;
                char quote = source[p++];
                if (quote != '"' && quote != '\'') return false;
                if (field == 1) {
                    if (!Take("1.0")) return false;
                } else if (field == 2) {
                    if (p >= source.Length || !Letter(source[p])) return false;
                    while (++p < source.Length) {
                        char c = source[p];
                        if (!Letter(c) && (c < '0' || c > '9') && c != '.' && c != '-' && c != '_') break;
                    }
                } else if (!Take("yes") && !Take("no")) return false;
                if (!Take(quote)) return false;
            }
            return field > 0 && Take("?>");
        }

        bool Open() {
            if (depth >= stack.Length || (depth == 0 && elements != 0) || ++elements > SvgToWpf.MaxElements) return false;
            Tag tag = new Tag { Start = p, Namespaces = bindings.Count };
            if (!Name(out tag.Local)) return false;
            tag.End = p;
            if (depth == 0 || stack[depth - 1].Element != null) {
                tag.Element = AllowedElements.Find(source, tag.Local, tag.End - tag.Local, out tag.Exact);
                if (depth == 0 && (tag.Element == null || tag.Element.Name != "svg")) return false;
            }
            if (tag.Element != null && tag.Start != tag.Local) Keep(tag.Start - 1, tag.Start);
            if (!Attributes(tag)) return false;
            if (tag.Start != tag.Local && ResolvePrefix(new SvgSlice(source, tag.Start, tag.Local - 1)).Text == null) return false;
            bool empty = Take('/');
            if (!Take('>')) return false;
            if (empty && tag.Exact && bindings.Count == tag.Namespaces) {
                Write().Append(tag.Element.Empty);
                return true;
            }
            if (tag.Element != null) {
                if (empty) Write().Append('>');
                else Keep(p - 1, p);
            }
            stack[depth++] = tag;
            if (empty) Close(tag, -1);
            return true;
        }
        void Close(Tag tag, int closing) {
            depth--;
            if (tag.Element != null) {
                if (closing >= 0 && tag.Start == tag.Local && p - closing == tag.End - tag.Start + 3) Keep(closing, p);
                else if (tag.Exact) Write().Append(tag.Element.Closing);
                else Write().Append("</").Append(source, tag.Local, tag.End - tag.Local).Append('>');
            }
            if (bindings.Count != tag.Namespaces) bindings.RemoveRange(tag.Namespaces, bindings.Count - tag.Namespaces);
        }

        SvgSlice ResolvePrefix(SvgSlice prefix) {
            if (prefix.Is("xml")) return new SvgSlice(XmlNamespace, 0, XmlNamespace.Length);
            for (int i = bindings.Count - 1; i >= 0; i--)
                if (bindings[i].Prefix.Equals(prefix)) return bindings[i].Uri;
            return default(SvgSlice);
        }

        bool Entity(ref int i) {
            string s = source;
            if (++i == s.Length) return false;
            if (s[i] == '#') {
                i++;
                bool hex = i < s.Length && s[i] == 'x';
                if (hex) i++;
                int value = 0, start = i;
                for (; i < s.Length && s[i] != ';'; i++) {
                    char c = s[i];
                    int digit;
                    if (c >= '0' && c <= '9') digit = c - '0';
                    else if (hex && (c | 32) >= 'a' && (c | 32) <= 'f') digit = (c | 32) - 'a' + 10;
                    else return false;
                    value = value * (hex ? 16 : 10) + digit;
                    if (value > 0x10ffff) return false;
                }
                if (i == start || i == s.Length) return false;
                if (value <= 0xffff) {
                    if (!XmlConvert.IsXmlChar((char)value)) return false;
                    decoded.Append((char)value);
                } else {
                    value -= 0x10000;
                    decoded.Append((char)(0xd800 + (value >> 10))).Append((char)(0xdc00 + (value & 1023)));
                }
                i++;
                return true;
            }
            p = i;
            if (Take("amp;")) decoded.Append('&');
            else if (Take("gt;")) decoded.Append('>');
            else if (Take("lt;")) decoded.Append('<');
            else if (Take("quot;")) decoded.Append('"');
            else if (Take("apos;")) decoded.Append('\'');
            else return false;
            i = p;
            return true;
        }
        const byte AttributeSpecial = 1, TextSpecial = 2;
        static readonly byte[] Specials = SpecialChars();
        static byte[] SpecialChars() {
            byte[] table = new byte[char.MaxValue + 1];
            for (int i = 0; i < ' '; i++) table[i] = AttributeSpecial | TextSpecial;
            for (int i = 0xd800; i < table.Length; i++) table[i] = AttributeSpecial | TextSpecial;
            foreach (char c in "<>&") table[c] = AttributeSpecial | TextSpecial;
            foreach (char c in "\"'UuJj\t\n") table[c] = AttributeSpecial;
            return table;
        }
        static int PlainEnd(string text, int i, int end) {
            byte[] specials = Specials;
            while (i < end) {
                char c = text[i];
                if ((specials[c] & AttributeSpecial) != 0) {
                    if ((c | 32) != 'u' || i + 1 < end && (text[i + 1] | 32) == 'r') break;
                }
                i++;
            }
            return i;
        }
        static int PlainTextEnd(string text, int i) {
            byte[] specials = Specials;
            while (i < text.Length) {
                char c = text[i];
                if ((specials[c] & TextSpecial) == 0) { i++; continue; }
                if (c == '<') return i;
                if (c != '&' || text.Length - i < 4) return -1;
                char entity = text[i + 1];
                if ((entity == 'l' || entity == 'g') && text[i + 2] == 't' && text[i + 3] == ';') i += 4;
                else if (entity == 'a' && text.Length - i >= 5 && text[i + 2] == 'm' && text[i + 3] == 'p' && text[i + 4] == ';') i += 5;
                else return -1;
            }
            return -1;
        }
        bool Content(char quote, bool cdata, out Part part) {
            string s = source;
            bool attr = quote != '\0';
            part = new Part { Text = s, Start = p };
            int end = cdata ? s.IndexOf("]]>", p, StringComparison.Ordinal) : s.Length;
            if (end < 0) return false;
            int i = p, mark = i;
            while (i < end) {
                i = PlainEnd(s, i, end);
                if (i == end) break;
                char c = s[i];
                if (attr && c == quote) break;
                if (c == '<' && !cdata) {
                    if (attr) return false;
                    break;
                }
                if (c == '&' && !cdata) {
                    if (mark == part.Start) decoded.Length = 0;
                    decoded.Append(s, mark, i - mark);
                    if (!Entity(ref i)) return false;
                    mark = i;
                    continue;
                }
                if (c < ' ') {
                    if (!White(c)) return false;
                    if (attr || c == '\r') {
                        if (mark == part.Start) decoded.Length = 0;
                        decoded.Append(s, mark, i - mark).Append(attr ? ' ' : '\n');
                        if (c == '\r' && i + 1 < end && s[i + 1] == '\n') i++;
                        mark = ++i;
                        continue;
                    }
                } else if (c >= '\ud800' && !XmlConvert.IsXmlChar(c)) {
                    if (!char.IsHighSurrogate(c) || ++i == end || !char.IsLowSurrogate(s[i])) return false;
                } else if (c == '>') {
                    if (!attr && !cdata && i >= part.Start + 2 && s[i - 1] == ']' && s[i - 2] == ']') return false;
                    part.Escape = true;
                } else if (attr) {
                    if (c == '"' || c == '\'') part.Escape = true;
                    else if ((c | 32) == 'u' && i + 3 < end && (s[i + 1] | 32) == 'r' && (s[i + 2] | 32) == 'l' && s[i + 3] == '(')
                        part.Url = true;
                    else if ((c | 32) == 'j' && end - i >= 11 && string.Compare(s, i, "javascript:", 0, 11, StringComparison.OrdinalIgnoreCase) == 0)
                        part.Script = true;
                } else if (cdata && (c == '<' || c == '&')) part.Escape = true;
                i++;
            }
            if (attr && i == end) return false;
            part.End = i;
            if (mark != part.Start) {
                part.Text = decoded.Append(s, mark, i - mark).ToString();
                part.Start = 0;
                part.End = part.Text.Length;
                part.Escape = true;
                if (attr) {
                    part.Url = part.Text.IndexOf("url(", StringComparison.OrdinalIgnoreCase) >= 0;
                    part.Script = part.Text.IndexOf("javascript:", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            p = i + (cdata ? 3 : attr ? 1 : 0);
            return true;
        }

        bool Text(bool cdata) {
            Atom element = stack[depth - 1].Element;
            if (!cdata) {
                int end = PlainTextEnd(source, p);
                if (end >= 0) {
                    if (element != null && element.Text) Keep(p, end);
                    p = end;
                    return true;
                }
            }
            Part part;
            if (!Content('\0', cdata, out part)) return false;
            if (element != null && element.Text) {
                if (part.Escape) AppendEscaped(Write(), part.Text, part.Start, part.End, false);
                else Keep(part.Start, part.End);
            }
            return true;
        }
        bool Attributes(Tag tag) {
            ulong seen = 0;
            if (unusual.Count != 0) unusual.Clear();
            if (qualified.Count != 0) qualified.Clear();
            string s = source;
            int run = tag.Local == tag.Start ? tag.Start - 1 : tag.Local;
            int prediction = tag.Element == null ? 0 : tag.Element.Index * AllowedAttributes.Count;
            for (;;) {
                if (tag.Element != null) {
                    int first = prediction, from = p;
                    ulong prior = seen;
                    AttributeRun previous = runs[first];
                    bool repeated = previous.Length != 0 && previous.Length <= s.Length - p &&
                        string.CompareOrdinal(s, previous.Start, s, p, previous.Length) == 0;
                    if (repeated) {
                        if ((seen & previous.Mask) != 0) return false;
                        seen |= previous.Mask;
                        prediction += previous.Count;
                        p += previous.Length;
                    }
                    while (p < s.Length && s[p] == ' ') {
                        Atom plain = predicted[prediction];
                        if (plain == null || s.Length - p < plain.Attribute.Length ||
                            string.CompareOrdinal(s, p, plain.Attribute, 0, plain.Attribute.Length) != 0) {
                            int name = p + 1, i = name;
                            while (i < s.Length) {
                                char c = s[i];
                                if (!Letter(c) && c != '-' && (c < '0' || c > '9')) break;
                                i++;
                            }
                            if (i + 1 >= s.Length || s[i] != '=' || s[i + 1] != '"') break;
                            bool canonical;
                            plain = AllowedAttributes.Find(s, name, i - name, out canonical);
                            if (!canonical || !plain.Plain) break;
                            predicted[prediction] = plain;
                        }
                        int end = PlainEnd(s, p + plain.Attribute.Length, s.Length);
                        if (end == s.Length || s[end] != '"') break;
                        if ((seen & plain.Bit) != 0) return false;
                        seen |= plain.Bit;
                        prediction++;
                        p = end + 1;
                    }
                    if (p > from && (!repeated || p - from != previous.Length))
                        runs[first] = new AttributeRun { Start = from, Length = p - from, Count = prediction - first, Mask = seen ^ prior };
                    Keep(run, p);
                }
                if (!Space()) break;
                if (p == s.Length) return false;
                if (s[p] == '/' || s[p] == '>') break;
                int start = p, local;
                if (!Name(out local)) return false;
                int length = p - local;
                bool prefixed = start != local;
                bool declaration = prefixed && local - start == 6 && string.CompareOrdinal(s, start, "xmlns", 0, 5) == 0;
                bool exact = false;
                Atom atom = prefixed ? null : AllowedAttributes.Find(s, local, length, out exact);
                if (exact) {
                    if ((seen & atom.Bit) != 0) return false;
                    seen |= atom.Bit;
                } else if (!unusual.Add(new SvgSlice(s, atom == null ? start : local, p))) return false;
                if (atom != null && atom.Name == "style" && tag.Element != null && RepeatStyle(local - 1, tag.Element.Index)) {
                    run = p;
                    continue;
                }
                Space();
                if (!Take('=')) return false;
                Space();
                if (p == s.Length) return false;
                char quote = s[p++];
                if (quote != '"' && quote != '\'') return false;
                Part part;
                if (!Content(quote, false, out part)) return false;
                run = p;
                if (declaration) {
                    SvgSlice prefix = new SvgSlice(s, local, local + length), uri = part.Slice;
                    if (prefix.Is("xmlns") || uri.Start == uri.End || uri.Is(XmlnsNamespace) || prefix.Is("xml") != uri.Is(XmlNamespace)) return false;
                    bindings.Add(new Binding { Prefix = prefix, Uri = uri });
                    continue;
                }
                if (prefixed) {
                    QualifiedName attribute = new QualifiedName { Prefix = new SvgSlice(s, start, local - 1), Local = new SvgSlice(s, local, local + length) };
                    if (attribute.Prefix.Is("xml") && attribute.Local.Is("space")) {
                        int first = part.Start, last = part.End;
                        while (first < last && White(part.Text[first])) first++;
                        while (last > first && White(part.Text[last - 1])) last--;
                        SvgSlice space = new SvgSlice(part.Text, first, last);
                        if (!space.Is("default") && !space.Is("preserve")) return false;
                    }
                    qualified.Add(attribute);
                } else if (exact && atom.Name == "xmlns") {
                    SvgSlice uri = part.Slice;
                    if (uri.Is(XmlnsNamespace) || uri.Is(XmlNamespace)) return false;
                }
                if (tag.Element == null || atom == null || part.Script) continue;
                if (atom.Name == "style") {
                    if (!part.Url) Style(part, local, length, tag.Element.Index);
                    continue;
                }
                if (part.Url) {
                    string stripped = StripUrlFunctions(part.Slice);
                    if (stripped.Length == 0 || stripped.IndexOf("url(", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        stripped.IndexOf("javascript:", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    part = new Part { Text = stripped, End = stripped.Length, Escape = true };
                }
                if (!part.Escape && quote == '"' && start == local && part.Start == local + length + 2 && s[start - 1] == ' ') {
                    Keep(start - 1, p);
                } else {
                    SvgBuffer target = Write().Append(' ').Append(s, local, length).Append("=\"");
                    if (part.Escape) AppendEscaped(target, part.Text, part.Start, part.End, true);
                    else target.Append(part.Text, part.Start, part.End - part.Start);
                    target.Append('"');
                }
            }
            if (qualified.Count > 0) {
                expanded.Clear();
                foreach (QualifiedName attribute in qualified) {
                    SvgSlice uri = ResolvePrefix(attribute.Prefix);
                    if (uri.Text == null || !expanded.Add(new QualifiedName { Prefix = uri, Local = attribute.Local })) return false;
                }
            }
            return true;
        }

        static bool BlockedStyle(Part part) {
            string s = part.Text;
            for (int i = part.Start; i < part.End; i++) {
                char c = s[i];
                if (c == '<' || c == '\\') return true;
                if ((c | 32) == 'j' && part.End - i >= 10 && string.Compare(s, i, "javascript", 0, 10, StringComparison.OrdinalIgnoreCase) == 0)
                    return true;
                if ((c | 32) == 'e' && part.End - i >= 10 && (s[i + 1] | 32) == 'x' &&
                    string.Compare(s, i, "expression", 0, 10, StringComparison.OrdinalIgnoreCase) == 0) return true;
                if (c == '@' && part.End - i >= 7 && string.Compare(s, i, "@import", 0, 7, StringComparison.OrdinalIgnoreCase) == 0)
                    return true;
            }
            return false;
        }

        int Written { get { return (output == null ? 0 : output.Length) + (runEnd - runStart); } }
        bool RepeatStyle(int start, int index) {
#if PROBES
            if (DiagStyleDropped != null) return false;
#endif
            StyleCopy previous = styles[index];
            if (previous.Length == 0 || previous.Length > source.Length - start ||
                string.CompareOrdinal(source, previous.Start, source, start, previous.Length) != 0) return false;
            p = start + previous.Length;
            if (previous.Unchanged) Keep(start, p);
            else if (previous.Count != 0) Write().Repeat(previous.Offset, previous.Count);
            return true;
        }
        void Style(Part part, int local, int length, int index) {
            int start = local - 1;
            int before = Written;
            CleanStyle(part, local, length);
            styles[index] = new StyleCopy { Start = start, Length = p - start, Offset = before, Count = Written - before,
                Unchanged = runStart <= start && runEnd == p };
        }
        void CleanStyle(Part part, int local, int length) {
            if (BlockedStyle(part)) return;
            string s = part.Text;
            bool inline = !part.Escape && part.Start == local + length + 2 && s[local - 1] == ' ' && s[part.Start - 1] == '"';
            bool kept = false;
            int i = part.Start;
            while (i < part.End) {
                int start = i, colon = -1;
                while (i < part.End && s[i] != ';') {
                    if (s[i] == ':' && colon < 0) colon = i;
                    i++;
                }
                int end = i++;
                while (start < end && char.IsWhiteSpace(s[start])) start++;
                while (end > start && char.IsWhiteSpace(s[end - 1])) end--;
                if (start == end) continue;
                int nameEnd = colon, value = colon + 1;
                while (nameEnd > start && char.IsWhiteSpace(s[nameEnd - 1])) nameEnd--;
                if (colon >= 0) while (value < end && char.IsWhiteSpace(s[value])) value++;
                if (nameEnd <= start || !SafeStyleName(s, start, nameEnd) || !SafeStyleValue(s, value, end)) {
#if PROBES
                    if (DiagStyleDropped != null) dropped.Add(s.Substring(start, end - start));
#endif
                    continue;
                }
                if (kept) {
                    if (inline && s[start - 1] == ';') Keep(start - 1, start);
                    else Write().Append(';');
                } else if (inline) Keep(local - 1, part.Start);
                else Write().Append(' ').Append(source, local, length).Append("=\"");
                kept = true;
                if (!part.Escape) {
                    if (nameEnd == colon && value == colon + 1) Keep(start, end);
                    else {
                        Keep(start, nameEnd);
                        Keep(colon, colon + 1);
                        Keep(value, end);
                    }
                } else {
                    SvgBuffer target = Write().Append(s, start, nameEnd - start).Append(':');
                    AppendEscaped(target, s, value, end, true);
                }
            }
            if (kept) {
                if (inline) Keep(part.End, part.End + 1);
                else Write().Append('"');
            }
        }
    }

    static string StripUrlFunctions(SvgSlice slice) {
        string value = slice.Text;
        var result = new StringBuilder(slice.End - slice.Start);
        int i = slice.Start;
        while (i < slice.End) {
            int hit = value.IndexOf("url(", i, slice.End - i, StringComparison.OrdinalIgnoreCase);
            if (hit < 0) { result.Append(value, i, slice.End - i); break; }
            result.Append(value, i, hit - i);
            int close = value.IndexOf(')', hit, slice.End - hit);
            i = close < 0 ? slice.End : close + 1;
        }
        string text = result.ToString().Trim();
        while (text.IndexOf("  ", StringComparison.Ordinal) >= 0) text = text.Replace("  ", " ");
        return text;
    }

    static readonly Names StyleProperties = new Names(
        "color","fill","fill-opacity","stroke","stroke-width","stroke-dasharray","stroke-dashoffset","stroke-linecap",
        "stroke-linejoin","stroke-opacity","opacity","font","font-family","font-size","font-weight","font-style",
        "letter-spacing","word-spacing","text-transform","direction","text-decoration","text-anchor","dominant-baseline","rx","ry"
    );
    static bool SafeStyleName(string text, int start, int end) {
        if (end - start > 2 && text[start] == '-' && text[start + 1] == '-') {
            for (int i = start + 2; i < end; i++) {
                char c = text[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
            }
            return true;
        }
        return StyleProperties.Find(text, start, end - start) != null;
    }
    static bool SafeStyleValue(string text, int start, int end) {
        if (start >= end) return false;
        int depth = 0, singles = 0, doubles = 0;
        for (int i = start; i < end; i++) {
            char c = text[i];
            if (c == '(') { depth++; continue; }
            if (c == ')') { depth--; if (depth < 0) return false; continue; }
            if (c == '\'') { singles++; continue; }
            if (c == '"') { doubles++; continue; }
            if (char.IsLetterOrDigit(c) || c == ' ' || c == '#' || c == ',' || c == '.' || c == '%' || c == '_' || c == '-') continue;
            return false;
        }
        return depth == 0 && (singles & 1) == 0 && (doubles & 1) == 0;
    }

    static void AppendEscaped(SvgBuffer output, string value, int start, int end, bool attribute) {
        for (int i = start; i < end; i++) {
            char c = value[i];
            if (c > '>') continue;
            string escape = null;
            if (c == '&') escape = "&amp;";
            else if (c == '<') escape = "&lt;";
            else if (c == '>') escape = "&gt;";
            else if (attribute) {
                if (c == '"') escape = "&quot;";
                else if (c == '\'') escape = "&#39;";
                else if (c == '\t') escape = "&#9;";
                else if (c == '\n') escape = "&#10;";
                else if (c == '\r') escape = "&#13;";
            }
            if (escape == null) continue;
            output.Append(value, start, i - start).Append(escape);
            start = i + 1;
        }
        if (start < end) output.Append(value, start, end - start);
    }
}
}
