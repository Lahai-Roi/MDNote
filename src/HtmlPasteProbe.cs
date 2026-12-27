using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
public partial class MainWindow {
    internal static int VerifyHtmlPaste(string outDir) { return HtmlPasteProbeRunner.Run(outDir); }
    internal static string HtmlPasteProbeRelaxBrackets(string markdown) { return RelaxPasteBrackets(markdown); }
    internal static string HtmlPasteProbeSheet(string text) { return PasteTextTable(text); }
    internal static bool HtmlPasteProbeBoldAt(string text, int caret) {
        var document = new TextDocument(text);
        var line = document.GetLineByOffset(caret);
        var block = MarkdownLivePreview.BlockAt(document, line);
        return !block.BlocksStructuralEditing && !MarkdownPlainText.IsBlockCodeAt(document, caret) &&
            HtmlPasteProbeStrip(text, caret, 0, "**x**") == "x";
    }
    internal static string HtmlPasteProbeStrip(string text, int caret, int length, string payload) {
        return StripEnclosingPasteStyles(payload, MarkdownLivePreview.ParseInlineText(text, false), text.Length, caret, length);
    }
    internal static string HtmlPasteProbeAt(string text, int caret, bool italic, bool rich) {
        string payload;
        if (!rich) payload = ClipboardMarkdown(italic ? "<em>x</em>" : "<strong>x</strong>");
        else {
            var run = new System.Windows.Documents.Run("x");
            if (italic) run.FontStyle = System.Windows.FontStyles.Italic;
            else run.FontWeight = System.Windows.FontWeights.Bold;
            var paragraph = new System.Windows.Documents.Paragraph(run);
            var imported = new System.Windows.Documents.FlowDocument();
            imported.Blocks.Add(paragraph);
            payload = MarkdownWriter.Write(imported);
        }
        return HtmlPasteProbeStrip(text, caret, 0, payload);
    }
    // The probe lives outside MainWindow, so the pure string-to-Markdown paste conversion is exposed here (no clipboard).
    internal static int HtmlPasteProbeEnumerateParagraphCount(System.Windows.Documents.FlowDocument doc) {
        int count = 0;
        foreach (var p in EnumerateParagraphs(doc.Blocks)) count++;
        return count;
    }
    internal static string HtmlPasteProbeMarkdown(string html, bool soft = false) {
        if (!soft) return ClipboardMarkdown(html);
        bool previous = softPasteLiteral;
        softPasteLiteral = true;
        try { return RelaxPasteBrackets(ClipboardMarkdown(html)); }
        finally { softPasteLiteral = previous; }
    }
}

// --html-paste-probe <outDir>: HTML paste conversion and inline command regression checks.
// Covers Google "AI Overview" paste (issue #8), pasted link destinations and underline toggling.
// Opens no window, never touches the clipboard.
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
            HeadingBreaks();
            PlainPasteBlocks();
            PasteEmphasisContext();
            PasteCrossEmphasisEdges();
            NestedPasteEmphasis();
            PasteEmphasisEnvelopes();
            PasteWhitespaceEnvelopes();
            SharedMarkdownRules();
            SharedCellSerialization();
            MsoListIndentation();
            MsoListRestart();
            MsoListCompoundLabels();
            OrderedPasteBoundaries();
            UnderlineAndLinkStyles();
            UnderlineToggleRoundTrips();
            LinkDestinations();
            ButtonCases();
            CustomTagNames();
            UnchangedCases();
            WrappedListItems();
            WordLabelsOutsideLists();
            WideTableSpans();
            DeepNesting();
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

    static void CustomTagNames() {
        string group = Convert("<p><button-group>Save</button-group> now</p>");
        Check("E2: <button-group> is not a <button>", group.IndexOf("Save", StringComparison.Ordinal) >= 0, group);
        string guide = Convert("<p>A <style-guide>Text</style-guide> B</p>");
        Check("E2: <style-guide> is not raw-text <style>", guide.IndexOf("Text", StringComparison.Ordinal) >= 0 && guide.IndexOf(" B", StringComparison.Ordinal) >= 0, guide);
        string wrapper = Convert("<table-wrapper><table><tr><th>H</th></tr><tr><td>Cell</td></tr></table></table-wrapper><p>After</p>");
        Check("E2: <table-wrapper> does not close the table early", wrapper.IndexOf("Cell", StringComparison.Ordinal) >= 0 && wrapper.IndexOf("After", StringComparison.Ordinal) >= 0, wrapper);
        string card = Convert("<p-card><p>Hi</p></p-card><p>Next</p>");
        Check("E2: <p-card> is not <p>", card.IndexOf("Hi", StringComparison.Ordinal) >= 0 && card.IndexOf("Next", StringComparison.Ordinal) >= 0, card);
        string word = Convert("<p>Word<o:p></o:p> line</p>");
        Check("E2: <o:p> keeps its namespaced name", word.IndexOf("Word", StringComparison.Ordinal) >= 0 && word.IndexOf("<o", StringComparison.Ordinal) < 0, word);
        string raw = Convert("<style>.a{} /* </style-guide> */ .b{}</style><p>Body</p>");
        Check("E2: </style-guide> does not end a real <style>", raw.IndexOf("Body", StringComparison.Ordinal) >= 0 && raw.IndexOf(".b{}", StringComparison.Ordinal) < 0 && raw.IndexOf("style-guide", StringComparison.Ordinal) < 0, raw);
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

    static void HeadingBreaks() {
        Exact("heading: h2 joins br", "<h2>a<br>b</h2>", "## a b");
        Exact("heading: h3 collapses source newline and indentation", "<h3>a\n  b</h3>", "### a b");
        Exact("heading: h2 with only br -> nothing", "<h2><br></h2>", "<null>");
        Exact("heading: role heading joins br like h2", "<div role=\"heading\" aria-level=\"2\">a<br>b</div>", "## a b");
        Exact("heading: empty role heading leaves no blank paragraph", "<p>A</p><div role=\"heading\"><br></div><p>B</p>", "A\n\nB");
        Exact("heading: formatting spans joined breaks", "<h2><b>A <br><br> B</b></h2>", "## **A B**");
        Exact("heading: underlined link spans a joined break", "<h2><u><a href=\"https://example.com/\">A<br>B</a></u></h2>", "## <ins>[A B](https://example.com/)</ins>");
    }

    static void SharedCellSerialization() {
        string html = Convert("<table><tr><th>A|B</th><th>C</th></tr><tr><td>D<br>E</td><td>F</td></tr></table>");
        string tsv = MainWindow.HtmlPasteProbeSheet("A|B\tC\n\"D\nE\"\tF");
        string expected = "| A\\|B | C |\n| --- | --- |\n| D<br>E | F |";
        Check("HTML and TSV cells share pipe and line-break serialization", html == expected && tsv == expected, html + " / " + tsv);
        string trailing = MainWindow.HtmlPasteProbeSheet("A\\\tB\nC\tD");
        Check("spreadsheet trailing backslash is serialized before a pipe", trailing == "| A\\\\ | B |\n| --- | --- |\n| C | D |", trailing);
    }

    static void PasteEmphasisContext() {
        const string text = "[Wiki](https://x/Foo_(bar)**suffix) **bold**";
        int open = text.IndexOf("bold", StringComparison.Ordinal);
        const string code = "```\n**bold**\n```";
        bool atOpen = MainWindow.HtmlPasteProbeBoldAt(text, open), atClose = MainWindow.HtmlPasteProbeBoldAt(text, open + 4);
        bool inUrl = MainWindow.HtmlPasteProbeBoldAt(text, text.IndexOf("suffix", StringComparison.Ordinal)), inCode = MainWindow.HtmlPasteProbeBoldAt(code, code.IndexOf("bold", StringComparison.Ordinal));
        Check("R7-15: paste uses shared link and emphasis ranges outside code", atOpen && atClose && !inUrl && !inCode,
            "open=" + atOpen + " close=" + atClose + " url=" + inUrl + " code=" + inCode);
    }

    static void PasteCrossEmphasisEdges() {
        foreach (bool rich in new[] { false, true }) {
            PasteCrossEmphasisEdge("italic into bold", "**abc**", 5, true, rich);
            PasteCrossEmphasisEdge("bold into italic", "*abc*", 4, false, rich);
        }
    }

    static void PasteCrossEmphasisEdge(string name, string line, int caret, bool italic, bool rich) {
        string label = "S18-02 " + (rich ? "rich text " : "HTML ") + name;
        string pasted = MainWindow.HtmlPasteProbeAt(line, caret, italic, rich);
        string expected = italic ? "*x*" : "**x**";
        Check(label + " conversion retains emphasis", pasted == expected, pasted);
        if (pasted == null) return;
        string repaired = MarkdownInlineSpans.RepairPastedEmphasis(line, caret, caret, pasted, false);
        string result = line.Insert(caret, repaired);
        var styles = new int[result.Length];
        foreach (var token in MarkdownLivePreview.InlineTokens(result)) {
            string tag = token.Kind == MarkdownLivePreview.InlineTokenKind.Html && token.Tag != null ? token.Tag.Name : "";
            int style = token.Kind == MarkdownLivePreview.InlineTokenKind.Strong || tag == "strong" ? 1
                : token.Kind == MarkdownLivePreview.InlineTokenKind.Emphasis || tag == "em" ? 2 : 0;
            if (style != 0) for (int i = token.BodyStart; i < token.BodyEnd; i++) styles[i] |= style;
        }
        int original = result.IndexOf("abc", StringComparison.Ordinal);
        int inserted = result.IndexOf('x');
        bool ranges = original >= 0 && inserted >= 0 && styles[inserted] == 3;
        if (original >= 0) for (int i = original; i < original + 3; i++) ranges &= styles[i] == (italic ? 1 : 2);
        Check(label + " destination keeps both styles", ranges && MarkdownPlainText.ConvertInline(result) == "abcx", result);
    }

    static void CheckNestedEmphasis(string name, string markdown, string expected, string[] pieces, int[] styles) {
        Check(name + " Markdown", markdown == expected, markdown);
        if (markdown == null) return;
        var actual = new int[markdown.Length];
        foreach (var token in MarkdownLivePreview.InlineTokens(markdown)) {
            string tag = token.Kind == MarkdownLivePreview.InlineTokenKind.Html && token.Tag != null ? token.Tag.Name : "";
            int style = token.Kind == MarkdownLivePreview.InlineTokenKind.Strong || tag == "strong" ? 1
                : token.Kind == MarkdownLivePreview.InlineTokenKind.Emphasis || tag == "em" ? 2 : 0;
            if (style != 0) for (int i = token.BodyStart; i < token.BodyEnd; i++) actual[i] |= style;
        }
        int at = 0; bool ranges = true;
        for (int i = 0; i < pieces.Length; i++) {
            at = markdown.IndexOf(pieces[i], at, StringComparison.Ordinal);
            if (at < 0) { ranges = false; break; }
            for (int end = at + pieces[i].Length; at < end; at++) ranges &= actual[at] == styles[i];
        }
        Check(name + " rendered text and ranges", ranges && MarkdownPlainText.ConvertInline(markdown) == String.Concat(pieces), markdown);
    }

    static void NestedEmphasisCase(string name, string html, string expected, string[] pieces, params int[] styles) {
        CheckNestedEmphasis("R17-01 HTML " + name, Convert(html), expected, pieces, styles);
        var paragraph = new System.Windows.Documents.Paragraph();
        for (int i = 0; i < pieces.Length; i++) {
            var run = new System.Windows.Documents.Run(pieces[i]);
            if ((styles[i] & 1) != 0) run.FontWeight = System.Windows.FontWeights.Bold;
            if ((styles[i] & 2) != 0) run.FontStyle = System.Windows.FontStyles.Italic;
            paragraph.Inlines.Add(run);
        }
        var document = new System.Windows.Documents.FlowDocument(); document.Blocks.Add(paragraph);
        CheckNestedEmphasis("R17-01 rich-text writer " + name, MarkdownWriter.Write(document), expected, pieces, styles);
    }

    static void NestedPasteEmphasis() {
        NestedEmphasisCase("bold with inner italic", "<b>hello<i>world</i></b>", "**hello*world***", new[] { "hello", "world" }, 1, 3);
        NestedEmphasisCase("bold with inner italic after space", "<b>hello <i>world</i></b>", "**hello *world***", new[] { "hello ", "world" }, 1, 3);
        NestedEmphasisCase("italic with inner bold", "<i>hello<b>world</b></i>", "*hello**world***", new[] { "hello", "world" }, 2, 3);
        NestedEmphasisCase("both end together before plain text", "<b>hello<i>world</i></b>again", "**hello*world***again", new[] { "hello", "world", "again" }, 1, 3, 0);
        NestedEmphasisCase("italic then adjacent bold", "<i>hello</i><b>world</b>", "*hello***world**", new[] { "hello", "world" }, 2, 1);
        NestedEmphasisCase("both cover the whole run", "<b><i>helloworld</i></b>", "***helloworld***", new[] { "helloworld" }, 3);
        NestedEmphasisCase("adjacent Hangul", "<b>안녕<i>하세요</i></b>", "**안녕*하세요***", new[] { "안녕", "하세요" }, 1, 3);
        NestedEmphasisCase("co-opened italic closes first", "<b><i>hello</i>world</b>", "***hello*world**", new[] { "hello", "world" }, 3, 1);
        NestedEmphasisCase("co-opened bold closes first", "<i><b>hello</b>world</i>", "***hello**world*", new[] { "hello", "world" }, 3, 2);
        NestedEmphasisCase("crossing styles need separate delimiters", "<b>hello<i>world</i></b><i>again</i>",
            "<strong>hello<em>world</em></strong><em>again</em>", new[] { "hello", "world", "again" }, 1, 3, 2);
    }

    static void PasteEmphasisEnvelopes() {
        const string url = "https://e.com/";
        string coloredLink = Convert("<a href='" + url + "'>One <span style='color:red'>two</span> three</a>");
        Check("S19-04/S20-07: one link across color changes",
            coloredLink == "[One <span style=\"color:#FF0000\">two</span> three](" + url + ")", coloredLink);
        var coloredParsed = MarkdownLivePreview.ParseInlineText(coloredLink, false);
        Check("S19-04/S20-07: the link remains one editable link",
            coloredParsed.Links != null && coloredParsed.Links.Count == 1, coloredLink);
        CheckNestedEmphasis("R18-02: one link with inner bold", Convert("<a href='" + url + "'>Read <strong>more</strong></a>"),
            "[Read **more**](" + url + ")", new[] { "Read ", "more" }, new[] { 0, 1 });
        CheckNestedEmphasis("R18-02: one color span with inner italic", Convert("<span style='color:#ff0000'>Red <em>text</em></span>"),
            "<span style=\"color:#FF0000\">Red *text*</span>", new[] { "Red ", "text" }, new[] { 0, 2 });
        Exact("R18-02: one link with inline code", "<a href='" + url + "'>the <code>git</code> guide</a>", "[the `git` guide](" + url + ")");
        Exact("R18-02: one strike with an inner bold transition", "<s>old <b>text</b> here</s>", "~~old **text** here~~");
        Exact("R18-02: one highlight with nested emphasis", "<mark><b>hello<i>world</i></b></mark>", "==**hello*world***==");
        Exact("R18-02: one underline with an inner italic transition", "<u>old <i>text</i> here</u>", "<ins>old *text* here</ins>");
        Exact("R18-02: one heading link with folded break and inner bold", "<h2><a href='" + url + "'>Read<br><b>more</b></a></h2>",
            "## [Read **more**](" + url + ")");
    }

    static void PasteWhitespaceEnvelopes() {
        const string url = "https://e.com/";
        const string color = "<span style=\"color:#FF0000\">";
        Exact("R19-03 HTML: a color-only space stays bare", "A<span style='color:red'> </span>B", "A B");
        Exact("R19-03 HTML: a link-only space stays bare", "A<a href='" + url + "'> </a>B", "A B");
        Exact("R19-03 HTML: formatting space stays within its shared envelope",
            "<a href='" + url + "' style='color:red'><b>hello</b> <i>world</i></a>",
            "[" + color + "**hello** *world*</span>](" + url + ")");
        var paragraph = new System.Windows.Documents.Paragraph();
        paragraph.Inlines.Add(new System.Windows.Documents.Run("A"));
        paragraph.Inlines.Add(new System.Windows.Documents.Run(" ") { Foreground = System.Windows.Media.Brushes.Red });
        paragraph.Inlines.Add(new System.Windows.Documents.Run("B"));
        paragraph.Inlines.Add(new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(" ")) { NavigateUri = new Uri(url) });
        paragraph.Inlines.Add(new System.Windows.Documents.Run("C"));
        var document = new System.Windows.Documents.FlowDocument();
        document.Blocks.Add(paragraph);
        string actual = MarkdownWriter.Write(document);
        Check("R19-03 rich text: color-only and link-only spaces stay bare", actual == "A B C", actual);
        RichTextWhitespaceEnvelope(true, "~~", "strike");
        RichTextWhitespaceEnvelope(false, "==", "highlight");
        var ulParagraph = new System.Windows.Documents.Paragraph();
        ulParagraph.Inlines.Add(new System.Windows.Documents.Run("note") { TextDecorations = System.Windows.TextDecorations.Underline });
        ulParagraph.Inlines.Add(new System.Windows.Documents.Run(" "));
        ulParagraph.Inlines.Add(new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("link") { TextDecorations = System.Windows.TextDecorations.Underline }) { NavigateUri = new Uri(url) });
        var ulDoc = new System.Windows.Documents.FlowDocument();
        ulDoc.Blocks.Add(ulParagraph);
        string ulActual = MarkdownWriter.Write(ulDoc);
        Check("R50-04 rich text: underline becomes <ins> without wrapping hyperlinks",
            ulActual == "<ins>note</ins> [link](" + url + ")", ulActual);
    }

    static void RichTextWhitespaceEnvelope(bool strike, string marker, string name) {
        var paragraph = new System.Windows.Documents.Paragraph();
        var bold = new System.Windows.Documents.Run("hello") { FontWeight = System.Windows.FontWeights.Bold };
        var space = new System.Windows.Documents.Run(" ");
        var italic = new System.Windows.Documents.Run("world") { FontStyle = System.Windows.FontStyles.Italic };
        foreach (var run in new[] { bold, space, italic }) {
            if (strike) run.TextDecorations = System.Windows.TextDecorations.Strikethrough;
            else run.Background = System.Windows.Media.Brushes.Yellow;
            paragraph.Inlines.Add(run);
        }
        paragraph.Inlines.Add(new System.Windows.Documents.Run(" end"));
        var document = new System.Windows.Documents.FlowDocument();
        document.Blocks.Add(paragraph);
        string actual = MarkdownWriter.Write(document);
        Check("R19-03 rich text: " + name + " stays open across bold, space and italic",
            actual == marker + "**hello** *world*" + marker + " end", actual);
        italic.Text = " ";
        actual = MarkdownWriter.Write(document);
        Check("R19-03 rich text: trailing " + name + " spaces stay outside its delimiters",
            actual == marker + "**hello**" + marker + "   end", actual);
    }

    static void PlainPasteBlocks() {
        string[] inputs = { "----------", "Title\n-----", "Title\r\n=====", "Title\r  -----", "- - -", "Title\n```lang" };
        string[] expected = { "\\----------", "Title\n\\-----", "Title\r\n\\=====", "Title\r  \\-----", "\\- - -", "Title\n\\```lang" };
        for (int i = 0; i < inputs.Length; i++) {
            string actual = MainWindow.SoftLiteral(inputs[i]);
            Check("R6-11: plain paste preserves block marker " + i, actual == expected[i], actual);
        }
        string emojiPlain = MainWindow.SoftLiteral("Use :smile: here and a_:smile: at 12:30");
        Check("R40-03 plain paste preserves literal emoji shortcodes",
            MarkdownPlainText.Convert(emojiPlain) == "Use :smile: here and a_:smile: at 12:30" && emojiPlain.IndexOf("12\\:30", StringComparison.Ordinal) < 0,
            emojiPlain + " -> " + MarkdownPlainText.Convert(emojiPlain));
        const string marker = "- item\n## heading";
        var cell = new TextDocument("| a | b |\n| --- | --- |");
        var paragraph = new TextDocument("text ");
        string inCell = MainWindow.PlainPasteLiteralAt(cell, 2, marker);
        string afterText = MainWindow.PlainPasteLiteralAt(paragraph, 5, marker);
        string atLineStart = MainWindow.PlainPasteLiteralAt(paragraph, 0, marker);
        Check("R7: plain-paste block escapes follow the destination",
            inCell == marker && afterText == "- item\n\\## heading" && atLineStart == "\\- item\n\\## heading",
            inCell + " | " + afterText + " | " + atLineStart);
        var quoted = new TextDocument("> ");
        var listed = new TextDocument("- ");
        var mixedRows = new TextDocument("text \n> \n- ");
        string afterQuote = MainWindow.PlainPasteLiteralAt(quoted, 2, "# heading");
        string afterList = MainWindow.PlainPasteLiteralAt(listed, 2, "1. item");
        string firstRow = MainWindow.PlainPasteLiteralAt(mixedRows, 5, "# heading", true);
        string secondRow = MainWindow.PlainPasteLiteralAt(mixedRows, 8, "# heading", true);
        string thirdRow = MainWindow.PlainPasteLiteralAt(mixedRows, 11, "# heading", true);
        Check("R8-12 block markers follow each quote or list destination", afterQuote == "\\# heading" && afterList == "1. item"
            && firstRow == "# heading" && secondRow == "\\# heading" && thirdRow == "\\# heading",
            afterQuote + " | " + afterList + " | " + firstRow + " | " + secondRow + " | " + thirdRow);
        string multilineQuote = MainWindow.PlainPasteLiteralAt(quoted, 2, "plain\n# heading");
        Check("R8-12 later lines after quote protect block starters", multilineQuote == "plain\n\\# heading", multilineQuote);
        foreach (string input in new[] { "`code`", "==marked==", "$x+y$" }) {
            string literalInline = MainWindow.SoftLiteral(input, false);
            bool formatted = false;
            foreach (var token in MarkdownLivePreview.InlineTokens(literalInline))
                if (token.Kind == MarkdownLivePreview.InlineTokenKind.Code || token.Kind == MarkdownLivePreview.InlineTokenKind.Highlight || token.Kind == MarkdownLivePreview.InlineTokenKind.Math) formatted = true;
            Check("R8-12/S8-03 plain paste leaves inline markup literal " + input,
                !formatted && MarkdownPlainText.ConvertInline(literalInline) == input, literalInline);
        }
        var pendingBold = new TextDocument("**");
        string pendingBoldPaste = MainWindow.PlainPasteWithContext(pendingBold, 2, 0, "bold**");
        string combinedBold = pendingBold.Text + pendingBoldPaste;
        bool hasBold = false;
        foreach (var token in MarkdownLivePreview.InlineTokens(combinedBold))
            if (token.Kind == MarkdownLivePreview.InlineTokenKind.Strong || token.Kind == MarkdownLivePreview.InlineTokenKind.Emphasis) hasBold = true;
        Check("S9-05: pasted closer does not complete surrounding emphasis",
            !hasBold && MarkdownPlainText.ConvertInline(combinedBold) == "**bold**", combinedBold);
        const string ticks = "``a`b``";
        string literalTicks = MainWindow.SoftLiteral(ticks, false);
        bool hasCode = false;
        foreach (var token in MarkdownLivePreview.InlineTokens(literalTicks))
            if (token.Kind == MarkdownLivePreview.InlineTokenKind.Code) hasCode = true;
        Check("S9-05: every ambiguous backtick remains literal", !hasCode && MarkdownPlainText.ConvertInline(literalTicks) == ticks, literalTicks);
        string ordered = MainWindow.SoftLiteral("1. item");
        Check("S9-05: equivalent ordered marker remains unescaped", ordered == "1. item", ordered);
        var suffix = new TextDocument("**");
        string suffixPaste = MainWindow.PlainPasteWithContext(suffix, 0, 0, "**bold");
        string combinedSuffix = suffixPaste + suffix.Text;
        Check("S9-05: pasted opener does not complete surrounding emphasis",
            MarkdownPlainText.ConvertInline(combinedSuffix) == "**bold**" && MarkdownLivePreview.InlineTokens(combinedSuffix).Count == 0, combinedSuffix);
        var selected = new TextDocument("**x**");
        string selectedPaste = MainWindow.PlainPasteWithContext(selected, 2, 1, "plain");
        Check("S9-05: existing surrounding emphasis can remain", selectedPaste == "plain", selectedPaste);
        string ambiguous = MainWindow.PlainPasteWithContext(new TextDocument("****"), 2, 0, "bold");
        Check("S9-05: plain paste is never refused", ambiguous != null && ambiguous.IndexOf("bold", StringComparison.Ordinal) >= 0, ambiguous);
        var codeSpan = new TextDocument("`ab`");
        string inCode = MainWindow.PlainPasteWithContext(codeSpan, 2, 0, "x*y");
        Check("S9-05: paste inside a code span stays raw", inCode == "x*y", inCode);
        const string prose = "a-b = c and [note]";
        string unchanged = MainWindow.SoftLiteral(prose);
        Check("R6-11: ordinary punctuation stays as typed", unchanged == prose, unchanged);
        string rich = MainWindow.HtmlPasteProbeMarkdown("<p>`code`</p>", true);
        Check("R6-11: rich paste keeps web backticks", rich == "`code`", rich);
    }

    static void SharedMarkdownRules() {
        Exact("oversized ordered start normalizes to a readable marker", "<ol start='1000000'><li>말</li></ol>", "1. 말");
        Exact("ten-digit ordered start remains a list", "<ol start='1000000000'><li>말</li></ol>", "1. 말");
        Exact("ordered item value and following item remain readable", "<ol start='999999'><li>a</li><li>b</li><li value='2147483647'>c</li><li>d</li><li value='7'>e</li></ol>", "999999. a\n1. b\n1) c\n1) d\n7. e");
        string relaxed = MainWindow.HtmlPasteProbeRelaxBrackets(@"text \\\[x]");
        Check("third slash escapes the bracket and can be relaxed", relaxed == @"text \\[x]", relaxed);
        relaxed = MainWindow.HtmlPasteProbeRelaxBrackets(@"text \\[x]");
        Check("second slash does not escape the bracket", relaxed == @"text \\[x]", relaxed);
        string literal = MainWindow.SoftLiteral("## head\r> quote\r3) item");
        Check("literal paste escapes shared heading, quote and ordered markers after CR", literal == "\\## head\r\\> quote\r3\\) item", literal);
        CopyPrefix("task body without a space", "- [x]일", 5, "- [x]일");
        CopyPrefix("ordered task-looking text stays in the body", "1. [x] 일", 7, "일");
        CopyPrefix("ten-digit marker stays literal", "1234567890. 일", 12, "일");
        CopyPrefix("full-width digit stays literal", "１. 일", 3, "일");
        CopyPrefix("seventh quote marker stays in the body", ">>>>>>> 본문", 8, "본문");
        CopyPrefix("fenced quote marker stays literal", "```\n> 본문\n```", 6, "본문", 2);
        var table = new TextDocument("| a | b | c | d |\n| :--- | :---: | ---: | --- |");
        string copy = MarkdownClipboard.LiveTableSelection(table, 2, 13);
        Check("table copy uses shared alignments", copy == "| a | b | c | d |\n| :--- | :---: | ---: | --- |", copy);
    }

    static string MsoItem(int level, string label, string text) {
        return "<p style='mso-list:l0 level" + level + "'><span style='mso-list:Ignore'>" + label + "</span>" + text + "</p>";
    }

    static void MsoListIndentation() {
        string html = MsoItem(1, "1.", "First") + MsoItem(2, "10.", "Nested")
            + MsoItem(3, "&#8226;", "Bullet") + MsoItem(1, "10.", "Tenth")
            + MsoItem(2, "&#8226;", "Child") + MsoItem(3, "1.", "Number")
            + MsoItem(1, "&#8226;", "Top bullet") + MsoItem(2, "1.", "Under bullet");
        Exact("R17-03: Word nested levels follow ancestor marker widths", html,
            "1. First\n   10. Nested\n       - Bullet\n10) Tenth\n    - Child\n      1. Number\n- Top bullet\n  1. Under bullet");
        Exact("R17-03: list widths reset between pastes", MsoItem(2, "&#8226;", "Orphan"), "  - Orphan");
    }

    static void MsoListRestart() {
        const string styles = "<style>@list l0:level2 {mso-level-number-format:alpha-lower;}"
            + "@list l0:level3 {mso-level-number-format:roman-lower;}</style>";
        string html = styles + MsoItem(1, "1.", "First") + MsoItem(2, "a.", "Sub A")
            + MsoItem(3, "i.", "Deep A") + MsoItem(2, "b.", "Sub B") + MsoItem(3, "i.", "Deep B")
            + MsoItem(1, "2.", "Second") + MsoItem(2, "a.", "Sub C") + MsoItem(2, "b.", "Sub D");
        Exact("R18-04: Word child counters restart under each parent", html,
            "1. First\n   1. Sub A\n      1. Deep A\n   2. Sub B\n      1. Deep B\n2. Second\n   1. Sub C\n   2. Sub D");
    }

    static void MsoListCompoundLabels() {
        const string expected = "1. First\n   1. Sub A\n   2. Sub B\n10) Tenth\n    1. Sub C\n    2. Sub D";
        string html = MsoItem(1, "1.", "First") + MsoItem(2, "1.1.", "Sub A") + MsoItem(2, "1.2.", "Sub B")
            + MsoItem(1, "10.", "Tenth") + MsoItem(2, "10.1.", "Sub C") + MsoItem(2, "10.2.", "Sub D");
        Exact("R19-06: Word compound labels work without list CSS", html, expected);
        Exact("R19-06: Word compound level text uses local counters",
            @"<style>@list l0:level2 {mso-level-text:'%1\.%2\.';}</style>" + html, expected);
        string parentOnly = "<style>@list l0:level2 {mso-level-text:'%1.';}</style>"
            + MsoItem(1, "1.", "First") + MsoItem(2, "1.", "Sub A") + MsoItem(2, "1.", "Sub B")
            + MsoItem(1, "10.", "Tenth") + MsoItem(2, "10.", "Sub C") + MsoItem(2, "10.", "Sub D");
        Exact("R19-06: Word level text with only an ancestor placeholder still counts each child", parentOnly, expected);
        Exact("R19-06: Word single own-level decimal keeps its explicit start",
            "<style>@list l0:level2 {mso-level-text:'%2.';}</style>" + MsoItem(1, "1.", "First") + MsoItem(2, "7.", "Sub G"),
            "1. First\n   7. Sub G");
    }

    static System.Windows.Documents.List OrderedProbeList(int start, string text) {
        var list = new System.Windows.Documents.List();
        list.MarkerStyle = System.Windows.TextMarkerStyle.Decimal;
        list.StartIndex = start;
        list.ListItems.Add(new System.Windows.Documents.ListItem(
            new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(text))));
        return list;
    }

    static void OrderedPasteBoundaries() {
        string separate = Convert("<ol><li>a</li></ol><ol start='4'><li>b</li></ol>");
        Check("S18-05: separate HTML lists keep distinct delimiters and starts",
            separate == "1. a\n\n4) b", separate);
        string separateText = MarkdownPlainText.Convert(separate);
        Check("S18-05: separate HTML lists display their original starts",
            separateText == "1. a\n\n4. b", separateText);

        string explicitValue = Convert("<ol><li>a</li><li value='7'>b</li><li>c</li></ol>");
        Check("S20-08: an explicit HTML value starts a new numbered run",
            explicitValue == "1. a\n7) b\n8) c", explicitValue);
        string explicitText = MarkdownPlainText.Convert(explicitValue);
        Check("S20-08: explicit HTML values display as in the source",
            explicitText == "1. a\n7. b\n8. c", explicitText);
        string word = Convert(MsoItem(1, "1.", "a") + MsoItem(1, "7.", "b") + MsoItem(1, "8.", "c"));
        Check("S20-08: Word explicit numbering starts a new numbered run",
            word == "1. a\n7) b\n8) c", word);
        string wordText = MarkdownPlainText.Convert(word);
        Check("S20-08: Word explicit numbering displays as in the source",
            wordText == "1. a\n7. b\n8. c", wordText);
        string wordLists = Convert("<p style='mso-list:l0 level1 lfo1'><span style='mso-list:Ignore'>1.</span>a</p>"
            + "<p style='mso-list:l0 level1 lfo2'><span style='mso-list:Ignore'>4.</span>b</p>");
        Check("S18-05: separate Word list instances keep separate starts", wordLists == "1. a\n4) b", wordLists);
        string wordCompound = Convert("<style>@list l0:level2 {mso-level-text:'%1\\.%2\\.';}</style>"
            + MsoItem(1, "1.", "parent") + MsoItem(2, "1.1.", "a") + MsoItem(2, "1.7.", "b"));
        Check("S20-08: Word compound numbering preserves an explicit child value",
            wordCompound == "1. parent\n   1. a\n   7) b", wordCompound);

        var document = new System.Windows.Documents.FlowDocument();
        var parent = OrderedProbeList(10, "parent");
        parent.ListItems.FirstListItem.Blocks.Add(OrderedProbeList(3, "child"));
        document.Blocks.Add(parent);
        document.Blocks.Add(OrderedProbeList(4, "next"));
        string rtf = MarkdownWriter.Write(document);
        Check("R15-16/S18-05: rich lists retain nested width and separate starts",
            rtf == "10. parent\n    3. child\n4) next", rtf);
        string rtfText = MarkdownPlainText.Convert(rtf);
        Check("R15-16/S18-05: rich lists display their original starts",
            rtfText == "10. parent\n  3. child\n4. next", rtfText);
    }

    static void CopyPrefix(string name, string text, int start, string expected, int length = -1) {
        var document = new TextDocument(text);
        string actual = MarkdownClipboard.LiveSelection(document, start, length < 0 ? text.Length - start : length, true);
        Check(name, actual == expected, actual);
    }

    static void UnderlineAndLinkStyles() {
        Exact("underline: u", "<u>Word</u>", "<ins>Word</ins>");
        Exact("underline: ins", "<ins>Word</ins>", "<ins>Word</ins>");
        Exact("underline: CSS shorthand", "<span style=\"text-decoration:underline\">Word</span>", "<ins>Word</ins>");
        Exact("R2-09: child CSS none keeps the ancestor underline", "<u>A <span style=\"text-decoration:none\">B</span> C</u>", "<ins>A B C</ins>");
        Exact("R2-09: child's own strike adds to the ancestor underline", "<u><span style=\"text-decoration-line:line-through\">Word</span></u>", "<ins>~~Word~~</ins>");
        Exact("R2-09: own CSS none disables the tag default", "<u style=\"text-decoration:none\">Word</u>", "Word");
        Exact("R2-09: own CSS line overrides the tag default", "<s style=\"text-decoration-line:underline\">Word</s>", "<ins>Word</ins>");
        Exact("underline: combined CSS underline and strike", "<span style=\"text-decoration: underline line-through\">Word</span>", "<ins>~~Word~~</ins>");
        const string anchor = "<a href=\"https://example.com/\"";
        const string link = "[Word](https://example.com/)";
        Exact("link: bare anchor has no underline", anchor + ">Word</a>", link);
        Exact("link: explicit underline", anchor + " style=\"text-decoration-line:underline\">Word</a>", "<ins>" + link + "</ins>");
        Exact("link: bold without underline", anchor + " style=\"font-weight:700\">Word</a>", "[**Word**](https://example.com/)");
        Exact("link: non-neutral RGB color", anchor + " style=\"color:rgb(26,115,232)\">Word</a>", "[<span style=\"color:#1A73E8\">Word</span>](https://example.com/)");
        Exact("link: neutral RGBA color filtered", anchor + " style=\"color:rgba(80,80,80,1)\">Word</a>", link);
        Exact("link: underline, bold, and non-neutral RGBA are kept", anchor + " style=\"text-decoration:underline;font-weight:700;color:rgba(26,115,232,.5)\">Word</a>", "<ins>[<span style=\"color:#1A73E8\">**Word**</span>](https://example.com/)</ins>");
        Exact("R2-09: child span does not remove the link's own underline or split its label", anchor + " style=\"text-decoration:underline\">A<span style=\"text-decoration:none\">B</span>C</a>", "<ins>[ABC](https://example.com/)</ins>");
        Exact("R2-09: link keeps ancestor underline and strike as well as its own bold and color", "<u><s>" + anchor + " style=\"text-decoration:none;font-weight:700;color:rgb(26,115,232)\">Word</a></s></u>", "<ins>[<span style=\"color:#1A73E8\">~~**Word**~~</span>](https://example.com/)</ins>");
        Exact("link: underlined anchor in table cell", "<table><tr><th>H</th></tr><tr><td><u>" + anchor + ">Word</a></u></td></tr></table>", "| H |\n| --- |\n| <ins>" + link + "</ins> |");
        string relaxed = MainWindow.HtmlPasteProbeMarkdown("<u>" + anchor + ">[Word]</a></u>", true);
        Check("link: bracket relaxation keeps the underlined link intact",
            relaxed == "<ins>[[Word]](https://example.com/)</ins>" || relaxed == @"<ins>[\[Word\]](https://example.com/)</ins>", relaxed);
        const string target = "<u>before selected after</u>";
        int selection = target.IndexOf("selected", StringComparison.Ordinal);
        string inline = MainWindow.HtmlPasteProbeStrip(target, selection, 8, Convert("<ins><strong>Word</strong></ins>"));
        Check("underline: enclosing underline makes a pasted inline wrapper redundant", inline == "**Word**", inline);
        string linked = MainWindow.HtmlPasteProbeStrip(target, selection, 8, Convert("<ins>" + anchor + ">Word</a></ins>"));
        Check("link: enclosing underline makes a pasted link wrapper redundant", linked == link, linked);
        string crossing = MainWindow.HtmlPasteProbeStrip(target, selection, target.Length - selection, "<ins>Word</ins>");
        Check("underline: selection crossing the close does not suppress pasted underline", crossing == "<ins>Word</ins>", crossing);
    }

    static void UnderlineToggleRoundTrips() {
        UnderlineToggleRoundTrip("mixed lines", "<ins>Alpha</ins>\nBeta",
            "<ins>Alpha</ins>\n<ins>Beta</ins>", "Alpha\nBeta");
        UnderlineToggleRoundTrip("mixed table cells", "| <ins><u>Alpha</u></ins> | Beta |\n| --- | --- |",
            "| <ins><u>Alpha</u></ins> | <ins>Beta</ins> |\n| --- | --- |", "| Alpha | Beta |\n| --- | --- |");
    }

    static void UnderlineToggleRoundTrip(string name, string initial, string underlined, string plain) {
        var document = new TextDocument(initial);
        CommandResult added = MarkdownCommands.ToggleUnderline(document, 0, document.TextLength);
        ApplyUnderlineEdits(document, added);
        Check(name + ": one underline toggle applies to all", added != null && document.Text == underlined, document.Text);
        CommandResult removed = added == null ? null
            : MarkdownCommands.ToggleUnderline(document, added.SelectionStart, added.SelectionLength);
        ApplyUnderlineEdits(document, removed);
        Check(name + ": second underline toggle removes from all", removed != null && document.Text == plain, document.Text);
    }

    static void ApplyUnderlineEdits(TextDocument document, CommandResult result) {
        if (result == null) return;
        foreach (SourceEdit edit in result.Edits) document.Replace(edit.Offset, edit.Length, edit.Text);
    }

    static void LinkDestinations() {
        CheckLinkDestination("https://en.wikipedia.org/wiki/Mercury_(planet)");
        CheckLinkDestination("https://example.com/A (test");
        CheckLinkDestination("https://example.com/A )test");
    }

    static void CheckLinkDestination(string url) {
        string markdown = MainWindow.HtmlPasteProbeMarkdown("<a href=\"" + url + "\">Page</a>", true);
        var parsed = MarkdownLivePreview.ParseInlineText(markdown, false);
        Check("pasted anchor parses as one link with its full destination: " + url,
            parsed.Links != null && parsed.Links.Count == 1 && parsed.Links[0].Url != null
            && Uri.UnescapeDataString(parsed.Links[0].Url) == url, markdown);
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
        Exact("R39-02 pre: single trailing newline is not doubled", "<pre><code>one\ntwo\n</code></pre>", "```\none\ntwo\n```");
        Exact("R39-02 pre: intentional extra blank line is preserved", "<pre>one\ntwo\n\n</pre>", "```\none\ntwo\n\n```");
        Exact("R40-02 direct nested ul under ul", "<ul><li>A</li><ul><li>B</li></ul><li>C</li></ul>", "- A\n  - B\n- C");
        Exact("R40-02 direct nested ol under ul without preceding li matches wrapped li", "<ul><ol><li>B</li></ol></ul>", Convert("<ul><li><ol><li>B</li></ol></li></ul>"));
        string table = Convert("<table><tr><th>H</th></tr><tr><td>v <button>x</button></td></tr></table>");
        Check("button: dropped inside table cell", table.Contains("| v |") && table.IndexOf("x", StringComparison.Ordinal) < 0, table);
        string bare = Convert("<div>Before <button>Copy</button> after</div>");
        Check("button: direct child of a block", bare == "Before after", bare);
    }

    static void WrappedListItems() {
        Exact("wrapped li: div between ul and li keeps items after a paragraph", "<p>Before</p><ul><div><li>one</li><li>two</li></div></ul>", "Before\n\n- one\n- two");
        Exact("wrapped li: ol numbering runs across the wrapper", "<ol start=\"3\"><div><li>one</li></div><li>two</li></ol>", "3. one\n4. two");
        Exact("wrapped li: reversed count includes wrapped items", "<ol reversed><div><li>a</li><li>b</li></div></ol>", "2. a\n1) b");
        Exact("wrapped li: span wrapper", "<ul><span><li>one</li></span></ul>", "- one");
        Exact("wrapped li: nested wrappers keep order and level", "<ul><div><section><li>a<ul><div><li>b</li></div></ul></li></section></div><li>c</li></ul>", "- a\n  - b\n- c");
        Exact("wrapped li: wrapped nested list stays under the previous item", "<ul><li>a</li><div><ul><li>b</li></ul></div><li>c</li></ul>", "- a\n  - b\n- c");
        Exact("wrapped li: direct nested list follows a wrapped item", "<ul><li>a</li><div><li>b</li></div><ul><li>c</li></ul></ul>", "- a\n- b\n  - c");
        Exact("wrapped li: link around the item is kept", "<ul><a href=\"https://e.com/\"><li>x</li></a></ul>", "- [x](https://e.com/)");
        Exact("loose list text: before and between items", "<ul>intro<li>a</li>note<li>b</li></ul>", "intro\n\n- a\n  \n  note\n- b");
        Exact("loose list text: does not consume an ordered number", "<ol><li>a</li><div>note</div><li>b</li></ol>", "1. a\n   \n   note\n2. b");
        Exact("loose list text: list without items", "<ul>only</ul>", "only");
        Exact("loose list text: blank source between items adds nothing", "<ul>\n<li>a</li>\n<br>\n<p> </p><p></p>\n<li>b</li>\n</ul>", "- a\n- b");
    }

    static void SoftExact(string name, string html, string expected) {
        string actual = MainWindow.HtmlPasteProbeMarkdown(html, true) ?? "<null>";
        Check(name, actual == expected, actual);
    }

    static void WordLabelsOutsideLists() {
        const string label = "<span style='mso-list:Ignore'>";
        const string head = "<table><tr><th>No</th><th>Name</th></tr><tr><td>";
        const string expectedHead = "| No | Name |\n| --- | --- |\n";
        SoftExact("word label: numbered heading keeps its number", "<h1 style='mso-list:l0 level2 lfo1'>" + label + "1.1<span>&nbsp;&nbsp; </span></span>Scope</h1>", "# 1.1 Scope");
        string labelled = Convert("<h2 style='mso-list:l0 level1 lfo1'>" + label + "1.</span>Title</h2>");
        string typed = Convert("<h2>1. Title</h2>");
        Check("word label: heading number is escaped like typed text", labelled == typed, labelled + " / " + typed);
        SoftExact("word label: number-only cell keeps its number", head + MsoItem(1, "1.", "") + "</td><td>Kim</td></tr></table>", expectedHead + "| 1. | Kim |");
        SoftExact("word label: cell paragraphs keep labels once", head + MsoItem(1, "1.", "a") + MsoItem(1, "2.", "b") + "</td><td>Kim</td></tr></table>", expectedHead + "| 1. a<br>2. b | Kim |");
        SoftExact("word label: cell bullet stays literal text", head + MsoItem(1, "&#183;", "a") + "</td><td>Kim</td></tr></table>", expectedHead + "| \u00B7 a | Kim |");
        SoftExact("word label: real list in a cell has one marker", head + "<ul><li>" + label + "&#183;</span>a</li></ul></td><td>Kim</td></tr></table>", expectedHead + "| \u2022 a | Kim |");
        SoftExact("word label: unwrapped single cell does not become a list", "<table><tr><td>" + label + "-</span>item</td></tr></table>", "\\- item");
        SoftExact("word label: heading inside a list item has one marker", "<ol><li><h2>" + label + "1.</span>Title</h2></li></ol>", "1. ## Title");
        SoftExact("word label: ordinary Word list is unchanged", MsoItem(1, "1.", "a") + MsoItem(2, "&#183;", "b") + MsoItem(1, "2.", "c"), "1. a\n   - b\n2. c");
        Exact("word label: Word list in a single cell is unchanged", "<table><tr><td>" + MsoItem(1, "1.", "a") + "</td></tr></table>", "1. a");
    }

    static System.Windows.Documents.TableRow RichRow(params string[] cells) {
        var row = new System.Windows.Documents.TableRow();
        foreach (string cell in cells) {
            string[] parts = cell.Split(':');
            row.Cells.Add(new System.Windows.Documents.TableCell(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(parts[0]))) { ColumnSpan = Int32.Parse(parts[1]), RowSpan = Int32.Parse(parts[2]) });
        }
        return row;
    }
    static void RichSpan(string name, string expected, params string[][] rows) {
        var group = new System.Windows.Documents.TableRowGroup();
        foreach (string[] cells in rows) group.Rows.Add(RichRow(cells));
        var table = new System.Windows.Documents.Table();
        table.RowGroups.Add(group);
        string written = MarkdownWriter.Write(new System.Windows.Documents.FlowDocument(table));
        Check("table span: rich-text " + name, written.Trim() == expected, written);
    }
    static void WideTableSpans() {
        var html = new StringBuilder("<table><tr><td rowspan=\"70\">M</td><td>v1</td></tr>");
        var expected = new StringBuilder("| M | v1 |\n| --- | --- |");
        for (int i = 2; i <= 70; i++) {
            html.Append("<tr><td>v").Append(i).Append("</td></tr>");
            expected.Append("\n|  | v").Append(i).Append(" |");
        }
        html.Append("<tr><td>x</td><td>y</td></tr></table>");
        expected.Append("\n| x | y |");
        Exact("table span: 70-row merge keeps the next column", html.ToString(), expected.ToString());
        var group = new System.Windows.Documents.TableRowGroup();
        for (int i = 1; i <= 71; i++) {
            var row = new System.Windows.Documents.TableRow();
            if (i == 1 || i == 71) row.Cells.Add(new System.Windows.Documents.TableCell(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(i == 1 ? "M" : "x"))) { RowSpan = i == 1 ? 70 : 1 });
            row.Cells.Add(new System.Windows.Documents.TableCell(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(i == 71 ? "y" : "v" + i))));
            group.Rows.Add(row);
        }
        var merged = new System.Windows.Documents.Table();
        merged.RowGroups.Add(group);
        string written = MarkdownWriter.Write(new System.Windows.Documents.FlowDocument(merged));
        Check("table span: rich-text 70-row merge keeps the next column", written.Trim() == expected.ToString(), written);

        html.Length = 0;
        html.Append("<table><tr><td colspan=\"100\">M</td><td>next</td></tr><tr>");
        for (int i = 0; i < 100; i++) html.Append("<td>c</td>");
        html.Append("<td>under</td></tr></table>");
        string wide = Convert(html.ToString());
        string[] lines = wide.Split('\n');
        Check("table span: 100-column merge keeps the next column", lines.Length == 3
            && Array.IndexOf(lines[0].Split('|'), " next ") == 101 && Array.IndexOf(lines[2].Split('|'), " under ") == 101, wide);

        Exact("table span: small spans are unchanged", "<table><tr><th colspan=\"2\">T</th></tr><tr><td rowspan=\"2\">a</td><td>b</td></tr><tr><td>c</td></tr></table>", "| T |  |\n| --- | --- |\n| a | b |\n|  | c |");
        const string banner = "| Banner |  |  |  |\n| --- | --- | --- | --- |\n|  |  | A | B |";
        Exact("table span: full-width colspan with rowspan keeps the table", "<table><tr><th colspan=\"999\" rowspan=\"2\">Banner</th></tr><tr><td>A</td><td>B</td></tr></table>", banner);
        Exact("table span: full-width colspan leaves room for the next cell", "<table><tr><td colspan=\"999\">Title</td><td>Right</td></tr><tr><td>A</td><td>B</td></tr></table>", "| Title | Right |\n| --- | --- |\n| A | B |");
        Exact("table span: full-width colspan over an empty row", "<table><tr><th colspan=\"999\" rowspan=\"2\">Banner</th></tr><tr></tr><tr><td>A</td><td>B</td></tr></table>", "| Banner |  |\n| --- | --- |\n|  |  |\n| A | B |");
        const string merged2 = "| Title |  | Amount |  | Total |\n| --- | --- | --- | --- | --- |\n| a | b | c | d | e |";
        Exact("table span: full-width colspan leaves room for merged cells", "<table><tr><td colspan=\"999\">Title</td><td colspan=\"2\">Amount</td><td>Total</td></tr><tr><td>a</td><td>b</td><td>c</td><td>d</td><td>e</td></tr></table>", merged2);
        RichSpan("full-width colspan leaves room for merged cells", merged2, new[] { "Title:999:1", "Amount:2:1", "Total:1:1" }, new[] { "a:1:1", "b:1:1", "c:1:1", "d:1:1", "e:1:1" });
        RichSpan("full-width colspan keeps the table", banner, new[] { "Banner:999:2" }, new[] { "A:1:1", "B:1:1" });
        RichSpan("full-width colspan ends at the real grid width", "| T |  |  |\n| --- | --- | --- |\n| A | B | C |", new[] { "T:999:1" }, new[] { "A:1:1", "B:1:1", "C:1:1" });
        var head = new System.Windows.Documents.TableRowGroup(); head.Rows.Add(RichRow("H:1:70", "I:1:1"));
        var tail = new System.Windows.Documents.TableRowGroup(); tail.Rows.Add(RichRow("a:1:1", "b:1:1"));
        var grouped = new System.Windows.Documents.Table(); grouped.RowGroups.Add(head); grouped.RowGroups.Add(tail);
        string split = MarkdownWriter.Write(new System.Windows.Documents.FlowDocument(grouped));
        Check("table span: rich-text rowspan stops at its row group", split.Trim() == "| H | I |\n| --- | --- |\n| a | b |", split);
        Exact("table span: oversized colspan ends at the real grid width", "<table><tr><td colspan=\"2147483647\">T</td></tr><tr><td>a</td><td>b</td></tr></table>", "| T |  |\n| --- | --- |\n| a | b |");

        html.Length = 0;
        html.Append("<table><tr><td rowspan=\"1000000\">M</td><td>v</td></tr>");
        for (int i = 1; i < 2000; i++) html.Append("<tr><td>v</td></tr>");
        html.Append("</table>");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        string hostile = Convert(html.ToString());
        watch.Stop();
        Check("table span: hostile rowspan stays within existing rows", hostile.Split('\n').Length == 2001 && hostile.EndsWith("\n|  | v |", StringComparison.Ordinal), hostile.Length.ToString(CultureInfo.InvariantCulture));
        Check("table span: hostile rowspan stays fast", watch.ElapsedMilliseconds < 2000, watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }

    static string Nest(int count, string inner) {
        var html = new StringBuilder();
        for (int i = 0; i < count; i++) html.Append("<div>");
        html.Append(inner);
        for (int i = 0; i < count; i++) html.Append("</div>");
        return html.ToString();
    }

    static string Quote(int level) {
        var prefix = new StringBuilder();
        for (int i = 0; i < level; i++) prefix.Append("> ");
        return prefix.ToString();
    }

    static void DeepNesting() {
        Exact("deep nesting: blocks keep their paragraphs", Nest(33, "<p>one</p><p>two</p><ul><li>four</li><li>five</li></ul>"), "one\n\ntwo\n\nfour\n\nfive");
        Exact("deep nesting: list items past the limit stay apart", Nest(32, "<ul><li>a</li><li>b</li></ul>"), "a\n\nb");
        Exact("deep nesting: list within the limit keeps its markers", Nest(31, "<ul><li>a</li><li>b</li></ul>"), "- a\n- b");

        const int replies = 17;
        var html = new StringBuilder();
        var expected = new StringBuilder();
        for (int i = 1; i <= replies; i++) {
            html.Append("<div>R").Append(i).Append("<blockquote>");
            if (i > 1) expected.Append('\n').Append(Quote(i - 2)).Append('\n');
            expected.Append(Quote(i - 1)).Append('R').Append(i);
        }
        html.Append("<p>end</p>");
        for (int i = 0; i < replies; i++) html.Append("</blockquote></div>");
        expected.Append('\n').Append(Quote(replies - 1)).Append('\n').Append(Quote(replies - 1)).Append("end");
        Exact("deep nesting: every mail reply keeps its own line", html.ToString(), expected.ToString());

        Exact("deep nesting: bold and links survive", Nest(33, "<p>a <b>b</b></p><p><a href=\"https://example.com/\">c</a></p>"), "a **b**\n\n[c](https://example.com/)");
        Exact("deep nesting: blank lines survive", Nest(33, "<div>a</div><div><br></div><div><br></div><div>b</div>"), "a\n\n\nb");
        Exact("deep nesting: code keeps its fence", Nest(33, "<p>x</p><pre>a\nb</pre>"), "x\n\n```\na\nb\n```");
        Exact("deep nesting: table cells stay apart", Nest(33, "<table><tr><td>a</td><td>b</td></tr></table>"), "a\n\nb");
        Exact("deep nesting: 6,000 levels keep paragraphs", Nest(6000, "<p>one</p><p>two</p>"), "one\n\ntwo");

        const string code = "<div style=\"white-space:pre\"><div>let a = *b*;</div><div>let c = [d];</div></div>";
        Exact("deep nesting: white-space:pre div becomes one fenced block", Nest(33, code), "```\nlet a = *b*;\nlet c = [d];\n```");
        Exact("deep nesting: single-line white-space:pre div stays plain text", Nest(33, "<div style=\"white-space:pre\"><div><span style=\"color:#9cdcfe;\">foo</span></div></div>"), "foo");
        const string blank = "<div style=\"white-space:pre\"><br></div>";
        Exact("deep nesting: blank white-space:pre divs keep blank lines", Nest(33, "<div>a</div>" + blank + blank + "<div>b</div>"), "a\n\n\nb");
        const string cellStart = "<table><tr><th>H</th><th>I</th></tr><tr><td>", cellEnd = "</td><td>z</td></tr></table>";
        string shallowCell = Convert(cellStart + code + cellEnd), deepCell = Convert(cellStart + Nest(33, code) + cellEnd);
        Check("deep nesting: white-space:pre div in a table cell matches the shallow cell",
            deepCell == shallowCell && deepCell.Contains("`let a = *b*;`") && deepCell.Contains("`let c = [d];`"), deepCell);
    }

    static void UnchangedCases() {
        Exact("unchanged: h3", "<h3>Title</h3>", "### Title");
        Exact("unchanged: h1", "<h1>Title</h1>", "# Title");
        Exact("unchanged: h2 with role-less aria-level", "<h2 aria-level=\"4\">Title</h2>", "## Title");
        Exact("unchanged: bullet list", "<ul><li>a</li><li>b</li></ul>", "- a\n- b");
        Exact("unchanged: ordered list", "<ol><li>a</li><li>b</li></ol>", "1. a\n2. b");
        Exact("nested list: ul inside li stays tight", "<ul><li>a<ul><li>b</li></ul></li><li>c</li></ul>", "- a\n  - b\n- c");
        Exact("nested list: p then ol inside li stays tight", "<ul><li><p>a</p><ol><li>b</li></ol></li></ul>", "- a\n  1. b");
        Exact("nested list: div wrapper around parent and ul stays tight", "<ul><li><div>Parent<ul><li>Child</li></ul></div></li></ul>", "- Parent\n  - Child");
        Exact("nested list: p then div-wrapped ol stays tight", "<ul><li><p>Parent</p><div><ol><li>Child</li></ol></div></li></ul>", "- Parent\n  1. Child");
        Exact("nested list: two divs with plain paragraphs keep blank line", "<ul><li><div>First</div><div>Second</div></li></ul>", "- First\n  \n  Second");
        Exact("nested list: separate div-wrapped ordered lists alternate delimiter", "<ul><li>Parent<div><ol><li>Alpha</li></ol></div><div><ol start=\"5\"><li>Beta</li></ol></div></li></ul>", "- Parent\n  1. Alpha\n  5) Beta");
        Exact("ordered lists: separate div-wrapped top-level lists alternate delimiter", "<div><ol><li>One</li></ol></div><div><ol start=\"5\"><li>Two</li></ol></div>", "1. One\n\n5) Two");
        Exact("ordered lists: deeply wrapped lists with button between alternate delimiter", "<div><div><ol><li>One</li></ol></div></div><button>Copy</button><div><ol start=\"5\"><li>Two</li></ol></div>", "1. One\n\n5) Two");
        Exact("ordered lists: paragraph inside wrapper resets ordered delimiter", "<div><ol><li>One</li></ol></div><div><p>Gap</p></div><div><ol start=\"5\"><li>Two</li></ol></div>", "1. One\n\nGap\n\n5. Two");
        Exact("ordered lists: direct then wrapped alternates delimiter", "<ol><li>One</li></ol><div><ol start=\"5\"><li>Two</li></ol></div>", "1. One\n\n5) Two");
        Exact("ordered lists: wrapped then direct alternates delimiter", "<div><ol><li>One</li></ol></div><ol start=\"5\"><li>Two</li></ol>", "1. One\n\n5) Two");
        Exact("word lists: separate mso-list sequences across blank paragraph alternate delimiter", "<p style=\"mso-list:l0 level1 lfo1\"><span style=\"mso-list:Ignore\">1.</span>a</p><p class=MsoNormal><o:p>&nbsp;</o:p></p><p style=\"mso-list:l1 level1 lfo2\"><span style=\"mso-list:Ignore\">1.</span>c</p>", "1. a\n\n1) c");
        Exact("word lists: separate div-wrapped mso-list sequences alternate delimiter", "<div><p style=\"mso-list:l0 level1 lfo1\"><span style=\"mso-list:Ignore\">1.</span>a</p></div><div><p style=\"mso-list:l1 level1 lfo2\"><span style=\"mso-list:Ignore\">1.</span>c</p></div>", "1. a\n\n1) c");
        Exact("word lists: non-empty paragraph between mso-list sequences resets delimiter", "<p style=\"mso-list:l0 level1 lfo1\"><span style=\"mso-list:Ignore\">1.</span>a</p><p>Gap</p><p style=\"mso-list:l1 level1 lfo2\"><span style=\"mso-list:Ignore\">1.</span>c</p>", "1. a\n\nGap\n\n1. c");
        Exact("word lists: same mso-list sequence across divs continues numbering", "<div><p style=\"mso-list:l0 level1 lfo1\"><span style=\"mso-list:Ignore\">1.</span>a</p></div><div><p style=\"mso-list:l0 level1 lfo1\"><span style=\"mso-list:Ignore\">2.</span>b</p></div>", "1. a\n\n2. b");
        Exact("task list: checked and unchecked checkboxes become markdown tasks", "<ul><li class=\"task\"><input type=\"checkbox\" disabled checked> Done</li><li class=\"task\"><input type=\"checkbox\" disabled> Todo</li></ul>", "- [x] Done\n- [ ] Todo");
        Exact("task list: wrapped checkboxes in p and label preserve state", "<ul><li><p><input type=\"checkbox\" checked=\"checked\" /> Wrapped</p></li><li><label><input type=\"checkbox\"> Labeled</label></li></ul>", "- [x] Wrapped\n- [ ] Labeled");
        Exact("task list: nested task list keeps 2-space indent", "<ul><li><input type=\"checkbox\" checked> Parent<ul><li><input type=\"checkbox\"> Child</li></ul></li></ul>", "- [x] Parent\n  - [ ] Child");
        Exact("task list: checkbox after text stays normal bullet", "<ul><li>Text <input type=\"checkbox\" checked> here</li></ul>", "- Text here");
        Exact("R41-03 single Excel cell unwraps to inline text", "<table><col><tr><!--StartFragment--><td>123</td><!--EndFragment--></tr></table>", "123");
        Exact("R41-03 Firefox partial web table cell unwraps to inline markdown", "<table><tbody><tr><td><!--StartFragment-->hello <b>world</b><!--EndFragment--></td></tr></tbody></table>", "hello **world**");
        Exact("R41-04 adjacent inline boundary spaces collapse to one", "hello <b> world</b>", "hello **world**");
        Exact("R41-04 three adjacent inline spaces collapse to one", "<b>hello </b> <i> world</i>", "**hello** *world*");
        Exact("R41-04 adjacent plain spans collapse boundary space", "<span>foo </span><span> bar</span>", "foo bar");
        Exact("R41-04 NBSP across boundary is not collapsed by inline space rule", "a&nbsp;<b>&nbsp;b</b>", "a  **b**");
        string softLinkDash = MainWindow.HtmlPasteProbeMarkdown("<p><a href=\"https://example.com\">Link</a> - desc</p>", true);
        Check("R42-02 soft paste does not escape mid-line dash after link", softLinkDash == "[Link](https://example.com/) - desc", softLinkDash);
        string softBoldMarkers = MainWindow.HtmlPasteProbeMarkdown("<p><b>Bold</b> + more > next 1. end</p>", true);
        Check("R42-02 soft paste does not escape mid-line block markers after inline format", softBoldMarkers == "**Bold** + more > next 1. end", softBoldMarkers);
        string softStartDash = MainWindow.HtmlPasteProbeMarkdown("<p>- item</p>", true);
        Check("R42-02 soft paste still escapes start-of-line dash", softStartDash == "\\- item", softStartDash);
        string softBreakDash = MainWindow.HtmlPasteProbeMarkdown("<p>Intro<br>- item</p>", true);
        Check("R42-02 soft paste still escapes dash after br", softBreakDash == "Intro\n\\- item", softBreakDash);
        Exact("R42-03 VS Code white-space:pre div becomes fenced code block with indentation and empty line",
            "<div style=\"color:#d4d4d4;background-color:#1e1e1e;font-family:Consolas,monospace;white-space:pre;\"><div><span style=\"color:#569cd6;\">const</span> x = 1;</div><div><br></div><div>    <span style=\"color:#c586c0;\">return</span> x;</div></div>",
            "```\nconst x = 1;\n\n    return x;\n```");
        Exact("R42-03 pre with child line divs preserves line breaks", "<pre><div>line1</div><div>line2</div></pre>", "```\nline1\nline2\n```");
        Exact("pre standalone br between line divs keeps one blank line",
            "<pre><div>a</div><br><div>b</div></pre>", "```\na\n\nb\n```");
        Exact("white-space:pre consecutive standalone breaks each keep one blank line",
            "<div style=\"white-space:pre\"><div>a</div><br><br><div>b</div></div>", "```\na\n\n\nb\n```");
        Exact("R42-04 Chrome font-weight heading omits duplicate bold", "<h2 style=\"font-weight:700\">Section Title</h2>", "## Section Title");
        Exact("R42-04 Chrome wrapped span font-weight heading omits duplicate bold", "<h3><span style=\"font-weight:700\">Wrapped Title</span></h3>", "### Wrapped Title");
        Exact("R42-04 Chrome role=heading font-weight omits duplicate bold", "<div role=\"heading\" aria-level=\"2\" style=\"font-weight:bold\">Role Title</div>", "## Role Title");
        Exact("R42-04 partial CSS bold inside heading is kept", "<h2>Hello <span style=\"font-weight:700\">World</span></h2>", "## Hello **World**");
        Exact("R42-04 Chrome th header font-weight omits duplicate bold while body th keeps it",
            "<table><tr><th style=\"font-weight:700\">H1</th><th><span style=\"font-weight:700\">H2</span></th></tr><tr><th style=\"font-weight:700\">RowH</th><td>Val</td></tr></table>",
            "| H1 | H2 |\n| --- | --- |\n| **RowH** | Val |");
        Exact("R43-03 tinted page body colors (GitHub dark, Tailwind gray/slate, Vue) are treated as neutral",
            "<p style=\"color:rgb(17,24,39)\">Gray900</p><p style=\"color:rgb(51,65,85)\">Slate700</p><p style=\"color:rgb(230,237,243)\">GhDark</p><p style=\"color:#2C3E50\">VueText</p>",
            "Gray900\n\nSlate700\n\nGhDark\n\nVueText");
        Exact("R43-03 chromatic colors including pastel lavender are preserved",
            "<p><span style=\"color:#DDD6FE\">Pastel</span> <span style=\"color:#1A73E8\">Blue</span></p>",
            "<span style=\"color:#DDD6FE\">Pastel</span> <span style=\"color:#1A73E8\">Blue</span>");
        Exact("R43-04 pre code wrapped line divs preserve line breaks",
            "<pre><code><div class=\"ec-line\"><div class=\"code\">const x = 1;</div></div><div class=\"ec-line\"><div class=\"code\">return x;</div></div></code></pre>",
            "```\nconst x = 1;\nreturn x;\n```");
        Exact("R43-04 pre line divs with newline text separators do not double blank lines",
            "<pre><div>line1</div>\n<div>line2</div></pre>",
            "```\nline1\nline2\n```");
        Exact("R43-04 trailing empty line div in white-space:pre preserves final blank line",
            "<div style=\"white-space:pre\"><div>line</div><div><br></div></div>",
            "```\nline\n\n```");
        Exact("R43-06 row-0 bold td spreadsheet headers omit duplicate bold while keeping partial and body bold",
            "<table><tr><td style=\"font-weight:700\">Name</td><td><span style=\"font-weight:bold\">Value</span></td><td>A <span style=\"font-weight:700\">B</span></td></tr><tr><td style=\"font-weight:700\">Row1</td><td>1</td><td>2</td></tr></table>",
            "| Name | Value | A **B** |\n| --- | --- | --- |\n| **Row1** | 1 | 2 |");
        Exact("task list: unchecked box ignores checked word in attribute values", "<ul><li><input type=\"checkbox\" disabled title=\"Not checked yet\"> Review draft</li><li><input type=\"checkbox\" class=\"a checked b\"> Classed</li><li><input type=\"checkbox\" aria-label=\"Not checked\" checked> Done</li></ul>", "- [ ] Review draft\n- [ ] Classed\n- [x] Done");
        Exact("ordered lists: reversed start preserves countdown numbering", "<ol reversed start=\"3\"><li>Alpha</li><li>Beta</li><li>Gamma</li></ol>", "3. Alpha\n2) Beta\n1. Gamma");
        Exact("ordered lists: reversed without start counts down from item count", "<ol reversed><li>Alpha</li><li>Beta</li><li>Gamma</li></ol>", "3. Alpha\n2) Beta\n1. Gamma");
        Exact("ordered lists: reversed reaching zero escapes non-positive label", "<ol reversed start=\"2\"><li>Two</li><li>One</li><li>Zero</li></ol>", "2. Two\n1) One\n\n0\\. Zero");
        Exact("unchanged: heading then list", "<h3>T</h3><ul><li>a</li></ul>", "### T\n\n- a");
        Exact("unchanged: strong", "<p>a <strong>b</strong> c</p>", "a **b** c");
        string inline = Convert("<p><strong>x</strong> and <code>y</code> <a href=\"https://example.com/\">z</a></p>");
        Check("unchanged: strong, code and link in one paragraph", inline == "**x** and `y` [z](https://example.com/)", inline);
        string table = Convert("<table><tr><th>H</th></tr><tr><td>v</td></tr></table>");
        Check("unchanged: table", table == "| H |\n| --- |\n| v |", table);
        Exact("R44-04 white-space pre-wrap preserves line breaks inside web text",
            "<div style=\"white-space: pre-wrap\">첫 줄\n둘째 줄\n\n셋째 줄</div>",
            "첫 줄\n둘째 줄\n\n셋째 줄");
        Exact("R44-04 white-space pre-line preserves breaks and nested normal collapses them",
            "<div style=\"white-space: pre-line\">a\nb<span style=\"white-space: normal\"> c\nd</span></div>",
            "a\nb c d");
        Exact("R45-08 fenced code block keeps escaped brackets verbatim",
            "<pre>x = re.sub(r\"\\[\\d+\\]\", \"\", s)</pre>",
            "```\nx = re.sub(r\"\\[\\d+\\]\", \"\", s)\n```");
        Exact("R45-08 nested blockquote code block keeps escaped brackets verbatim",
            "<blockquote><pre>\\[a\\]</pre></blockquote>",
            "> ```\n> \\[a\\]\n> ```");
        Exact("R46-01 VS Code single-word white-space:pre div stays inline text instead of fenced block",
            "<div style=\"color:#d4d4d4;background-color:#1e1e1e;font-family:Consolas,monospace;white-space:pre;\"><div><span style=\"color:#9cdcfe;\">foo</span></div></div>",
            "foo");
        string vscodeInlineSoft = MainWindow.HtmlPasteProbeMarkdown("<div style=\"white-space:pre;\"><div><span style=\"color:#9cdcfe;\">a * b</span></div></div>", true);
        Check("R46-01 VS Code single-line soft paste escapes inline markdown without color tags", vscodeInlineSoft == "a \\* b", vscodeInlineSoft);
        Exact("R46-01 explicit single-line pre tag stays fenced code block", "<pre>foo</pre>", "```\nfoo\n```");
        Exact("R48 table cell flattens pre, heading, blockquote, and list without block markers",
            "<table><tr><th>Item</th><th>Detail</th></tr><tr><td><h3>Title</h3><blockquote>Note</blockquote></td><td><pre>a = 1\nb = 2</pre><ul><li>one</li><li>two</li></ul></td></tr></table>",
            "| Item | Detail |\n| --- | --- |\n| Title<br><br>Note | `a = 1`<br>`b = 2`<br><br>• one<br>• two |");
        Exact("R48 HTML boolean checked and reversed depend on presence, not value",
            "<ul><li><input type=\"checkbox\" checked=\"false\"> Done</li></ul><ol reversed=\"false\" start=\"2\"><li>Two</li><li>One</li></ol>",
            "- [x] Done\n\n2. Two\n1) One");
        var rtfTableDoc = new System.Windows.Documents.FlowDocument { FontSize = 16 };
        var rtfTable = new System.Windows.Documents.Table();
        var rtfGroup = new System.Windows.Documents.TableRowGroup();
        var rtfRow1 = new System.Windows.Documents.TableRow();
        rtfRow1.Cells.Add(new System.Windows.Documents.TableCell(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("H"))));
        var rtfRow2 = new System.Windows.Documents.TableRow();
        var rtfBigP = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("Big Cell")) { FontSize = 24, FontWeight = System.Windows.FontWeights.Bold };
        rtfRow2.Cells.Add(new System.Windows.Documents.TableCell(rtfBigP));
        rtfGroup.Rows.Add(rtfRow1); rtfGroup.Rows.Add(rtfRow2);
        rtfTable.RowGroups.Add(rtfGroup); rtfTableDoc.Blocks.Add(rtfTable);
        string rtfTableMd = MarkdownWriter.Write(rtfTableDoc);
        Check("R48 RTF table cell heading-sized paragraph stays flat without ##", !rtfTableMd.Contains("##") && rtfTableMd.Contains("Big Cell"), rtfTableMd);
        Exact("unchanged: double space between plain texts", "<p>a  b</p>", "a b");
        string r9SpacedRule = MainWindow.HtmlPasteProbeMarkdown("<p>- - -</p>", true);
        Check("fb18r9-neon1 soft paste escapes spaced dash rule", r9SpacedRule == "\\- - -", r9SpacedRule);
        string r9CompactRule = MainWindow.HtmlPasteProbeMarkdown("<p>---</p>", true);
        Check("fb18r9-neon1 soft paste escapes compact dash rule", r9CompactRule == "\\---", r9CompactRule);
        string r9BreakRule = MainWindow.HtmlPasteProbeMarkdown("<p>Intro<br>- - -</p>", true);
        Check("fb18r9-neon1 soft paste escapes spaced rule after br", r9BreakRule == "Intro\n\\- - -", r9BreakRule);
        string r9SetextEq = MainWindow.HtmlPasteProbeMarkdown("<p>Title<br>===</p>", true);
        Check("fb18r9-neon1 soft paste escapes setext equals after br", r9SetextEq == "Title\n\\===", r9SetextEq);
        string r9Hr = MainWindow.HtmlPasteProbeMarkdown("<hr>", true);
        Check("fb18r9-neon1 explicit hr stays horizontal rule", r9Hr == "---", r9Hr);
        Exact("fb18r10-4 ul li hr separates as standalone rule", "<ul><li><hr></li></ul>", "---");
        Exact("fb18r10-4 ul li hr between items separates cleanly", "<ul><li>a</li><li><hr></li><li>b</li></ul>", "- a\n\n---\n\n- b");
        Exact("fb18r10-4 ol li hr breaks run and separates cleanly", "<ol><li>a</li><li><hr></li><li>b</li></ol>", "1. a\n\n---\n\n3. b");
        Exact("fb18r10-4 task checkbox li hr separates as standalone rule", "<ul><li><input type=\"checkbox\"><hr></li></ul>", "---");
        string r10LiteralRuleLi = MainWindow.HtmlPasteProbeMarkdown("<ul><li><p>- - -</p></li></ul>", true);
        Check("fb18r10-4 literal spaced dash inside li stays bullet item", r10LiteralRuleLi == "- \\- - -", r10LiteralRuleLi);
        Exact("fb18r11-4 checkbox before hr keeps checkbox on following body",
            "<ul><li><input type=\"checkbox\" checked><hr><p>Done</p></li></ul>", "---\n\n- [x] Done");
        Exact("fb18r11-p3 ol explicit value hr does not flip delimiter",
            "<ol><li>a</li><li value=\"5\"><hr></li><li>b</li></ol>", "1. a\n\n---\n\n6. b");
        Exact("fb18r11-neon3 nested ul hr after br separates with blank line",
            "<ul><li>a<br>b<ul><li><hr></li></ul></li></ul>", "- a\n  b\n  \n  ---");
        Exact("fb18r11-5 wide ordered marker keeps nested hr within 3-column rule limit",
            "<ol start=\"10\"><li>parent<ul><li><hr></li></ul></li></ol>", "10. parent\n    \n---");
        Exact("fb18r11-5 wide ordered marker keeps inline hr within 3-column rule limit",
            "<ol start=\"10\"><li>a<hr>b</li></ol>", "10. a\n    \n---\n    \n    b");
        Exact("fb18r11-5 deeply nested ul hr stays within 3-column rule limit",
            "<ul><li>a<ul><li>b<ul><li><hr></li></ul></li></ul></li></ul>", "- a\n  - b\n    \n  ---");
        string r11FenceRule = Convert("<ol start=\"10\"><li><pre><code>---\n</code></pre></li></ol>");
        Check("fb18r11-5 fenced dash line under wide ordered marker keeps 4-space indent",
            r11FenceRule.Contains("\n    ---\n"), r11FenceRule);
        string r12NestedUlPre = Convert("<ul><li>outer<ul><li><pre>---\ncode</pre></li></ul></li></ul>");
        Check("fb18r12-neon1 nested ul pre keeps dash line indented inside fence",
            r12NestedUlPre == "- outer\n  - ```\n    ---\n    code\n    ```", r12NestedUlPre);
        string r12WideOlNestedPre = Convert("<ol start=\"10\"><li>a<ul><li><pre>---\ncode</pre></li></ul></li></ol>");
        Check("fb18r12-sol3 wide ol nested ul pre keeps 6-space indent on dash line",
            r12WideOlNestedPre == "10. a\n    - ```\n      ---\n      code\n      ```", r12WideOlNestedPre);
        string r12NestedPreThenHr = Convert("<ol start=\"10\"><li>outer<ul><li><pre>code</pre></li></ul><hr></li></ol>");
        Check("fb18r12-neon1 hr after nested pre stays standalone rule",
            r12NestedPreThenHr == "10. outer\n    - ```\n      code\n      ```\n    \n---", r12NestedPreThenHr);
        string r12QuotePre = Convert("<ol start=\"10\"><li>a<ul><li><blockquote><pre>---\ncode</pre></blockquote></li></ul></li></ol>");
        Check("fb18r12-d1 nested list blockquote pre keeps dash line indented",
            r12QuotePre.Contains("\n      > ---\n"), r12QuotePre);
        string r13NestedFenceVerbatim = MainWindow.HtmlPasteProbeMarkdown("<ul><li><pre>~~~\n~~~\n\\[x\\]</pre></li></ul>", true);
        Check("fb18r13-sol1 nested fence crossing verbatim preserves escaped brackets",
            r13NestedFenceVerbatim.Contains("\\[x\\]"), r13NestedFenceVerbatim);
        string r13RelaxVerbatimNested = MainWindow.HtmlPasteProbeRelaxBrackets("- ```\n  ~~~\n  ~~~\n  \\[x\\]\n  ```");
        Check("fb18r13-sol1 RelaxPasteBrackets keeps nested fence across verbatim lines",
            r13RelaxVerbatimNested.Contains("\\[x\\]"), r13RelaxVerbatimNested);
        Exact("rev280 style raw text with lt keeps following paragraph",
            "<p>Before</p><style>@media (width < 600px) { .x { color:red; } }</style><p>After</p>",
            "Before\n\nAfter");
        Exact("rev280 script raw text with lt and fake close tag keeps following paragraph",
            "<p>Before</p><script>if (a < b && c > d) { var s = \"</p>\"; }</script><p>After</p>",
            "Before\n\nAfter");
        Exact("rev280 word commented style keeps following paragraph",
            "<style><!-- p { color:red; } --></style><p>Keep</p>",
            "Keep");
        Exact("rev280 unquoted href ending in slash keeps link",
            "<a href=https://example.org/>Visit</a>",
            "[Visit](https://example.org/)");
        Exact("rev280 custom style-guide element does not swallow following paragraph",
            "<p>Before</p><style-guide>Guide</style-guide><p>After</p>",
            "Before\n\nGuide\n\nAfter");
        string unclosedStyleFrag = MainWindow.HtmlPasteProbeMarkdown("<html><body><style>.a{color:red}<!--StartFragment--><p>Visible</p><!--EndFragment--></body></html>", true);
        Check("rev280 unclosed style before StartFragment does not swallow fragment",
            unclosedStyleFrag != null && unclosedStyleFrag.Contains("Visible") && !unclosedStyleFrag.Contains("color:red"), unclosedStyleFrag ?? "<null>");

        int tableParaCount = MainWindow.HtmlPasteProbeEnumerateParagraphCount(rtfTableDoc);
        Check("N62 EnumerateParagraphs includes RTF table cell paragraphs", tableParaCount == 2, tableParaCount.ToString(CultureInfo.InvariantCulture));
        var bgDoc = new System.Windows.Documents.FlowDocument { FontSize = 16 };
        var bgP = new System.Windows.Documents.Paragraph();
        bgP.Inlines.Add(new System.Windows.Documents.Run("white") { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 255)) });
        bgP.Inlines.Add(new System.Windows.Documents.Run(" "));
        bgP.Inlines.Add(new System.Windows.Documents.Run("dark") { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 30, 30)) });
        bgP.Inlines.Add(new System.Windows.Documents.Run(" "));
        bgP.Inlines.Add(new System.Windows.Documents.Run("keep") { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 0)) });
        bgDoc.Blocks.Add(bgP);
        string bgMd = MarkdownWriter.Write(bgDoc);
        Check("N62 neutral white/dark backgrounds not highlighted while yellow kept",
            bgMd.Contains("==keep==") && !bgMd.Contains("==white==") && !bgMd.Contains("==dark=="), bgMd);

        string zwSoft = MainWindow.HtmlPasteProbeMarkdown("<p><strong>hello</strong>\u200B<strong>world</strong></p>", true);
        string zwHard = MainWindow.HtmlPasteProbeMarkdown("<p><strong>hello</strong>\u200B<strong>world</strong></p>", false);
        string zwEnt = MainWindow.HtmlPasteProbeMarkdown("<p><strong>hello</strong>&#8203;<strong>world</strong></p>", true);
        string zwBom = MainWindow.HtmlPasteProbeMarkdown("<p><strong>hello</strong>\uFEFF<strong>world</strong></p>", true);
        Check("N69 zero-width between bold spans does not produce ****",
            zwSoft == "**helloworld**" && zwHard == "**helloworld**" && zwEnt == "**helloworld**" && zwBom == "**helloworld**",
            zwSoft + " | " + zwHard + " | " + zwEnt + " | " + zwBom);

        string n70Code = MainWindow.HtmlPasteProbeMarkdown("<p>cost $5 and <code>$HOME</code></p>", true);
        string n70Link = MainWindow.HtmlPasteProbeMarkdown("<p>cost $5 and <a href=\"https://example.com/$id\">link</a></p>", true);
        Check("N70 HTML paste counts $ inside code and link URL",
            n70Code == "cost \\$5 and `$HOME`" && n70Link == "cost \\$5 and [link](https://example.com/$id)",
            n70Code + " | " + n70Link);
        var n70Doc = new System.Windows.Documents.FlowDocument { FontSize = 16 };
        var n70P = new System.Windows.Documents.Paragraph();
        n70P.Inlines.Add(new System.Windows.Documents.Run("cost $5 and "));
        n70P.Inlines.Add(new System.Windows.Documents.Run("$HOME") { FontFamily = new System.Windows.Media.FontFamily("Consolas, Malgun Gothic") });
        n70Doc.Blocks.Add(n70P);
        string n70Writer = MarkdownWriter.Write(n70Doc);
        Check("N70 MarkdownWriter counts $ inside inline code", n70Writer == "cost &#36;5 and `$HOME`", n70Writer);

        string n72Soft = MainWindow.HtmlPasteProbeMarkdown("<p>필독!<a href=\"https://a\">공지</a></p>", true);
        string n72Hard = MainWindow.HtmlPasteProbeMarkdown("<p>필독!<a href=\"https://a\">공지</a></p>", false);
        Check("N72 HTML paste escapes ! before link",
            n72Soft == "필독\\![공지](https://a/)" && n72Hard == "필독\\![공지](https://a/)",
            n72Soft + " | " + n72Hard);
        var n72Doc = new System.Windows.Documents.FlowDocument { FontSize = 16 };
        var n72P = new System.Windows.Documents.Paragraph();
        n72P.Inlines.Add(new System.Windows.Documents.Run("필독!"));
        var n72Link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("공지")) { NavigateUri = new Uri("https://a/") };
        n72P.Inlines.Add(n72Link);
        n72Doc.Blocks.Add(n72P);
        string n72Writer = MarkdownWriter.Write(n72Doc);
        Check("N72 MarkdownWriter escapes ! before link", n72Writer == "필독\\![공지](https://a/)", n72Writer);

        string n73Inner = MainWindow.HtmlPasteProbeMarkdown("<p><mark>x==y</mark></p>", true);
        string n73SameLine = MainWindow.HtmlPasteProbeMarkdown("<p>x==y <mark>note</mark></p>", true);
        string n73Trail = MainWindow.HtmlPasteProbeMarkdown("<p><mark>foo=</mark></p>", true);
        string n73Lead = MainWindow.HtmlPasteProbeMarkdown("<p><mark>=foo</mark></p>", true);
        Check("N73 HTML paste escapes == with mark and boundary =",
            n73Inner == "==x\\==y==" && n73SameLine == "x\\==y ==note==" && n73Trail == "==foo\\===" && n73Lead == "==\\=foo==",
            n73Inner + " | " + n73SameLine + " | " + n73Trail + " | " + n73Lead);
        var n73Doc = new System.Windows.Documents.FlowDocument { FontSize = 16 };
        var n73P = new System.Windows.Documents.Paragraph();
        var n73Yellow = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 0));
        n73P.Inlines.Add(new System.Windows.Documents.Run("foo=") { Background = n73Yellow });
        n73P.Inlines.Add(new System.Windows.Documents.Run(" "));
        n73P.Inlines.Add(new System.Windows.Documents.Run("=bar") { Background = n73Yellow });
        n73Doc.Blocks.Add(n73P);
        string n73Writer = MarkdownWriter.Write(n73Doc);
        Check("N73 MarkdownWriter escapes boundary = inside highlight", n73Writer == "==foo&#61;== ==&#61;bar==", n73Writer);
    }
}
}
