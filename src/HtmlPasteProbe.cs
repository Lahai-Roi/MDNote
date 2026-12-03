using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MDNote {
public partial class MainWindow {
    internal static int VerifyHtmlPaste(string outDir) { return HtmlPasteProbeRunner.Run(outDir); }
    // The probe lives outside MainWindow, so the pure string-to-Markdown paste conversion is exposed here (no clipboard).
    internal static string HtmlPasteProbeMarkdown(string html) { return ClipboardMarkdown(html); }
}

// --html-paste-probe <outDir>: GitHub issue #8 (Google "AI Overview" paste). Pure string checks of
// ClipboardMarkdown: role="heading" blocks become headings, <button> content is dropped, ordinary
// h1-h6 / lists / inline styles keep their output. Opens no window, never touches the clipboard.
// Report <outDir>\html-paste-probe.txt plus html-paste-probe-PASS.txt or -FAIL.txt.
internal static class HtmlPasteProbeRunner {
    static StringBuilder report;
    static bool all;

    static string Convert(string html) {
        string markdown = MainWindow.HtmlPasteProbeMarkdown(html);
        return markdown == null ? "<null>" : markdown.Replace("\r\n", "\n");
    }

    static void Check(string name, bool ok, string actual) {
        report.Append(ok ? "PASS " : "FAIL ").Append(name);
        if (!ok) report.Append(" | actual: ").Append(actual == null ? "" : actual.Replace("\n", "\\n"));
        report.Append('\n');
        if (!ok) all = false;
    }

    static void Exact(string name, string html, string expected) {
        string actual = Convert(html);
        Check(name, actual == expected, actual);
    }

    internal static int Run(string outDir) {
        string dir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(dir);
        report = new StringBuilder();
        all = true;
        report.Append("# HtmlPasteProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o", CultureInfo.InvariantCulture)).Append("\n\n");
        int exit = 0;
        try {
            GoogleExample();
            HeadingLevels();
            ButtonCases();
            UnchangedCases();
        } catch (Exception ex) {
            exit = 1;
            all = false;
            report.Append("FAIL probe exception: ").Append(ex).Append('\n');
        }
        report.Append('\n').Append(all && exit == 0 ? "RESULT PASS" : "RESULT FAIL").Append('\n');
        string text = report.ToString();
        File.WriteAllText(Path.Combine(dir, "html-paste-probe.txt"), text, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, all && exit == 0 ? "html-paste-probe-PASS.txt" : "html-paste-probe-FAIL.txt"), text, new UTF8Encoding(false));
        return all && exit == 0 ? 0 : 1;
    }

    static void GoogleExample() {
        string html = "<div role=\"heading\" aria-level=\"3\">Key points</div>"
            + "<ul><li><strong>Fast:</strong> it starts in <code>0.2s</code>. <span><button aria-label=\"GitHub (+3) – related results\"><span>GitHub</span><span>+3</span></button></span></li>"
            + "<li>Second <em>item</em> <button><span>Docs</span><span>+2</span></button></li></ul>";
        string md = Convert(html);
        Check("google: subheading is ### line", md.StartsWith("### Key points\n"), md);
        Check("google: strong kept", md.Contains("**Fast:**"), md);
        Check("google: code kept", md.Contains("`0.2s`"), md);
        Check("google: no GitHub text", md.IndexOf("GitHub", StringComparison.Ordinal) < 0, md);
        Check("google: no +3 / +2 / Docs text", md.IndexOf("+3", StringComparison.Ordinal) < 0 && md.IndexOf("+2", StringComparison.Ordinal) < 0 && md.IndexOf("Docs", StringComparison.Ordinal) < 0, md);
        Check("google: two list items", Regex.Matches(md, @"(?m)^- ").Count == 2, md);
        Check("google: no trailing spaces on any line", !Regex.IsMatch(md, @"[ \t]+(\n|$)"), md);
    }

    static void HeadingLevels() {
        // 12-03 user test: the copy button wraps paragraphs, headings and lists in one <span> (wide drags too)
        Exact("google copy button: span-wrapped blocks keep their lines", "<div><span><div><mark><strong>Lead.</strong></mark></div><div>Second <strong>bold</strong> line.</div><div role=\"heading\" aria-level=\"4\">Key points</div><ul><li><span><strong>A.</strong> one</span></li><li><span><strong>B.</strong> two</span></li></ul><div>End.</div></span></div>", "==**Lead.**==\n\nSecond **bold** line.\n\n#### Key points\n\n- **A.** one\n- **B.** two\n\nEnd.");
        Exact("span holding only inline text stays inline", "<p>a <span>b <strong>c</strong></span> d</p>", "a b **c** d");
        Exact("heading: aria-level missing -> ##", "<div role=\"heading\">Title</div>", "## Title");
        Exact("heading: aria-level 9 -> ##", "<div role=\"heading\" aria-level=\"9\">Title</div>", "## Title");
        Exact("heading: aria-level 0 -> ##", "<div role=\"heading\" aria-level=\"0\">Title</div>", "## Title");
        Exact("heading: aria-level text -> ##", "<div role=\"heading\" aria-level=\"x\">Title</div>", "## Title");
        Exact("heading: aria-level 1 -> #", "<div role=\"heading\" aria-level=\"1\">Title</div>", "# Title");
        Exact("heading: aria-level 6 -> ######", "<div role=\"heading\" aria-level=\"6\">Title</div>", "###### Title");
        Exact("heading: role=HEADING uppercase", "<div role=\"HEADING\" aria-level=\"1\">Title</div>", "# Title");
        Exact("heading: span with role", "<span role=\"Heading\" aria-level=\"4\">Sub</span>", "#### Sub");
        Exact("heading: single-quoted attributes", "<div role='heading' aria-level='5'>Sub</div>", "##### Sub");
        Exact("heading: followed by paragraph", "<div role=\"heading\" aria-level=\"2\">A</div><p>B</p>", "## A\n\nB");
        Exact("heading: data-role is not a role", "<div data-role=\"heading\">x</div>", "x");
        Exact("heading: other role is not a heading", "<div role=\"note\">x</div>", "x");
    }

    static void ButtonCases() {
        Exact("button: mid-sentence keeps one space", "<p>Hello <button>Copy</button> world</p>", "Hello world");
        Exact("button: no spaces around stays joined", "<p>Hello<button>Copy</button>world</p>", "Helloworld");
        Exact("button: trailing button", "<p>Text <button>Copy</button></p>", "Text");
        Exact("button: leading button", "<p><button>Copy</button> Text</p>", "Text");
        Exact("button: nested span and inner text dropped", "<p>A <button><span>GitHub</span><span>+3</span></button> B</p>", "A B");
        Exact("button: inside a span between words", "<p>A <span><button>x</button></span> B</p>", "A B");
        Exact("button: only a button -> nothing", "<p><button>x</button></p>", "<null>");
        Exact("button: heading containing only a button -> nothing", "<div role=\"heading\" aria-level=\"3\"><button>x</button></div>", "<null>");
        Exact("button: inside a heading", "<div role=\"heading\" aria-level=\"3\">Title <button>Copy</button></div>", "### Title");
        Exact("button: inside an h2", "<h2>Title <button>Copy</button></h2>", "## Title");
        Exact("button: role=button on a span is NOT dropped", "<p>a <span role=\"button\">Z</span></p>", "a Z");
        Exact("button: trailing button in a link", "<p><a href=\"https://example.com\">Source <button>x</button></a></p>", "[Source](https://example.com/)");
        Exact("button: leading button in a link", "<p><a href=\"https://example.com\"><button>x</button> Source</a></p>", "[Source](https://example.com/)");
        Exact("button: link then text keeps one space", "<p><a href=\"https://example.com\">Source <button>x</button></a> more</p>", "[Source](https://example.com/) more");
        Exact("button: leading button in a link keeps the outside space", "<p>See <a href=\"https://example.com\"><button>x</button> Source</a></p>", "See [Source](https://example.com/)");
        Exact("button: trailing button in a link before punctuation", "<p><a href=\"https://example.com\">Source <button>x</button></a>.</p>", "[Source](https://example.com/).");
        Exact("button: leading button in a coloured span keeps the outside space", "<p>See <span style=\"color:#ff0000\"><button>x</button> Red</span></p>", "See <span style=\"color:#FF0000\">Red</span>");
        Exact("button: trailing button in a coloured span before punctuation", "<p><span style=\"color:#ff0000\">Red <button>x</button></span>, next</p>", "<span style=\"color:#FF0000\">Red</span>, next");
        Exact("button: trailing button in a coloured span", "<p><span style=\"color:#ff0000\">Red <button>x</button></span></p>", "<span style=\"color:#FF0000\">Red</span>");
        Exact("button: space trimmed off a link keeps one space before plain text", "<p><a href=\"https://a\">Source </a><button>x</button>text</p>", "[Source](https://a/) text");
        Exact("button: space trimmed between two links keeps one space", "<p><a href=\"https://a\">Source</a><button>x</button><a href=\"https://b\"> Next</a></p>", "[Source](https://a/) [Next](https://b/)");
        Exact("button: space between bold and italic keeps one space outside both", "<p><strong>First</strong><button>Source</button><em> second</em></p>", "**First** *second*");
        Exact("button: no space on either side stays joined between styles", "<p><b>a</b><button>x</button><i>b</i></p>", "**a***b*");
        Exact("heading: data-aria-level is ignored", "<div role=\"heading\" data-aria-level=\"5\">T</div>", "## T");
        Exact("attribute: data-href is not href", "<p><a data-href=\"x\" href=\"https://e.com\">a</a></p>", "[a](https://e.com/)");
        string pre = Convert("<pre>code<button>Copy</button></pre>");
        Check("button: dropped inside pre", pre.Contains("code") && pre.IndexOf("Copy", StringComparison.Ordinal) < 0, pre);
        string table = Convert("<table><tr><th>H</th></tr><tr><td>v <button>x</button></td></tr></table>");
        Check("button: dropped inside table cell", table.Contains("| v |") && table.IndexOf("x", StringComparison.Ordinal) < 0, table);
        string bare = Convert("<div>Before <button>Copy</button> after</div>");
        Check("button: direct child of a block", bare == "Before after", bare);
    }

    static void UnchangedCases() {
        Exact("unchanged: h3", "<h3>Title</h3>", "### Title");
        Exact("unchanged: h1", "<h1>Title</h1>", "# Title");
        Exact("unchanged: h2 with role-less aria-level", "<h2 aria-level=\"4\">Title</h2>", "## Title");
        Exact("unchanged: bullet list", "<ul><li>a</li><li>b</li></ul>", "- a\n- b");
        Exact("unchanged: ordered list", "<ol><li>a</li><li>b</li></ol>", "1. a\n2. b");
        Exact("unchanged: heading then list", "<h3>T</h3><ul><li>a</li></ul>", "### T\n\n- a");
        Exact("unchanged: strong", "<p>a <strong>b</strong> c</p>", "a **b** c");
        string inline = Convert("<p><strong>x</strong> and <code>y</code> <a href=\"https://example.com/\">z</a></p>");
        Check("unchanged: strong, code and link in one paragraph", inline == "**x** and `y` [z](https://example.com/)", inline);
        string table = Convert("<table><tr><th>H</th></tr><tr><td>v</td></tr></table>");
        Check("unchanged: table", table == "| H |\n| --- |\n| v |", table);
        Exact("unchanged: double space between plain texts", "<p>a  b</p>", "a b");
    }
}
}
