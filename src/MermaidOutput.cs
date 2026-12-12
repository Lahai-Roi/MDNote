using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
namespace MDNote {
static class MermaidOutput {
    internal const int RenderWaitMilliseconds = 3000;
    internal const double MaxDisplayWidth = 680;
    static readonly string[] AllowedElements = new string[] {
        "svg","g","text","tspan","path","rect","circle","ellipse","line","polyline","polygon","title","desc"
    };
    static readonly string[] AllowedAttributes = new string[] {
        "xmlns","viewBox","width","height","x","y","x1","y1","x2","y2","cx","cy","r","rx","ry","d","points",
        "transform","fill","stroke","stroke-width","stroke-dasharray","stroke-linecap","stroke-linejoin",
        "fill-opacity","stroke-opacity","opacity","text-anchor","dominant-baseline","font-size","font-weight",
        "font-style","font-family","class","dx","dy","style"
    };
    static readonly string[] TextElements = new string[] { "text","tspan","title","desc" };

    internal static bool IsMermaidInfo(string info) {
        return string.Equals(Markdown.FirstLanguageWord(info), "mermaid", StringComparison.OrdinalIgnoreCase);
    }

    internal static int DocumentBudgetMilliseconds = 8000;
#if PROBES
    internal static int DiagDelayMilliseconds;
    internal static long DiagEngineCalls, DiagCacheHits, DiagBudgetSkips;
    internal static Action<string> DiagStyleDropped;
#endif
    const int CacheCapacity = 32;
    sealed class Rendered { internal string Key, Svg; internal double Width, Height; }
    static readonly object Sync = new object();
    static readonly Dictionary<string, LinkedListNode<Rendered>> Cache = new Dictionary<string, LinkedListNode<Rendered>>(StringComparer.Ordinal);
    static readonly LinkedList<Rendered> CacheOrder = new LinkedList<Rendered>();
    static int documentDepth, documentSpent;
    internal static void BeginDocument() { lock (Sync) { if (documentDepth++ == 0) documentSpent = 0; } }
    internal static void EndDocument() { lock (Sync) { if (documentDepth > 0) documentDepth--; } }
    internal static void ClearCache() { lock (Sync) { Cache.Clear(); CacheOrder.Clear(); } }
    internal static readonly IdleEviction Idle = new IdleEviction(ClearCache, 600);
    static void Remember(string key, string svg, double width, double height) {
        lock (Sync) {
            LinkedListNode<Rendered> node;
            if (Cache.TryGetValue(key, out node)) { CacheOrder.Remove(node); Cache.Remove(key); }
            while (Cache.Count >= CacheCapacity && CacheOrder.Last != null) {
                Cache.Remove(CacheOrder.Last.Value.Key);
                CacheOrder.RemoveLast();
            }
            Cache[key] = CacheOrder.AddFirst(new Rendered { Key = key, Svg = svg, Width = width, Height = height });
        }
    }

    internal static string RenderSvg(string source, string fontFamily, double fontSize, out double width, out double height) {
        width = 0;
        height = 0;
        try {
            Idle.Touch();
            if (MermaidEngine.Unavailable) return null;
            if (source == null || source.Trim().Length == 0) return null;
            if (source.Length > MermaidEngine.MaxSourceChars) return null;
            if (!SvgToWpf.IsFinitePositive(fontSize) || fontSize < 4) fontSize = 16;
            string family = string.IsNullOrEmpty(fontFamily) ? "Segoe UI" : fontFamily;
            string key = source + "\u0001" + family + "\u0001" + fontSize.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            int wait = RenderWaitMilliseconds;
            bool scoped;
            lock (Sync) {
                LinkedListNode<Rendered> node;
                if (Cache.TryGetValue(key, out node)) {
                    CacheOrder.Remove(node); CacheOrder.AddFirst(node);
#if PROBES
                    DiagCacheHits++;
#endif
                    width = node.Value.Width;
                    height = node.Value.Height;
                    return node.Value.Svg;
                }
                scoped = documentDepth > 0;
                if (scoped) {
                    int left = DocumentBudgetMilliseconds - documentSpent;
                    if (left <= 0) {
#if PROBES
                        DiagBudgetSkips++;
#endif
                        return null;
                    }
                    if (left < wait) wait = left;
                }
            }
            int started = Environment.TickCount;
            MermaidResult result = null;
            try {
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
                    DiagEngineCalls++;
#endif
                    result = MermaidEngine.RenderSync(source, family, fontSize, 1.0, wait);
                }
#if PROBES
                else if (scoped) DiagBudgetSkips++;
#endif
            } finally {
                if (scoped) lock (Sync) { documentSpent += Math.Max(0, unchecked(Environment.TickCount - started)); }
            }
            if (result == null) return null;
            if (result.Error != null) {
                if (!result.TimedOut && result.Error != "unavailable" && result.Error != "reentrant") Remember(key, null, 0, 0);
                return null;
            }
            if (result.Svg == null || result.Svg.Length == 0) return null;
            width = result.Width;
            height = result.Height;
            Remember(key, result.Svg, width, height);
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

    internal static string SanitizeSvg(string svg) {
        if (svg == null) return null;
        XDocument parsed;
        try { parsed = Load(svg); } catch (Exception) { return null; }
        if (parsed == null) return null;
        XElement root = parsed.Root;
        if (root == null || !SameName(root.Name.LocalName, "svg")) return null;
        var output = new StringBuilder(svg.Length + 64);
        int elements = 0;
        if (!WriteElement(root, output, 0, ref elements)) return null;
        return output.Length == 0 ? null : output.ToString();
    }

    static XDocument Load(string svg) {
        var settings = new XmlReaderSettings();
        settings.DtdProcessing = DtdProcessing.Prohibit;
        settings.XmlResolver = null;
        settings.CheckCharacters = false;
        using (var reader = XmlReader.Create(new StringReader(svg), settings)) return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    static bool WriteElement(XElement element, StringBuilder output, int depth, ref int elements) {
        if (depth > 64) return false;
        elements++;
        if (elements > SvgToWpf.MaxElements) return false;
        string name = element.Name.LocalName;
        if (!Allowed(AllowedElements, name)) return false;
        output.Append('<').Append(name);
        foreach (XAttribute attribute in element.Attributes()) {
            if (attribute.IsNamespaceDeclaration) {
                if (!SameName(attribute.Name.LocalName, "xmlns")) continue;
                output.Append(" xmlns=\"");
                AppendEscaped(output, attribute.Value, true);
                output.Append('"');
                continue;
            }
            string attributeName = attribute.Name.LocalName;
            if (!Allowed(AllowedAttributes, attributeName)) continue;
            string value = attribute.Value;
            if (value == null) continue;
            if (value.IndexOf("javascript:", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (SameName(attributeName, "style")) {
                value = CleanStyle(value);
                if (value == null) continue;
            } else if (value.IndexOf("url(", StringComparison.OrdinalIgnoreCase) >= 0) {
                value = StripUrlFunctions(value);
                if (value.Length == 0) continue;
            }
            output.Append(' ').Append(attributeName).Append("=\"");
            AppendEscaped(output, value, true);
            output.Append('"');
        }
        output.Append('>');
        foreach (XNode node in element.Nodes()) {
            var child = node as XElement;
            if (child != null) {
                if (!Allowed(AllowedElements, child.Name.LocalName)) continue;
                if (!WriteElement(child, output, depth + 1, ref elements)) return false;
                continue;
            }
            var text = node as XText;
            if (text == null || !Allowed(TextElements, name)) continue;
            string content = text.Value;
            if (content == null || content.Length == 0) continue;
            AppendEscaped(output, content, false);
        }
        output.Append("</").Append(name).Append('>');
        return true;
    }

    static bool Allowed(string[] names, string name) {
        for (int i = 0; i < names.Length; i++) if (SameName(names[i], name)) return true;
        return false;
    }

    static bool SameName(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    static string StripUrlFunctions(string value) {
        var result = new StringBuilder(value.Length);
        int i = 0;
        while (i < value.Length) {
            int hit = value.IndexOf("url(", i, StringComparison.OrdinalIgnoreCase);
            if (hit < 0) { result.Append(value, i, value.Length - i); break; }
            result.Append(value, i, hit - i);
            int close = value.IndexOf(')', hit);
            i = close < 0 ? value.Length : close + 1;
        }
        string text = result.ToString().Trim();
        while (text.IndexOf("  ", StringComparison.Ordinal) >= 0) text = text.Replace("  ", " ");
        return text;
    }

    static readonly string[] StyleProperties = new string[] {
        "color","fill","fill-opacity","stroke","stroke-width","stroke-dasharray","stroke-dashoffset","stroke-linecap",
        "stroke-linejoin","stroke-opacity","opacity","font","font-family","font-size","font-weight","font-style",
        "letter-spacing","word-spacing","text-transform","direction","text-decoration","text-anchor","dominant-baseline","rx","ry"
    };
    static string CleanStyle(string value) {
        if (value.IndexOf("url(", StringComparison.OrdinalIgnoreCase) >= 0) return null;
        if (value.IndexOf("expression", StringComparison.OrdinalIgnoreCase) >= 0) return null;
        if (value.IndexOf("javascript", StringComparison.OrdinalIgnoreCase) >= 0) return null;
        if (value.IndexOf("@import", StringComparison.OrdinalIgnoreCase) >= 0) return null;
        if (value.IndexOf('<') >= 0) return null;
        if (value.IndexOf('\\') >= 0) return null;
        StringBuilder kept = null;
        string[] declarations = value.Split(';');
        for (int i = 0; i < declarations.Length; i++) {
            string declaration = declarations[i].Trim();
            if (declaration.Length == 0) continue;
            int colon = declaration.IndexOf(':');
            string name = colon <= 0 ? null : declaration.Substring(0, colon).Trim();
            string text = colon <= 0 ? null : declaration.Substring(colon + 1).Trim();
            if (name == null || !SafeStyleName(name) || !SafeStyleValue(text)) {
#if PROBES
                Action<string> dropped = DiagStyleDropped;
                if (dropped != null) dropped(declaration);
#endif
                continue;
            }
            if (kept == null) kept = new StringBuilder(value.Length);
            else kept.Append(';');
            kept.Append(name).Append(':').Append(text);
        }
        return kept == null ? null : kept.ToString();
    }
    static bool SafeStyleName(string name) {
        if (name.Length > 2 && name[0] == '-' && name[1] == '-') {
            for (int i = 2; i < name.Length; i++) {
                char c = name[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
            }
            return true;
        }
        return Allowed(StyleProperties, name);
    }
    static bool SafeStyleValue(string text) {
        if (text == null || text.Length == 0) return false;
        int depth = 0, singles = 0, doubles = 0;
        for (int i = 0; i < text.Length; i++) {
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

    static void AppendEscaped(StringBuilder output, string value, bool attribute) {
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            if (c == '&') { output.Append("&amp;"); continue; }
            if (c == '<') { output.Append("&lt;"); continue; }
            if (c == '>') { output.Append("&gt;"); continue; }
            if (attribute) {
                if (c == '"') { output.Append("&quot;"); continue; }
                if (c == '\'') { output.Append("&#39;"); continue; }
                if (c == '\t') { output.Append("&#9;"); continue; }
                if (c == '\n') { output.Append("&#10;"); continue; }
                if (c == '\r') { output.Append("&#13;"); continue; }
            }
            if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') continue;
            if (c == '￾' || c == '￿') continue;
            output.Append(c);
        }
    }
}
}
