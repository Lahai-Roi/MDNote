using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
// Headless GUI probe for the P1 live-preview behaviors. Generated document only;
// no user file is read. Writes a report and a PASS marker into the output folder.
internal static class LivePreviewProbe {
    const string DocumentText = "# Heading\n![missing](missing.png)\n\n| alpha | beta | gamma |\n| --- | --- | --- |\n| one | two | three |\n| four | five | six |\n\n- [ ] task\n\n[t](https://example.invalid/x)\nplain";
    const string LinkUrl = "https://example.invalid/x";

    internal static int Run(string outDir) {
        string dir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();
        report.Append("# LivePreviewProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
        bool all = true;
        var rules = new TextDocument(new string('-', MarkdownLivePreview.ParseLimit) + "\n" + new string('-', MarkdownLivePreview.ParseLimit + 1));
        Check(ref all, report, "detached rule grammar honors the parse limit",
            MarkdownLivePreview.IsRuleLine(rules, rules.GetLineByNumber(1)) && !MarkdownLivePreview.IsRuleLine(rules, rules.GetLineByNumber(2)),
            "the limit is inclusive; an oversized line stays literal");
        int exit = 0;
        Application app = null;
        bool ownApp = false;
        SourceEditor editor = null;
        MarkdownLivePreview.Session session = null;
        Window window = null;
        try {
            app = Application.Current;
            if (app == null) {
                app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                ownApp = true;
            }
            editor = new SourceEditor {
                FontFamily=new FontFamily("Malgun Gothic"), FontSize=16, WordWrap=true,
                Background=Brushes.White, Foreground=Brushes.Black
            };
            editor.TextArea.TextView.LineHeight = double.NaN;
            editor.Text = DocumentText;
            var settings = new MarkdownLivePreview.Settings {
                FontSize=16, Family="Malgun Gothic", LinePercent=150, Dark=false,
                WordWrap=true, BaseDirectory=dir
            };
            session = MarkdownLivePreview.Attach(editor, settings);
            window = new Window {
                Left=-20000, Top=0, Width=900, Height=1100, ShowInTaskbar=false,
                ShowActivated=false, WindowStyle=WindowStyle.None, Content=editor
            };
            window.Show();
            Pump(editor);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);

            // a. Read-only sessions never reveal markup, from either flag.
            DocumentLine firstLine = editor.Document.GetLineByNumber(1);
            bool aCaret = session.Raw(firstLine);
            settings.ReadOnly = true;
            session.Update(settings);
            Pump(editor);
            bool aOption = session.Raw(firstLine);
            settings.ReadOnly = false;
            session.Update(settings);
            Pump(editor);
            bool aRestored = session.Raw(firstLine);
            editor.IsReadOnly = true;
            bool aEditor = session.Raw(firstLine);
            editor.IsReadOnly = false;
            Check(ref all, report, "a read-only Raw", aCaret && !aOption && aRestored && !aEditor,
                "caret=" + aCaret + ", option=" + aOption + ", restored=" + aRestored + ", editor=" + aEditor);

            // b. Update rebuilds derived state without touching the editor font.
            VisualLine heading = editor.TextArea.TextView.GetVisualLine(1);
            double heightBefore = heading == null ? 0 : heading.Height;
            var bigger = new MarkdownLivePreview.Settings {
                FontSize=24, Family="Malgun Gothic", LinePercent=150, Dark=false,
                WordWrap=true, BaseDirectory=dir
            };
            session.Update(bigger);
            Pump(editor);
            VisualLine grown = editor.TextArea.TextView.GetVisualLine(1);
            double heightAfter = grown == null ? 0 : grown.Height;
            double editorFont = editor.FontSize;
            session.Update(settings);
            Pump(editor);
            Check(ref all, report, "b Update font height", heightBefore > 0 && heightAfter > heightBefore + 1 && Math.Abs(editorFont - 16) < 0.01,
                "height " + N(heightBefore) + "->" + N(heightAfter) + ", editor font=" + N(editorFont));

            // c. A raw image line shows the source text and keeps the image as a
            // zero-document-length visual element.
            editor.TextArea.Caret.Line = 2;
            Pump(editor);
            DocumentLine imageLine = editor.Document.GetLineByNumber(2);
            VisualLine imageVisual = editor.TextArea.TextView.GetVisualLine(2);
            bool cRaw = session.Raw(imageLine);
            VisualLineElement imageElement = null;
            if (imageVisual != null) {
                foreach (VisualLineElement element in imageVisual.Elements) {
                    if (element.GetType().Name == "RawImageElement") imageElement = element;
                }
            }
            bool cLengths = imageElement != null && imageElement.DocumentLength == 0 && imageElement.VisualLength == 1;
            int cVisual = imageVisual == null ? -1 : imageVisual.VisualLength;
            // text + strut + raw image element + word-wrap filler
            int cExpected = imageLine.Length + 3;
            Check(ref all, report, "c raw image line", cRaw && cLengths && cVisual == cExpected,
                "raw=" + cRaw + ", element=" + (imageElement != null) + ", doc/visual=" +
                (imageElement == null ? "-" : imageElement.DocumentLength + "/" + imageElement.VisualLength) +
                ", line visual=" + cVisual + "/" + cExpected);

            // d. A raw table row keeps the column stops of its formatted neighbours.
            editor.TextArea.Caret.Line = 7;
            Pump(editor);
            DocumentLine formattedLine = editor.Document.GetLineByNumber(6);
            DocumentLine tableRawLine = editor.Document.GetLineByNumber(7);
            VisualLine formatted = editor.TextArea.TextView.GetVisualLine(6);
            VisualLine tableRaw = editor.TextArea.TextView.GetVisualLine(7);
            MarkdownLivePreview.LineInfo formattedInfo = session.Info(formattedLine);
            MarkdownLivePreview.LineInfo tableRawInfo = session.Info(tableRawLine);
            bool dRaw = session.Raw(tableRawLine) && !session.Raw(formattedLine);
            double worst = -1;
            string cells = "";
            if (formatted != null && tableRaw != null && formattedInfo.Cells != null && tableRawInfo.Cells != null &&
                formattedInfo.Cells.Count == tableRawInfo.Cells.Count) {
                worst = 0;
                int count = Math.Min(3, formattedInfo.Cells.Count);
                for (int c = 0; c < count; c++) {
                    double fx = CellX(formatted, formattedInfo.Cells[c].Start);
                    double rx = CellX(tableRaw, tableRawInfo.Cells[c].Start);
                    double dx = Math.Abs(fx - rx);
                    if (dx > worst) worst = dx;
                    if (c > 0) cells += ", ";
                    cells += N(fx) + "/" + N(rx);
                }
            }
            Check(ref all, report, "d raw table alignment", dRaw && worst >= 0 && worst <= 6,
                "max dx=" + N(worst) + " cells(formatted/raw)=" + cells);

            // e. The preview click on the checkbox toggles the task without moving
            // the caret (the line is formatted, so the checkbox exists).
            editor.TextArea.Caret.Line = 11;
            Pump(editor);
            CheckBox box = FindCheckBox(editor.TextArea.TextView);
            DocumentLine taskLine = editor.Document.GetLineByNumber(9);
            int taskOffset = taskLine.Offset + 3;
            int caretBefore = editor.TextArea.Caret.Offset;
            char taskBefore = editor.Document.GetCharAt(taskOffset);
            bool clickRaised = false;
            if (box != null) {
                var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left);
                // Real input tunnels PreviewMouseDown; WPF re-raises it as the direct
                // PreviewMouseLeftButtonDown on each element of the route (incl. TextArea).
                args.RoutedEvent = UIElement.PreviewMouseDownEvent;
                args.Source = box;
                box.RaiseEvent(args);
                clickRaised = args.Handled;
                Pump(editor);
            }
            char taskAfter = editor.Document.GetCharAt(taskOffset);
            bool caretSame = editor.TextArea.Caret.Offset == caretBefore;
            bool eFormatted = !session.Raw(taskLine);
            Check(ref all, report, "e checkbox preview click",
                box != null && clickRaised && taskBefore == ' ' && taskAfter == 'x' && caretSame && eFormatted,
                "box=" + (box != null) + ", handled=" + clickRaised + ", '" + taskBefore + "'->'" + taskAfter +
                "', caret=" + caretBefore + "/" + editor.TextArea.Caret.Offset + ", formatted=" + eFormatted);

            // f. Link lookup works from the parsed line, including a raw link line.
            DocumentLine linkLine = editor.Document.GetLineByNumber(11);
            string atLink = session.LinkAt(linkLine.Offset + 1);
            string outside = session.LinkAt(0);
            Check(ref all, report, "f link lookup", atLink == LinkUrl && outside == null,
                "at=" + (atLink == null ? "null" : atLink) + ", outside=" + (outside == null ? "null" : outside));

            // g. A press freezes the reveal set until EndPress applies it once.
            bool gBefore = session.Raw(editor.Document.GetLineByNumber(11));
            session.BeginPress();
            editor.TextArea.Caret.Line = 12;
            bool gFrozen = session.Raw(editor.Document.GetLineByNumber(11)) && !session.Raw(editor.Document.GetLineByNumber(12));
            session.EndPress();
            bool gApplied = !session.Raw(editor.Document.GetLineByNumber(11)) && session.Raw(editor.Document.GetLineByNumber(12));
            Pump(editor);
            Check(ref all, report, "g press freeze", gBefore && gFrozen && gApplied,
                "before=" + gBefore + ", frozen=" + gFrozen + ", applied=" + gApplied);

            // h. <font> tags follow the basic view (MDNote.cs:83,89-95): the tags are hidden
            // and colour / font-size apply; a tag with no readable colour keeps the text
            // unstyled. The basic parse of the same text is the reference.
            string fontText = "plain <font color=\"#C03030\">red words</font> tail\n\n" +
                "<font face=\"Arial\">face text</font> and <font color=\"blue\" style=\"font-size:22px\">blue big</font>\n";
            editor.Text = fontText;
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            FlowDocument basicFont = Markdown.Parse(fontText, 16, "Malgun Gothic", Brushes.Black, false, "");
            Run basicRed = FindRun(basicFont, "red words"), basicFace = FindRun(basicFont, "face text"), basicBlue = FindRun(basicFont, "blue big");
            DocumentLine fontLine = editor.Document.GetLineByNumber(1), secondFontLine = editor.Document.GetLineByNumber(3);
            MarkdownLivePreview.LineInfo fontInfo = session.Info(fontLine), secondFontInfo = session.Info(secondFontLine);
            string firstText = editor.Document.GetText(fontLine);
            int open = firstText.IndexOf("<font", StringComparison.Ordinal);
            int openEnd = firstText.IndexOf('>', open) + 1;
            int redStart = firstText.IndexOf("red words", StringComparison.Ordinal);
            int close = firstText.IndexOf("</font>", StringComparison.Ordinal);
            bool hiddenTags = HasHidden(fontInfo, open, openEnd - open) && HasHidden(fontInfo, close, 7);
            StyledBrush red = StyleAt(fontInfo, redStart);
            string secondText = editor.Document.GetText(secondFontLine);
            int faceStart = secondText.IndexOf("face text", StringComparison.Ordinal);
            int blueStart = secondText.IndexOf("blue big", StringComparison.Ordinal);
            StyledBrush face = StyleAt(secondFontInfo, faceStart), blue = StyleAt(secondFontInfo, blueStart);
            bool hColour = basicRed != null && red.Color != null && basicRed.Foreground is SolidColorBrush &&
                SameColor(red.Color, (SolidColorBrush)basicRed.Foreground) &&
                blue.Color != null && basicBlue != null && basicBlue.Foreground is SolidColorBrush &&
                SameColor(blue.Color, (SolidColorBrush)basicBlue.Foreground);
            bool hFace = basicFace != null && face.Color == null;
            bool hSize = basicBlue != null && Math.Abs(basicBlue.FontSize - 22) < .01 && Math.Abs(blue.Size - 22) < .01;
            editor.TextArea.Caret.Line = 3;
            Pump(editor);
            VisualLine fontVisual = editor.TextArea.TextView.GetVisualLine(1);
            string fontGlyphs = fontVisual == null ? "" : GlyphText(fontVisual);
            bool hGlyphs = fontGlyphs == "plain red words tail";
            bool hInk = ElementColour(fontVisual, redStart) != null && SameColor(ElementColour(fontVisual, redStart), (SolidColorBrush)basicRed.Foreground);
            Check(ref all, report, "h font tags hide and colour text",
                hiddenTags && hColour && hFace && hSize && hGlyphs && hInk,
                "hidden=" + hiddenTags + ", colour=" + hColour + ", unstyled=" + hFace + ", size=" + hSize +
                ", glyphs=" + fontGlyphs + ", ink=" + hInk);

            // i. Setext headings: the text line takes the heading scale, the underline line
            // folds while the caret is elsewhere and is revealed on the caret line. A "---"
            // after a blank line stays a rule, a table delimiter row is untouched, and the
            // underline of an underline line is a rule (the basic view's order, MDNote.cs:51).
            editor.Text = "Title\n===\n\nSubtitle\n---\n\nBody text\n\nRule above\n\n---\n\n" +
                "| A | B |\n| --- | --- |\n| 1 | 2 |\n\nend\n\na\n===\n---\n";
            editor.TextArea.Caret.Line = 7;
            Pump(editor);
            MarkdownLivePreview.LineInfo title = session.Info(editor.Document.GetLineByNumber(1));
            MarkdownLivePreview.LineInfo titleUnderline = session.Info(editor.Document.GetLineByNumber(2));
            MarkdownLivePreview.LineInfo subtitle = session.Info(editor.Document.GetLineByNumber(4));
            MarkdownLivePreview.LineInfo subtitleUnderline = session.Info(editor.Document.GetLineByNumber(5));
            MarkdownLivePreview.LineInfo body = session.Info(editor.Document.GetLineByNumber(7));
            MarkdownLivePreview.LineInfo ruleAbove = session.Info(editor.Document.GetLineByNumber(9));
            MarkdownLivePreview.LineInfo rule = session.Info(editor.Document.GetLineByNumber(11));
            MarkdownLivePreview.LineInfo tableHeader = session.Info(editor.Document.GetLineByNumber(13));
            MarkdownLivePreview.LineInfo tableDelimiter = session.Info(editor.Document.GetLineByNumber(14));
            MarkdownLivePreview.LineInfo doubleText = session.Info(editor.Document.GetLineByNumber(19));
            MarkdownLivePreview.LineInfo doubleUnderline = session.Info(editor.Document.GetLineByNumber(20));
            MarkdownLivePreview.LineInfo doubleRule = session.Info(editor.Document.GetLineByNumber(21));
            bool iParse = title.Setext && title.Heading == 1 && titleUnderline.SetextUnderline == 1 &&
                subtitle.Setext && subtitle.Heading == 2 && subtitleUnderline.SetextUnderline == 2 &&
                !body.Setext && body.Heading == 0;
            bool iRules = rule.Rule && rule.SetextUnderline == 0 && !ruleAbove.Setext &&
                tableDelimiter.Delimiter && tableHeader.Header && !tableHeader.Setext &&
                doubleText.Heading == 1 && doubleUnderline.SetextUnderline == 1 && doubleRule.Rule && doubleRule.SetextUnderline == 0;
            VisualLine titleVisual = editor.TextArea.TextView.GetVisualLine(1);
            VisualLine bodyVisual = editor.TextArea.TextView.GetVisualLine(7);
            bool iFolded = !OwnVisualLine(editor.TextArea.TextView, 2) &&
                titleVisual != null && bodyVisual != null && !GlyphText(titleVisual).Contains("===");
            bool iScale = titleVisual != null && bodyVisual != null && titleVisual.Height >= bodyVisual.Height * 1.8;
            editor.TextArea.Caret.Line = 2;
            Pump(editor);
            VisualLine revealed = editor.TextArea.TextView.GetVisualLine(2);
            bool iReveal = OwnVisualLine(editor.TextArea.TextView, 2) && revealed != null && GlyphText(revealed).Contains("===");
            editor.TextArea.Caret.Line = 7;
            Pump(editor);
            bool iFoldAgain = !OwnVisualLine(editor.TextArea.TextView, 2);
            // Typing the underline under a line turns it into H1 and deleting it reverts;
            // the heading above must re-render both times (neighbour invalidation).
            editor.Text = "Title\nBody\n";
            editor.TextArea.Caret.Line = 1;
            Pump(editor);
            DocumentLine typed = editor.Document.GetLineByNumber(1);
            double before = editor.TextArea.TextView.GetVisualLine(1) == null ? 0 : editor.TextArea.TextView.GetVisualLine(1).Height;
            editor.Document.Insert(typed.EndOffset, "\n===");
            Pump(editor);
            MarkdownLivePreview.LineInfo typedTitle = session.Info(editor.Document.GetLineByNumber(1));
            VisualLine typedVisual = editor.TextArea.TextView.GetVisualLine(1);
            bool iTyped = typedTitle.Setext && typedTitle.Heading == 1 && typedVisual != null && typedVisual.Height > before + 8 &&
                !OwnVisualLine(editor.TextArea.TextView, 2);
            editor.Document.Remove(typed.EndOffset, 4);
            Pump(editor);
            MarkdownLivePreview.LineInfo reverted = session.Info(editor.Document.GetLineByNumber(1));
            VisualLine shrunk = editor.TextArea.TextView.GetVisualLine(1);
            bool iReverted = !reverted.Setext && reverted.Heading == 0 && shrunk != null && Math.Abs(shrunk.Height - before) < .6;
            Check(ref all, report, "i setext heading parse", iParse && iRules,
                "parse=" + iParse + " rules=" + iRules + " h1=" + title.Heading + "/" + titleUnderline.SetextUnderline +
                " h2=" + subtitle.Heading + "/" + subtitleUnderline.SetextUnderline + " rule=" + rule.Rule +
                " double=" + doubleText.Heading + "/" + doubleUnderline.SetextUnderline + "/" + doubleRule.Rule);
            Check(ref all, report, "i setext underline folds and reveals", iFolded && iReveal && iFoldAgain && iScale,
                "folded=" + iFolded + " reveal=" + iReveal + " again=" + iFoldAgain + " scale=" + iScale);
            Check(ref all, report, "i setext typing toggles", iTyped && iReverted,
                "typed=" + iTyped + " reverted=" + iReverted + " heights " + N(before) + "/" +
                N(typedVisual == null ? 0 : typedVisual.Height) + "/" + N(shrunk == null ? 0 : shrunk.Height));

            // j. The underline can be the last line (no trailing newline); a malformed font
            // tag stays literal instead of crashing or hiding text.
            editor.Text = "Last line\n===";
            editor.TextArea.Caret.Line = 1;
            Pump(editor);
            MarkdownLivePreview.LineInfo lastTitle = session.Info(editor.Document.GetLineByNumber(1));
            MarkdownLivePreview.LineInfo lastUnderline = session.Info(editor.Document.GetLineByNumber(2));
            bool jLast = editor.Document.LineCount == 2 && lastTitle.Setext && lastTitle.Heading == 1 &&
                lastUnderline.SetextUnderline == 1 && !OwnVisualLine(editor.TextArea.TextView, 2);
            editor.Text = "open <font color=\"red\">never closed\n\nlone </font\n";
            editor.TextArea.Caret.Line = 3;
            Pump(editor);
            MarkdownLivePreview.LineInfo openTag = session.Info(editor.Document.GetLineByNumber(1));
            MarkdownLivePreview.LineInfo loneClose = session.Info(editor.Document.GetLineByNumber(3));
            bool jLiteral = openTag.Styles.Count == 0 && openTag.Replacements.Count == 0 &&
                loneClose.Styles.Count == 0 && loneClose.Replacements.Count == 0 &&
                GlyphText(editor.TextArea.TextView.GetVisualLine(1)).Contains("<font");
            Check(ref all, report, "j setext last line and malformed tags", jLast && jLiteral,
                "last=" + jLast + " literal=" + jLiteral + " lines=" + editor.Document.LineCount);

            // k. A full-width space (U+3000, the Japanese/Chinese IME's space) is text, not a
            // marker separator: only an ASCII space or tab makes a list, heading or rule, the
            // rule the structural keys already read. Basic (every line formatted) and Live (the
            // caret line as source) share this parser, so both settings must parse the same,
            // and MD-to-TXT and the outline must read the lines the screen draws.
            editor.Text = "-　a\n1.　a\n#　a\n---　\n- a\n>　a\n　\n";
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            settings.HideMarkers = true;   // Basic
            session.Update(settings);
            Pump(editor);
            bool kBasic = FullWidthSpaceParse(session, editor.Document);
            settings.HideMarkers = false;  // Live
            session.Update(settings);
            Pump(editor);
            bool kLive = FullWidthSpaceParse(session, editor.Document);
            bool kTxt = MarkdownPlainText.Convert("-　a") == "-　a" && MarkdownPlainText.Convert("1.　a") == "1.　a" &&
                MarkdownPlainText.Convert("#　a") == "#　a" && MarkdownPlainText.Convert("---　") == "---　" &&
                MarkdownPlainText.Convert("- a") == "- a" && MarkdownPlainText.Convert(">　a") == "　a" &&
                MarkdownPlainText.Convert("# a") == "a" && MarkdownPlainText.Convert("> a") == "a" &&
                MarkdownPlainText.Convert("　") == "　";
            editor.Text = "　# 제목\n#　제목\n# 제목\n";
            Pump(editor);
            int kHeadings;
            string kTitle;
            OutlineHeadings(editor, out kHeadings, out kTitle);
            bool kOutline = kHeadings == 1 && kTitle == "제목";
            Check(ref all, report, "k full-width space keeps lines paragraphs (basic and live)", kBasic && kLive,
                "basic=" + kBasic + ", live=" + kLive);
            Check(ref all, report, "k full-width space MD to TXT", kTxt,
                "list=" + MarkdownPlainText.Convert("-　a") + ", quote=" + MarkdownPlainText.Convert(">　a"));
            Check(ref all, report, "k full-width space outline", kOutline,
                "headings=" + kHeadings + ", title=" + (kTitle == null ? "null" : kTitle));

            // l. CommonMark block and inline rules on the rendered line, in both settings: the
            // heading's closing "#" run and named entities are markup, "_ _ _" is a rule, a lazy
            // quote line keeps the quote, and a link's balanced-paren target plus a shortcut
            // reference resolve (the same rules the print and TXT renderers read).
            editor.Text = "## 제목 ##\n### C#\n\n&copy; &mdash; &hellip;\n\n_ _ _\n\n> 인용\n이어지는 줄\n\n" +
                "[위키](https://example.invalid/a_(b))\n[문서] 참고\n\n[문서]: https://example.invalid/doc\n끝\n";
            editor.TextArea.Caret.Line = 15;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            // One more frame: the reference-definition scan is queued by the parse (never run
            // inside it) and lands here before the shortcut link is read.
            Pump(editor);
            bool lBasic = false, lLive = false, lazyAligned = true;
            string lazyDetail = "";
            foreach (bool hide in new[] { true, false }) {
                settings.HideMarkers = hide;
                session.Update(settings);
                Pump(editor);
                // 11-05: the lazy continuation line starts right of the quote bar, at the same x as
                // the quote line's own first glyph (it used to start at x 0, under the bar), and a
                // caret at its offset 0 names that spot.
                VisualLine quoteVisual = editor.TextArea.TextView.GetVisualLine(8), lazyVisual = editor.TextArea.TextView.GetVisualLine(9);
                double quoteX = quoteVisual == null ? -1 : CellX(quoteVisual, 2), lazyX = lazyVisual == null ? -2 : CellX(lazyVisual, 0);
                bool aligned = quoteX > 1 && Math.Abs(quoteX - lazyX) <= 1;
                lazyAligned &= aligned;
                lazyDetail += (hide ? " basic" : " live") + ": quote x=" + quoteX.ToString("0.##") + ", lazy x=" + lazyX.ToString("0.##");
                MarkdownLivePreview.LineInfo common1 = session.Info(editor.Document.GetLineByNumber(1));
                MarkdownLivePreview.LineInfo common2 = session.Info(editor.Document.GetLineByNumber(2));
                MarkdownLivePreview.LineInfo common4 = session.Info(editor.Document.GetLineByNumber(4));
                MarkdownLivePreview.LineInfo common6 = session.Info(editor.Document.GetLineByNumber(6));
                MarkdownLivePreview.LineInfo common9 = session.Info(editor.Document.GetLineByNumber(9));
                string glyph1 = GlyphText(editor.TextArea.TextView.GetVisualLine(1));
                string glyph2 = GlyphText(editor.TextArea.TextView.GetVisualLine(2));
                // An entity is drawn as an embedded formatted-text object, so the WPF glyph runs
                // do not contain its label; read the visible text from the line parse and keep the
                // glyph read for the markup half (the raw "&copy;" must not be drawn as text).
                string glyph4 = GlyphText(editor.TextArea.TextView.GetVisualLine(4));
                string visible4 = VisibleLine(common4);
                string glyph9 = GlyphText(editor.TextArea.TextView.GetVisualLine(9));
                string glyph11 = GlyphText(editor.TextArea.TextView.GetVisualLine(11));
                string glyph12 = GlyphText(editor.TextArea.TextView.GetVisualLine(12));
                bool ok = common1.Heading == 2 && glyph1 == "제목" &&
                    common2.Heading == 3 && glyph2 == "C#" &&
                    editor.Document.GetText(editor.Document.GetLineByNumber(4)).IndexOf("&copy;", StringComparison.Ordinal) >= 0 &&
                    visible4 == "© — …" && glyph4.IndexOf("&", StringComparison.Ordinal) < 0 &&
                    common6.Rule && glyph9 == "이어지는 줄" && common9.Quote && common9.LazyQuote &&
                    glyph11 == "위키" && session.LinkAt(editor.Document.GetLineByNumber(11).Offset + 1) == "https://example.invalid/a_(b)" &&
                    glyph12 == "문서 참고" && session.LinkAt(editor.Document.GetLineByNumber(12).Offset + 2) == "ref:문서";
                if (hide) lBasic = ok; else lLive = ok;
            }
            settings.HideMarkers = false;
            session.Update(settings);
            Pump(editor);
            Check(ref all, report, "l CommonMark blocks and links (basic and live)", lBasic && lLive,
                "basic=" + lBasic + ", live=" + lLive);
            Check(ref all, report, "l lazy quote line starts at the quote line's first glyph x (basic and live)", lazyAligned, lazyDetail);

            // m. An ATX heading may be indented at most three columns (the basic view's
            // MarkdownPlainText.AtxHeading): four spaces make ordinary paragraph text, and inside
            // a quote the spaces after the ">" are what count. A list item's heading is still
            // judged after its own marker.
            string mText = "   # three\n    # four\n>   # quoted three\n>     # quoted four\n- ### item heading\n";
            editor.Text = mText;
            editor.TextArea.Caret.Line = 5;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            string[] mPlain = { "   # three", "    # four" };
            int[] mExpected = { 1, 0 };
            bool mPlainOk = true;
            string mPlainDetail = "";
            for (int mi = 0; mi < mPlain.Length; mi++) {
                MarkdownLivePreview.LineInfo mLineInfo = session.Info(editor.Document.GetLineByNumber(mi + 1));
                int mBasicLevel; string mBasicBody;
                int mOracle = MarkdownPlainText.AtxHeading(mPlain[mi], out mBasicLevel, out mBasicBody) ? mBasicLevel : 0;
                bool mOk = mLineInfo.Heading == mExpected[mi] && mLineInfo.Heading == mOracle;
                if (!mOk) mPlainOk = false;
                mPlainDetail += " " + mi + ":" + mLineInfo.Heading + "/" + mOracle;
            }
            MarkdownLivePreview.LineInfo mQuoted = session.Info(editor.Document.GetLineByNumber(3));
            MarkdownLivePreview.LineInfo mQuotedFour = session.Info(editor.Document.GetLineByNumber(4));
            MarkdownLivePreview.LineInfo mItem = session.Info(editor.Document.GetLineByNumber(5));
            bool mRest = mQuoted.Heading == 1 && mQuotedFour.Heading == 0 && mItem.Heading == 3;
            string mGlyphs = GlyphText(editor.TextArea.TextView.GetVisualLine(1)) + "|" +
                GlyphText(editor.TextArea.TextView.GetVisualLine(2)) + "|" +
                GlyphText(editor.TextArea.TextView.GetVisualLine(3)) + "|" +
                GlyphText(editor.TextArea.TextView.GetVisualLine(4));
            bool mDraw = GlyphText(editor.TextArea.TextView.GetVisualLine(1)).Contains("three") &&
                GlyphText(editor.TextArea.TextView.GetVisualLine(2)).Contains("# four") &&
                GlyphText(editor.TextArea.TextView.GetVisualLine(3)).Contains("quoted three") &&
                GlyphText(editor.TextArea.TextView.GetVisualLine(4)).Contains("# quoted four");
            Check(ref all, report, "m ATX heading indentation matches the basic rule", mPlainOk && mRest && mDraw,
                "plain=" + mPlainDetail + " rest=" + mRest + " glyphs=" + mGlyphs);

            // n. A title is not part of a target: the quoted ("url \"t\"") and the parenthesized
            // ("url (t)") forms both leave the destination alone (the basic view's TargetParts),
            // for links and images alike. An angle autolink hides its brackets and opens the URL.
            editor.Text = "[설계서](https://example.invalid/spec (3장))\n[따옴표](https://example.invalid/x \"t\")\n" +
                "![샷](shot.png (실행 화면))\n<https://example.invalid/a_(b)>\n";
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            DocumentLine nParen = editor.Document.GetLineByNumber(1);
            DocumentLine nQuote = editor.Document.GetLineByNumber(2);
            DocumentLine nImageLine = editor.Document.GetLineByNumber(3);
            DocumentLine nAngle = editor.Document.GetLineByNumber(4);
            MarkdownLivePreview.LineInfo nImageInfo = session.Info(nImageLine);
            MarkdownLivePreview.LineInfo nAngleInfo = session.Info(nAngle);
            string nImageSource = null;
            foreach (MarkdownLivePreview.Replacement nReplacement in nImageInfo.Replacements)
                if (nReplacement.Kind == MarkdownLivePreview.ReplacementKind.Image) nImageSource = nReplacement.Source;
            string nAngleGlyphs = GlyphText(editor.TextArea.TextView.GetVisualLine(4));
            bool nOk = session.LinkAt(nParen.Offset + 1) == "https://example.invalid/spec" &&
                session.LinkAt(nQuote.Offset + 1) == "https://example.invalid/x" &&
                nImageSource == "shot.png" &&
                session.LinkAt(nAngle.Offset + 1) == "https://example.invalid/a_(b)" &&
                HasHidden(nAngleInfo, 0, 1) && HasHidden(nAngleInfo, nAngle.Length - 1, 1) &&
                nAngleGlyphs == "https://example.invalid/a_(b)";
            Check(ref all, report, "n link and image titles plus angle autolink", nOk,
                "urls=" + session.LinkAt(nParen.Offset + 1) + " / " + session.LinkAt(nQuote.Offset + 1) +
                " image=" + (nImageSource == null ? "null" : nImageSource) +
                " angle=" + session.LinkAt(nAngle.Offset + 1) + " glyphs=" + nAngleGlyphs);
            ReferenceImageCases(ref all, report, editor, session);

            // o. Small inline rules: a code span's one-space padding is stripped (UnpadCode), a
            // backslash at the line's end is a hard break and draws nothing, and an HTML comment
            // that closes on the same line is markup (GitHub hides it).
            editor.Text = "` code ` and `code`\n첫 줄\\\n둘째 줄\nx <!-- note --> y\n끝\n";
            editor.TextArea.Caret.Line = 5;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            MarkdownLivePreview.LineInfo oCode = session.Info(editor.Document.GetLineByNumber(1));
            string oGlyph1 = GlyphText(editor.TextArea.TextView.GetVisualLine(1));
            string oGlyph2 = GlyphText(editor.TextArea.TextView.GetVisualLine(2));
            string oGlyph4 = GlyphText(editor.TextArea.TextView.GetVisualLine(4));
            bool oOk = HasHidden(oCode, 1, 1) && HasHidden(oCode, 6, 1) && oGlyph1 == "code and code" &&
                oGlyph2 == "첫 줄" && oGlyph4.Replace(" ", "") == "xy" &&
                oGlyph4.IndexOf("note", StringComparison.Ordinal) < 0;
            Check(ref all, report, "o code span padding, trailing backslash, HTML comment", oOk,
                "code='" + oGlyph1 + "' backslash='" + oGlyph2 + "' comment='" + oGlyph4 + "'");

            // p. The delimiter row is structure for input too: a commit aimed at it lands in the
            // next row's first cell, and typing over a selection that starts on it changes
            // nothing (the same rule Delete, Cut and Paste read).
            editor.Text = "| a | b |\n| --- | --- |\n| c | d |\n";
            editor.TextArea.Caret.Line = 3;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            DocumentLine pDelimiter = editor.Document.GetLineByNumber(2);
            DocumentLine pRow = editor.Document.GetLineByNumber(3);
            int pClamped = editor.CellClamp == null ? -1 : editor.CellClamp(pDelimiter.Offset + 3);
            editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(editor.TextArea, pDelimiter.Offset, pRow.Offset + 3);
            editor.TextArea.Caret.Offset = pRow.Offset + 3;
            Pump(editor);
            bool pTouches = session.SelectionTouchesDelimiter();
            string pError = null;
            try { editor.TextArea.PerformTextInput("x"); } catch (Exception ex) { pError = ex.GetType().Name; }
            Pump(editor);
            bool pKept = pError == null && editor.Document.Text == "| a | b |\n| --- | --- |\n| c | d |\n";
            editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(editor.TextArea, pDelimiter.Offset + 3, pDelimiter.Offset + 3);
            editor.TextArea.Caret.Offset = pDelimiter.Offset + 3;
            Pump(editor);
            try { editor.TextArea.PerformTextInput("y"); } catch (Exception ex) { pError = ex.GetType().Name; }
            Pump(editor);
            bool pCaretKept = pError == null && editor.Document.Text == "| a | b |\n| --- | --- |\n| c | d |\n";
            Check(ref all, report, "p delimiter row keeps commits and caret input out",
                pClamped == pRow.Offset + 2 && pTouches && pKept && pCaretKept,
                "clamp=" + pClamped + "/" + (pRow.Offset + 2) + " touches=" + pTouches +
                " kept=" + pKept + "/" + pCaretKept + " error=" + pError);

            // q. CommonMark list numbering and nesting on the rendered line, the same rule the
            // print and TXT renderers read (bughunt3 rendering items 10 and 11): a blank line
            // between items keeps one list, so three "1." items separated by blank lines draw
            // 1, 2, 3; and a child marker must reach the parent item's content column (3 for
            // "1. "), so a two-space bullet is a sibling top-level list drawn at the same text x
            // and only a three-space one nests.
            editor.Text = "1. 하나\n\n1. 둘\n\n1. 셋\n\n끝\n";
            editor.TextArea.Caret.Line = 7;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            string qLabels = ListLabel(session, editor.Document.GetLineByNumber(1)) + "|" +
                ListLabel(session, editor.Document.GetLineByNumber(3)) + "|" +
                ListLabel(session, editor.Document.GetLineByNumber(5));
            bool qBlank = qLabels == "1.|2.|3.";
            editor.Text = "1. 첫 항목\n  - 얕은 항목\n- 기준\n끝\n";
            editor.TextArea.Caret.Line = 4;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            MarkdownLivePreview.LineInfo qOrdered = session.Info(editor.Document.GetLineByNumber(1));
            MarkdownLivePreview.LineInfo qShallow = session.Info(editor.Document.GetLineByNumber(2));
            VisualLine qShallowLine = editor.TextArea.TextView.GetVisualLine(2);
            VisualLine qSiblingLine = editor.TextArea.TextView.GetVisualLine(3);
            double qShallowX = qShallowLine == null ? -1 : CellX(qShallowLine, 4);
            double qSiblingX = qSiblingLine == null ? -2 : CellX(qSiblingLine, 2);
            bool qSibling = qOrdered.List != null && qOrdered.List.Ordered && qOrdered.List.Depth == 0 &&
                qShallow.List != null && !qShallow.List.Ordered && qShallow.List.Depth == 0 && qShallow.List.Indent == 2 &&
                Math.Abs(qShallowX - qSiblingX) < .6;
            editor.Text = "1. 첫 항목\n   - 깊은 항목\n끝\n";
            editor.TextArea.Caret.Line = 3;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            MarkdownLivePreview.LineInfo qDeep = session.Info(editor.Document.GetLineByNumber(2));
            bool qNest = qDeep.List != null && !qDeep.List.Ordered && qDeep.List.Depth == 1;
            Check(ref all, report, "q list numbering across blank lines and content-column nesting", qBlank && qSibling && qNest,
                "labels=" + qLabels + " sibling=" + qSibling + " x=" + N(qShallowX) + "/" + N(qSiblingX) + " nest=" + qNest);

            // q2. A body line indented to the item's content column is that item's continuation, so it
            // does not end the list: the next, deeper marker nests under it (depth 1, 2) and the
            // ordered and task items after the bullets are back at depth 0. A lazy (unindented) line
            // still ends the list.
            editor.Text = "본문 첫 줄입니다.\n\n- 목록 첫째 항목\n- ## 목록 안 2단계 제목\n  목록 안 본문 한 줄.\n" +
                "  - ### 한 단계 들어간 목록 안 3단계 제목\n    더 들어간 목록 본문.\n" +
                "    - #### 두 단계 들어간 4단계 제목\n      가장 깊은 목록 본문.\n" +
                "1. ### 번호 목록 안 3단계 제목\n   번호 목록 본문.\n- [ ] ## 할 일 안 2단계 제목\n";
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            MarkdownLivePreview.LineInfo q2Top = session.Info(editor.Document.GetLineByNumber(4));
            MarkdownLivePreview.LineInfo q2Child = session.Info(editor.Document.GetLineByNumber(6));
            MarkdownLivePreview.LineInfo q2Grand = session.Info(editor.Document.GetLineByNumber(8));
            MarkdownLivePreview.LineInfo q2Ordered = session.Info(editor.Document.GetLineByNumber(10));
            MarkdownLivePreview.LineInfo q2Task = session.Info(editor.Document.GetLineByNumber(12));
            bool q2Depth = q2Top.List != null && q2Top.List.Depth == 0 && q2Child.List != null && q2Child.List.Depth == 1 &&
                q2Grand.List != null && q2Grand.List.Depth == 2 && q2Ordered.List != null && q2Ordered.List.Ordered && q2Ordered.List.Depth == 0 &&
                q2Task.List != null && q2Task.List.Task && q2Task.List.Depth == 0;
            editor.Text = "- 하나\n  본문\n- 둘\n게으른 줄\n  - 셋\n";
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            MarkdownLivePreview.LineInfo q2Lazy = session.Info(editor.Document.GetLineByNumber(5));
            bool q2LazyEnds = q2Lazy.List != null && q2Lazy.List.Depth == 0;
            Check(ref all, report, "q2 indented body line keeps the list open for the next nested item", q2Depth && q2LazyEnds,
                "depths=" + (q2Top.List == null ? -1 : q2Top.List.Depth) + "/" + (q2Child.List == null ? -1 : q2Child.List.Depth) + "/" + (q2Grand.List == null ? -1 : q2Grand.List.Depth) +
                " ordered=" + (q2Ordered.List == null ? -1 : q2Ordered.List.Depth) + " task=" + (q2Task.List == null ? -1 : q2Task.List.Depth) + " lazyEnds=" + q2LazyEnds);

            // r. The live "#anchor" click rule (MainWindow.OpenLiveAnchor): the fragment lands on the
            // heading line it names - ATX, setext, list and quote headings alike - and a fragment
            // that names nothing resolves to -1, which is the click's "move nothing". The scan picks
            // candidates by their raw text, so the view's parse still decides: a heading inside a
            // fence is not a target, and of two headings with the same text the first one wins.
            editor.Text = "# 첫째 제목\n\n본문\n\n## 둘째 제목\n\n셋째 제목\n===\n\n- ### 항목 제목\n\n" +
                "> # 인용 제목\n\n```\n# 코드 제목\n```\n\n끝\n\n## 첫째 제목\n";
            editor.TextArea.Caret.Line = 18;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);
            DocumentLine anchorFirst = editor.Document.GetLineByNumber(1);
            DocumentLine anchorSecond = editor.Document.GetLineByNumber(5);
            DocumentLine anchorSetext = editor.Document.GetLineByNumber(7);
            DocumentLine anchorList = editor.Document.GetLineByNumber(10);
            DocumentLine anchorQuote = editor.Document.GetLineByNumber(12);
            int anchorCaretBefore = editor.TextArea.Caret.Offset;
            int anchorFenced = MainWindow.FindLiveAnchorOffset(editor.Document, session, AnchorRule.Target("#코드-제목"));
            if (anchorFenced >= 0) MainWindow.JumpLiveAnchor(editor, anchorFenced);
            Pump(editor);
            int anchorMissing = MainWindow.FindLiveAnchorOffset(editor.Document, session, AnchorRule.Target("#없는-제목"));
            if (anchorMissing >= 0) MainWindow.JumpLiveAnchor(editor, anchorMissing);
            Pump(editor);
            bool anchorStill = editor.TextArea.Caret.Offset == anchorCaretBefore;
            Check(ref all, report, "r missing anchor moves nothing", anchorFenced == -1 && anchorMissing == -1 && anchorStill,
                "fenced=" + anchorFenced + ", missing=" + anchorMissing + ", caret " + anchorCaretBefore + "/" + editor.TextArea.Caret.Offset);
            int anchorDuplicate = MainWindow.FindLiveAnchorOffset(editor.Document, session, AnchorRule.Target("#첫째-제목"));
            int anchorSetextFound = MainWindow.FindLiveAnchorOffset(editor.Document, session, AnchorRule.Target("#셋째-제목"));
            int anchorListFound = MainWindow.FindLiveAnchorOffset(editor.Document, session, AnchorRule.Target("#항목-제목"));
            int anchorQuoteFound = MainWindow.FindLiveAnchorOffset(editor.Document, session, AnchorRule.Target("#인용-제목"));
            int anchorJump = MainWindow.FindLiveAnchorOffset(editor.Document, session, AnchorRule.Target("#둘째-제목"));
            if (anchorJump >= 0) MainWindow.JumpLiveAnchor(editor, anchorJump);
            Pump(editor);
            bool anchorLanded = anchorJump == anchorSecond.Offset && editor.TextArea.Caret.Line == 5 &&
                editor.TextArea.Caret.Offset == anchorSecond.Offset;
            Check(ref all, report, "r anchor jump lands on the heading",
                anchorDuplicate == anchorFirst.Offset && anchorJump == anchorSecond.Offset && anchorLanded &&
                anchorSetextFound == anchorSetext.Offset && anchorListFound == anchorList.Offset && anchorQuoteFound == anchorQuote.Offset,
                "first=" + anchorDuplicate + "/" + anchorFirst.Offset + " second=" + anchorJump + "/" + anchorSecond.Offset +
                " setext=" + anchorSetextFound + "/" + anchorSetext.Offset + " list=" + anchorListFound + "/" + anchorList.Offset +
                " quote=" + anchorQuoteFound + "/" + anchorQuote.Offset + " caret line=" + editor.TextArea.Caret.Line);

            // 11-05: Enter after an opening fence writes the block (NoRevealProbe.FenceEnterCases).
            bool fenceHide = settings.HideMarkers;
            settings.HideMarkers = false; session.Update(settings); Pump(editor);
            NoRevealProbe.FenceEnterCases(ref all, report, editor, session, "live");
            settings.HideMarkers = true; session.Update(settings); Pump(editor);
            NoRevealProbe.FenceEnterCases(ref all, report, editor, session, "basic");
            settings.HideMarkers = fenceHide; session.Update(settings); Pump(editor);

            DetailsCases(ref all, report, editor, session, settings);
            DetailsRightArrowCases(ref all, report, editor, session, settings);
            FrontMatterDetailsCase(ref all, report, editor, session);
            HiddenFenceWholeLineCutCase(ref all, report, editor, session, settings);
            ReferenceAfterFoldCases(ref all, report, editor, session, settings);
            ReferenceUncollapsedUnderFenceCase(ref all, report, editor, session, settings);
            FoldHostTailClickAndDragCase(ref all, report);
            HeadingFoldBoundaryEditCase(ref all, report, editor, session, settings);
            RenderedBlockReplacesInnerFold(ref all, report, editor, session);
            LooseListTableOwnerCase(ref all, report, editor, session);
            SingleRowTableRectangleCase(ref all, report, editor, session, settings);
            SingleRowInlineRectangleCase(ref all, report, editor, session, settings);
            UnicodeInlineWhitespaceCases(ref all, report, editor, session, settings);
            UnderlineEdgeCases(ref all, report, editor, session, settings);
            FootnoteRevealCases(ref all, report, editor, session, settings);
            NoRevealProbe.DetailsHostCases(ref all, report);
            editor.Text = "[valid]: /target\n[invalid]: <unterminated\n> [TOC]";
            Pump(editor);
            Check(ref all, report, "definitions require a valid shared destination",
                session.Info(editor.Document.GetLineByNumber(1)).RefDefinition && !session.Info(editor.Document.GetLineByNumber(2)).RefDefinition,
                "only the valid reference becomes a definition");
            foreach (bool basic in new[] { true, false }) {
                settings.HideMarkers = basic; session.Update(settings);
                editor.Text = "- Plan\n  [TOC]\n\n> quoted\nlazy line\n---\n\n- >  # Heading\nend";
                editor.Select(editor.Document.TextLength, 0); Pump(editor);
                var itemToc = session.Info(editor.Document.GetLineByNumber(2));
                var lazyHeading = session.Info(editor.Document.GetLineByNumber(5));
                var lazyRule = session.Info(editor.Document.GetLineByNumber(6));
                var nestedHeading = session.Info(editor.Document.GetLineByNumber(8));
                Check(ref all, report, "r8 parser owners basic=" + basic,
                    !itemToc.Toc && lazyHeading.LazyQuote && !lazyHeading.Setext && lazyHeading.Heading == 0 &&
                    lazyRule.Rule && lazyRule.SetextUnderline == 0 && nestedHeading.Heading == 1, null);
                foreach (string prior in new[] { "[TOC]", "<div>hello</div>", "<hr>", "$$x+1$$" }) {
                    editor.Text = prior + "\n---\nend"; editor.Select(editor.Document.TextLength, 0); Pump(editor);
                    var ruleAfterBlock = session.Info(editor.Document.GetLineByNumber(2));
                    Check(ref all, report, "r8-05 rule after " + prior + " basic=" + basic,
                        ruleAfterBlock.Rule && ruleAfterBlock.SetextUnderline == 0, null);
                }
            }
            MethodInfo footnoteTip = typeof(MarkdownLivePreview.Session).GetMethod("LinkTipDefinition", BindingFlags.Instance | BindingFlags.NonPublic);
            if (footnoteTip == null) throw new MissingMemberException("probe: Session has no LinkTipDefinition");
            editor.Text = "text [^n]\n\n[^n]: note";
            bool smallFound = footnoteTip.Invoke(session, new object[] { "n", true }) != null;
            editor.Text = "text [^n]\n\n[^n]: note\n" + new string('x', 1048576);
            bool largeSkipped = footnoteTip.Invoke(session, new object[] { "n", true }) == null;
            editor.Text = "text [^n]\n\n[^n]: changed";
            object restored = footnoteTip.Invoke(session, new object[] { "n", true });
            Check(ref all, report, "r8-09 footnote scan limit and version invalidation",
                smallFound && largeSkipped && restored != null && restored.ToString().Contains("changed"), null);
            var previousContext = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(editor.Dispatcher));
            try { FootnoteIndexCases(ref all, report, editor, session); }
            finally { System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext); }
        } catch (Exception ex) {
            exit = 2;
            all = false;
            report.Append("FAIL exception ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            report.Append(ex.StackTrace).Append('\n');
        } finally {
            if (session != null) session.Dispose();
            if (window != null) window.Close();
            if (exit == 0 && !all) exit = 1;
            report.Append("\nResult: ").Append(exit == 0 ? "PASS" : "FAIL").Append('\n');
            try {
                File.WriteAllText(Path.Combine(dir, "livepreview-probe.txt"), report.ToString(), new UTF8Encoding(false));
                string pass = Path.Combine(dir, "livepreview-probe-PASS.txt");
                if (exit == 0) File.WriteAllText(pass, "PASS\n", new UTF8Encoding(false));
                else if (File.Exists(pass)) File.Delete(pass);
            } catch (Exception) {
                exit = 2;
            }
            if (ownApp && app != null) {
                try { app.Shutdown(); }
                catch (InvalidOperationException) { }
            }
        }
        Trace(report.ToString());
        return exit;
    }

    static void FootnoteIndexCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session) {
        Type type = typeof(MarkdownLivePreview.Session);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        MethodInfo select = type.GetMethod("SelectFootnoteReference", flags);
        MethodInfo tip = type.GetMethod("LinkTipTarget", flags);
        FieldInfo index = type.GetField("footnotes", flags);
        FieldInfo version = type.GetField("footnotesVersion", flags);
        FieldInfo scanning = type.GetField("footnotesScanning", flags);
        if (select == null || tip == null || index == null || version == null || scanning == null)
            throw new MissingMemberException("probe: footnote index members missing");
        bool idle = WaitForFootnote(delegate { return !(bool)scanning.GetValue(session); });
        editor.Text = "text [^n]\n\n[^n]: note";
        editor.Select(0, 0);
        select.Invoke(session, new object[] { "n" });
        bool small = index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version) &&
            editor.SelectionStart == 5 && editor.SelectionLength == 4;

        string large = "text [^n]\n\n[^n]: note\n" + new string('x', 1048576);
        editor.Text = large;
        editor.Select(0, 0);
        select.Invoke(session, new object[] { "n" });
        bool deferred = index.GetValue(session) == null && editor.SelectionLength == 0;
        bool completed = WaitForFootnote(delegate {
            return index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version);
        });
        bool jumped = editor.SelectionStart == 5 && editor.SelectionLength == 4;
        Check(ref all, report, "s9-10 return link uses versioned footnote index",
            idle && small && deferred && completed && jumped,
            "idle=" + idle + " small=" + small + " deferred=" + deferred + " completed=" + completed + " jumped=" + jumped);

        editor.Text = "reset";
        editor.Text = large;
        editor.Select(0, 0);
        select.Invoke(session, new object[] { "n" });
        bool navigationDeferred = (bool)scanning.GetValue(session);
        editor.Select(12, 3);
        int movedCaret = editor.TextArea.Caret.Offset;
        bool navigationCompleted = WaitForFootnote(delegate {
            return index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version);
        });
        Check(ref all, report, "s10-08 newer navigation survives deferred return link",
            navigationDeferred && navigationCompleted && editor.SelectionStart == 12 && editor.SelectionLength == 3 &&
            editor.TextArea.Caret.Offset == movedCaret, null);

        editor.Text = "reset";
        editor.Text = large;
        editor.Select(0, 0);
        select.Invoke(session, new object[] { "n" });
        editor.Select(12, 0);
        editor.Select(0, 0);
        bool returnedCompleted = WaitForFootnote(delegate {
            return index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version);
        });
        Check(ref all, report, "s10-08 navigation away and back cancels deferred return link",
            returnedCompleted && editor.SelectionStart == 0 && editor.SelectionLength == 0 && editor.TextArea.Caret.Offset == 0, null);

        editor.Text = "reset";
        editor.Text = large;
        editor.Select(0, 0);
        select.Invoke(session, new object[] { "n" });
        editor.Text = "new text [^n]\n\n[^n]: newer";
        editor.Select(0, 0);
        bool stopped = WaitForFootnote(delegate { return !(bool)scanning.GetValue(session); });
        bool staleDropped = editor.SelectionStart == 0 && editor.SelectionLength == 0;
        Check(ref all, report, "s9-10 pending return link drops after edit", stopped && staleDropped, null);

        editor.Text = large;
        select.Invoke(session, new object[] { "n" });
        editor.Document.Insert(0, "z");
        editor.Select(0, 0);
        select.Invoke(session, new object[] { "n" });
        bool retried = WaitForFootnote(delegate {
            return index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version);
        });
        Check(ref all, report, "s9-10 newer return link retries older scan", retried &&
            editor.SelectionStart == 6 && editor.SelectionLength == 4, null);

        Func<string, MarkdownLivePreview.LinkPart> linkOf = delegate(string url) {
            return new MarkdownLivePreview.LinkPart { Url = url, IsFootnote = url.StartsWith("#^", StringComparison.Ordinal) };
        };
        editor.Text = large;
        tip.Invoke(session, new object[] { linkOf("#ref:n") });
        bool hoverQueued = (bool)scanning.GetValue(session) || index.GetValue(session) != null;
        bool hoverCompleted = WaitForFootnote(delegate {
            return index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version);
        });
        Check(ref all, report, "s9-10 return link hover queues footnote index", hoverQueued && hoverCompleted, null);

        editor.Text = "text [^n]\n\n[^n]:\n    The note text.\nnot part of note";
        string nextLineTip = (string)tip.Invoke(session, new object[] { linkOf("#^n") });
        Check(ref all, report, "s10-11 footnote hover starts on next line",
            nextLineTip != null && nextLineTip.Contains("The note text.") && !nextLineTip.Contains("not part of note"), null);

        editor.Text = "text [^n]\r\n\r\n[^n]: First line.\r\n    Second line.\r\nnot part of note";
        string multiLineTip = (string)tip.Invoke(session, new object[] { linkOf("#^n") });
        Check(ref all, report, "s10-11 footnote hover includes continuation",
            multiLineTip != null && multiLineTip.Contains("First line.") && multiLineTip.Contains("Second line.") &&
            !multiLineTip.Contains("not part of note"), null);

        editor.Text = "text [^n]\n\n[^n]:\n\tThe note text.\n    Another line.\n" + new string('x', 1048576);
        tip.Invoke(session, new object[] { linkOf("#^n") });
        bool bodyCompleted = WaitForFootnote(delegate {
            return index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version);
        });
        string largeTip = (string)tip.Invoke(session, new object[] { linkOf("#^n") });
        Check(ref all, report, "s10-11 background index keeps complete footnote body",
            bodyCompleted && largeTip != null && largeTip.Contains("The note text.") && largeTip.Contains("Another line."), null);

        WaitForFootnote(delegate { return !(bool)scanning.GetValue(session); });
        string forward = "text [^n] and [Docs]\n\n[^n]: note\n[docs]: https://example.com\n" + new string('x', 1048576);
        editor.Text = forward; editor.Select(0, 0);
        int resolved = -1;
        Action<string> forwardClick = delegate(string url) {
            if (url.StartsWith("#^", StringComparison.Ordinal))
                session.ResolveDefinition(url.Substring(2), true, delegate(int offset) { resolved = offset; MainWindow.JumpLiveAnchor(editor, offset); });
        };
        session.LinkActivated += forwardClick;
        try {
            bool clicked = session.ActivateLinkAt(6, true);
            bool forwardDeferred = resolved < 0 && (bool)scanning.GetValue(session);
            bool forwardCompleted = WaitForFootnote(delegate { return resolved >= 0; });
            Check(ref all, report, "R10-03 large forward footnote click waits for index and jumps",
                clicked && forwardDeferred && forwardCompleted && resolved == forward.IndexOf("[^n]:", StringComparison.Ordinal) &&
                editor.CaretOffset == resolved, "deferred=" + forwardDeferred + " completed=" + forwardCompleted);
        } finally { session.LinkActivated -= forwardClick; }
        bool shortcutReady = WaitForFootnote(delegate {
            return session.LinkAt(forward.IndexOf("[Docs]", StringComparison.Ordinal) + 1) == "ref:Docs";
        });
        Check(ref all, report, "R10-08 large shortcut reference appears after the shared index", shortcutReady, null);
        int referenceOffset = -1;
        session.ResolveDefinition("docs", false, delegate(int offset) { referenceOffset = offset; });
        Check(ref all, report, "R10-03 reference definition uses the shared index",
            referenceOffset == forward.IndexOf("[docs]:", StringComparison.Ordinal), null);
        editor.Text = "reset"; editor.Text = forward; editor.Select(0, 0);
        int cancelled = -1;
        session.ResolveDefinition("n", true, delegate(int offset) { cancelled = offset; });
        editor.Select(2, 1); editor.Select(0, 0);
        bool cancelCompleted = WaitForFootnote(delegate {
            return index.GetValue(session) != null && Object.ReferenceEquals(version.GetValue(session), editor.Document.Version);
        });
        Check(ref all, report, "R10-03 forward navigation cancels after moving away and back",
            cancelCompleted && cancelled < 0 && editor.CaretOffset == 0 && editor.SelectionLength == 0, null);
        editor.Text = "reset"; editor.Text = forward; editor.Select(0, 0);
        cancelled = -1;
        session.ResolveDefinition("n", true, delegate(int offset) { cancelled = offset; });
        editor.Document.Insert(0, "z");
        bool oldScanStopped = WaitForFootnote(delegate { return !(bool)scanning.GetValue(session); });
        Check(ref all, report, "R10-03 forward navigation cancels after document edit",
            oldScanStopped && cancelled < 0, null);

        editor.Text = "text [^n]\n\n[^n]: short note\nend";
        session.Options.HideMarkers = false; session.Options.ReadOnly = false; session.Update(session.Options);
        editor.Select(0, 0); editor.ScrollToHome(); Pump(editor);
        var noteLine = editor.Document.GetLineByNumber(3);
        var view = editor.TextArea.TextView;
        VisualLine noteVisual = view.GetVisualLine(3);
        Point arrowPoint = new Point(-100, -100);
        if (noteVisual != null) foreach (VisualLineElement element in noteVisual.Elements) {
            if (!(element is MarkdownLivePreview.BackrefElement)) continue;
            TextLine row = noteVisual.GetTextLine(element.VisualColumn);
            double left = noteVisual.GetTextLineVisualXPosition(row, element.VisualColumn);
            double right = noteVisual.GetTextLineVisualXPosition(row, element.VisualColumn + element.VisualLength);
            double y = noteVisual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle);
            arrowPoint = new Point((left + right) / 2, y) - view.ScrollOffset;
        }
        Action<string> handler = delegate { };
        session.LinkActivated += handler;
        try {
            int arrowHit = session.LinkHitOffset(arrowPoint);
            bool labelLink = session.LinkAt(noteLine.Offset + 2) != null;
            int farHit = session.LinkHitOffset(new Point(arrowPoint.X + 400, arrowPoint.Y));
            int before = editor.CaretOffset;
            bool farActivated = farHit >= 0 && session.ActivateLinkAt(farHit, true);
            bool arrowActivated = arrowHit >= 0 && session.ActivateLinkAt(arrowHit, true);
            bool arrowJumped = arrowActivated && editor.SelectionStart == 5 && editor.SelectionLength == 4;
            editor.Select(noteLine.Offset, 0); Pump(editor);
            int rawHit = session.LinkHitOffset(arrowPoint);
            bool rawActivated = rawHit >= 0 && session.ActivateLinkAt(rawHit, true);
            Check(ref all, report, "R10-09 return arrow hit excludes blank space and raw caret line",
                arrowHit == noteLine.EndOffset && labelLink && farHit < 0 && !farActivated && before == 0 && arrowJumped &&
                session.Raw(noteLine) && !rawActivated && editor.CaretOffset == noteLine.Offset,
                "arrow=" + arrowHit + " far=" + farHit + " raw=" + rawHit + " arrowJumped=" + arrowJumped);
        } finally { session.LinkActivated -= handler; }
    }

    static bool WaitForFootnote(Func<bool> ready) {
        if (ready()) return true;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        timer.Tick += delegate { if (ready() || clock.ElapsedMilliseconds >= 10000) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        return ready();
    }

    static void Trace(string text) {
        try { System.Diagnostics.Trace.WriteLine(text); }
        catch (Exception) { }
        try { Console.WriteLine(text); }
        catch (Exception) { }
    }

    static void Pump(SourceEditor editor) {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
        editor.UpdateLayout();
        editor.TextArea.TextView.EnsureVisualLines();
    }

    internal static bool ClickDetails(SourceEditor editor, MarkdownLivePreview.Session session, int lineNumber, bool triangle) {
        return ClickDetails(editor, session, lineNumber, triangle, false, false, 5);
    }
    internal static bool ClickDetails(SourceEditor editor, MarkdownLivePreview.Session session, int lineNumber, bool triangle, bool ctrl, bool shift, double titleOffset) {
        TextView view = editor.TextArea.TextView;
        VisualLine visual = view.GetVisualLine(lineNumber);
        if (visual == null || visual.FirstDocumentLine.LineNumber != lineNumber) return false;
        foreach (VisualLineElement candidate in visual.Elements) {
            var toggle = candidate as DetailsToggleElement;
            if (toggle == null) continue;
            var row = visual.GetTextLine(toggle.VisualColumn);
            double a = visual.GetTextLineVisualXPosition(row, toggle.VisualColumn);
            double b = visual.GetTextLineVisualXPosition(row, toggle.VisualColumn + toggle.VisualLength);
            double x = triangle ? (a + b) / 2 : Math.Max(a, b) + titleOffset;
            double y = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle);
            return session.ToggleDetailsAt(new Point(x - view.HorizontalOffset, y - view.VerticalOffset), ctrl, shift);
        }
        return false;
    }

    static void DetailsCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session,
        MarkdownLivePreview.Settings settings) {
        const string text = "above\n<details data-open='no' title='open'>\n<summary>Outer title</summary>\nouter body\n" +
            "<details>\n<summary>Inner title</summary>\ninner body\n</details>\n</details>\n" +
            "<details OPEN=\"false\">\n<summary>Initially open</summary>\nopen body\n</details>\nafter\n";
        TextView view = editor.TextArea.TextView;
        long guards = MarkdownLivePreview.DiagFoldGuards, recoveries = MarkdownLivePreview.DiagFoldRecoveries;
        foreach (bool basic in new[] { true, false }) {
            settings.ReadOnly = false; settings.HideMarkers = basic;
            session.Update(settings);
            editor.Text = "reset";
            editor.Text = text;
            editor.Select(0, 0);
            editor.ScrollToVerticalOffset(0);
            Pump(editor);
            var doc = editor.Document;
            var undo = doc.UndoStack;
            int undoLimit = undo.SizeLimit;
            undo.SizeLimit = 20; undo.ClearAll(); undo.MarkAsOriginalFile();
            var version = doc.Version;
            bool initial = session.IsDetailsCollapsedLine(doc.GetLineByNumber(4)) &&
                !OwnVisualLine(view, 4) && OwnVisualLine(view, 12);
            bool title = !ClickDetails(editor, session, 3, false);
            bool ctrlShiftNo = !ClickDetails(editor, session, 3, false, true, true, 5);
            bool ctrlEmptyNo = !ClickDetails(editor, session, 3, false, true, false, 400);
            bool ctrlOpen = ClickDetails(editor, session, 3, false, true, false, 5); Pump(editor);
            bool ctrlOpened = OwnVisualLine(view, 4);
            bool ctrlClose = ClickDetails(editor, session, 3, false, true, false, 5); Pump(editor);
            bool ctrlClosed = !OwnVisualLine(view, 4);
            Check(ref all, report, "fb1 edit-mode Ctrl+click title toggles only on title text (basic=" + basic + ")",
                title && ctrlShiftNo && ctrlEmptyNo && ctrlOpen && ctrlOpened && ctrlClose && ctrlClosed,
                "plain=" + title + " ctrlShift=" + ctrlShiftNo + " empty=" + ctrlEmptyNo + " open=" + ctrlOpen + "/" + ctrlOpened + " close=" + ctrlClose + "/" + ctrlClosed);
            bool click = ClickDetails(editor, session, 3, true); Pump(editor);
            bool childShut = OwnVisualLine(view, 4) && !OwnVisualLine(view, 7);
            bool child = ClickDetails(editor, session, 6, true); Pump(editor);
            bool close = ClickDetails(editor, session, 3, true); Pump(editor);
            bool bothShut = !OwnVisualLine(view, 6) && !OwnVisualLine(view, 7);
            bool reopen = ClickDetails(editor, session, 3, true); Pump(editor);
            bool childRemembered = OwnVisualLine(view, 7);
            bool closeChild = ClickDetails(editor, session, 6, true); Pump(editor);
            bool closeParent = ClickDetails(editor, session, 3, true); Pump(editor);
            DocumentLine inner = doc.GetLineByNumber(7);
            editor.Select(inner.Offset, 5); Pump(editor);
            bool nestedEntry = editor.SelectionStart == inner.Offset && OwnVisualLine(view, 4) && OwnVisualLine(view, 7);
            bool stable = Object.ReferenceEquals(version, doc.Version) && doc.Text == text && undo.IsOriginalFile && !undo.CanUndo && !undo.CanRedo;
            Check(ref all, report, "details defaults, clicking only triangle, nested state and no edit (basic=" + basic + ")",
                initial && title && click && childShut && child && close && bothShut && reopen && childRemembered &&
                closeChild && closeParent && nestedEntry && stable,
                "initial=" + initial + " title=" + title + " nested=" + childShut + "/" + bothShut + "/" + childRemembered +
                " nested entry=" + nestedEntry + " unchanged=" + stable);

            // The focused Live summary is raw, but still hosts the folded range and has a triangle.
            editor.Select(doc.GetLineByNumber(3).Offset + "<summary>".Length + 2, 0); Pump(editor);
            bool rawShape = session.Raw(doc.GetLineByNumber(3)) == !basic;
            bool rawToggle = ClickDetails(editor, session, 3, true); Pump(editor);
            var summary = doc.GetLineByNumber(3);
            VisualLine host = view.GetVisualLine(3);
            bool rawFold = host != null && host.FirstDocumentLine == summary && host.LastDocumentLine.LineNumber == 9;
            EditingCommands.MoveDownByLine.Execute(null, editor.TextArea); Pump(editor);
            bool arrow = editor.TextArea.Caret.Line == 4 && OwnVisualLine(view, 4);
            Check(ref all, report, "details raw host and down arrow (basic=" + basic + ")", rawShape && rawToggle && rawFold && arrow,
                "raw=" + rawShape + " click=" + rawToggle + " span=" + rawFold + " arrow line=" + editor.TextArea.Caret.Line);

            editor.Select(0, 0); Pump(editor);
            bool foldedForEdit = ClickDetails(editor, session, 3, true); Pump(editor);
            doc.Insert(doc.GetLineByNumber(1).EndOffset, "!"); Pump(editor);
            bool afterOutside = session.IsDetailsCollapsedLine(doc.GetLineByNumber(4));
            bool outsideUndo = undo.CanUndo;
            if (outsideUndo) undo.Undo();
            Pump(editor);
            doc.Insert(doc.GetLineByNumber(9).EndOffset, "not-a-closer"); Pump(editor);
            bool afterBoundary = OwnVisualLine(view, 4) && !session.IsDetailsCollapsedLine(doc.GetLineByNumber(4));
            bool boundaryUndo = undo.CanUndo;
            if (boundaryUndo) undo.Undo();
            Pump(editor);
            boundaryUndo &= session.IsDetailsCollapsedLine(doc.GetLineByNumber(4)) && doc.Text == text;
            undo.SizeLimit = undoLimit;
            Check(ref all, report, "details outside edit, closer edit and undo (basic=" + basic + ")",
                foldedForEdit && afterOutside && outsideUndo && afterBoundary && boundaryUndo,
                "outside=" + afterOutside + " edited closer=" + afterBoundary + " undo=" + boundaryUndo);
        }
        settings.ReadOnly = true;
        session.Update(settings);
        editor.Select(0, 0); Pump(editor);
        bool readTitle = ClickDetails(editor, session, 3, false); Pump(editor);
        Check(ref all, report, "details read-only title toggles", readTitle && OwnVisualLine(view, 4) && editor.Document.Text == text, null);
        editor.Text = "above\n<details>\n<summary>See [Docs](" + LinkUrl + ") and more</summary>\nbody\n</details>\nafter";
        editor.Select(0, 0); Pump(editor);
        var linkHost = view.GetVisualLine(3);
        int label = editor.Text.IndexOf("Docs", StringComparison.Ordinal) + 1;
        bool linkWins = false;
        if (linkHost != null) {
            int column = linkHost.GetVisualColumn(label - linkHost.FirstDocumentLine.Offset);
            var row = linkHost.GetTextLine(column);
            double a = linkHost.GetTextLineVisualXPosition(row, column);
            double b = linkHost.GetTextLineVisualXPosition(row, column + 1);
            double y = linkHost.GetTextLineVisualYPosition(row, VisualYPosition.LineMiddle);
            Point point = new Point((a + b) / 2, y) - view.ScrollOffset;
            var hit = view.GetPositionFloor(point + view.ScrollOffset);
            int offset = hit.HasValue ? editor.Document.GetOffset(hit.Value.Location) : -1;
            string activated = null;
            Action<string> capture = delegate(string url) { activated = url; };
            session.LinkActivated += capture;
            try {
                linkWins = session.LinkAt(offset) == LinkUrl && !session.ToggleDetailsAt(point) &&
                    session.IsDetailsCollapsedLine(editor.Document.GetLineByNumber(4)) &&
                    session.ActivateLinkAt(offset, false) && activated == LinkUrl &&
                    (session.LinkTipAt(offset) ?? "").StartsWith(LinkUrl, StringComparison.Ordinal);
            } finally { session.LinkActivated -= capture; }
        }
        bool triangleStillToggles = ClickDetails(editor, session, 3, true); Pump(editor);
        Check(ref all, report, "R2-11 read-only summary link wins; triangle still toggles",
            linkWins && triangleStillToggles && OwnVisualLine(view, 4), null);
        settings.ReadOnly = false;
        session.Update(settings);
        editor.Text = "above\n<details>\n<summary>Real</summary>\n```\n</details>\n```\nbody\n</details>\n" +
            "<details>\n<summary>Missing closer</summary>\nlast";
        editor.Select(0, 0); Pump(editor);
        bool fencedMarker = session.IsDetailsCollapsedLine(editor.Document.GetLineByNumber(7));
        bool unclosed = !ClickDetails(editor, session, 10, true) && OwnVisualLine(view, 11);
        Check(ref all, report, "details respects fenced markers and missing closers", fencedMarker && unclosed, null);
        Check(ref all, report, "details did not need emergency fold guards", guards == MarkdownLivePreview.DiagFoldGuards &&
            recoveries == MarkdownLivePreview.DiagFoldRecoveries, "guards=" + (MarkdownLivePreview.DiagFoldGuards - guards) +
            " recoveries=" + (MarkdownLivePreview.DiagFoldRecoveries - recoveries));
    }

    static void DetailsRightArrowCases(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool oldHide = settings.HideMarkers, oldReadOnly = settings.ReadOnly;
        const string fixture = "<details>\n<summary>Title</summary>\nbody\n</details>\nafter";
        try {
            foreach (bool basic in new[] { true, false }) foreach (bool extend in new[] { false, true }) {
                settings.ReadOnly = false; settings.HideMarkers = basic; session.Update(settings);
                editor.Text = "reset"; editor.Text = fixture;
                editor.Select(0, 0); editor.ScrollToHome(); Pump(editor);
                var doc = editor.Document;
                var summary = doc.GetLineByNumber(2);
                int edge = basic ? summary.Offset + doc.GetText(summary).IndexOf("</summary>", StringComparison.Ordinal) : summary.EndOffset;
                editor.Select(edge, 0); Pump(editor);
                int start = editor.CaretOffset;
                bool folded = session.IsDetailsCollapsedLine(doc.GetLineByNumber(3));
                (extend ? EditingCommands.SelectRightByCharacter : EditingCommands.MoveRightByCharacter).Execute(null, editor.TextArea);
                Pump(editor);
                int target = doc.GetLineByNumber(3).Offset;
                bool ok = folded && editor.CaretOffset == target && !session.IsDetailsCollapsedLine(doc.GetLineByNumber(3)) &&
                    (extend ? editor.SelectionStart == start && editor.SelectionLength == target - start : editor.SelectionLength == 0);
                Check(ref all, report, "r16-05 right enters folded body basic=" + basic + " extend=" + extend,
                    ok, "folded=" + folded + " start=" + start + " caret=" + editor.CaretOffset + " target=" + target);
            }
            // R42-05: 1 char before visible </summary> end moves to line end first, then second Right expands.
            settings.ReadOnly = false; settings.HideMarkers = false; session.Update(settings);
            editor.Text = "reset"; editor.Text = fixture;
            editor.Select(0, 0); editor.ScrollToHome(); Pump(editor);
            {
                var doc = editor.Document;
                var summary = doc.GetLineByNumber(2);
                editor.Select(summary.EndOffset - 1, 0); Pump(editor);
                EditingCommands.MoveRightByCharacter.Execute(null, editor.TextArea); Pump(editor);
                bool stayedFoldedAtEnd = editor.CaretOffset == summary.EndOffset && session.IsDetailsCollapsedLine(doc.GetLineByNumber(3));
                EditingCommands.MoveRightByCharacter.Execute(null, editor.TextArea); Pump(editor);
                bool expandedSecond = editor.CaretOffset == doc.GetLineByNumber(3).Offset && !session.IsDetailsCollapsedLine(doc.GetLineByNumber(3));
                Check(ref all, report, "R42-05 live right 1 char before summary end does not expand early",
                    stayedFoldedAtEnd && expandedSecond, "first=" + stayedFoldedAtEnd + " second=" + expandedSecond + " caret=" + editor.CaretOffset);
            }
            // R43-01: End, Shift+End, Ctrl+Right on collapsed summary stay at summary line end without unfolding.
            foreach (bool basic in new[] { true, false }) {
                settings.ReadOnly = false; settings.HideMarkers = basic; session.Update(settings);
                editor.Text = "reset"; editor.Text = fixture;
                editor.Select(0, 0); editor.ScrollToHome(); Pump(editor);
                var doc = editor.Document;
                var summary = doc.GetLineByNumber(2);
                int startPos = basic ? summary.Offset + "<summary>".Length : summary.Offset;
                editor.Select(startPos, 0); Pump(editor);
                EditingCommands.MoveToLineEnd.Execute(null, editor.TextArea); Pump(editor);
                bool endOk = editor.CaretOffset == summary.EndOffset && editor.SelectionLength == 0 && session.IsDetailsCollapsedLine(doc.GetLineByNumber(3));
                editor.Select(startPos, 0); Pump(editor);
                EditingCommands.SelectToLineEnd.Execute(null, editor.TextArea); Pump(editor);
                bool shiftEndOk = editor.SelectionStart == startPos && editor.SelectionStart + editor.SelectionLength == summary.EndOffset && session.IsDetailsCollapsedLine(doc.GetLineByNumber(3));
                editor.Select(startPos, 0); Pump(editor);
                int safety = 0;
                while (editor.CaretOffset < summary.EndOffset && safety++ < 8) {
                    EditingCommands.MoveRightByWord.Execute(null, editor.TextArea); Pump(editor);
                }
                bool wordEndOk = editor.CaretOffset == summary.EndOffset && session.IsDetailsCollapsedLine(doc.GetLineByNumber(3));
                EditingCommands.MoveRightByWord.Execute(null, editor.TextArea); Pump(editor);
                bool wordExpandOk = editor.CaretOffset == doc.GetLineByNumber(3).Offset && !session.IsDetailsCollapsedLine(doc.GetLineByNumber(3));
                Check(ref all, report, "R43-01 End/Shift+End/Ctrl+Right on folded summary basic=" + basic,
                    endOk && shiftEndOk && wordEndOk && wordExpandOk,
                    "end=" + endOk + " shiftEnd=" + shiftEndOk + " wordEnd=" + wordEndOk + " wordExpand=" + wordExpandOk + " caret=" + editor.CaretOffset);
            }
        } finally { settings.HideMarkers = oldHide; settings.ReadOnly = oldReadOnly; session.Update(settings); }
    }

    static void FrontMatterDetailsCase(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session) {
        var text = new StringBuilder("---\n<details>\n<summary>Folded</summary>\n");
        for (int i = 0; i < 60; i++) text.Append("body\n");
        text.Append("</details>\n");
        for (int i = 0; i < 100; i++) text.Append("padding\n");
        text.Append("--");
        editor.Text = text.ToString();
        editor.Select(0, 0); editor.ScrollToVerticalOffset(0); Pump(editor);
        var doc = editor.Document;
        var body = doc.GetLineByNumber(4);
        bool folded = session.FrontMatterEnd < 1 && session.IsDetailsCollapsedLine(body);
        editor.Select(doc.TextLength, 0); editor.ScrollToEnd(); Pump(editor);
        bool offscreen = session.View.GetVisualLine(3) == null && session.IsDetailsCollapsedLine(body);
        doc.Insert(doc.TextLength, "-");
        Check(ref all, report, "R3-15 adding the front-matter closer releases an offscreen details fold immediately",
            folded && offscreen && session.FrontMatterEnd == doc.LineCount && !session.IsDetailsCollapsedLine(body),
            "initially folded=" + folded + ", still folded offscreen=" + offscreen + ", closer=" + session.FrontMatterEnd);
    }

    static void HiddenFenceWholeLineCutCase(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool oldHide = settings.HideMarkers, oldWholeLine = editor.Options.CutCopyWholeLine;
        var oldWriter = session.HostCutCopy;
        try {
            settings.HideMarkers = true; session.Update(settings);
            editor.Options.CutCopyWholeLine = true;
            int writes = 0;
            session.HostCutCopy = delegate { writes++; return true; };
            const string text = "before\n```text\n\n```\nafter";
            foreach (int number in new[] { 2, 3, 4 }) {
                editor.Text = text; Pump(editor);
                var doc = editor.Document;
                var line = doc.GetLineByNumber(number);
                editor.Select(line.Offset, 0); Pump(editor);
                // A caret cannot rest on a hidden fence row: SnapHiddenCaret moves it off (into the body
                // or the next visible line). This check drives the guard at the fence offset directly, so
                // the guard re-places the caret there and the snap moves it off again; what matters is
                // that the Cut is refused, nothing is copied and the caret never stays on a fence row.
                int caretBefore = editor.CaretOffset;
                var version = doc.Version;
                var outcome = session.TryGuardedReplace(line.Offset, 0, null, MarkdownLivePreview.EditOrigin.Cut); Pump(editor);
                Check(ref all, report, "S3-03 whole-line Cut at hidden fence/body line " + number + " refuses without copy or edit",
                    outcome == MarkdownLivePreview.GuardOutcome.Refused && writes == 0 && Object.ReferenceEquals(version, doc.Version) &&
                    doc.Text == text && doc.GetLineByOffset(editor.CaretOffset).LineNumber != 2 &&
                    doc.GetLineByOffset(editor.CaretOffset).LineNumber != 4 && editor.SelectionLength == 0,
                    "outcome=" + outcome + ", writes=" + writes + ", caret=" + caretBefore + "->" + editor.CaretOffset);
            }
        } finally {
            session.HostCutCopy = oldWriter;
            editor.Options.CutCopyWholeLine = oldWholeLine;
            settings.HideMarkers = oldHide; session.Update(settings);
        }
    }

    static void ReferenceUncollapsedUnderFenceCase(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool oldHide = settings.HideMarkers;
        settings.HideMarkers = true; session.Update(settings);
        try {
            editor.Text = "intro\npara\n[ref]: https://example.invalid/a\n[ref2]: https://example.invalid/b\n\nafter\n";
            editor.Select(editor.Document.GetLineByNumber(6).Offset, 0);
            Pump(editor);
            var doc = editor.Document;
            bool foldedBefore = session.ReferenceBelow(doc.GetLineByNumber(2)) != null;
            doc.Insert(0, "```\n");
            Pump(editor);
            bool unfolded = session.ReferenceBelow(doc.GetLineByNumber(3)) == null &&
                !session.Info(doc.GetLineByNumber(4)).RefDefinition && OwnVisualLine(editor.TextArea.TextView, 4);
            Check(ref all, report, "F14 fence above hidden reference definition releases stale collapse",
                foldedBefore && unfolded, "foldedBefore=" + foldedBefore + " unfolded=" + unfolded);
        } finally {
            settings.HideMarkers = oldHide; session.Update(settings);
        }
    }

    static void FoldHostTailClickAndDragCase(ref bool all, StringBuilder report) {
        var box = new System.Windows.Controls.TextBox { Text = "find" };
        var editor = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = true };
        var settings = new MarkdownLivePreview.Settings { FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, WordWrap = true, HideMarkers = true };
        var session = MarkdownLivePreview.Attach(editor, settings);
        var panel = new System.Windows.Controls.Grid();
        panel.Children.Add(box);
        panel.Children.Add(editor);
        var win = new Window { Left = -20000, Top = 0, Width = 700, Height = 500, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = panel };
        try {
            editor.Text = "# Folded heading\nbody one\nbody two\n\n# after\n";
            win.Show();
            Pump(editor);
            var doc = editor.Document;
            var host = doc.GetLineByNumber(1);
            editor.Select(doc.GetLineByNumber(5).Offset, 0);
            HeadingFold.SetCollapsed(doc, host, true);
            session.RefreshHeadingPreferences();
            Pump(editor);
            var view = editor.TextArea.TextView;
            VisualLine visual = view.GetVisualLine(1);
            var folded = session.HeadingFoldBelow(host);
            if (visual == null || folded == null) {
                Check(ref all, report, "F12 fold host tail click focuses editor and clamps drag", false, "folded=" + (folded != null));
                return;
            }
            System.Windows.Input.FocusManager.SetFocusedElement(win, box);
            double midY = visual.VisualTop + visual.Height * 0.5 - view.VerticalOffset;
            double tailX = visual.TextLines[0].WidthIncludingTrailingWhitespace + 40 - view.HorizontalOffset;
            Point tailViewPoint = new Point(tailX, midY);
            MethodInfo place = typeof(MarkdownLivePreview.Session).GetMethod("PlaceFoldHostTailCaret", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo clamp = typeof(MarkdownLivePreview.Session).GetMethod("ClampFoldHostTailOffset", BindingFlags.Instance | BindingFlags.NonPublic);
            bool handled = (bool)place.Invoke(session, new object[] { tailViewPoint, false });
            bool focused = System.Windows.Input.FocusManager.GetFocusedElement(win) == editor.TextArea;
            Pump(editor);
            int clampedTail = (int)clamp.Invoke(session, new object[] { tailViewPoint + view.ScrollOffset, doc.GetLineByNumber(3).EndOffset });
            int normalText = (int)clamp.Invoke(session, new object[] { new Point(10, visual.VisualTop + visual.Height * 0.5), host.Offset + 2 });
            Check(ref all, report, "F12 fold host tail click focuses editor and clamps drag",
                handled && editor.CaretOffset == host.EndOffset && focused && clampedTail == host.EndOffset && normalText == host.Offset + 2,
                "handled=" + handled + " caret=" + editor.CaretOffset + "/" + host.EndOffset + " focused=" + focused + " clamped=" + clampedTail + " normal=" + normalText);
        } finally {
            try { session.Dispose(); } catch (Exception) { }
            try { win.Close(); } catch (Exception) { }
        }
    }

    static void HeadingFoldBoundaryEditCase(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool oldHide = settings.HideMarkers;
        settings.HideMarkers = true; session.Update(settings);
        try {
            editor.Text = "# H1\nbody 1\nbody 2\n# H2\nnext text\n# H3\ntail\n";
            editor.Select(editor.Document.GetLineByNumber(6).Offset, 0);
            Pump(editor);
            var doc = editor.Document;
            var h1 = doc.GetLineByNumber(1);
            HeadingFold.SetCollapsed(doc, h1, true);
            session.RefreshHeadingPreferences();
            Pump(editor);
            var fold1 = session.HeadingFoldBelow(h1);
            if (fold1 == null) {
                Check(ref all, report, "F22 typing below folded heading keeps unrelated fold intact", false, "setup fold missing");
                return;
            }
            doc.Insert(doc.GetLineByNumber(4).EndOffset, "x");
            bool keptOnHeading = ReferenceEquals(fold1, session.HeadingFoldBelow(h1)) && fold1.IsCollapsed;
            doc.Insert(doc.GetLineByNumber(5).EndOffset, "y");
            bool keptOnNext = ReferenceEquals(fold1, session.HeadingFoldBelow(h1)) && fold1.IsCollapsed;
            Pump(editor);
            doc.Remove(doc.GetLineByNumber(4).Offset, 2);
            Pump(editor);
            var expanded = session.HeadingFoldBelow(h1);
            bool grewWhenHeadingLost = expanded != null && expanded.End.LineNumber >= 4;

            editor.Text = "## H1\nbody\n## H2\nnext\n## H3\ntail\n";
            editor.Select(editor.Document.GetLineByNumber(5).Offset, 0);
            Pump(editor);
            var subH1 = doc.GetLineByNumber(1);
            HeadingFold.SetCollapsed(doc, subH1, true);
            session.RefreshHeadingPreferences();
            Pump(editor);
            var subFold = session.HeadingFoldBelow(subH1);
            doc.Insert(doc.GetLineByNumber(3).Offset, "#");
            Pump(editor);
            var subExpanded = session.HeadingFoldBelow(subH1);
            bool grewOnLevelChange = subFold != null && subExpanded != null && subExpanded.End.LineNumber >= 4;

            Check(ref all, report, "F22 typing below folded heading keeps unrelated fold intact and updates on boundary change",
                keptOnHeading && keptOnNext && grewWhenHeadingLost && grewOnLevelChange,
                "heading=" + keptOnHeading + " next=" + keptOnNext + " lost=" + grewWhenHeadingLost + " level=" + grewOnLevelChange);
        } finally {
            settings.HideMarkers = oldHide; session.Update(settings);
        }
    }

    static void LooseListTableOwnerCase(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session) {
        editor.Text = "before\n1. outer\n   - inner\n\n   | A | B |\n   | --- | --- |\n   | a | b |\n1. next\nafter";
        editor.Select(0, 0); Pump(editor);
        var doc = editor.Document;
        var outerLine = doc.GetLineByNumber(2);
        var header = session.Info(doc.GetLineByNumber(5));
        var row = session.Info(doc.GetLineByNumber(7));
        var next = session.Info(doc.GetLineByNumber(8));
        var inner = header.Before.List;
        var outer = inner == null ? null : inner.Parent;
        double width = MarkdownLivePreview.ListContentWidth(outer, session.Options.FontScale);
        bool looseNested = header.Before.ListGap && outer != null && outer.Start == outerLine;
        bool aligned = header.Table && row.Table && width > 0 && header.TableIndent == width && row.TableIndent == width;
        bool continues = next.Before.List != null && next.Before.List.Start == outerLine &&
            next.List != null && next.List.Start == outerLine && next.List.Number == 2;
        Check(ref all, report, "R7-07 a loose outdented table aligns to and continues the outer list",
            looseNested && aligned && continues, "loose=" + looseNested + " aligned=" + aligned + " continues=" + continues);
    }

    static void RenderedBlockReplacesInnerFold(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session) {
        editor.Text = "before\n$$\na+b\nc+d\n$$\nafter";
        editor.Select(0, 0); Pump(editor);
        var doc = editor.Document;
        var opener = doc.GetLineByNumber(2);
        var inner = doc.GetLineByNumber(3);
        session.PrepareMath(opener, false);
        session.PrepareDelimiter(inner, true);
        var field = typeof(MarkdownLivePreview.Session).GetField("delimiterSections", BindingFlags.Instance | BindingFlags.NonPublic);
        var sections = (Dictionary<DocumentLine, CollapsedLineSection>)field.GetValue(session);
        CollapsedLineSection old;
        bool seeded = sections.TryGetValue(inner, out old) && old.IsCollapsed;
        session.PrepareMath(opener, true);
        var installed = session.MathBelow(opener);
        bool correctRange = installed != null && installed.Start == inner && installed.End == doc.GetLineByNumber(5);
        bool replaced = seeded && !old.IsCollapsed && !sections.ContainsKey(inner);
        session.PrepareMath(opener, false);
        Check(ref all, report, "R7-09 installing a rendered fold removes the fold hosted inside its body",
            replaced && correctRange, "seeded=" + seeded + " replaced=" + replaced + " range=" + correctRange);
    }

    static void ReferenceImageCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session) {
        const string full = "![Logo][ LOGO ]", collapsed = "![logo][]", shortcut = "![logo]";
        const string undefined = "![*alt*][unknown]", source = "logo wide.png", target = "<logo wide.png>";
        const string definition = "[logo]: <logo wide.png> \"title\"";
        string linked = "[" + full + "](" + LinkUrl + ")";
        var references = new ReferenceTable();
        references.Scan(new[] { definition }, 0);
        foreach (string image in new[] { full, collapsed, shortcut }) {
            var tokens = MarkdownLivePreview.InlineTokens(image, references: references);
            Check(ref all, report, "S19-06 defined image token " + image, tokens.Count == 1 &&
                tokens[0].Kind == MarkdownLivePreview.InlineTokenKind.Image &&
                tokens[0].Start == 0 && tokens[0].End == image.Length && tokens[0].BodyStart == 2 &&
                tokens[0].BodyEnd == image.IndexOf(']') && tokens[0].Destination == target &&
                tokens[0].TargetStart == -1 && tokens[0].TargetEnd == -1, null);
        }
        bool literal = true;
        foreach (string image in new[] { undefined, "![unknown][]", "![unknown]" })
            literal &= !MarkdownLivePreview.InlineTokens(image, references: references).Exists(t => t.Kind == MarkdownLivePreview.InlineTokenKind.Image || t.Kind == MarkdownLivePreview.InlineTokenKind.Link || t.Kind == MarkdownLivePreview.InlineTokenKind.Reference);
        var guarded = MarkdownLivePreview.InlineTokens(undefined, conservativeReferences: true);
        Check(ref all, report, "S19-06 undefined image is literal but guarded as a unit", literal && guarded.Count == 1 &&
            guarded[0].Kind == MarkdownLivePreview.InlineTokenKind.Image && guarded[0].Start == 0 && guarded[0].End == undefined.Length &&
            LinkPasteRules.TouchesLinkOrReference(undefined, 2, 3) &&
            LinkPasteRules.TouchesLinkOrReference(undefined, undefined.Length - 2, undefined.Length - 1), null);
        var linkedTokens = MarkdownLivePreview.InlineTokens(linked, references: references);
        Check(ref all, report, "S19-06 linked image keeps the outer link token", linkedTokens.Count == 2 &&
            linkedTokens[0].Kind == MarkdownLivePreview.InlineTokenKind.Link && linkedTokens[0].End == linked.Length &&
            linked.Substring(linkedTokens[0].TargetStart, linkedTokens[0].TargetEnd - linkedTokens[0].TargetStart) == LinkUrl &&
            linkedTokens[1].Kind == MarkdownLivePreview.InlineTokenKind.Image && linkedTokens[1].Start == 1 &&
            linkedTokens[1].End == full.Length + 1 && linkedTokens[1].Destination == target, null);
        var titledReferences = new ReferenceTable();
        titledReferences.Scan(new[] { definition }, 0, includeLinkTitles: true);
        var titledTokens = MarkdownLivePreview.InlineTokens(full, references: titledReferences);
        Check(ref all, report, "reference image token preserves the serialized target title",
            titledTokens.Count == 1 && titledTokens[0].Kind == MarkdownLivePreview.InlineTokenKind.Image &&
            titledTokens[0].Destination == target + " \"title\"", null);

        editor.Text = string.Join("\n", new[] { full, collapsed, shortcut, undefined, linked, "", definition, "end" });
        editor.Select(editor.Document.TextLength, 0);
        Pump(editor);
        bool ready = WaitForFootnote(delegate { return session.ReferenceLabelDefined("logo"); });
        bool previews = ready;
        string previewDetail = ready ? "" : "not ready";
        string[] alts = { "Logo", "logo", "logo", null, "Logo" };
        for (int i = 0; i < alts.Length; i++) {
            var line = editor.Document.GetLineByNumber(i + 1);
            var info = session.Info(line);
            string alt = alts[i];
            bool lineOk = alt == null ? !info.Replacements.Exists(r => r.Kind == MarkdownLivePreview.ReplacementKind.Image) && info.Links == null :
                info.Replacements.Exists(r => r.Kind == MarkdownLivePreview.ReplacementKind.Image && r.Source == source && r.Label == alt);
            if (!lineOk) previewDetail += " line" + (i + 1) + ":repl=" + info.Replacements.Count + ",links=" + (info.Links == null ? 0 : info.Links.Count);
            previews &= lineOk;
        }
        var linkedLine = editor.Document.GetLineByNumber(5);
        int offset = linkedLine.Offset + 2;
        string activated = null;
        Action<string> handler = delegate(string url) { activated = url; };
        session.LinkActivated += handler;
        bool clickable;
        try {
            string tip = session.LinkTipAt(offset);
            clickable = tip != null && tip.StartsWith(LinkUrl, StringComparison.Ordinal) &&
                session.ActivateLinkAt(offset, true) && activated == LinkUrl;
        } finally { session.LinkActivated -= handler; }
        Check(ref all, report, "S19-06 live reference images preview", previews, previews ? null : previewDetail);
        Check(ref all, report, "S19-06 linked reference image link click", clickable, null);
        var imageSpans = MarkdownLivePreview.ImageSpans(editor.Document);
        Check(ref all, report, "S19-06 image save spans point at the used definition, not reference labels",
            imageSpans.Count == 1 && imageSpans[0].Angle && imageSpans[0].Source == source &&
            imageSpans[0].Offset == editor.Document.GetLineByNumber(7).Offset + definition.IndexOf('<') &&
            imageSpans[0].Length == target.Length && editor.Document.GetText(imageSpans[0].Offset, imageSpans[0].Length) == target, null);
        editor.Select(0, 0);
        Pump(editor);
        var first = editor.Document.GetLineByNumber(1);
        VisualLine visual = editor.TextArea.TextView.GetVisualLine(1);
        bool rawImage = false;
        if (visual != null) foreach (VisualLineElement element in visual.Elements)
            if (element is MarkdownLivePreview.RawImageElement && element.DocumentLength == 0) rawImage = true;
        Check(ref all, report, "S19-06 caret line shows source and a zero-length image", session.Raw(first) && rawImage, null);

        var definitionLine = editor.Document.GetLineByNumber(7);
        editor.Document.Replace(definitionLine.Offset, definitionLine.Length, "[logo]: changed.png");
        bool refreshed = WaitForFootnote(delegate {
            var info = session.Info(editor.Document.GetLineByNumber(1));
            return info.Replacements.Exists(r => r.Kind == MarkdownLivePreview.ReplacementKind.Image && r.Source == "changed.png");
        });
        Check(ref all, report, "S19-06 editing only the definition refreshes the image", refreshed, null);
    }

    static void ReferenceAfterFoldCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session,
        MarkdownLivePreview.Settings settings) {
        string[] blocks = { "<details>\n<summary>More</summary>\nbody\n</details>", "$$\nx^2\n$$", "```mermaid\nflowchart LR\nA --> B\n```" };
        bool oldReadOnly = settings.ReadOnly;
        settings.ReadOnly = true; session.Update(settings);
        try {
            foreach (string block in blocks) {
                editor.Text = "above\n\n" + block + "\n[ref]: " + LinkUrl + "\n\nafter";
                editor.Select(0, 0); editor.ScrollToVerticalOffset(0);
                int host = block.StartsWith("<", StringComparison.Ordinal) ? 4 : 3;
                int close = editor.Document.LineCount - 3;
                DocumentLine closer = editor.Document.GetLineByNumber(close);
                long guards = MarkdownLivePreview.DiagFoldGuards, recoveries = MarkdownLivePreview.DiagFoldRecoveries;
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(35) };
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int stable = 0;
                timer.Tick += delegate {
                    var view = session.View;
                    VisualLine visual = view.VisualLinesValid ? view.GetVisualLine(host) : null;
                    if (visual != null && visual.LastDocumentLine == closer && OwnVisualLine(view, close + 1) &&
                        session.ReferenceBelow(closer) == null) stable++;
                    else stable = 0;
                    if (stable >= 2 || clock.ElapsedMilliseconds >= 5000 || guards != MarkdownLivePreview.DiagFoldGuards)
                        frame.Continue = false;
                };
                timer.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timer.Stop(); }
                Check(ref all, report, "R2-01 reference after " + block.Split('\n')[0], stable >= 2 &&
                    guards == MarkdownLivePreview.DiagFoldGuards && recoveries == MarkdownLivePreview.DiagFoldRecoveries,
                    "stable passes=" + stable + " guard trips=" + (MarkdownLivePreview.DiagFoldGuards - guards));
                editor.Text = "reset";
            }
        } finally { settings.ReadOnly = oldReadOnly; session.Update(settings); }
    }

    static void SingleRowTableRectangleCase(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session,
        MarkdownLivePreview.Settings settings) {
        const string text = "| h | i |\n| --- | --- |\n| a | c |";
        bool oldHide = settings.HideMarkers;
        settings.HideMarkers = false; session.Update(settings);
        try {
            editor.Text = text;
            var data = editor.Document.GetLineByNumber(3);
            editor.Select(data.Offset + 2, 0); Pump(editor);
            var area = editor.TextArea;
            area.Selection = new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,
                new ICSharpCode.AvalonEdit.TextViewPosition(3, 3), new ICSharpCode.AvalonEdit.TextViewPosition(3, 4));
            ISegment span = area.Selection.SurroundingSegment;
            bool setup = span != null && span.Offset == data.Offset + 2 && span.Length == 1;
            if (setup) area.PerformTextInput("|");
            Check(ref all, report, "R2-03 a one-row table rectangle takes the normal escaping rule",
                setup && editor.Text == text.Replace("| a | c |", "| \\| | c |"), "setup=" + setup + " text=" + editor.Text);

            editor.Text = text;
            data = editor.Document.GetLineByNumber(3);
            editor.Select(data.Offset + 2, 0); Pump(editor);
            area.Selection = new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,
                new ICSharpCode.AvalonEdit.TextViewPosition(3, 3), new ICSharpCode.AvalonEdit.TextViewPosition(3, 4));
            bool clearedThroughGuard = false;
            var clear = editor.GuardedSelectionClear;
            editor.GuardedSelectionClear = delegate(int offset, int length) {
                clearedThroughGuard = offset == data.Offset + 2 && length == 1;
                return clear != null ? clear(offset, length) : MarkdownLivePreview.GuardOutcome.PassThrough;
            };
            try { editor.ClearSelectionForImeComposition(); }
            finally { editor.GuardedSelectionClear = clear; }
            Check(ref all, report, "R2-03 IME pre-clear takes the normal selection guard",
                clearedThroughGuard && area.Selection.IsEmpty && editor.Text == text.Replace("| a | c |", "|  | c |"),
                "guarded=" + clearedThroughGuard + " text=" + editor.Text);
        } finally { settings.HideMarkers = oldHide; session.Update(settings); }
    }

    static void UnicodeInlineWhitespaceCases(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool oldHide = settings.HideMarkers;
        settings.HideMarkers = true; session.Update(settings);
        try {
            foreach (string space in new[] { "　", " " }) foreach (int start in new[] { 2, 3 }) {
                string expected = start == 2 ? space + "**b**" : "**a**" + space;
                editor.Text = "**ab**";
                editor.Select(start, 1);
                bool search = session.ReplaceVisible(start, start + 1, space) && editor.Text == expected;
                editor.Text = "**ab**";
                editor.Select(start, 1);
                bool typing = session.TryGuardedReplace(start, 1, space, MarkdownLivePreview.EditOrigin.Typing) ==
                    MarkdownLivePreview.GuardOutcome.Applied && editor.Text == expected;
                editor.Text = "**ab**";
                editor.Select(start, 1);
                int at, length, caret;
                string inserted;
                bool paste = session.PlanGuardedReplace(start, 1, space, out at, out length, out inserted, out caret) &&
                    editor.Text.Remove(at, length).Insert(at, inserted) == expected;
                Check(ref all, report, "S6-06 U+" + ((int)space[0]).ToString("X4") + " edge " + start,
                    search && typing && paste, "search=" + search + ", typing=" + typing + ", paste plan=" + paste);
            }
            var markers = new List<MarkdownInlineSpans.Restored> {
                new MarkdownInlineSpans.Restored { Pos = 0, Len = 2, Opener = true },
                new MarkdownInlineSpans.Restored { Pos = 4, Len = 2, Opener = false, EdgeFlanking = true }
            };
            foreach (char separator in new[] { '\r', '\n', '\v', '\f', '\u0085', '\u2028', '\u2029' }) {
                string source = "**a" + separator + "**";
                bool moved = false;
                string result = MarkdownInlineSpans.RepairEdgeWhitespace(source, markers, delegate { moved = true; });
                Check(ref all, report, "S6-06 leaves line separator U+" + ((int)separator).ToString("X4"),
                    !moved && result == source, "moved=" + moved);
            }
        } finally { settings.HideMarkers = oldHide; session.Update(settings); }
    }

    static void SingleRowInlineRectangleCase(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool oldHide = settings.HideMarkers;
        settings.HideMarkers = true; session.Update(settings);
        const string text = "a **bold** z";
        var area = editor.TextArea;
        try {
            foreach (bool paste in new[] { false, true }) {
                editor.Text = text;
                editor.Select(0, 0); Pump(editor);
                var box = new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,
                    new ICSharpCode.AvalonEdit.TextViewPosition(1, 1), new ICSharpCode.AvalonEdit.TextViewPosition(1, 7));
                area.Selection = box;
                ISegment span = box.SurroundingSegment;
                bool setup = Object.ReferenceEquals(area.Selection, box) && span != null && span.Offset == 0 &&
                    span.EndOffset > 4 && span.EndOffset < 8;
                if (!setup) {
                    Check(ref all, report, "R6-04 partial inline rectangle setup", false,
                        "span=" + (span == null ? "null" : span.Offset + ".." + span.EndOffset));
                    continue;
                }
                int start = span.Offset, length = span.Length;
                var actual = paste ? session.PrepareGuardedPaste(start, length) :
                    session.TryGuardedReplace(start, length, "X", MarkdownLivePreview.EditOrigin.Typing);
                bool linear = !(area.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection);
                string actualText = editor.Text;
                int actualStart = editor.SelectionStart, actualLength = editor.SelectionLength;
                editor.Text = text;
                editor.Select(start, length);
                var expected = paste ? session.PrepareGuardedPaste(start, length) :
                    session.TryGuardedReplace(start, length, "X", MarkdownLivePreview.EditOrigin.Typing);
                Check(ref all, report, "R6-04 one-row inline rectangle matches linear " + (paste ? "paste preflight" : "typing"),
                    linear && actual == expected && actualText == editor.Text && actualStart == editor.SelectionStart && actualLength == editor.SelectionLength,
                    "linear=" + linear + ", outcome=" + actual + "/" + expected);
            }
        } finally { settings.HideMarkers = oldHide; session.Update(settings); }
    }

    static void UnderlineEdgeCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session,
        MarkdownLivePreview.Settings settings) {
        foreach (bool basic in new[] { true, false }) foreach (string tag in new[] { "ins", "U" }) {
            settings.HideMarkers = basic; session.Update(settings);
            string open = "<" + tag + ">", close = "</" + tag + ">";
            editor.Text = open + "abc" + close + " tail";
            int edge = open.Length + 3;
            editor.Select(edge, 0); Pump(editor);
            bool b, i, s, c, h, u; int heading;
            session.FormatAt(editor.CaretOffset, out b, out i, out s, out c, out h, out u, out heading);
            bool on = u;
            editor.Select(edge + close.Length, 0); Pump(editor);
            session.NoteStyleEnded(editor.CaretOffset, "</ins>");
            session.FormatAt(editor.CaretOffset, out b, out i, out s, out c, out h, out u, out heading);
            var ime = new ImePendingStyle();
            session.ApplyEndedToImeStyle(editor.CaretOffset, ime);
            bool off = !u && ime.NoUnderline && session.IsStyleEndedAt(editor.CaretOffset, "</u>");
            bool resume = session.ResumeEndedStyle("</u>");
            session.FormatAt(editor.CaretOffset, out b, out i, out s, out c, out h, out u, out heading);
            editor.TextArea.PerformTextInput("x"); Pump(editor);
            bool inside = editor.Text == open + "abcx" + close + " tail";
            editor.Text = open + "abc" + close + " tail";
            editor.Select(edge + close.Length, 0); Pump(editor);
            session.NoteStyleEnded(editor.CaretOffset, "</ins>");
            editor.TextArea.PerformTextInput("x"); Pump(editor);
            bool outside = editor.Text == open + "abc" + close + "x tail";
            Check(ref all, report, "underline edge + IME, tag=" + tag + " basic=" + basic, on && off && resume && u && inside && outside,
                "on=" + on + " ended=" + off + " resumed=" + (resume && u) + " inside=" + inside + " outside=" + outside);
        }
    }

    static void FootnoteRevealCases(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool oldHide = settings.HideMarkers, oldReadOnly = settings.ReadOnly;
        try {
            settings.HideMarkers = false; settings.ReadOnly = false; session.Update(settings);
            const string text = "above line\n\n" +
                "Kyoto's autumn leaves peak[^1] around mid-November, so colors should just be starting. Have to ==head to the airport on the last morning==, leaving only **two and a half days** on the ground—don't overpack the schedule!\n\n" +
                "[^1]: Shifts a bit each year; check the foliage forecast before leaving.\n\n" +
                "x<sup>2</sup> and H<sub>2</sub>O\n\n| item | note |\n| --- | --- |\n| text[^1] | value |\n\nend";
            editor.Text = text;
            editor.Select(editor.Document.TextLength, 0); editor.ScrollToHome(); Pump(editor);
            var aboveLine = editor.Document.GetLineByNumber(1);
            var reference = editor.Document.GetLineByNumber(3);
            var definition = editor.Document.GetLineByNumber(5);
            var scripts = editor.Document.GetLineByNumber(7);
            var table = editor.Document.GetLineByNumber(11);
            int refStart = editor.Document.GetText(reference).IndexOf("[^1]", StringComparison.Ordinal);
            var offRefVisual = editor.TextArea.TextView.GetVisualLine(3);
            var offRefStrut = MarkdownLivePreview.StrutOf(offRefVisual);
            bool formatted = !session.Raw(reference) && offRefStrut != null && !offRefStrut.Raw &&
                HasHidden(session.Info(reference), refStart, 2) && HasHidden(session.Info(reference), refStart + 3, 1);
            bool rawReference = true;
            for (int round = 0; round < 2; round++) {
                editor.Select(reference.Offset, 0); Pump(editor);
                var visual = editor.TextArea.TextView.GetVisualLine(3);
                var strut = MarkdownLivePreview.StrutOf(visual);
                rawReference &= session.Raw(reference) && strut != null && strut.Raw &&
                    GlyphText(visual).Contains("[^1]") && GlyphText(visual).Contains("==head") &&
                    GlyphText(visual).Contains("**two") && VisibleInk(visual, refStart, 4);
                editor.Select(editor.Document.TextLength, 0); Pump(editor);
                var afterOff = editor.TextArea.TextView.GetVisualLine(3);
                var afterStrut = MarkdownLivePreview.StrutOf(afterOff);
                formatted &= !session.Raw(reference) && afterStrut != null && !afterStrut.Raw;
            }
            editor.Select(reference.Offset, 0); Pump(editor);
            editor.Select(aboveLine.Offset, 0);
            editor.Select(reference.Offset, 0);
            Pump(editor);
            var upDownVisual = editor.TextArea.TextView.GetVisualLine(3);
            var upDownStrut = MarkdownLivePreview.StrutOf(upDownVisual);
            bool staleUpDown = session.Raw(reference) && upDownStrut != null && upDownStrut.Raw &&
                GlyphText(upDownVisual).Contains("[^1]") && VisibleInk(upDownVisual, refStart, 4);
            editor.Select(definition.Offset, 0); Pump(editor);
            editor.Select(aboveLine.Offset, 0);
            editor.Select(definition.Offset, 0);
            Pump(editor);
            var defUpDownVisual = editor.TextArea.TextView.GetVisualLine(5);
            var defUpDownStrut = MarkdownLivePreview.StrutOf(defUpDownVisual);
            bool staleDefUpDown = session.Raw(definition) && defUpDownStrut != null && defUpDownStrut.Raw &&
                GlyphText(defUpDownVisual).Contains("[^1]:") && VisibleInk(defUpDownVisual, 0, 5);
            editor.Select(aboveLine.Offset, 0); Pump(editor);
            editor.TextArea.TextView.Redraw();
            session.BeginPress();
            editor.Select(reference.Offset, 0);
            editor.TextArea.TextView.GetOrConstructVisualLine(reference);
            session.EndPress();
            Pump(editor);
            var frozenVisual = editor.TextArea.TextView.GetVisualLine(3);
            var frozenStrut = MarkdownLivePreview.StrutOf(frozenVisual);
            bool staleFrozen = session.Raw(reference) && frozenStrut != null && frozenStrut.Raw &&
                GlyphText(frozenVisual).Contains("[^1]") && VisibleInk(frozenVisual, refStart, 4);
            editor.Select(aboveLine.Offset, 0); Pump(editor);
            editor.Document.BeginUpdate();
            try {
                editor.Document.Insert(aboveLine.Offset, "x");
                editor.TextArea.Caret.Offset = reference.Offset;
            } finally {
                editor.Document.EndUpdate();
            }
            Pump(editor);
            var docChangeVisual = editor.TextArea.TextView.GetVisualLine(3);
            var docChangeStrut = MarkdownLivePreview.StrutOf(docChangeVisual);
            bool staleDocChange = session.Raw(reference) && docChangeStrut != null && docChangeStrut.Raw &&
                GlyphText(docChangeVisual).Contains("[^1]") && VisibleInk(docChangeVisual, refStart, 4);
            editor.Document.Remove(aboveLine.Offset, 1); Pump(editor);
            editor.Select(definition.Offset, 0); Pump(editor);
            var definitionVisual = editor.TextArea.TextView.GetVisualLine(5);
            var defStrut = MarkdownLivePreview.StrutOf(definitionVisual);
            bool rawDefinition = session.Raw(definition) && defStrut != null && defStrut.Raw &&
                GlyphText(definitionVisual).Contains("[^1]:") && VisibleInk(definitionVisual, 0, 5);
            editor.Select(aboveLine.Offset, 0); Pump(editor);
            var offDefVisual = editor.TextArea.TextView.GetVisualLine(5);
            var offDefStrut = MarkdownLivePreview.StrutOf(offDefVisual);
            bool formattedDefinition = !session.Raw(definition) && offDefStrut != null && !offDefStrut.Raw &&
                HasHidden(session.Info(definition), 0, 2);
            editor.Select(scripts.Offset, 0); Pump(editor);
            var scriptsVisual = editor.TextArea.TextView.GetVisualLine(7);
            bool rawScripts = session.Raw(scripts) && GlyphText(scriptsVisual).Contains("<sup>2</sup>") &&
                GlyphText(scriptsVisual).Contains("<sub>2</sub>") && VisibleInk(scriptsVisual, 6, 1) && VisibleInk(scriptsVisual, 24, 1);
            editor.Select(table.Offset + 3, 0); Pump(editor);
            var tableInfo = session.Info(table);
            bool rawTable = session.Raw(table) && tableInfo.Row != null && tableInfo.Row.Raw &&
                tableInfo.Row.Texts[0] != null && tableInfo.Row.Texts[0].Text.Contains("[^1]");
            if (rawTable) {
                int oneAt = tableInfo.Row.Texts[0].Text.IndexOf('1');
                TextRunProperties oneProps = oneAt >= 0 && oneAt < tableInfo.Row.Texts[0].Properties.Length ? tableInfo.Row.Texts[0].Properties[oneAt] : null;
                rawTable = oneProps != null && Math.Abs(oneProps.FontRenderingEmSize - settings.FontSize) < 0.1 &&
                    oneProps.BaselineAlignment == BaselineAlignment.Baseline;
            }
            settings.HideMarkers = true; session.Update(settings);
            editor.Select(reference.Offset, 0); Pump(editor);
            var basicRefVisual = editor.TextArea.TextView.GetVisualLine(3);
            var basicRefStrut = MarkdownLivePreview.StrutOf(basicRefVisual);
            bool basic = !session.Raw(reference) && basicRefStrut != null && !basicRefStrut.Raw &&
                HasHidden(session.Info(reference), refStart, 2);
            editor.Select(definition.Offset, 0); Pump(editor);
            var basicDefVisual = editor.TextArea.TextView.GetVisualLine(5);
            var basicDefStrut = MarkdownLivePreview.StrutOf(basicDefVisual);
            basic &= !session.Raw(definition) && basicDefStrut != null && !basicDefStrut.Raw &&
                HasHidden(session.Info(definition), 0, 2);
            Check(ref all, report, "footnote and script source stays visible on the live caret line",
                formatted && rawReference && staleUpDown && staleDefUpDown && staleFrozen && staleDocChange &&
                rawDefinition && formattedDefinition && rawScripts && rawTable && basic,
                "formatted=" + formatted + ", reference=" + rawReference + ", upDown=" + staleUpDown +
                ", defUpDown=" + staleDefUpDown + ", frozen=" + staleFrozen + ", docChange=" + staleDocChange +
                ", definition=" + rawDefinition + ", formattedDef=" + formattedDefinition +
                ", scripts=" + rawScripts + ", table=" + rawTable + ", basic=" + basic);
        } finally {
            settings.HideMarkers = oldHide; settings.ReadOnly = oldReadOnly; session.Update(settings);
        }
    }

    static bool VisibleInk(VisualLine visual, int start, int length) {
        if (visual == null) return false;
        int end = start + length, covered = start;
        foreach (VisualLineElement element in visual.Elements) {
            int a = Math.Max(start, element.RelativeTextOffset), b = Math.Min(end, element.RelativeTextOffset + element.DocumentLength);
            if (b <= a) continue;
            if (a > covered || element.VisualLength != element.DocumentLength || element.TextRunProperties == null) return false;
            Brush brush = element.TextRunProperties.ForegroundBrush;
            var solid = brush as SolidColorBrush;
            if (brush == null || brush.Opacity <= 0 || solid != null && solid.Color.A == 0) return false;
            covered = b;
        }
        return covered >= end;
    }

    static double CellX(VisualLine line, int relativeOffset) {
        int column = line.GetVisualColumn(relativeOffset);
        return line.GetVisualPosition(column, VisualYPosition.LineTop).X;
    }

    sealed class StyledBrush {
        internal Brush Color;
        internal double Size;
    }

    // The style that covers a source offset, merging colour and size like the transformer does.
    static StyledBrush StyleAt(MarkdownLivePreview.LineInfo info, int offset) {
        var found = new StyledBrush();
        foreach (MarkdownLivePreview.StyledPart part in info.Styles) {
            if (offset < part.Start || offset >= part.Start + part.Length) continue;
            if (part.Color != null) found.Color = part.Color;
            if (part.Size > 0) found.Size = part.Size;
            else if (part.SizeEm > 0) found.Size = 16 * part.SizeEm;
        }
        return found;
    }

    static bool HasHidden(MarkdownLivePreview.LineInfo info, int start, int length) {
        foreach (MarkdownLivePreview.Replacement replacement in info.Replacements)
            if (replacement.Kind == MarkdownLivePreview.ReplacementKind.Hidden && replacement.Start == start && replacement.Length == length) return true;
        return false;
    }

    static bool SameColor(Brush a, Brush b) {
        var first = a as SolidColorBrush; var second = b as SolidColorBrush;
        return first != null && second != null && first.Color == second.Color;
    }

    static Brush ElementColour(VisualLine visual, int relativeOffset) {
        if (visual == null) return null;
        foreach (VisualLineElement element in visual.Elements) {
            if (element.RelativeTextOffset != relativeOffset || element.TextRunProperties == null) continue;
            return element.TextRunProperties.ForegroundBrush;
        }
        return null;
    }

    static string GlyphText(VisualLine visual) {
        var text = new StringBuilder();
        if (visual == null) return "";
        foreach (TextLine line in visual.TextLines)
            foreach (IndexedGlyphRun run in line.GetIndexedGlyphRuns())
                if (run.GlyphRun.Characters != null) text.Append(new string(new List<char>(run.GlyphRun.Characters).ToArray()));
        return text.ToString();
    }

    // The text the renderer draws for a line, from its parse: hidden runs are source markup and
    // vanish, a Glyph replacement (a decoded entity) shows its label, a <br> is a line break and
    // a table cell gap is one space (the walk Session.VisibleText uses). An entity label is an
    // embedded formatted-text object drawn by its element, so the glyph runs do not contain it.
    static string VisibleLine(MarkdownLivePreview.LineInfo info) {
        string value = info.Text;
        var text = new StringBuilder();
        int at = 0;
        foreach (MarkdownLivePreview.Replacement replacement in info.Replacements) {
            if (replacement.Start >= value.Length) break;
            int start = replacement.Start;
            if (start > at) text.Append(value, at, start - at);
            int end = Math.Min(value.Length, start + replacement.Length);
            if (end > at) at = end;
            if (replacement.Kind == MarkdownLivePreview.ReplacementKind.Column) text.Append(' ');
            else if (replacement.Kind == MarkdownLivePreview.ReplacementKind.LineBreak) text.Append('\n');
            else if (replacement.Kind == MarkdownLivePreview.ReplacementKind.Glyph && replacement.Label != null) text.Append(replacement.Label);
        }
        if (at < value.Length) text.Append(value, at, value.Length - at);
        return text.ToString();
    }

    // A visual line that starts at this document line. A folded underline has none of its
    // own: it joins the heading line above (the same merge the table delimiter uses).
    static bool OwnVisualLine(TextView view, int lineNumber) {
        VisualLine line = view.GetVisualLine(lineNumber);
        return line != null && line.FirstDocumentLine.LineNumber == lineNumber;
    }

    // The k check's text: lines 1-4 are paragraphs ("-　a", "1.　a", "#　a", "---　" keep a
    // full-width space as content), line 5 is a list with an ASCII space, line 6 a quote whose
    // ">" alone is hidden, leaving "　a" as its content, and line 7 a line of just U+3000: that
    // is content, not a blank line, so right under the quote line it continues that quote lazily
    // (a blank line is what would end the quote).
    static bool FullWidthSpaceParse(MarkdownLivePreview.Session session, TextDocument document) {
        return ParagraphLine(session, document.GetLineByNumber(1)) && ParagraphLine(session, document.GetLineByNumber(2)) &&
            ParagraphLine(session, document.GetLineByNumber(3)) && ParagraphLine(session, document.GetLineByNumber(4)) &&
            ListItemLine(session, document.GetLineByNumber(5)) && QuoteFullWidthLine(session, document.GetLineByNumber(6)) &&
            LazyFullWidthLine(session, document.GetLineByNumber(7));
    }

    // A line of just U+3000 is content, so under a quote paragraph it is a lazy continuation:
    // not a paragraph of its own, and not a blank line that would close the quote.
    static bool LazyFullWidthLine(MarkdownLivePreview.Session session, DocumentLine line) {
        MarkdownLivePreview.LineInfo info = session.Info(line);
        return !info.Code && !info.FenceLine && info.Quote && info.LazyQuote && info.Heading == 0 && !info.Setext &&
            info.SetextUnderline == 0 && !info.Rule && !info.Delimiter && !info.Header && !info.Table && info.List == null;
    }

    // A line the renderer draws as plain paragraph text: no heading, rule, table, quote or list.
    static bool ParagraphLine(MarkdownLivePreview.Session session, DocumentLine line) {
        MarkdownLivePreview.LineInfo info = session.Info(line);
        return !info.Code && !info.FenceLine && !info.Quote && info.Heading == 0 && !info.Setext &&
            info.SetextUnderline == 0 && !info.Rule && !info.Delimiter && !info.Header && !info.Table && info.List == null;
    }

    static bool ListItemLine(MarkdownLivePreview.Session session, DocumentLine line) {
        MarkdownLivePreview.LineInfo info = session.Info(line);
        return !info.Code && info.Heading == 0 && info.List != null &&
            info.ListStart == 0 && info.ListEnd == 2 && info.ListBody == 2;
    }

    // The number the live view draws on an ordered list line: the label of its Number
    // replacement ("2."), or "" when the line is not an ordered item.
    static string ListLabel(MarkdownLivePreview.Session session, DocumentLine line) {
        MarkdownLivePreview.LineInfo info = session.Info(line);
        if (info.List == null || !info.List.Ordered) return "";
        foreach (MarkdownLivePreview.Replacement replacement in info.Replacements)
            if (replacement.Kind == MarkdownLivePreview.ReplacementKind.Number) return replacement.Label == null ? "" : replacement.Label;
        return info.List.Number.ToString(CultureInfo.InvariantCulture) + ".";
    }

    // ">　a": the quote marker is the line's only hidden prefix (one character), so the
    // full-width space is the quote's first content character and shows as "　a".
    static bool QuoteFullWidthLine(MarkdownLivePreview.Session session, DocumentLine line) {
        MarkdownLivePreview.LineInfo info = session.Info(line);
        if (!info.Quote || info.QuoteLevels != 1 || info.Replacements.Count != 1) return false;
        MarkdownLivePreview.Replacement prefix = info.Replacements[0];
        return prefix.Start == 0 && prefix.Length == 1 && prefix.Prefix &&
            prefix.Kind == MarkdownLivePreview.ReplacementKind.Spacer;
    }

    // The source outline's own scan (a private MainWindow static), called through reflection so
    // the probe reads the heading rule the panel uses without opening a window.
    static void OutlineHeadings(SourceEditor editor, out int count, out string title) {
        count = 0;
        title = null;
        MethodInfo scan = typeof(MainWindow).GetMethod("ScanSourceOutline", BindingFlags.Static | BindingFlags.NonPublic, null,
            new Type[] { typeof(ITextSource), typeof(System.Threading.CancellationToken) }, null);
        if (scan == null) throw new MissingMemberException("probe: MainWindow has no method 'ScanSourceOutline'");
        object roots = scan.Invoke(null, new object[] { editor.Document.CreateSnapshot(), System.Threading.CancellationToken.None });
        foreach (object node in (System.Collections.IEnumerable)roots) {
            count++;
            PropertyInfo titleProperty = node.GetType().GetProperty("Title");
            if (titleProperty != null) title = (string)titleProperty.GetValue(node, null);
        }
    }

    static Run FindRun(FlowDocument document, string needle) {
        foreach (Block block in document.Blocks) {
            var paragraph = block as Paragraph;
            if (paragraph == null) continue;
            Run run = FindRun(paragraph.Inlines, needle);
            if (run != null) return run;
        }
        return null;
    }

    static Run FindRun(InlineCollection inlines, string needle) {
        foreach (Inline inline in inlines) {
            var run = inline as Run;
            if (run != null && run.Text.IndexOf(needle, StringComparison.Ordinal) >= 0) return run;
            var span = inline as Span;
            if (span != null) {
                Run found = FindRun(span.Inlines, needle);
                if (found != null) return found;
            }
        }
        return null;
    }

    static CheckBox FindCheckBox(DependencyObject root) {
        int count;
        try { count = VisualTreeHelper.GetChildrenCount(root); }
        catch (InvalidOperationException) { return null; }
        for (int i = 0; i < count; i++) {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            CheckBox box = child as CheckBox;
            if (box != null && box.Tag is MarkdownLivePreview.Session.TaskTag) return box;
            CheckBox nested = FindCheckBox(child);
            if (nested != null) return nested;
        }
        return null;
    }

    static void Check(ref bool all, StringBuilder report, string name, bool ok, string detail) {
        report.Append(ok ? "PASS " : "FAIL ").Append(name);
        if (detail != null) report.Append(": ").Append(detail);
        report.Append('\n');
        if (!ok) all = false;
    }

    static string N(double value) {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}

// Stage 2/3 of the live-as-basic audit (원문 비공개 편집). With Settings.HideMarkers on, the
// caret must never rest inside a hidden marker, Home/End must not stop before a hidden line
// prefix, a double-click word must not contain markup characters, and a hidden marker deletes
// as one unit. Every count is measured twice: with the setting OFF (today's reveal rule) and
// ON, so the report shows what changed. A FAIL here is the measurement, not a crash.
internal static class NoRevealProbe {
    const string DocumentText =
        "# Heading one\n" +
        "## Heading two\n" +
        "plain **bold** and *italic* and ~~strike~~ and `code` here\n" +
        "<span style=\"color:#C03030\">red span</span> and <font color=\"blue\">blue font</font> tail\n" +
        "> quoted **bold** text\n" +
        "> > nested quote\n" +
        "- bullet item\n" +
        "- [ ] task item\n" +
        "- [x] done item\n" +
        "1. numbered item\n" +
        "[t](https://example.invalid/x) and [ref][id] and [^n] note\n" +
        "![alt](missing.png)\n" +
        "line one<br>line two\n" +
        "| alpha | beta |\n" +
        "| --- | --- |\n" +
        "| one | two |\n" +
        "after table\n" +
        "---\n" +
        "[id]: https://example.invalid/def\n" +
        "[^n]: note text\n";

    // Markup characters. The generated document above contains them only as markup, so a
    // word range that holds one came from a marker and not from the text.
    const string MarkupChars = "*#>|";

    internal sealed class Tally {
        internal int SeekStops, SeekInside, WalkStops, WalkInside, BeforePrefix;
        internal int WordRanges, WordMarked, Skipped;
        internal readonly List<string> Samples = new List<string>();
        internal void Note(string text) { if (Samples.Count < 10) Samples.Add(text); }
        internal string Line() {
            return "seek stops=" + SeekStops + " inside=" + SeekInside + ", walk stops=" + WalkStops +
                " inside=" + WalkInside + ", before prefix=" + BeforePrefix + ", words=" + WordRanges +
                " with markup=" + WordMarked + ", skipped lines=" + Skipped;
        }
    }

    internal static int Run(string outDir) {
        string dir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();
        report.Append("# NoRevealProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
        bool all = true;
        int exit = 0;
        Application app = null;
        bool ownApp = false;
        SourceEditor editor = null;
        MarkdownLivePreview.Session session = null;
        Window window = null;
        try {
            app = Application.Current;
            if (app == null) {
                app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                ownApp = true;
            }
            editor = new SourceEditor {
                FontFamily=new FontFamily("Malgun Gothic"), FontSize=16, WordWrap=true,
                Background=Brushes.White, Foreground=Brushes.Black
            };
            editor.TextArea.TextView.LineHeight = double.NaN;
            editor.Text = DocumentText;
            var settings = new MarkdownLivePreview.Settings {
                FontSize=16, Family="Malgun Gothic", LinePercent=150, Dark=false,
                WordWrap=true, BaseDirectory=dir
            };
            session = MarkdownLivePreview.Attach(editor, settings);
            window = new Window {
                Left=-20000, Top=0, Width=900, Height=1100, ShowInTaskbar=false,
                ShowActivated=false, WindowStyle=WindowStyle.None, Content=editor
            };
            window.Show();
            Pump(editor);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            Pump(editor);

            // Baseline: the setting off, i.e. the caret line is revealed and its markers are
            // ordinary text characters the caret can sit between.
            Tally off = Measure(editor, session);
            report.Append("- OFF ").Append(off.Line()).Append('\n');
            AppendSamples(report, off);

            // The setting on: every line stays formatted.
            settings.HideMarkers = true;
            session.Update(settings);
            Pump(editor);
            Tally on = Measure(editor, session);
            report.Append("- ON  ").Append(on.Line()).Append('\n');
            AppendSamples(report, on);

            // The probe must be able to see the condition it forbids: with the setting off the
            // marker characters are reachable, so a zero there would mean nothing was measured.
            Check(ref all, report, "off baseline reaches marker interiors", off.SeekInside > 0 || off.WalkInside > 0,
                off.Line());
            Check(ref all, report, "on: no seek stop inside a hidden marker", on.SeekInside == 0, on.Line());
            Check(ref all, report, "on: no key walk stop inside a hidden marker", on.WalkInside == 0, on.Line());
            Check(ref all, report, "on: Home/End never before a hidden prefix", on.BeforePrefix == 0, on.Line());
            Check(ref all, report, "on: double-click words carry no markup", on.WordMarked == 0,
                "checked=" + on.WordRanges + " marked=" + on.WordMarked);

            // C1b-overlap-2: a hidden run draws zero width, so its two visual columns name one
            // spot. The caret after the leading ** is before 굵; four Rights are 굵, 게, space, 기,
            // and the hidden * between the space and 기 must not cost a fifth press. The two
            // Lefts back test the mirror: one visible character per press, the hidden * skipped.
            editor.Text = "**굵게 *기울임* 굵게**\n";
            editor.Select(2, 0);
            Pump(editor);
            for (int step = 0; step < 4; step++) Press(editor, EditingCommands.MoveRightByCharacter);
            int afterItalic = editor.CaretOffset;
            Press(editor, EditingCommands.MoveLeftByCharacter);
            int beforeItalic = editor.CaretOffset;
            Press(editor, EditingCommands.MoveLeftByCharacter);
            int beforeSpace = editor.CaretOffset;
            Check(ref all, report, "basic caret: Right x4 crosses a hidden opener", afterItalic == 7,
                "caret=" + afterItalic + " expected 7 (after 기), text='" + Flat(editor.Text) + "'");
            // Left crosses one visible character too: the second press passes the hidden opener
            // and the space it sits on, so it reaches 4 (before the space). The key path adds that
            // step (the session's HiddenRunLeft key handler); the engine's own stops are
            // unchanged, so the host's caret snapping still sees the run's start column.
            Check(ref all, report, "basic caret: Left from after the italic's first syllable",
                beforeItalic == 6 && beforeSpace == 4,
                "caret=" + beforeItalic + " expected 6, then " + beforeSpace + " expected 4, text='" + Flat(editor.Text) + "'");
            // Shift+Right shares that movement path, so the selection also extends by visible
            // characters: four presses cover 굵, 게, space and 기 (the hidden * is inside the range
            // but is not a stop the key spends a press on).
            editor.Select(2, 0);
            Pump(editor);
            for (int step = 0; step < 4; step++) Press(editor, EditingCommands.SelectRightByCharacter);
            Check(ref all, report, "basic caret: Shift+Right extends by visible characters",
                editor.SelectionStart == 2 && editor.SelectionLength == 5,
                "selection=" + editor.SelectionStart + "," + editor.SelectionLength + " expected 2,5, text='" + Flat(editor.Text) + "'");
            // Shift+Left follows the same rule from the same positions: from offset 7 two presses
            // cover 기 and the space, with the hidden * inside the range (selection 4..7).
            editor.Select(7, 0);
            Pump(editor);
            Press(editor, EditingCommands.SelectLeftByCharacter);
            Press(editor, EditingCommands.SelectLeftByCharacter);
            Check(ref all, report, "basic caret: Shift+Left extends by visible characters",
                editor.SelectionStart == 4 && editor.SelectionLength == 3,
                "selection=" + editor.SelectionStart + "," + editor.SelectionLength + " expected 4,3, text='" + Flat(editor.Text) + "'");
            editor.Select(0, 0);
            Pump(editor);

            // GitHub alerts / Obsidian callouts: the marker is hidden on screen only, the quote's lines
            // carry the type, the first line shows the icon and title.
            AlertChecks(ref all, report, editor, session);
            editor.Select(0, 0);
            Pump(editor);

            // A quote line indented to an item's content column continues the item's quote: same bar x,
            // same text x, the list stays open (basic and live).
            ListQuoteChecks(ref all, report, editor, session, settings);
            // An alert opened inside an item colours the item's later quote lines; a marker on a joined line is plain text;
            // a setext heading in an item keeps the list open (basic and live).
            ItemAlertChecks(ref all, report, editor, session, settings);
            editor.Select(0, 0);
            Pump(editor);

            // The preference is the only way in (there is no menu item yet): a default file is
            // off and writes no attribute, a saved one round-trips.
            var defaults = new ViewPreferences();
            string defaultXml = defaults.Serialize();
            string savedXml = new ViewPreferences { HideMarkers=true }.Serialize();
            string settingsPath = Path.Combine(dir, "noreveal-settings.xml");
            File.WriteAllText(settingsPath, savedXml, new UTF8Encoding(false));
            ViewPreferences reloaded = ViewPreferences.Load(settingsPath);
            Check(ref all, report, "preference liveHideMarkers default off and saved",
                !defaults.HideMarkers && defaultXml.IndexOf("liveHideMarkers", StringComparison.Ordinal) < 0 &&
                savedXml.IndexOf("liveHideMarkers=\"true\"", StringComparison.Ordinal) >= 0 && reloaded.HideMarkers,
                "default=" + defaults.HideMarkers + " saved=" + reloaded.HideMarkers);

            // The reader's old 8192-character limit reset every setting when ten long recent paths
            // pushed the file past it; the limit is now 65536 and a stored path is capped at 520
            // characters, so a long recent list can no longer grow the file past the reader.
            var longRecent = new List<string>();
            for (int i = 0; i < 10; i++) longRecent.Add(Path.Combine(dir, new string('r', 760) + i + ".md"));
            string capXml = new ViewPreferences { Recent = longRecent }.Serialize();
            Check(ref all, report, "settings drop a recent path too long to store",
                capXml.IndexOf("Recent", StringComparison.Ordinal) < 0 && capXml.Length < 65536,
                "recent tags=" + (capXml.IndexOf("Recent", StringComparison.Ordinal) >= 0) + " length=" + capXml.Length);
            var builder = new StringBuilder("<MDNote font=\"Consolas\" size=\"20\" dark=\"true\" linePercent=\"150\" customLinePercent=\"175\" language=\"ko\" liveMode=\"true\">");
            for (int i = 0; i < 10; i++) builder.Append("<Recent>").Append(Path.Combine(dir, new string('q', 900) + i + ".md")).Append("</Recent>");
            builder.Append("</MDNote>");
            string bigPath = Path.Combine(dir, "big-recent-settings.xml");
            File.WriteAllText(bigPath, builder.ToString(), new UTF8Encoding(false));
            bool unreadable;
            ViewPreferences big = ViewPreferences.Load(bigPath, out unreadable);
            Check(ref all, report, "settings beyond the old 8192 limit still load the other values",
                builder.Length > 8192 && !unreadable && big.Dark && big.Family == "Consolas" && big.Size == 20 && big.Recent.Count == 0,
                "xml=" + builder.Length + " unreadable=" + unreadable + " dark=" + big.Dark + " font=" + big.Family + " size=" + big.Size + " recent=" + big.Recent.Count);
            string brokenPath = Path.Combine(dir, "broken-settings.xml");
            File.WriteAllText(brokenPath, "<MDNote", new UTF8Encoding(false));
            ViewPreferences broken = ViewPreferences.Load(brokenPath, out unreadable);
            Check(ref all, report, "an unparsable settings file is reported so it is kept as a .bak",
                unreadable && broken.Family == "Malgun Gothic" && broken.Size == 16 && !broken.Dark,
                "unreadable=" + unreadable + " font=" + broken.Family + " size=" + broken.Size);
            string goodA = Path.Combine(dir, "recent-a.md"), goodB = Path.Combine(dir, "recent-b.md");
            string badRecentPath = Path.Combine(dir, "bad-recent-settings.xml");
            File.WriteAllText(badRecentPath, "<MDNote font=\"Consolas\" size=\"20\" dark=\"true\" language=\"ko\"><Recent>" + goodA +
                "</Recent><Recent>C:\\bad|name.md</Recent><Recent>" + goodB + "</Recent></MDNote>", new UTF8Encoding(false));
            ViewPreferences badRecent = ViewPreferences.Load(badRecentPath, out unreadable);
            Check(ref all, report, "an invalid recent path skips only that entry",
                !unreadable && badRecent.Dark && badRecent.Family == "Consolas" && badRecent.Size == 20 &&
                badRecent.Recent.Count == 2 && badRecent.Recent[0] == goodA && badRecent.Recent[1] == goodB,
                "unreadable=" + unreadable + " dark=" + badRecent.Dark + " font=" + badRecent.Family + " recent=" + String.Join("|", badRecent.Recent.ToArray()));

            // A table cell draws its picture as one object position of the cell text: the row
            // stays formatted, the picture is scaled to the cell width (never wider than it),
            // and the "![alt](src)" source behind it is untouched. An image that cannot be
            // decoded keeps the source text, so the alt text is still there to be read.
            string cellImage = Path.Combine(dir, "gaps-cell.png");
            WriteProbePng(cellImage, 96, 64);
            string cellText = "| left | right |\n| --- | --- |\n| one | ![shot](gaps-cell.png) |\ntail\n";
            editor.Text = cellText;
            editor.TextArea.Caret.Line = 4;
            PumpImages(editor);
            DocumentLine cellRowLine = editor.Document.GetLineByNumber(3);
            VisualLine cellVisual = editor.TextArea.TextView.GetVisualLine(3);
            MarkdownLivePreview.TableRowElement cellRow = RowElement(cellVisual);
            bool aFormatted = cellRow != null && !session.Raw(cellRowLine);
            bool aCellImage = cellRow != null && cellRow.CellHasImage(1);
            double cellRoom = cellRow == null || cellRow.Row.Widths.Length < 2 ? 0 : cellRow.Row.Widths[1] - cellRow.Row.Padding * 2;
            double drawnWidth = MarkdownLivePreview.DiagImageWidth, drawnHeight = MarkdownLivePreview.DiagImageHeight;
            bool aPinned = drawnWidth > 1 && drawnWidth <= cellRoom + 0.5 && drawnHeight > 1;
            bool aTall = cellVisual != null && cellVisual.Height > 40;
            bool aText = editor.Document.Text == cellText;
            Check(ref all, report, "A table cell image draws inside its cell",
                aFormatted && aCellImage && aPinned && aTall && aText,
                "formatted=" + aFormatted + ", image=" + aCellImage + ", drawn=" + Num(drawnWidth) + "x" + Num(drawnHeight) +
                ", room=" + Num(cellRoom) + ", row height=" + Num(cellVisual == null ? 0 : cellVisual.Height) + ", text=" + aText);
            // The caret row follows the same reveal rule as the rest of its markup: with the
            // no-reveal mode on the cell keeps its picture, and with the setting off the row
            // is raw and shows the source instead.
            editor.TextArea.Caret.Line = 3;
            Pump(editor);
            VisualLine caretVisual = editor.TextArea.TextView.GetVisualLine(3);
            MarkdownLivePreview.TableRowElement caretRow = RowElement(caretVisual);
            bool aCaretNoReveal = !session.Raw(editor.Document.GetLineByNumber(3)) && caretRow != null &&
                caretRow.CellHasImage(1) && editor.Document.Text == cellText;
            settings.HideMarkers = false;
            session.Update(settings);
            editor.TextArea.Caret.Line = 3;
            Pump(editor);
            VisualLine rawVisual = editor.TextArea.TextView.GetVisualLine(3);
            MarkdownLivePreview.TableRowElement rawRow = RowElement(rawVisual);
            string rawGlyphs = rawVisual == null ? "-" : Glyphs(rawVisual);
            bool aCaretRaw = session.Raw(editor.Document.GetLineByNumber(3)) && rawRow != null && !rawRow.CellHasImage(1) &&
                rawGlyphs.IndexOf("![shot]", StringComparison.Ordinal) >= 0 && editor.Document.Text == cellText;
            settings.HideMarkers = true;
            session.Update(settings);
            Pump(editor);
            Check(ref all, report, "A caret row follows the reveal rule for the cell image", aCaretNoReveal && aCaretRaw,
                "no-reveal=" + aCaretNoReveal + ", raw=" + aCaretRaw + ", glyphs=" + rawGlyphs);
            string missingCell = "| left | right |\n| --- | --- |\n| one | ![gone](nope.png) |\ntail\n";
            editor.Text = missingCell;
            editor.TextArea.Caret.Line = 4;
            Pump(editor);
            VisualLine missingVisual = editor.TextArea.TextView.GetVisualLine(3);
            MarkdownLivePreview.TableRowElement missingRow = RowElement(missingVisual);
            string missingGlyphs = missingVisual == null ? "-" : Glyphs(missingVisual);
            bool aMissing = missingRow != null && !missingRow.CellHasImage(1) &&
                missingGlyphs.IndexOf("![gone]", StringComparison.Ordinal) >= 0 && editor.Document.Text == missingCell;
            Check(ref all, report, "A table cell image that fails keeps the alt source", aMissing,
                "row=" + (missingRow != null) + ", glyphs=" + missingGlyphs);

            // A reference definition line is the basic view's hidden line: with the no-reveal
            // mode on and the caret elsewhere it takes no height and draws nothing, and the
            // caret line brings the grey source back. The setting off keeps it as it was.
            string refText = "# title\n\nsee [k][id] here\n\n[id]: https://example.invalid/def \"t\"\n\nafter\n";
            editor.Text = refText;
            editor.TextArea.Caret.Line = 1;
            Pump(editor);
            Pump(editor);
            MarkdownLivePreview.LineInfo refInfo = session.Info(editor.Document.GetLineByNumber(5));
            VisualLine refVisual = editor.TextArea.TextView.GetVisualLine(5);
            double refHiddenHeight = refVisual == null ? -1 : refVisual.Height;
            string refHiddenGlyphs = Glyphs(refVisual);
            bool refOwnLine = OwnVisualLine(editor.TextArea.TextView, 5);
            bool bHidden = refInfo.RefDefinition && !refOwnLine &&
                refHiddenGlyphs.IndexOf("example.invalid/def", StringComparison.Ordinal) < 0;
            editor.TextArea.Caret.Line = 5;
            Pump(editor);
            VisualLine refShown = editor.TextArea.TextView.GetVisualLine(5);
            double refShownHeight = refShown == null ? -1 : refShown.Height;
            string refShownGlyphs = Glyphs(refShown);
            bool bShown = OwnVisualLine(editor.TextArea.TextView, 5) && refShown != null && refShownHeight > 5 &&
                refShownGlyphs.IndexOf("example.invalid/def", StringComparison.Ordinal) >= 0;
            settings.HideMarkers = false;
            session.Update(settings);
            editor.TextArea.Caret.Line = 1;
            Pump(editor);
            VisualLine refPlain = editor.TextArea.TextView.GetVisualLine(5);
            bool bSettingOff = refPlain != null && refPlain.Height > 5 && OwnVisualLine(editor.TextArea.TextView, 5) &&
                Glyphs(refPlain).IndexOf("example.invalid/def", StringComparison.Ordinal) >= 0;
            settings.HideMarkers = true;
            session.Update(settings);
            Pump(editor);
            Check(ref all, report, "B reference definition line folds unless the caret is on it",
                bHidden && bShown && bSettingOff && editor.Document.Text == refText,
                "hidden=" + bHidden + "(" + (refVisual == null ? "null" : refVisual.FirstDocumentLine.LineNumber + ".." +
                refVisual.LastDocumentLine.LineNumber) + ", " + Num(refHiddenHeight) + ", '" + refHiddenGlyphs + "') shown=" + bShown +
                "(" + Num(refShownHeight) + ") off=" + bSettingOff + " text=" + (editor.Document.Text == refText));

            // Stage 3d: an Alt+drag rectangle selection would need every line's own segment
            // widened to stay whole, so rectangle selection is turned off while markers are
            // hidden and comes back with the setting off.
            settings.HideMarkers = false;
            session.Update(settings);
            Pump(editor);
            bool rectangleOffSetting = editor.Options.EnableRectangularSelection;
            settings.HideMarkers = true;
            session.Update(settings);
            Pump(editor);
            Check(ref all, report, "rectangle selection stays on with the setting off and off with it on",
                rectangleOffSetting && !editor.Options.EnableRectangularSelection,
                "off=" + rectangleOffSetting + " on=" + editor.Options.EnableRectangularSelection);

            // A rectangle made while the setting was off becomes an ordinary selection, and its
            // two endpoints then follow the same widening rule as any other selection.
            settings.HideMarkers = false;
            session.Update(settings);
            Pump(editor);
            editor.Text = "a **bold** b\nc **two** d";
            Pump(editor);
            editor.ScrollTo(1, 0);
            Pump(editor);
            // Reveal both lines first: the rectangle's positions are visual columns, and only
            // the caret/selection lines carry their markers as real characters with the
            // setting off. A whole-document selection keeps them laid out that way.
            editor.Select(0, editor.Document.TextLength);
            Pump(editor);
            int rectStart = -1, rectEnd = -1;
            try {
                // Both endpoints sit inside the second `*` of an opening `**` pair: line 1
                // widens 3 -> 2, line 2 widens 16 -> 17 (the marker's end).
                editor.TextArea.Selection = new ICSharpCode.AvalonEdit.Editing.RectangleSelection(editor.TextArea,
                    new ICSharpCode.AvalonEdit.TextViewPosition(1, 4), new ICSharpCode.AvalonEdit.TextViewPosition(2, 4));
                ISegment segment = editor.TextArea.Selection.SurroundingSegment;
                if (segment != null) { rectStart = segment.Offset; rectEnd = segment.EndOffset; }
            } catch (Exception ex) { report.Append("FAIL rectangle construction threw ").Append(ex.GetType().Name).Append('\n'); all = false; }
            settings.HideMarkers = true;
            session.Update(settings);
            Pump(editor);
            Check(ref all, report, "rectangle selection becomes a plain widened selection",
                !(editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) &&
                editor.SelectionStart == 2 && editor.SelectionLength == 15,
                "type=" + editor.TextArea.Selection.GetType().Name + " start=" + editor.SelectionStart + " length=" + editor.SelectionLength +
                " rect=" + rectStart + ".." + rectEnd);

            // Unselected emphasis/code markers are transparent to character deletion; a
            // structural marker/tag/url still deletes as one unit. 2.3.1 (D1): replacing a
            // selection changes only the characters the reader selected; the markers it cut off
            // are written back next to the new text. A selection of only hidden markers therefore
            // changes nothing, and typing over one keeps the pair around the typed text.
            EditCase(ref all, report, editor, session, "backspace after opening ** deletes visible space", "a **bold** b", 4, KeyAction.Backspace, "a**bold** b");
            EditCase(ref all, report, editor, session, "delete before closing ** deletes visible space", "a **bold** b", 8, KeyAction.Delete, "a **bold**b");
            HiddenBoundaryCases(ref all, report, editor, session);
            EditCase(ref all, report, editor, session, "backspace after ## un-formats", "## title", 3, KeyAction.Backspace, "title");
            EditCase(ref all, report, editor, session, "backspace after > removes the prefix", "> quoted", 2, KeyAction.Backspace, "quoted");
            EditCase(ref all, report, editor, session, "backspace after <br> removes the tag", "x<br>y", 5, KeyAction.Backspace, "xy");
            EditCase(ref all, report, editor, session, "backspace after an image removes it whole", "![alt](missing.png)", 18, KeyAction.Backspace, "");
            EditCase(ref all, report, editor, session, "backspace after a link target takes the label character and the emptied link", "[t](https://x)", 14, KeyAction.Backspace, "");
            EditCase(ref all, report, editor, session, "backspace over hidden markers only deletes nothing", "a **bold** b", -8, KeyAction.Backspace, "a **bold** b");
            EditCase(ref all, report, editor, session, "backspace inside text stays one char", "a **bold** b", 6, KeyAction.Backspace, "a **bld** b");
            EditCase(ref all, report, editor, session, "typing over hidden markers only keeps the pair around the typed text", "a **bold** b", -8, KeyAction.Type, "a **boldX** b");
            EditCase(ref all, report, editor, session, "typing inside styled text replaces one char", "a **bold** b", -4, KeyAction.Type, "a **Xold** b");

            // b55: with the markers hidden, the caret at the text start of a line whose text opens
            // with an inline pair ("- **item**") draws on the same spot as the structural prefix's
            // end. A Backspace there is the line's own marker rule, not the pair's: the bullet, the
            // heading mark, the quote level or the task box goes and the text keeps its bold. Both
            // offsets that draw on that spot are the same case - the prefix's end and the far side
            // of the opening marker - and a plain line is the reference result.
            string[] leadLines = {
                "- **목록굵게** 항목", "2", "4", "**목록굵게** 항목",
                "# **제목**", "2", "4", "**제목**",
                "> **인용**", "2", "4", "**인용**",
                "- [ ] **할 일**", "6", "8", "**할 일**",
                "- 항목", "2", "2", "항목",
                "# 제목", "2", "2", "제목",
                "> 인용", "2", "2", "인용",
                "- [ ] 할 일", "6", "6", "할 일"
            };
            for (int i = 0; i < leadLines.Length; i += 4) {
                string leadText = leadLines[i];
                int leadEnd = Int32.Parse(leadLines[i + 1], CultureInfo.InvariantCulture);
                int afterMarker = Int32.Parse(leadLines[i + 2], CultureInfo.InvariantCulture);
                EditCase(ref all, report, editor, session, "backspace at the text start of '" + leadText + "'",
                    leadText, leadEnd, KeyAction.Backspace, leadLines[i + 3]);
                if (afterMarker != leadEnd) {
                    EditCase(ref all, report, editor, session, "backspace past the opening marker of '" + leadText + "'",
                        leadText, afterMarker, KeyAction.Backspace, leadLines[i + 3]);
                }
            }
            // The hidden-run rule is what the hidden markers are: with them shown they are real
            // characters, so the same caret offset takes the character it sits after.
            settings.HideMarkers = false;
            session.Update(settings);
            Pump(editor);
            EditCase(ref all, report, editor, session, "backspace past a shown ** takes one character",
                "- **abc**", 4, KeyAction.Backspace, "- *abc**");
            settings.HideMarkers = true;
            session.Update(settings);
            Pump(editor);

            // Deleting the whole inner text of an emphasis, strike or code pair takes the pair
            // with it (the no-reveal view would otherwise draw a bare "****"), in one undo step.
            // A typed replacement over the same selection keeps the pair.
            PairShellCase(ref all, report, editor, "backspace over the whole inner text of ** removes the pair",
                "본문 **굵게** 글자", 5, 2, KeyAction.Backspace, "본문  글자");
            PairShellCase(ref all, report, editor, "delete over the whole inner text of ** removes the pair",
                "본문 **굵게** 글자", 5, 2, KeyAction.Delete, "본문  글자");
            PairShellCase(ref all, report, editor, "backspace over the whole inner text of ~~ removes the pair",
                "a ~~지움~~ b", 4, 2, KeyAction.Backspace, "a  b");
            PairShellCase(ref all, report, editor, "delete over the whole inner text of `` removes the pair",
                "x `코드` y", 3, 2, KeyAction.Delete, "x  y");
            PairShellCase(ref all, report, editor, "typing over the whole inner text keeps the ** pair",
                "본문 **굵게** 글자", 5, 2, KeyAction.Type, "본문 **X** 글자");
            PairShellCase(ref all, report, editor, "typing over the whole inner text keeps the `` pair",
                "x `코드` y", 3, 2, KeyAction.Type, "x `X` y");
            WordMarkerCases(ref all, report, editor, session);

            // Stage 3d: a multi-line paste follows the single-line rule. Both endpoints that sit
            // inside a marker (or the last line's hidden prefix) are widened, so no half marker
            // survives the edit.
            PasteCase(ref all, report, editor, "multi-line paste over partial markers widens both ends",
                "a **bold** b\nc **two** d", 3, 18, "X", "a X d");
            PasteCase(ref all, report, editor, "multi-line paste ending inside a hidden prefix drops it whole",
                "alpha\n## title", 2, 6, "X", "alXtitle");
            PasteCase(ref all, report, editor, "multi-line paste without markup is unchanged",
                "one\ntwo", 1, 5, "X", "oXo");

            // A caret that sits inside a marker when the setting turns on (the offset was set
            // while markers were visible) would split it; the paste moves to the nearest edge.
            settings.HideMarkers = false;
            session.Update(settings);
            Pump(editor);
            editor.Text = "a **bold** b";
            Pump(editor);
            editor.TextArea.Caret.Offset = 3;
            Pump(editor);
            settings.HideMarkers = true;
            session.Update(settings);
            Pump(editor);
            bool caretInside = editor.CaretOffset == 3;
            bool pasted = SetClipboard("X");
            if (pasted) {
                ApplicationCommands.Paste.Execute(null, editor.TextArea);
                Pump(editor);
            }
            Check(ref all, report, "paste at a caret inside a hidden marker keeps it whole",
                pasted && editor.Document.Text == "a X**bold** b",
                "text='" + editor.Document.Text + "' caret was inside=" + caretInside + " clipboard=" + pasted);

            // Stage 3d regression found by the setting-ON probe run: a table row's leading
            // pipes are not a hidden line prefix, so the caret snap no longer pushes an empty
            // first cell's caret past its own pipe into the next cell.
            editor.Text = "before\n\n| Left heading | Center heading |\n| :--- | :---: |\n| alpha | |\n| | middle |\n\nafter\n";
            Pump(editor);
            editor.ScrollTo(1, 0);
            Pump(editor);
            int emptyCell = -1;
            string emptyDetail = TableCellClick(editor, session, 6, 0, out emptyCell);
            Check(ref all, report, "empty first cell keeps the caret in its cell", emptyCell == 2,
                "offset=" + emptyCell + " " + emptyDetail);

            TableGapCases(ref all, report, editor, session);
            DragMoveCases(ref all, report);
            PasteAndWordCases(ref all, report);

            FixedFindings(ref all, report, editor, session, settings, dir);
            VisibleSearchChecks(ref all, report, dir);
            ReaderUndoChecks(ref all, report);

            report.Append("\nNotes:\n");
            report.Append("- highlight (==text==) is not a live syntax: MarkdownLivePreview has no highlight\n");
            report.Append("  style, so the document uses a <span style=\"color:...\"> span for the same hidden tags.\n");
            report.Append("- lines whose markup covers the whole line (rule, table delimiter, setext underline)\n");
            report.Append("  have no visible character and are left out of the caret walk (").Append(on.Skipped + " lines).\n");
            report.Append("\nRules: a selection follows the single-line widening rule at both ends however many\n");
            report.Append("lines it spans, so a multi-line paste or delete never leaves half a marker or half a\n");
            report.Append("hidden line prefix; a caret inside a marker moves to the nearest edge before a paste;\n");
            report.Append("and Alt+drag rectangle selection is off while markers are hidden (a rectangle made\n");
            report.Append("earlier becomes an ordinary selection that follows the same rule).\n");
        } catch (Exception ex) {
            exit = 2;
            all = false;
            report.Append("FAIL exception ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            report.Append(ex.StackTrace).Append('\n');
        } finally {
            if (session != null) session.Dispose();
            if (window != null) window.Close();
            if (exit == 0 && !all) exit = 1;
            report.Append("\nResult: ").Append(exit == 0 ? "PASS" : "FAIL").Append('\n');
            try {
                File.WriteAllText(Path.Combine(dir, "noreveal-probe.txt"), report.ToString(), new UTF8Encoding(false));
                string pass = Path.Combine(dir, "noreveal-probe-PASS.txt");
                if (exit == 0) File.WriteAllText(pass, "PASS\n", new UTF8Encoding(false));
                else if (File.Exists(pass)) File.Delete(pass);
            } catch (Exception) {
                exit = 2;
            }
            if (ownApp && app != null) {
                try { app.Shutdown(); }
                catch (InvalidOperationException) { }
            }
        }
        Trace(report.ToString());
        return exit;
    }

    // fix13: the first text typed on the empty line directly under a table row (or directly above
    // a header row) writes the blank separator line in the same document update as the text, so
    // the table keeps its shape and one undo takes the newline and the text back together. Input
    // goes through the same TextArea path a key takes; the IME commit runs the editor's simulated
    // composition the way ImeProbe does. NoRevealProbe has no window, so the deltas the window
    // feeds to its history are recorded here to measure the undo step.
    static void TableGapCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session) {
        report.Append("\n## fix13 table gap typing\n");
        DocumentHistory history = new DocumentHistory();
        bool record = true;
        editor.ContentDelta += delegate(object sender, DocumentChangeEventArgs change) {
            if (record) history.RecordDelta(change.Offset, change.RemovedText.Text, change.InsertedText.Text);
        };
        const string Below = "before\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\n\nafter\n";
        const string BelowTyped = "before\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\n\nk\nafter\n";
        const string Above = "before\n\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\ntail\n";
        const string AboveTyped = "before\n\nk\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\ntail\n";

        editor.Text = Below; Pump(editor);
        int blank = editor.Document.GetLineByNumber(6).Offset;
        editor.Select(blank, 0); Pump(editor);
        history.Clear();
        editor.TextArea.PerformTextInput("k"); Pump(editor);
        Check(ref all, report, "typing under a table keeps one blank line",
            editor.Document.Text == BelowTyped && editor.CaretOffset == blank + 2,
            "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset + "/" + (blank + 2));
        record = false;
        bool undone = history.ApplySource(false, editor);
        record = true;
        Pump(editor);
        Check(ref all, report, "one undo takes back the newline and the typed text",
            undone && editor.Document.Text == Below, "undone=" + undone + " text=[" + Flat(editor.Document.Text) + "]");

        editor.Text = Above; Pump(editor);
        int aboveLine = editor.Document.GetLineByNumber(3).Offset;
        editor.Select(aboveLine, 0); Pump(editor);
        history.Clear();
        editor.TextArea.PerformTextInput("k"); Pump(editor);
        Check(ref all, report, "typing above a table keeps one blank line",
            editor.Document.Text == AboveTyped && editor.CaretOffset == aboveLine + 1,
            "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset + "/" + (aboveLine + 1));

        editor.Text = Below; Pump(editor);
        blank = editor.Document.GetLineByNumber(6).Offset;
        editor.Select(blank, 0); Pump(editor);
        history.Clear();
        editor.SimulateImeCommit(1);
        editor.TextArea.PerformTextInput("한"); Pump(editor);
        editor.ResetCompositionSimulation();
        string imeTyped = BelowTyped.Replace("\nk\n", "\n한\n");
        Check(ref all, report, "an IME commit on that line keeps the blank line",
            editor.Document.Text == imeTyped && editor.CaretOffset == blank + 2 && !editor.ImeBusy,
            "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset + "/" + (blank + 2) + " busy=" + editor.ImeBusy);

        // A cell is ordinary editing: no newline is written anywhere.
        editor.Text = Below; Pump(editor);
        var row = editor.Document.GetLineByNumber(5);
        var rowInfo = session.Info(row);
        editor.Select(row.Offset + rowInfo.Cells[0].Start + 2, 0); Pump(editor);
        history.Clear();
        editor.TextArea.PerformTextInput("x"); Pump(editor);
        Check(ref all, report, "typing inside a cell writes no newline",
            editor.Document.Text == Below.Replace("| c1 |", "| c1x |") && editor.Document.LineCount == 8,
            "text=[" + Flat(editor.Document.Text) + "] lines=" + editor.Document.LineCount);
    }

    // The Enter key as a key press: the tunnelling PreviewKeyDown reaches the editor before the
    // TextArea; a key nobody handled becomes AvalonEdit's own newline text input.
    static bool FenceProbeEnter(SourceEditor editor) {
        PresentationSource source = PresentationSource.FromVisual(editor);
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter);
        args.RoutedEvent = Keyboard.PreviewKeyDownEvent;
        editor.TextArea.RaiseEvent(args);
        if (!args.Handled) editor.TextArea.PerformTextInput("\n");
        Pump(editor);
        return args.Handled;
    }
    static void FenceProbeType(SourceEditor editor, string text) {
        for (int i = 0; i < text.Length; i++) { editor.TextArea.PerformTextInput(text.Substring(i, 1)); Pump(editor); }
    }
    static int FenceProbeCount(string text, string fence) {
        int count = 0;
        foreach (string line in text.Replace("\r", "").Split('\n')) if (line.TrimStart(' ').StartsWith(fence, StringComparison.Ordinal)) count++;
        return count;
    }
    // 11-05 user decision: typing "```" (and the info string) writes nothing extra and keeps the
    // caret on that line in both views; Enter at the end of an unclosed opening fence writes the
    // empty body line and the closing fence in one update (one undo), Backspace in that empty
    // block takes them back.
    // Run from --livepreview-probe (no clipboard there), with both view modes.
    internal static void FenceEnterCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session, string mode) {
        report.Append("\n## fence Enter (").Append(mode).Append(")\n");
        DocumentHistory history = new DocumentHistory();
        bool record = true;
        EventHandler<DocumentChangeEventArgs> recorder = delegate(object sender, DocumentChangeEventArgs change) {
            if (record) history.RecordDelta(change.Offset, change.RemovedText.Text, change.InsertedText.Text);
        };
        editor.ContentDelta += recorder;
        try {
            string p = mode + ": ";
            editor.Text = "hello\n"; Pump(editor);
            editor.Select(editor.Document.TextLength, 0); Pump(editor);
            FenceProbeType(editor, "```");
            DocumentLine fenceLine = editor.Document.GetLineByNumber(2);
            Check(ref all, report, p + "typed ``` writes nothing extra and keeps the caret on its line",
                editor.Document.Text == "hello\n```" && editor.CaretOffset == 9 && session.Raw(fenceLine),
                "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset + " raw=" + session.Raw(fenceLine));
            FenceProbeType(editor, "python");
            Check(ref all, report, p + "the info string goes on the fence line",
                editor.Document.Text == "hello\n```python" && editor.CaretOffset == 15,
                "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);
            bool handled = FenceProbeEnter(editor);
            Check(ref all, report, p + "Enter after ```python writes the empty block, caret on the body",
                handled && editor.Document.Text == "hello\n```python\n\n```" && editor.CaretOffset == 16,
                "handled=" + handled + " text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);
            FenceProbeType(editor, "abc");
            Check(ref all, report, p + "text typed next lands inside the block",
                editor.Document.Text == "hello\n```python\nabc\n```" && editor.CaretOffset == 19,
                "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);

            // One undo gives back exactly the opening line, caret at its end.
            editor.Text = "hello\n```python"; Pump(editor);
            editor.Select(editor.Document.TextLength, 0); Pump(editor);
            history.Clear();
            FenceProbeEnter(editor);
            record = false;
            bool undone = history.ApplySource(false, editor);
            record = true;
            Pump(editor);
            Check(ref all, report, p + "one undo restores the ```python line, caret at its end",
                undone && editor.Document.Text == "hello\n```python" && editor.CaretOffset == 15,
                "undone=" + undone + " text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);

            editor.Text = "~~~"; Pump(editor);
            editor.Select(3, 0); Pump(editor);
            FenceProbeEnter(editor);
            Check(ref all, report, p + "Enter after ~~~ writes a tilde block",
                editor.Document.Text == "~~~\n\n~~~" && editor.CaretOffset == 4,
                "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);

            editor.Text = "a\r\n  ````js"; Pump(editor);
            editor.Select(editor.Document.TextLength, 0); Pump(editor);
            FenceProbeEnter(editor);
            Check(ref all, report, p + "Enter keeps the indent, run length and CRLF",
                editor.Document.Text == "a\r\n  ````js\r\n\r\n  ````" && editor.CaretOffset == 13,
                "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);

            // The newline text path (an IME's Enter) takes the same rule.
            editor.Text = "```"; Pump(editor);
            editor.Select(3, 0); Pump(editor);
            editor.TextArea.PerformTextInput("\n"); Pump(editor);
            Check(ref all, report, p + "a newline text input after ``` writes the block",
                editor.Document.Text == "```\n\n```" && editor.CaretOffset == 4,
                "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);

            // A closing fence below: Enter is a plain line break (no second closer).
            // (The basic view moves a caret off a closed, hidden opening fence, so only the live
            // view can put the caret there.)
            editor.Text = "x\n```py\nmid\n```\nend"; Pump(editor);
            editor.Select(editor.Document.GetLineByNumber(2).EndOffset, 0); Pump(editor);
            int before = FenceProbeCount(editor.Document.Text, "```");
            int lines = editor.Document.LineCount;
            if (mode == "live") {
                handled = FenceProbeEnter(editor);
                Check(ref all, report, p + "Enter on an opening fence closed below is a plain newline",
                    !handled && FenceProbeCount(editor.Document.Text, "```") == before && editor.Document.LineCount == lines + 1,
                    "handled=" + handled + " text=[" + Flat(editor.Document.Text) + "]");
            }

            // Inside a code block a "```js" line is code: Enter is a plain newline there.
            editor.Text = "```\n```js\n```"; Pump(editor);
            editor.Select(editor.Document.GetLineByNumber(2).EndOffset, 0); Pump(editor);
            before = FenceProbeCount(editor.Document.Text, "```");
            handled = FenceProbeEnter(editor);
            Check(ref all, report, p + "Enter on ``` inside a code block is a plain newline",
                !handled && FenceProbeCount(editor.Document.Text, "```") == before && editor.Document.LineCount == 4,
                "handled=" + handled + " text=[" + Flat(editor.Document.Text) + "]");

            // A backtick in the info string is not a fence (CommonMark): no block.
            editor.Text = "```a`b"; Pump(editor);
            editor.Select(editor.Document.TextLength, 0); Pump(editor);
            handled = FenceProbeEnter(editor);
            Check(ref all, report, p + "Enter after ```a`b writes no block", !handled && editor.Document.Text.Replace("\r", "") == "```a`b\n",
                "handled=" + handled + " text=[" + Flat(editor.Document.Text) + "]");

            string tilde = "   ~~~~a`b  ";
            editor.Text = tilde; Pump(editor);
            editor.Select(tilde.Length, 0); Pump(editor);
            handled = FenceProbeEnter(editor);
            Check(ref all, report, p + "tilde info accepts a backtick and the closer omits info and trailing spaces",
                handled && editor.Document.Text == tilde + "\n\n   ~~~~" && editor.CaretOffset == tilde.Length + 1,
                "handled=" + handled + " text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);

            foreach (string prefix in new[] { "    ", "\t", "> ", "- " }) {
                string opener = prefix + "```js";
                editor.Text = opener; Pump(editor);
                editor.Select(opener.Length, 0); Pump(editor);
                handled = FenceProbeEnter(editor);
                Check(ref all, report, p + "no automatic closer after [" + Flat(opener) + "]",
                    !handled && editor.Document.LineCount == 2 && editor.Document.GetText(editor.Document.GetLineByNumber(1)) == opener,
                    "handled=" + handled + " text=[" + Flat(editor.Document.Text) + "]");
            }
            foreach (int at in new[] { 2, 5 }) {
                const string opener = "```python";
                editor.Text = opener; Pump(editor);
                editor.Select(at, 0); Pump(editor);
                handled = FenceProbeEnter(editor);
                Check(ref all, report, p + "Enter inside the opening line at " + at + " splits it without a closer",
                    !handled && editor.Document.Text.Replace("\r", "") == opener.Insert(at, "\n"),
                    "handled=" + handled + " text=[" + Flat(editor.Document.Text) + "]");
            }

            // Backspace on the empty body: in basic (HideMarkers) mode the single fence-pair rule
            // removes both hidden fence lines; in live mode it edits raw source (deletes only the
            // empty line break so the closing fence stays paired and never orphans the opener).
            editor.Text = "hello\n```python"; Pump(editor);
            editor.Select(editor.Document.TextLength, 0); Pump(editor);
            FenceProbeEnter(editor);
            history.Clear();
            Press(editor, EditingCommands.Backspace);
            if (session.Options.HideMarkers) {
                Check(ref all, report, p + "Backspace in the empty block removes both fences",
                    editor.Document.Text == "hello\n" && editor.CaretOffset == 6,
                    "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);
            } else {
                Check(ref all, report, p + "Backspace in the empty block deletes one newline and keeps closer",
                    editor.Document.Text == "hello\n```python\n```" && editor.CaretOffset == 15 && session.Raw(editor.Document.GetLineByNumber(2)),
                    "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);
                Press(editor, EditingCommands.Backspace);
                Check(ref all, report, p + "the next Backspace deletes one info character",
                    editor.Document.Text == "hello\n```pytho\n```" && editor.CaretOffset == 14,
                    "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);
            }
        } finally {
            editor.ContentDelta -= recorder;
        }
    }

    const BindingFlags ProbeMembers = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static FieldInfo ProbeRequireField(string name) { var field = typeof(MainWindow).GetField(name, ProbeMembers); if (field == null) throw new MissingMemberException("probe: MainWindow has no field '" + name + "'"); return field; }
    static PropertyInfo ProbeRequireProperty(string name) { var property = typeof(MainWindow).GetProperty(name, ProbeMembers); if (property == null) throw new MissingMemberException("probe: MainWindow has no property '" + name + "'"); return property; }
    static T ProbeField<T>(MainWindow window, string name) { return (T)ProbeRequireField(name).GetValue(window); }
    static void ProbeSet(MainWindow window, string name, object value) { ProbeRequireField(name).SetValue(window, value); }
    static T ProbeProp<T>(MainWindow window, string name) { return (T)ProbeRequireProperty(name).GetValue(window, null); }
    static T ProbeStatic<T>(string name) { return (T)ProbeRequireField(name).GetValue(null); }
    static void ProbeStaticSet(string name, object value) { ProbeRequireField(name).SetValue(null, value); }
    static object ProbeCall(MainWindow window, string name, params object[] args) { var method = typeof(MainWindow).GetMethod(name, ProbeMembers); if (method == null) throw new MissingMemberException("probe: MainWindow has no method '" + name + "'"); return method.Invoke(window, args); }
    static void ProbePump() { LongLineBench.Idle(); Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { })); LongLineBench.Idle(); }

    // P2 items 3-4: an in-document drag move takes the same hidden-marker rules the paste path
    // applies. The source range is widened to whole pairs (so no "****" is left and the moved
    // block keeps its markers), the drop point is snapped out of a hidden prefix or marker, and a
    // drop in the blank band below the last line still runs the app's one-entry move instead of
    // AvalonEdit's insert-then-delete. Driven on a real MainWindow's edit surface; no input is sent.
    static void DragMoveCases(ref bool all, StringBuilder report) {
        report.Append("\n## internal drag move with hidden markers\n");
        bool oldHide = ProbeStatic<bool>("hideMarkers");
        bool oldDefault = ProbeDefaults.Live;
        MainWindow window = null;
        try {
            ProbeStaticSet("hideMarkers", true);
            ProbeDefaults.Live = true;
            window = new MainWindow { ShowInTaskbar=false, ShowActivated=false, Width=900, Height=700 };
            window.Show(); window.Left = -20000;
            window.SetText("**메모**\n끝");
            window.SetMode(true);
            ProbePump();
            SourceEditor source = ProbeField<SourceEditor>(window, "source");
            MarkdownLivePreview.Session session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
            bool basic = session != null && session.Options.HideMarkers;
            // The visible text of the pair is dragged; both hidden markers travel with it.
            source.Select(2, 2);
            ProbePump();
            source.NoteDragSource();
            bool moved = (bool)ProbeCall(window, "MoveSelectionTo", source.Document.TextLength);
            ProbePump();
            string movedText = source.Document.Text;
            bool movedOk = basic && moved && movedText == "\n끝**메모**" &&
                source.SelectionStart == 2 && source.SelectionLength == 6;
            Check(ref all, report, "drag move of a hidden pair carries its markers", movedOk,
                "basic=" + basic + " moved=" + moved + " text='" + Flat(movedText) + "' sel=" + source.SelectionStart + "/" + source.SelectionLength);
            ProbeCall(window, "Undo"); ProbePump();
            Check(ref all, report, "one undo restores the dragged pair", source.Document.Text == "**메모**\n끝",
                "text='" + Flat(source.Document.Text) + "'");

            // A drop on a list line's left margin names line.Offset, in front of the hidden "- ";
            // the snapped drop point belongs after the prefix so the list stays a list.
            window.SetText("- 항목\n**메모**");
            window.SetMode(true);
            ProbePump();
            source.Select(5, 6);
            ProbePump();
            source.NoteDragSource();
            bool snapped = (bool)ProbeCall(window, "MoveSelectionTo", 0);
            ProbePump();
            string snappedText = source.Document.Text;
            Check(ref all, report, "drag drop on a list margin lands after the hidden prefix",
                basic && snapped && snappedText == "- **메모**항목\n",
                "moved=" + snapped + " text='" + Flat(snappedText) + "'");

            // The blank band below the last line has no caret position; the app's move path must
            // still take the drop so one undo restores it (two vendor changes would duplicate).
            window.SetText("**메모**\n끝\n");
            window.SetMode(true);
            ProbePump();
            source.Select(0, 6);
            ProbePump();
            source.NoteDragSource();
            DataObject data = MoveDragData(source, source.SelectedText);
            ICSharpCode.AvalonEdit.Rendering.TextView view = source.TextArea.TextView;
            view.EnsureVisualLines();
            DragEventArgs args = NewDropArgs(data, view, new Point(10, view.ActualHeight + 40),
                DragDropEffects.Move | DragDropEffects.Copy, DragDropKeyStates.LeftMouseButton);
            args.RoutedEvent = DragDrop.PreviewDropEvent;
            args.Source = source.TextArea;
            source.TextArea.RaiseEvent(args);
            ProbePump();
            string belowText = source.Document.Text;
            Check(ref all, report, "drop below the last line moves as the app's single entry",
                basic && args.Handled && belowText == "\n끝\n**메모**",
                "handled=" + args.Handled + " effects=" + args.Effects + " text='" + Flat(belowText) + "'");
            ProbeCall(window, "Undo"); ProbePump();
            Check(ref all, report, "one undo after the below-last-line drop restores the text",
                source.Document.Text == "**메모**\n끝\n", "text='" + Flat(source.Document.Text) + "'");
            ProbeCall(window, "Redo"); ProbePump();
            Check(ref all, report, "one redo after the below-last-line drop reapplies it",
                source.Document.Text == belowText, "text='" + Flat(source.Document.Text) + "'");
        } catch (Exception ex) {
            report.Append("FAIL internal drag move section threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            all = false;
        } finally {
            ProbeStaticSet("hideMarkers", oldHide);
            ProbeDefaults.Live = oldDefault;
            if (window != null) {
                try { ProbeSet(window, "documentOperationBusy", false); ProbeSet(window, "saved", ProbeProp<string>(window, "text")); ProbeSet(window, "savedTextMode", ProbeProp<bool>(window, "PlainText")); var history = ProbeProp<DocumentHistory>(window, "History"); if (history != null) history.SavedNewline = ProbeField<string>(window, "documentNewline"); ProbeSet(window, "recoveredDocument", false); ProbeCall(window, "CaptureTab"); window.Close(); }
                catch (Exception) { }
            }
        }
    }

    // P3 items 5-8. A word step no longer stops on a hidden marker (Ctrl+Left just outside a
    // closing run used to spend a press on the same drawn spot), a formatted paste inside an
    // inline code span stays literal, a multi-line paste into a list item or a quote continues
    // the caret line's prefix (the same continuation Enter writes there), and every paste lands
    // on the document's own line ending. Driven on a real MainWindow's edit surface; no input
    // is sent and the clipboard is never read or written (a DataObject stands in for it).
    static void PasteAndWordCases(ref bool all, StringBuilder report) {
        report.Append("\n## P3 word movement and paste\n");
        bool oldHide = ProbeStatic<bool>("hideMarkers");
        bool oldDefault = ProbeDefaults.Live;
        MainWindow window = null;
        try {
            ProbeStaticSet("hideMarkers", true);
            ProbeDefaults.Live = true;
            window = new MainWindow { ShowInTaskbar=false, ShowActivated=false, Width=900, Height=700 };
            window.Show(); window.Left = -20000;
            SourceEditor source = null;

            // 5. Ctrl+Left at the end of a bold run: the first press reaches the word start.
            // The closing run draws on the line end's own column, so a stop at its start looked
            // like the caret had not moved.
            window.SetText("**hello world**");
            window.SetMode(true);
            ProbePump();
            source = ProbeField<SourceEditor>(window, "source");
            source.Select(source.Document.TextLength, 0);
            ProbePump();
            EditingCommands.MoveLeftByWord.Execute(null, source.TextArea);
            ProbePump();
            int wordCaret = source.CaretIndex;
            Check(ref all, report, "ctrl+left outside a closing marker moves in one press", wordCaret == 8,
                "caret=" + wordCaret + "/8 text='" + Flat(source.Document.Text) + "'");
            EditingCommands.MoveLeftByWord.Execute(null, source.TextArea);
            ProbePump();
            int wordCaret2 = source.CaretIndex;
            Check(ref all, report, "ctrl+left reaches the previous word start", wordCaret2 == 2,
                "caret=" + wordCaret2 + "/2");

            // 6. A formatted paste inside an inline code span is inserted literally: the span has
            // no inline markup, so a converted "**굵게**" would draw its stars inside the code.
            window.SetText("a `code` b");
            window.SetMode(true);
            ProbePump();
            source.Select(5, 0);
            ProbePump();
            var rich = new DataObject();
            rich.SetData(DataFormats.UnicodeText, "굵게");
            rich.SetData(DataFormats.Html, "<b>굵게</b>");
            ProbeCall(window, "PasteData", rich, false);
            ProbePump();
            string codeText = source.Document.Text;
            Check(ref all, report, "formatted paste inside inline code stays literal", codeText == "a `co굵게de` b",
                "text='" + Flat(codeText) + "'");

            // 11-09 user (bug B): a multi-line paste inside an open inline pair used to split it - the line
            // break landed between its markers and the tail drew raw "</span>==". The block is inserted as
            // its visible text and every break closes the enclosing pairs and reopens them on the next
            // line (the same split Enter writes), so the document's own markers stay balanced everywhere.
            ProbeSet(window, "documentNewline", "\n");
            string spanOpen = "<span style=\"color:#B91C1C\">";
            string spanLine = "==a" + spanOpen + "bc</span>==";
            window.SetText(spanLine);
            window.SetMode(true);
            ProbePump();
            source.Select(spanLine.IndexOf("bc") + 1, 0);
            ProbePump();
            var spanData = new DataObject();
            spanData.SetData(DataFormats.UnicodeText, "테스트</span>\n==테스트입력");
            MarkdownClipboard.Set(spanData, "테스트</span>\n==테스트입력");
            ProbeCall(window, "PasteData", spanData, false);
            ProbePump();
            string spanExpected = "==a" + spanOpen + "b테스트</span>==\n==" + spanOpen + "\\=\\=테스트입력c</span>==";
            Check(ref all, report, "multi-line paste inside ==...<span>...== keeps every marker balanced",
                source.Document.Text == spanExpected, "text='" + Flat(source.Document.Text) + "' expected='" + Flat(spanExpected) + "'");

            // The user's own shape: one character selected inside the coloured span, then the paste.
            window.SetText(spanLine);
            window.SetMode(true);
            ProbePump();
            source.Select(spanLine.IndexOf("bc") + 1, 1);
            ProbePump();
            var spanSelData = new DataObject();
            spanSelData.SetData(DataFormats.UnicodeText, "테스트</span>\n==테스트입력");
            MarkdownClipboard.Set(spanSelData, "테스트</span>\n==테스트입력");
            ProbeCall(window, "PasteData", spanSelData, false);
            ProbePump();
            string spanSelExpected = "==a" + spanOpen + "b테스트</span>==\n==" + spanOpen + "\\=\\=테스트입력</span>==";
            Check(ref all, report, "multi-line paste over a selection inside ==...<span>...== keeps every marker balanced",
                source.Document.Text == spanSelExpected, "text='" + Flat(source.Document.Text) + "' expected='" + Flat(spanSelExpected) + "'");

            window.SetText("==ab==");
            window.SetMode(true);
            ProbePump();
            source.Select(3, 0);
            ProbePump();
            PastePlainData(window, "X\nY");
            Check(ref all, report, "multi-line paste inside ==...== reopens the pair on the next line",
                source.Document.Text == "==aX==\n==Yb==", "text='" + Flat(source.Document.Text) + "'");

            window.SetText("`ab`");
            window.SetMode(true);
            ProbePump();
            source.Select(2, 0);
            ProbePump();
            PastePlainData(window, "X\nY");
            Check(ref all, report, "multi-line paste inside `...` reopens the code span on the next line",
                source.Document.Text == "`aX`\n`Yb`", "text='" + Flat(source.Document.Text) + "'");

            window.SetText("==ab==");
            window.SetMode(true);
            ProbePump();
            source.Select(3, 0);
            ProbePump();
            PastePlainData(window, "Z");
            Check(ref all, report, "a one-line paste inside ==...== keeps its own markup",
                source.Document.Text == "==aZb==", "text='" + Flat(source.Document.Text) + "'");

            // 7. A multi-line paste into a list item or a quote continues the prefix Enter writes
            // on that line; a pasted line that already carries the prefix keeps its own.
            window.SetText("- 항목");
            window.SetMode(true);
            ProbePump();
            source.Select(source.Document.TextLength, 0);
            ProbePump();
            PastePlainData(window, "둘째\n셋째");
            string listText = source.Document.Text;
            Check(ref all, report, "multi-line paste continues a list prefix", listText == "- 항목둘째\n- 셋째",
                "text='" + Flat(listText) + "'");

            window.SetText("> 인용");
            window.SetMode(true);
            ProbePump();
            source.Select(source.Document.TextLength, 0);
            ProbePump();
            PastePlainData(window, "가\n나");
            string quoteText = source.Document.Text;
            Check(ref all, report, "multi-line paste continues a quote prefix", quoteText == "> 인용가\n> 나",
                "text='" + Flat(quoteText) + "'");

            window.SetText("- [ ] 항목");
            window.SetMode(true);
            ProbePump();
            source.Select(source.Document.TextLength, 0);
            ProbePump();
            PastePlainData(window, "가\n나");
            string taskText = source.Document.Text;
            Check(ref all, report, "multi-line paste continues a task prefix", taskText == "- [ ] 항목가\n- [ ] 나",
                "text='" + Flat(taskText) + "'");

            window.SetText("- 항목");
            window.SetMode(true);
            ProbePump();
            source.Select(source.Document.TextLength, 0);
            ProbePump();
            PastePlainData(window, "a\n- b");
            string keptText = source.Document.Text;
            Check(ref all, report, "a pasted line with its own prefix keeps it", keptText == "- 항목a\n- b",
                "text='" + Flat(keptText) + "'");

            window.SetText("본문");
            window.SetMode(true);
            ProbePump();
            source.Select(source.Document.TextLength, 0);
            ProbePump();
            PastePlainData(window, "가\n나");
            string plainText = source.Document.Text;
            Check(ref all, report, "a plain line gets no continuation prefix", plainText == "본문가\n나",
                "text='" + Flat(plainText) + "'");

            // 8. Ctrl+V of a plain-text clipboard keeps the document's line ending: a CRLF copy
            // into an LF document used to mix the buffer's newlines.
            window.SetText("a");
            ProbeSet(window, "documentNewline", "\n");
            window.SetMode(true);
            ProbePump();
            source.Select(1, 0);
            ProbePump();
            PastePlainData(window, "x\r\ny");
            string lfText = source.Document.Text;
            Check(ref all, report, "paste into an LF document keeps LF", lfText == "ax\ny",
                "text='" + Flat(lfText) + "'");

            window.SetText("a");
            ProbeSet(window, "documentNewline", "\r\n");
            window.SetMode(true);
            ProbePump();
            source.Select(1, 0);
            ProbePump();
            PastePlainData(window, "x\ny");
            string crlfText = source.Document.Text;
            Check(ref all, report, "paste into a CRLF document keeps CRLF", crlfText == "ax\r\ny",
                "text='" + Flat(crlfText) + "'");

            // 9. TXT (plain) mode has no LivePaste, so the clipboard string reaches the buffer
            // through the basic fallback instead. It used to be inserted as-is: a CRLF copy into
            // an LF .txt mixed the buffer's line endings (the save normalized the file, the
            // buffer and its undo offsets did not). Both directions follow the document rule now.
            ProbeSet(window, "textMode", true);
            window.SetText("a");
            ProbeSet(window, "documentNewline", "\n");
            window.SetMode(true);
            ProbePump();
            source.Select(1, 0);
            ProbePump();
            PastePlainData(window, "x\r\ny");
            string txtLfText = source.Document.Text;
            Check(ref all, report, "TXT paste into an LF document keeps LF", txtLfText == "ax\ny",
                "text='" + Flat(txtLfText) + "'");

            window.SetText("a");
            ProbeSet(window, "documentNewline", "\r\n");
            window.SetMode(true);
            ProbePump();
            source.Select(1, 0);
            ProbePump();
            PastePlainData(window, "x\ny");
            string txtCrlfText = source.Document.Text;
            Check(ref all, report, "TXT paste into a CRLF document keeps CRLF", txtCrlfText == "ax\r\ny",
                "text='" + Flat(txtCrlfText) + "'");
        } catch (Exception ex) {
            report.Append("FAIL P3 word and paste section threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            all = false;
        } finally {
            ProbeStaticSet("hideMarkers", oldHide);
            ProbeDefaults.Live = oldDefault;
            if (window != null) {
                try { ProbeSet(window, "documentOperationBusy", false); ProbeSet(window, "saved", ProbeProp<string>(window, "text")); ProbeSet(window, "savedTextMode", ProbeProp<bool>(window, "PlainText")); var history = ProbeProp<DocumentHistory>(window, "History"); if (history != null) history.SavedNewline = ProbeField<string>(window, "documentNewline"); ProbeSet(window, "recoveredDocument", false); ProbeCall(window, "CaptureTab"); window.Close(); }
                catch (Exception) { }
            }
        }
    }

    // A Ctrl+V of a plain-text clipboard: the DataObject carries UnicodeText only, and the
    // window's own paste path runs (the probe never reads or writes the real clipboard).
    static void PastePlainData(MainWindow window, string value) {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, value);
        ProbeCall(window, "PasteData", data, false);
        ProbePump();
    }

    // The internal-move drag data: the dragged text and the token the editor put on its own drag,
    // which is what lets InternalMoveTarget tell this move from an unrelated drop.
    static DataObject MoveDragData(SourceEditor editor, string selected) {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, selected);
        data.SetData(SourceEditor.DragTokenFormat, editor.DragSourceToken);
        return data;
    }

    // A DragEventArgs carrying the given point. WPF keeps the drop point in a private field of the
    // usable constructor form, so it is set through reflection (the same seam DropProbe uses);
    // GetPosition then answers the point the probe placed.
    static DragEventArgs NewDropArgs(IDataObject data, DependencyObject target, Point point, DragDropEffects allowed, DragDropKeyStates keys) {
        ConstructorInfo chosen = null;
        foreach (ConstructorInfo candidate in typeof(DragEventArgs).GetConstructors(ProbeMembers)) {
            ParameterInfo[] parameters = candidate.GetParameters();
            bool dataParameter = false, targetParameter = false, pointParameter = false;
            foreach (ParameterInfo parameter in parameters) {
                if (parameter.ParameterType == typeof(IDataObject)) dataParameter = true;
                else if (parameter.ParameterType == typeof(DependencyObject)) targetParameter = true;
                else if (parameter.ParameterType == typeof(Point)) pointParameter = true;
            }
            if (dataParameter && targetParameter && pointParameter && (chosen == null || parameters.Length > chosen.GetParameters().Length)) chosen = candidate;
        }
        if (chosen == null) throw new MissingMemberException("probe: DragEventArgs constructor");
        ParameterInfo[] form = chosen.GetParameters();
        object[] values = new object[form.Length];
        bool hasPoint = false;
        for (int i = 0; i < form.Length; i++) {
            Type type = form[i].ParameterType;
            if (type == typeof(IDataObject)) values[i] = data;
            else if (type == typeof(DragDropKeyStates)) values[i] = keys;
            else if (type == typeof(DragDropEffects)) values[i] = allowed;
            else if (type == typeof(DependencyObject)) values[i] = target;
            else if (type == typeof(Point)) { values[i] = point; hasPoint = true; }
            else if (type == typeof(bool)) values[i] = false;
            else values[i] = null;
        }
        DragEventArgs args = (DragEventArgs)chosen.Invoke(values);
        if (!hasPoint) {
            FieldInfo pointField = typeof(DragEventArgs).GetField("_dropPoint", ProbeMembers);
            if (pointField == null) foreach (FieldInfo field in typeof(DragEventArgs).GetFields(ProbeMembers)) {
                if (field.FieldType == typeof(Point)) { pointField = field; break; }
            }
            if (pointField == null) throw new MissingFieldException("probe: DragEventArgs drop point");
            pointField.SetValue(args, point);
        }
        return args;
    }

    // Find/Replace must run over the text the reader sees: with the markers hidden a hit is a
    // visible range, and its source range (the markers between the first and last character
    // included) is what the selection, the highlight and Replace use. These checks drive a real
    // window's own search bar; no keyboard or mouse input is sent.
    internal static void DetailsHostCases(ref bool all, StringBuilder report) {
        const string text = "above\n<details>\n<summary>Host test</summary>\nneedle in folded body\n</details>\nafter\n";
        bool oldHide = ProbeStatic<bool>("hideMarkers"), oldDefault = ProbeDefaults.Live;
        MainWindow window = null;
        try {
            ProbeStaticSet("hideMarkers", true); ProbeDefaults.Live = true;
            window = new MainWindow { Left=-20000, ShowInTaskbar=false, ShowActivated=false, Width=900, Height=700 };
            window.Show(); window.Left = -20000;
            window.SetText(text); window.SetMode(true); ProbePump();
            ProbeCall(window, "StoreSavedBaseline", text, false);
            SourceEditor source = ProbeField<SourceEditor>(window, "source");
            var session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
            var history = ProbeProp<DocumentHistory>(window, "History");
            var body = source.Document.GetLineByNumber(4);
            source.Select(0, 0); ProbePump();
            bool initial = session.IsDetailsCollapsedLine(body);
            bool clean = !ProbeProp<bool>(window, "HasUnsavedChanges");
            bool beforeUndo = history.CanUndo, beforeRedo = history.CanRedo;
            bool clicked = LivePreviewProbe.ClickDetails(source, session, 3, true); ProbePump();
            bool unchanged = clean && !ProbeProp<bool>(window, "HasUnsavedChanges") &&
                beforeUndo == history.CanUndo && beforeRedo == history.CanRedo && source.Text == text;
            bool refold = LivePreviewProbe.ClickDetails(source, session, 3, true); ProbePump();
            bool hiddenAtJump = session.IsDetailsCollapsedLine(body);
            bool jumped = window.GoToLineNumber(4); ProbePump();
            bool jumpLanded = jumped && source.TextArea.Caret.Line == 4 && !session.IsDetailsCollapsedLine(body);
            source.Select(0, 0); ProbePump();
            bool refoldForFind = LivePreviewProbe.ClickDetails(source, session, 3, true); ProbePump();
            bool hiddenAtFind = session.IsDetailsCollapsedLine(body);
            ProbeCall(window, "ShowSearch");
            TextBox query = ProbeField<TextBox>(window, "query");
            query.Text = "needle"; ProbePump();
            ProbeCall(window, "Find"); ProbePump();
            bool found = source.SelectionStart == body.Offset && source.SelectedText == "needle" && !session.IsDetailsCollapsedLine(body);
            Check(ref all, report, "details host no dirty/undo; Find and Go to Line reveal collapsed content",
                initial && clicked && unchanged && refold && hiddenAtJump && jumpLanded && refoldForFind && hiddenAtFind && found,
                "initial=" + initial + " clean=" + unchanged + " jump=" + jumpLanded + " find=" + found);
            DetailsPersistenceCases(window, ref all, report);
            DetailsRenderedBlockJumpCase(window, ref all, report);
        } finally {
            ProbeStaticSet("hideMarkers", oldHide); ProbeDefaults.Live = oldDefault;
            if (window != null) { ProbeSet(window, "closeApproved", true); window.Close(); }
        }
    }

    static void DetailsRenderedBlockJumpCase(MainWindow window, ref bool all, StringBuilder report) {
        const string text = "above\n<details>\n<summary>Rendered blocks</summary>\n```mermaid\nflowchart LR\nA --> B\n```\n\n" +
            "$$\na+b\n$$\n\n<table>\n<tr><td>cell</td></tr>\n</table>\n</details>\nafter";
        window.SetText(text); ProbePump();
        var source = ProbeField<SourceEditor>(window, "source");
        var session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
        source.Select(0, 0); ProbePump();
        var doc = source.Document;
        var mermaid = doc.GetLineByNumber(4);
        var target = doc.GetLineByNumber(5);
        var closer = doc.GetLineByNumber(7);
        var math = doc.GetLineByNumber(9);
        var table = doc.GetLineByNumber(13);
        bool folded = session.IsDetailsCollapsedLine(target) && session.IsDetailsCollapsedLine(math) && session.IsDetailsCollapsedLine(table);
        var mermaidInfo = session.Info(mermaid);
        var tableInfo = session.Info(table);
        session.PrepareMermaid(mermaid, mermaidInfo);
        session.PrepareMath(math, true);
        session.PrepareHtmlTable(table, tableInfo);
        bool skipped = mermaidInfo.Mermaid && session.Info(math).MathCount > 0 && tableInfo.HtmlTable &&
            session.MermaidBlockCount == 0 && session.MathBelow(math) == null && session.HtmlTableBlockCount == 0;
        session.PrepareMath(math, false);

        var field = typeof(MarkdownLivePreview.Session).GetField("mathSections", ProbeMembers);
        var sections = field.GetValue(session);
        var stale = session.MathBelow(mermaid);
        if (stale == null) {
            stale = session.View.CollapseLines(target, closer);
            sections.GetType().GetMethod("Add", ProbeMembers).Invoke(sections, new object[] { mermaid, stale });
        }
        bool allowed = !window.GoToLineHidden(5);
        bool jumped = window.GoToLineNumber(5); ProbePump();
        bool exposed = jumped && source.TextArea.Caret.Line == 5 && !session.IsDetailsCollapsedLine(target) && !stale.IsCollapsed;
        Check(ref all, report, "R7-04 collapsed details skip rendered blocks and Go to Line releases an overlapping fold",
            folded && skipped && allowed && exposed, "folded=" + folded + " skipped=" + skipped + " allowed=" + allowed + " exposed=" + exposed);
    }

    static void DetailsPersistenceCases(MainWindow window, ref bool all, StringBuilder report) {
        const string text = "above\n<details>\n<summary>Closed by default</summary>\nfirst body\n</details>\n\n" +
            "<details open>\n<summary>Open by default</summary>\nsecond body\n</details>\nafter\n";
        ProbeCall(window, "CloseSearch");
        window.SetText(text);
        ProbeCall(window, "StoreSavedBaseline", text, false);
        var tab = ProbeField<object>(window, "activeDocument");
        var source = ProbeField<SourceEditor>(window, "source");
        var document = source.Document;
        source.Select(0, 0); source.ScrollToHome(); ProbePump();
        var session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
        bool open = LivePreviewProbe.ClickDetails(source, session, 3, true); ProbePump();
        bool close = LivePreviewProbe.ClickDetails(source, session, 8, true); ProbePump();
        bool toggled = open && close && DetailsMatch(session, document, false, true);
        Check(ref all, report, "details manual overrides set in both directions", toggled, null);

        ProbeCall(window, "CreateTab"); ProbePump();
        bool switched = !Object.ReferenceEquals(tab, ProbeField<object>(window, "activeDocument")) &&
            (session.IsDisposed || !Object.ReferenceEquals(session, ProbeField<MarkdownLivePreview.Session>(window, "livePreview")));
        ProbeCall(window, "SelectTabForSwitch", tab, null); ProbePump();
        session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
        Check(ref all, report, "R1-09 details overrides survive a tab round trip",
            toggled && switched && DetailsMatch(session, document, false, true), null);

        var preview = ProbeField<CheckBox>(window, "preview");
        preview.IsChecked = true; ProbePump();
        bool detached = session != null && session.IsDisposed && ProbeField<MarkdownLivePreview.Session>(window, "livePreview") == null;
        preview.IsChecked = false; ProbePump();
        Check(ref all, report, "R1-09 details overrides survive a Source View round trip",
            toggled && detached && DetailsMatch(ProbeField<MarkdownLivePreview.Session>(window, "livePreview"), document, false, true), null);

        preview.IsChecked = true; ProbePump();
        var opener = document.GetLineByNumber(2);
        int from = opener.PreviousLine.EndOffset;
        document.Remove(from, opener.EndOffset - from);
        bool pruned = opener.IsDeleted && !DetailsFold.IsExpanded(document, new DetailsFold.Block { Opener=opener });
        var oldOpen = new DetailsFold.Block { Opener=document.GetLineByNumber(6), HasOpenAttribute=true };
        bool overrideBeforeReplace = !DetailsFold.IsExpanded(document, oldOpen);
        window.SetText(text); ProbePump();
        bool reset = DetailsFold.IsExpanded(document, oldOpen);
        preview.IsChecked = false; ProbePump();
        Check(ref all, report, "R1-09 details overrides are pruned on deletion and reset by whole-text replacement in Source View",
            pruned && overrideBeforeReplace && reset && DetailsMatch(ProbeField<MarkdownLivePreview.Session>(window, "livePreview"), document, true, false),
            "pruned=" + pruned + " override before replace=" + overrideBeforeReplace + " reset=" + reset);
    }

    static bool DetailsMatch(MarkdownLivePreview.Session session, TextDocument document, bool firstClosed, bool secondClosed) {
        return session != null && !session.IsDisposed && Object.ReferenceEquals(session.Document, document) &&
            session.IsDetailsCollapsedLine(document.GetLineByNumber(4)) == firstClosed &&
            session.IsDetailsCollapsedLine(document.GetLineByNumber(9)) == secondClosed;
    }

    static void VisibleSearchChecks(ref bool all, StringBuilder report, string dir) {
        report.Append("\n## visible text Find/Replace\n");
        object oldHide = ProbeStatic<bool>("hideMarkers");
        bool oldDefault = ProbeDefaults.Live;
        MainWindow window = null;
        try {
            ProbeStaticSet("hideMarkers", true);
            ProbeDefaults.Live = true;
            window = new MainWindow { ShowInTaskbar=false, ShowActivated=false, Width=900, Height=700 };
            window.Show(); window.Left = -20000;
            window.SetText("# 제목\n\n한글 **검색** 구간 한글 검색 구간\n\n| 이름 | 값 |\n| --- | --- |\n| 표 셀 | 둘 |\n\n[보일 글자](https://example.invalid/x) 그리고 **Alpha** alpha ALPHA\n\n[id]: https://example.invalid/def\n\ntail paragraph\n");
            window.SetMode(true);
            ProbePump();
            SourceEditor source = ProbeField<SourceEditor>(window, "source");
            ProbeCall(window, "EnsureSearchBuilt"); // 2.6.0: the find bar is built on first use
            TextBox query = ProbeField<TextBox>(window, "query");
            TextBox replacement = ProbeField<TextBox>(window, "replacement");
            TextBlock count = ProbeField<TextBlock>(window, "matchCount");
            TextBlock status = ProbeField<TextBlock>(window, "status");
            CheckBox caseBox = ProbeField<CheckBox>(window, "matchCase");
            MarkdownLivePreview.Session session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
            bool raw = session != null && session.Raw(source.Document.GetLineByNumber(3));
            Check(ref all, report, "search runs on a live surface with hidden markers",
                session != null && session.Options.HideMarkers && !session.Options.ReadOnly && !raw,
                "session=" + (session == null ? "-" : "hide=" + session.Options.HideMarkers + ", readOnly=" + session.Options.ReadOnly) + ", raw=" + raw);
            ProbeCall(window, "ShowSearch");
            ProbePump();
            string before = source.Text;

            // The reader sees "한글 검색 구간" twice; the first one is bold in the source. The count
            // follows the visible text and Find selects the source range with the markers inside.
            query.Text = "한글 검색 구간";
            ProbePump();
            bool counted = count.Text.EndsWith(" / 2", StringComparison.Ordinal);
            ProbeCall(window, "Find");
            ProbePump();
            int crossStart = source.SelectionStart;
            string crossText = source.SelectedText;
            bool crossAt = crossStart == source.Document.Text.IndexOf("한글 **검색** 구간", StringComparison.Ordinal);
            Check(ref all, report, "find across an emphasis pair counts and selects the source range",
                counted && count.Text == "1 / 2" && crossText == "한글 **검색** 구간" && crossAt,
                "count=" + count.Text + ", selected='" + crossText + "', start=" + crossStart);

            // Replace takes the formatting of the match's first visible character (the editor's
            // word rule), so a match that spans a marker pair is rewritten, not refused.
            string wordDocument = "한글 **검색** 구간\n";
            replacement.Text = "X";
            string wordPlain = WordReplace(window, source, query, replacement, wordDocument, "한글 검색");
            replacement.Text = "Y";
            string wordStyled = WordReplace(window, source, query, replacement, wordDocument, "검색 구간");
            replacement.Text = "시험";
            string wordInside = WordReplace(window, source, query, replacement, "**테스트예시**\n", "테스트");
            replacement.Text = "숨길";
            string wordLink = WordReplace(window, source, query, replacement, "[보일 글자](https://a.b)\n", "보일");
            Check(ref all, report, "replace keeps the first visible character's formatting",
                wordPlain == "X 구간\n" && wordStyled == "한글 **Y**\n" && wordInside == "**시험예시**\n" && wordLink == "[숨길 글자](https://a.b)\n",
                "plain='" + Flat(wordPlain) + "', styled='" + Flat(wordStyled) + "', inside='" + Flat(wordInside) + "', link='" + Flat(wordLink) + "'");

            // Replace all applies the same rule to every match in one undo step.
            window.SetText("**a** a\n");
            ProbePump();
            query.Text = "a";
            ProbeCall(window, "RefreshSearchNow");
            ProbePump();
            replacement.Text = "x";
            ProbeCall(window, "ReplaceAll");
            string allStatus = status.Text;
            ProbePump();
            string allText = source.Text;
            ProbeCall(window, "Undo");
            ProbePump();
            Check(ref all, report, "replace-all keeps each match's own formatting in one undo step",
                allText == "**x** x\n" && source.Text == "**a** a\n" && allStatus.StartsWith("2", StringComparison.Ordinal),
                "text='" + Flat(allText) + "', status='" + allStatus + "', undo=" + (source.Text == "**a** a\n"));

            // Structure the rewrite cannot touch (a match across a table's cell pipes) is left and
            // counted in the status instead of being half written.
            string tableDocument = "| 가 | 나 |\n| --- | --- |\n";
            window.SetText(tableDocument);
            ProbePump();
            query.Text = "가 나";
            ProbeCall(window, "RefreshSearchNow");
            ProbePump();
            replacement.Text = "X";
            ProbeCall(window, "ReplaceAll");
            string skipStatus = status.Text;
            ProbePump();
            Check(ref all, report, "replace-all leaves a match across table pipes and reports it",
                source.Text == tableDocument && skipStatus.StartsWith("0", StringComparison.Ordinal) && skipStatus.IndexOf("건너뛰", StringComparison.Ordinal) >= 0,
                "status='" + skipStatus + "', text unchanged=" + (source.Text == tableDocument));

            // A table cell is its own source range in the row; the row's pipes are hidden.
            window.SetText(before);
            ProbePump();
            query.Text = "표 셀";
            ProbePump();
            ProbeCall(window, "Find");
            ProbePump();
            Check(ref all, report, "a match inside a table cell finds the cell text",
                count.Text == "1 / 1" && source.SelectedText == "표 셀",
                "count=" + count.Text + ", selected='" + source.SelectedText + "'");

            // Link text is visible; the "](url)" behind it and a folded reference definition are not.
            query.Text = "보일 글자";
            ProbePump();
            ProbeCall(window, "Find");
            ProbePump();
            bool linkFound = count.Text == "1 / 1" && source.SelectedText == "보일 글자";
            query.Text = "example.invalid";
            ProbePump();
            bool hiddenUrl = count.Text.EndsWith(" / 0", StringComparison.Ordinal);
            Check(ref all, report, "link text is searchable and the URL behind it is not", linkFound && hiddenUrl,
                "link='" + (linkFound ? "found" : "missing") + "', url count=" + count.Text);

            query.Text = "alpha";
            ProbePump();
            bool insensitive = count.Text.EndsWith(" / 3", StringComparison.Ordinal);
            caseBox.IsChecked = true;
            ProbePump();
            bool sensitive = count.Text.EndsWith(" / 1", StringComparison.Ordinal);
            caseBox.IsChecked = false;
            ProbePump();
            Check(ref all, report, "case rule follows the visible text", insensitive && sensitive,
                "insensitive(3)=" + insensitive + ", sensitive(1)=" + sensitive);

            // Replace-all over a cross-format query: the first hit keeps its plain first character,
            // the second is plain anyway; one undo step restores the whole body.
            string plainDoc = "한글 **검색** 구간 한글 검색 구간\n";
            window.SetText(plainDoc);
            ProbePump();
            query.Text = "한글 검색 구간";
            ProbeCall(window, "RefreshSearchNow");
            ProbePump();
            replacement.Text = "바뀜";
            ProbeCall(window, "ReplaceAll");
            string crossAllStatus = status.Text;
            ProbePump();
            string afterAll = source.Text;
            ProbeCall(window, "Undo");
            ProbePump();
            Check(ref all, report, "replace-all rewrites every cross-format hit and one undo restores it",
                afterAll == "바뀜 바뀜\n" && crossAllStatus.StartsWith("2", StringComparison.Ordinal) && source.Text == plainDoc,
                "text='" + Flat(afterAll) + "', status='" + crossAllStatus + "', undo=" + (source.Text == plainDoc));

            if (Environment.GetEnvironmentVariable("MDNOTE_SEARCH_BENCH") == "1") MeasureVisibleSearch(report);
        } catch (Exception ex) {
            report.Append("FAIL visible search exception ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            // A reflected call wraps the real failure; the inner one names the broken step.
            for (Exception inner = ex.InnerException; inner != null; inner = inner.InnerException)
                report.Append("  inner ").Append(inner.GetType().Name).Append(": ").Append(inner.Message).Append('\n').Append(inner.StackTrace).Append('\n');
            all = false;
        } finally {
            ProbeStaticSet("hideMarkers", oldHide);
            ProbeDefaults.Live = oldDefault;
            if (window != null) {
                try { ProbeProp<string>(window, "text"); ProbeSet(window, "documentOperationBusy", false); ProbeSet(window, "saved", ProbeProp<string>(window, "text")); ProbeSet(window, "savedTextMode", ProbeProp<bool>(window, "PlainText")); var history = ProbeProp<DocumentHistory>(window, "History"); if (history != null) history.SavedNewline = ProbeField<string>(window, "documentNewline"); ProbeSet(window, "recoveredDocument", false); ProbeCall(window, "CaptureTab"); window.Close(); }
                catch (Exception) { }
            }
        }
    }

    // The b25 contract on the surface that reads Markdown now: reading mode lets the reader tick a
    // task box, and the window's own undo/redo (what the Keys handler calls for Ctrl+Z / Ctrl+Y)
    // must replay exactly that tick on the live source surface without leaving read mode or
    // touching the rest of the body. A general edit stays out of the read surface's reach.
    static void ReaderUndoChecks(ref bool all, StringBuilder report) {
        report.Append("\n## reading-mode task undo\n");
        object oldHide = ProbeStatic<bool>("hideMarkers");
        bool oldDefault = ProbeDefaults.Live;
        MainWindow window = null;
        try {
            ProbeStaticSet("hideMarkers", true);
            ProbeDefaults.Live = true;
            string body = "# 제목\n\n- [ ] 첫 일\n- [ ] 둘째 일\n\n본문 그대로 남는다\n";
            string ticked = body.Replace("- [ ] 첫 일", "- [x] 첫 일");
            window = new MainWindow { ShowInTaskbar=false, ShowActivated=false, Width=900, Height=700 };
            window.Show(); window.Left = -20000;
            window.SetText(body);
            window.SetMode(false);
            ProbePump();
            SourceEditor source = ProbeField<SourceEditor>(window, "source");
            MarkdownLivePreview.Session session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
            bool reading = session != null && session.Options.ReadOnly && !ProbeField<bool>(window, "editing");
            if (session != null) session.ToggleTask(source.Document.GetLineByNumber(3), 2);
            ProbePump();
            string afterTick = source.Text;
            ProbeCall(window, "Undo");
            ProbePump();
            string afterUndo = source.Text;
            ProbeCall(window, "Redo");
            ProbePump();
            string afterRedo = source.Text;
            Check(ref all, report, "a reader's tick is undone and redone without leaving read mode",
                reading && afterTick == ticked && afterUndo == body && afterRedo == ticked && !ProbeField<bool>(window, "editing"),
                "readOnly=" + reading + ", tick='" + Flat(afterTick) + "', undo='" + Flat(afterUndo) + "', redo='" + Flat(afterRedo) + "', editing=" + ProbeField<bool>(window, "editing"));

            bool undoKey = ReaderHistoryKey(window, source, Key.Z, ModifierKeys.Control);
            string afterUndoKey = source.Text;
            bool redoKey = ReaderHistoryKey(window, source, Key.Y, ModifierKeys.Control);
            string afterRedoKey = source.Text;
            bool undoAgain = ReaderHistoryKey(window, source, Key.Z, ModifierKeys.Control);
            bool alternateRedo = ReaderHistoryKey(window, source, Key.Z, ModifierKeys.Control | ModifierKeys.Shift);
            Check(ref all, report, "reading task history: Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z match menu commands",
                undoKey && redoKey && undoAgain && alternateRedo && afterUndoKey == body && afterRedoKey == ticked && source.Text == ticked && !ProbeField<bool>(window, "editing"),
                "undo='" + Flat(afterUndoKey) + "', redo='" + Flat(afterRedoKey) + "', alternate redo='" + Flat(source.Text) + "'");

            // Undo on the read surface is not a general edit path: a typed entry stays refused there,
            // so the body does not move and the redo stack (cleared by that typing) stays empty.
            window.SetMode(true);
            ProbePump();
            source.Document.Insert(source.Document.GetLineByNumber(1).EndOffset, "메모");
            ProbePump();
            string edited = source.Text;
            window.SetMode(false);
            ProbePump();
            ProbeCall(window, "Undo");
            ProbePump();
            bool refusedByMenu = source.Text == edited;
            bool ordinaryUndoKey = ReaderHistoryKey(window, source, Key.Z, ModifierKeys.Control);
            // History is private on the window, so the refused press is read back through it.
            var history = (DocumentHistory)typeof(MainWindow).GetProperty("History", ProbeMembers).GetValue(window, null);
            // CanUndo stays true, so the press was refused rather than reset as a mismatch.
            bool refused = history != null && history.CanUndo && !history.CanRedo;
            Check(ref all, report, "reading-mode undo refuses an ordinary edit",
                refusedByMenu && ordinaryUndoKey && !ProbeField<bool>(window, "editing") && edited != afterRedo && source.Text == edited && refused,
                "editing=" + ProbeField<bool>(window, "editing") + ", text='" + Flat(source.Text) + "', canRedo=" + (history != null && history.CanRedo));

            window.SetModeRestoring(true, true);
            window.SetText("Status: [x]\n");
            ProbePump();
            source.Document.Replace(source.Text.IndexOf('x'), 1, " ");
            ProbePump();
            ProbeCall(window, "StoreSavedBaseline", source.Text, false);
            window.SetMode(false);
            ProbePump();
            int undoDepth = history.UndoDepth;
            ProbeCall(window, "Undo");
            ProbePump();
            Check(ref all, report, "R2-05 reading Undo cannot change saved bracketed prose",
                undoDepth > 0 && history.UndoDepth == undoDepth && !history.CanRedo && source.Text == "Status: [ ]\n", Flat(source.Text));

            window.SetMode(true);
            window.SetText(body);
            ProbePump();
            session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
            if (session != null) session.ToggleTask(source.Document.GetLineByNumber(3), 2);
            ProbePump();
            bool editTicked = source.Text == ticked;
            ProbeCall(window, "Undo");
            ProbePump();
            window.SetMode(false);
            ProbePump();
            int redoDepth = history.RedoDepth;
            ProbeCall(window, "Redo");
            ProbePump();
            Check(ref all, report, "R2-05 reading Redo cannot replay a checkbox clicked while editing",
                editTicked && redoDepth > 0 && history.RedoDepth == redoDepth && source.Text == body, Flat(source.Text));
        } catch (Exception ex) {
            report.Append("FAIL reading-mode task undo exception ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            all = false;
        } finally {
            ProbeStaticSet("hideMarkers", oldHide);
            ProbeDefaults.Live = oldDefault;
            if (window != null) {
                try { ProbeSet(window, "documentOperationBusy", false); ProbeSet(window, "saved", ProbeProp<string>(window, "text")); ProbeSet(window, "savedTextMode", ProbeProp<bool>(window, "PlainText")); var history = ProbeProp<DocumentHistory>(window, "History"); if (history != null) history.SavedNewline = ProbeField<string>(window, "documentNewline"); ProbeSet(window, "recoveredDocument", false); ProbeCall(window, "CaptureTab"); window.Close(); }
                catch (Exception) { }
            }
        }
    }

    static bool ReaderHistoryKey(MainWindow window, SourceEditor source, Key key, ModifierKeys modifiers) {
        var oldFocus = MainWindow.FunctionKeyFocus;
        var oldModifiers = MainWindow.ShortcutModifiersProbe;
        try {
            MainWindow.FunctionKeyFocus = delegate { return source.TextArea; };
            MainWindow.ShortcutModifiersProbe = modifiers;
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key);
            args.RoutedEvent = Keyboard.PreviewKeyDownEvent;
            source.TextArea.RaiseEvent(args);
            ProbePump();
            return args.Handled;
        } finally {
            MainWindow.FunctionKeyFocus = oldFocus;
            MainWindow.ShortcutModifiersProbe = oldModifiers;
        }
    }

    // One Replace press on a fresh body: sets the text and the query, runs the window's own
    // ReplaceOne and returns the resulting source text.
    static string WordReplace(MainWindow window, SourceEditor source, TextBox query, TextBox replacement, string document, string text) {
        window.SetText(document);
        ProbePump();
        query.Text = text;
        ProbeCall(window, "RefreshSearchNow");
        ProbePump();
        ProbeCall(window, "ReplaceOne");
        ProbePump();
        return source.Text;
    }

    // One-run measurement (the report says "1회"): the visible map is O(document) and is built only
    // when a search asks for it, so this times the first build and then a search over the cache.
    static void MeasureVisibleSearch(StringBuilder report) {
        MainWindow window = null;
        try {
            ProbeStaticSet("hideMarkers", true);
            ProbeDefaults.Live = true;
            string document = LivePreviewBench.GenerateMarkdown(4000000, 77);
            window = new MainWindow { ShowInTaskbar=false, ShowActivated=false, Width=900, Height=700 };
            window.Show(); window.Left = -20000;
            window.SetText(document);
            window.SetMode(true);
            ProbePump();
            MarkdownLivePreview.Session session = ProbeField<MarkdownLivePreview.Session>(window, "livePreview");
            ProbeCall(window, "EnsureSearchBuilt"); // 2.6.0: the find bar is built on first use
            TextBox query = ProbeField<TextBox>(window, "query");
            int[] offsets = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string visible = session == null ? "" : session.VisibleText(out offsets);
            long build = clock.ElapsedMilliseconds;
            clock.Restart();
            if (session != null) session.VisibleText(out offsets);
            long cached = clock.ElapsedMilliseconds;
            ProbeCall(window, "ShowSearch");
            ProbePump();
            clock.Restart();
            query.Text = "측정용 문서";
            ProbePump();
            long search = clock.ElapsedMilliseconds;
            clock.Restart();
            query.Text = "없는 문자열";
            ProbePump();
            long missing = clock.ElapsedMilliseconds;
            report.Append("- visible map 1회: source=").Append(document.Length).Append(" chars, visible=").Append(visible.Length)
                .Append(", build=").Append(build).Append("ms, cached=").Append(cached).Append("ms, cached search=")
                .Append(search).Append("ms, miss search=").Append(missing).Append("ms, lines=")
                .Append(ProbeField<SourceEditor>(window, "source").Document.LineCount).Append(", offsets=").Append(offsets == null ? 0 : offsets.Length).Append('\n');
        } catch (Exception ex) {
            report.Append("- visible map measurement failed: ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
        } finally {
            if (window != null) {
                try { ProbeSet(window, "documentOperationBusy", false); ProbeSet(window, "saved", ProbeProp<string>(window, "text")); ProbeSet(window, "savedTextMode", ProbeProp<bool>(window, "PlainText")); var history = ProbeProp<DocumentHistory>(window, "History"); if (history != null) history.SavedNewline = ProbeField<string>(window, "documentNewline"); ProbeSet(window, "recoveredDocument", false); window.Close(); }
                catch (Exception) { }
            }
        }
    }

    static void AppendSamples(StringBuilder report, Tally tally) {
        foreach (string sample in tally.Samples) report.Append("  - ").Append(sample).Append('\n');
    }

    static Tally Measure(SourceEditor editor, MarkdownLivePreview.Session session) {
        var tally = new Tally();
        ICSharpCode.AvalonEdit.Editing.TextArea area = editor.TextArea;
        ICSharpCode.AvalonEdit.Document.TextDocument document = editor.Document;
        // 1. Every logical offset, set directly (the undo/search/API path).
        for (int number = 1; number <= document.LineCount; number++) {
            ICSharpCode.AvalonEdit.Document.DocumentLine line = document.GetLineByNumber(number);
            MarkdownLivePreview.LineInfo info = session.Info(line);
            if (WholeLineHidden(info)) { tally.Skipped++; continue; }
            for (int at = 0; at <= line.Length; at++) {
                area.Caret.Offset = line.Offset + at;
                Pump(editor);
                int settled = area.Caret.Offset;
                tally.SeekStops++;
                if (settled < line.Offset || settled > line.EndOffset) continue;
                int relative = settled - line.Offset;
                if (InsideMarker(info, relative)) {
                    tally.SeekInside++;
                    tally.Note("seek line " + number + " offset " + relative);
                }
                if (relative == 0 && info.LeadEnd > 0) {
                    tally.BeforePrefix++;
                    tally.Note("seek line " + number + " stopped at the line start before a prefix");
                }
            }
        }
        // 2. Keyboard walk: Left/Right, Home/End and Ctrl+Left/Right over every line.
        for (int number = 1; number <= document.LineCount; number++) {
            ICSharpCode.AvalonEdit.Document.DocumentLine line = document.GetLineByNumber(number);
            MarkdownLivePreview.LineInfo info = session.Info(line);
            if (WholeLineHidden(info)) continue;
            area.Caret.Offset = line.Offset;
            Pump(editor);
            // Home
            Press(editor, EditingCommands.MoveToLineStart);
            Record(tally, line, info, area, "Home", true, false);
            Walk(editor, area, line, info, tally, EditingCommands.MoveRightByCharacter, "Right");
            // End
            Press(editor, EditingCommands.MoveToLineEnd);
            Record(tally, line, info, area, "End", false, true);
            Walk(editor, area, line, info, tally, EditingCommands.MoveLeftByCharacter, "Left");
            // Ctrl+Left / Ctrl+Right
            Press(editor, EditingCommands.MoveToLineStart);
            Walk(editor, area, line, info, tally, EditingCommands.MoveRightByWord, "Ctrl+Right");
            Press(editor, EditingCommands.MoveToLineEnd);
            Walk(editor, area, line, info, tally, EditingCommands.MoveLeftByWord, "Ctrl+Left");
        }
        // 3. Double-click word selection, read through the same projection the view uses.
        ICSharpCode.AvalonEdit.Rendering.TextView view = editor.TextArea.TextView;
        for (int number = 1; number <= document.LineCount; number++) {
            ICSharpCode.AvalonEdit.Document.DocumentLine line = document.GetLineByNumber(number);
            MarkdownLivePreview.LineInfo info = session.Info(line);
            if (WholeLineHidden(info)) continue;
            editor.ScrollTo(number - 1, 0);
            Pump(editor);
            ICSharpCode.AvalonEdit.Rendering.VisualLine visual = view.GetVisualLine(number);
            if (visual == null || visual.IsDisposed || visual.FirstDocumentLine.LineNumber != number) continue;
            for (int column = 0; column <= visual.VisualLength; column++) {
                TextLine textLine = visual.GetTextLine(Math.Min(column, visual.VisualLength));
                double x = visual.GetTextLineVisualXPosition(textLine, column) - view.HorizontalOffset;
                double y = visual.GetTextLineVisualYPosition(textLine, VisualYPosition.TextTop) - view.VerticalOffset + 2;
                int start, end;
                if (!session.WordAtPoint(new Point(x, y), out start, out end)) continue;
                if (end <= start) continue;
                tally.WordRanges++;
                string word = document.GetText(start, end - start);
                if (word.IndexOfAny(MarkupChars.ToCharArray()) >= 0) {
                    tally.WordMarked++;
                    tally.Note("word line " + number + " '" + word + "'");
                }
            }
        }
        return tally;
    }

    static void Press(SourceEditor editor, RoutedCommand command) {
        command.Execute(null, editor.TextArea);
        Pump(editor);
    }

    // Steps the caret to the next stop and records each landed offset, stopping when it leaves
    // the line or stops moving (the last stop of the line).
    static void Walk(SourceEditor editor, ICSharpCode.AvalonEdit.Editing.TextArea area, ICSharpCode.AvalonEdit.Document.DocumentLine line,
        MarkdownLivePreview.LineInfo info, Tally tally, RoutedCommand command, string label) {
        int previous = area.Caret.Offset;
        int guard = 0;
        while (guard++ <= line.Length + 4) {
            command.Execute(null, area);
            Pump(editor);
            int at = area.Caret.Offset;
            if (at == previous) break;
            previous = at;
            if (at < line.Offset || at > line.EndOffset) break;
            RecordAt(tally, line, info, at, label);
        }
    }

    static void Record(Tally tally, ICSharpCode.AvalonEdit.Document.DocumentLine line, MarkdownLivePreview.LineInfo info,
        ICSharpCode.AvalonEdit.Editing.TextArea area, string label, bool homeCheck, bool endCheck) {
        int at = area.Caret.Offset;
        if (at < line.Offset || at > line.EndOffset) return;
        RecordAt(tally, line, info, at, label);
        int relative = at - line.Offset;
        if ((homeCheck || endCheck) && relative < info.LeadEnd) {
            tally.BeforePrefix++;
            tally.Note(label + " line " + line.LineNumber + " stopped at " + relative + " before a prefix ending at " + info.LeadEnd);
        }
    }

    static void RecordAt(Tally tally, ICSharpCode.AvalonEdit.Document.DocumentLine line, MarkdownLivePreview.LineInfo info,
        int offset, string label) {
        tally.WalkStops++;
        int relative = offset - line.Offset;
        if (InsideMarker(info, relative)) {
            tally.WalkInside++;
            tally.Note(label + " line " + line.LineNumber + " offset " + relative);
        }
    }

    static bool InsideMarker(MarkdownLivePreview.LineInfo info, int relative) {
        foreach (MarkdownLivePreview.Replacement replacement in info.Replacements) {
            if (replacement.Length <= 0) continue;
            if (relative > replacement.Start && relative < replacement.Start + replacement.Length) return true;
        }
        return false;
    }

    // A line whose markup covers all of its text (a rule, a table delimiter, a setext underline)
    // has no visible character, so its caret stops are not part of this contract.
    static bool WholeLineHidden(MarkdownLivePreview.LineInfo info) {
        return info.Rule || info.Delimiter || info.SetextUnderline > 0;
    }

    enum KeyAction { Backspace, Delete, Type, WordBackspace, WordDelete, Cut }

    // The command a non-typing case executes. The word keys are the same commands Ctrl+Backspace
    // and Ctrl+Delete are bound to in the editor build (EditingCommands.DeletePreviousWord/
    // DeleteNextWord), so the probe drives the real command path.
    static RoutedCommand KeyCommand(KeyAction action) {
        if (action == KeyAction.Backspace) return EditingCommands.Backspace;
        if (action == KeyAction.WordBackspace) return EditingCommands.DeletePreviousWord;
        if (action == KeyAction.WordDelete) return EditingCommands.DeleteNextWord;
        if (action == KeyAction.Cut) return ApplicationCommands.Cut;
        return EditingCommands.Delete;
    }

    // One edit case: the caret is placed (a negative offset means "select from |offset| for one
    // character"), the key is executed and the resulting source is compared.
    static void EditCase(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session,
        string name, string text, int offset, KeyAction action, string expected) {
        editor.Text = text;
        Pump(editor);
        int at = offset < 0 ? -offset : offset;
        if (offset < 0) {
            editor.Select(at, 1);
            editor.TextArea.Caret.Offset = at + 1;
        } else {
            editor.Select(at, 0);
            editor.TextArea.Caret.Offset = at;
        }
        Pump(editor);
        try {
            if (action == KeyAction.Type) editor.TextArea.PerformTextInput("X");
            else KeyCommand(action).Execute(null, editor.TextArea);
        }
        catch (Exception ex) { report.Append("FAIL ").Append(name).Append(" threw ").Append(ex.GetType().Name).Append('\n'); all = false; return; }
        Pump(editor);
        string actual = editor.Document.Text;
        bool ok = actual == expected;
        report.Append(ok ? "PASS " : "FAIL ").Append(name).Append(": '").Append(text).Append("' -> '").Append(actual).Append("' expected '").Append(expected).Append("'\n");
        if (!ok) all = false;
    }

    // Both edges and every interior offset of a hidden pair are visually identical. Freeze
    // the caret guard to exercise the command with an interior source offset too, as a press
    // or an API callback can leave one there before the next normalisation pass.
    static void HiddenBoundaryCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session) {
        foreach (string marker in new[]{"**","~~","`","*"}) {
            string text="본문 "+marker+"굵게"+marker+" 글자";
            for (int side=0;side<2;side++) for (int delta=0;delta<=marker.Length;delta++) foreach (bool back in new[]{true,false}) {
                editor.Text=text;Pump(editor);
                int at=3+(side==0 ? 0 : marker.Length+2)+delta;
                string expected=side==0 ? back ? "본문"+marker+"굵게"+marker+" 글자" : "본문 "+marker+"게"+marker+" 글자" :
                    back ? "본문 "+marker+"굵"+marker+" 글자" : "본문 "+marker+"굵게"+marker+"글자";
                var undo=editor.Document.UndoStack;int limit=undo.SizeLimit;undo.SizeLimit=20;
                session.BeginPress();
                try {
                    editor.Select(at,0);editor.CaretOffset=at;
                    (back ? EditingCommands.Backspace : EditingCommands.Delete).Execute(null,editor.TextArea);
                } finally { session.EndPress(); }
                Pump(editor);
                string actual=editor.Document.Text;
                bool canUndo=undo.CanUndo;if(canUndo)undo.Undo();Pump(editor);
                Check(ref all,report,"hidden boundary "+marker+" "+(side==0?"open":"close")+"+"+delta+" "+(back?"Backspace":"Delete"),
                    actual==expected&&canUndo&&editor.Document.Text==text,
                    "at="+at+", text='"+actual+"', expected='"+expected+"', one undo="+(editor.Document.Text==text));
                undo.SizeLimit=limit;
            }
            // The last visible character takes its empty shell with it without a selection.
            foreach (bool back in new[]{true,false}) {
                string single="x "+marker+"게"+marker+" y";
                PairShellCase(ref all,report,editor,"last character beside "+marker+" "+(back?"Backspace":"Delete"),
                    single,back ? 3+marker.Length*2 : 2,0,back?KeyAction.Backspace:KeyAction.Delete,"x  y");
            }
        }
        foreach (string marker in new[]{"**","~~","`","*"}) foreach (bool back in new[]{true,false}) {
            string prefix="| head | h2 |\n| --- | --- |\n";
            string text=prefix+"| "+marker+"게"+marker+" | z |\n";
            PairShellCase(ref all,report,editor,"table last character beside "+marker+" "+(back?"Backspace":"Delete"),
                text,prefix.Length+(back ? 3+marker.Length*2 : 2),0,back?KeyAction.Backspace:KeyAction.Delete,prefix+"|  | z |\n");
        }
        EditCase(ref all,report,editor,session,"backspace past closing marker deletes a surrogate pair",
            "x **😀** y",8,KeyAction.Backspace,"x  y");
        EditCase(ref all,report,editor,session,"backspace skips adjacent closing markers",
            "x **~~굵게~~** y",12,KeyAction.Backspace,"x **~~굵~~** y");
        foreach (string newline in new[]{"\n","\r\n"}) {
            PairShellCase(ref all,report,editor,"backspace at opening pair joins a whole newline "+newline.Length,
                "앞"+newline+"**굵게**",3+newline.Length,0,KeyAction.Backspace,"앞**굵게**");
            PairShellCase(ref all,report,editor,"delete at closing pair joins a whole newline "+newline.Length,
                "**굵게**"+newline+"뒤",6,0,KeyAction.Delete,"**굵게**뒤");
        }
    }

    // P2 items 1-2: Ctrl+Backspace / Ctrl+Delete take the visual-line word range, which can start
    // or end on a zero-width marker run, and a selection can cut a pair. 2.3.1 (D1): the word range
    // and the selection follow the same rule as typing and paste: only the drawn characters the
    // range holds go, and a marker the range cut off is written back next to the change. The whole
    // pair is still taken when nothing drawn would remain inside it (an emptied pair is never left).
    static void WordMarkerCases(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session) {
        // At the end of a pair the word range is only the hidden closing run. Taking the pair
        // whole is what keeps a lone "**" from being drawn as text.
        PairShellCase(ref all, report, editor, "ctrl+backspace at the end of ** takes the whole pair",
            "**굵게**", 6, 0, KeyAction.WordBackspace, "");
        PairShellCase(ref all, report, editor, "ctrl+delete at the start of ** takes the whole pair",
            "**굵게**", 0, 0, KeyAction.WordDelete, "");
        PairShellCase(ref all, report, editor, "ctrl+backspace keeps the text before the pair",
            "본문 **굵게**", 9, 0, KeyAction.WordBackspace, "본문 ");
        PairShellCase(ref all, report, editor, "ctrl+delete keeps the text after the pair",
            "**굵게** 글자", 2, 0, KeyAction.WordDelete, " 글자");
        // The word range holds "world" and the closing run. The text left inside the pair keeps its
        // opener, so the cut-off closer is written back after "hello" (the space moves outside it).
        PairShellCase(ref all, report, editor, "ctrl+backspace over a multi-word pair keeps the pair around the remaining text",
            "x **hello world**", 17, 0, KeyAction.WordBackspace, "x **hello** ");
        PairShellCase(ref all, report, editor, "ctrl+backspace over a one-sided selection takes the pair",
            "a **bold** b", 4, 6, KeyAction.WordBackspace, "a  b");
        PairShellCase(ref all, report, editor, "ctrl+delete inside a table cell takes the cell's pair",
            "| **메모** | z |", 2, 0, KeyAction.WordDelete, "|  | z |");
        PairShellCase(ref all, report, editor, "ctrl+backspace inside a table cell takes the cell's pair",
            "| **메모** | z |", 8, 0, KeyAction.WordBackspace, "|  | z |");
        // The selection half of item 2: the range covers the visible text and the closing marker,
        // the opening marker is outside it. No drawn character is left inside the pair, so the
        // opener goes with the selected text and its closer (an emptied pair is never left on screen).
        PairShellCase(ref all, report, editor, "backspace over a one-sided selection takes the pair",
            "a **bold** b", 4, 6, KeyAction.Backspace, "a  b");
        PairShellCase(ref all, report, editor, "delete over a one-sided selection takes the pair",
            "a **bold** b", 2, 7, KeyAction.Delete, "a  b");
        PairShellCase(ref all, report, editor, "cut over a one-sided selection takes the pair",
            "a **bold** b", 4, 6, KeyAction.Cut, "a  b");
    }

    // One pair case: the inner text is selected and a delete, backspace or typed replacement runs.
    // A delete of everything inside the pair takes both markers with it and one undo puts the pair
    // and its text back; typing replaces only the text and the markers stay. A selection that cuts
    // one marker redraws it next to the change (2.3.1 D1), so "a  b" here means the pair was emptied.
    static void PairShellCase(ref bool all, StringBuilder report, SourceEditor editor,
        string name, string text, int start, int length, KeyAction action, string expected) {
        editor.Text = text;
        Pump(editor);
        editor.Select(start, length);
        editor.TextArea.Caret.Offset = start + length;
        Pump(editor);
        // SourceEditor turns AvalonEdit's own stack off (SourceEditor.TrackDocument sets the
        // size limit to 0; the window keeps DocumentHistory instead), so this probe turns it on
        // for the one edit and reads the step count from it.
        ICSharpCode.AvalonEdit.Document.UndoStack undo = editor.Document.UndoStack;
        int limit = undo.SizeLimit;
        undo.SizeLimit = 50;
        try {
            if (action == KeyAction.Type) editor.TextArea.PerformTextInput("X");
            else KeyCommand(action).Execute(null, editor.TextArea);
            Pump(editor);
            string actual = editor.Document.Text;
            bool ok = actual == expected;
            report.Append(ok ? "PASS " : "FAIL ").Append(name).Append(": '").Append(text).Append("' -> '").Append(actual).Append("' expected '").Append(expected).Append("'\n");
            if (!ok) all = false;
            if (action == KeyAction.Type) return;
            // One step has to bring the pair and its text back.
            bool canUndo = undo.CanUndo;
            if (canUndo) undo.Undo();
            Pump(editor);
            string restored = editor.Document.Text;
            bool okUndo = canUndo && restored == text;
            report.Append(okUndo ? "PASS " : "FAIL ").Append(name).Append(" one undo restores the pair: '").Append(restored).Append("' expected '").Append(text).Append("'\n");
            if (!okUndo) all = false;
        }
        catch (Exception ex) { report.Append("FAIL ").Append(name).Append(" threw ").Append(ex.GetType().Name).Append('\n'); all = false; }
        finally { undo.SizeLimit = limit; }
    }

    static void Pump(SourceEditor editor) {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
        editor.UpdateLayout();
        editor.TextArea.TextView.EnsureVisualLines();
    }

    // ---- GitHub alerts / Obsidian callouts in the basic (no-reveal) view ----
    // The line's parse after the editor holds `text` (the file text is never touched by the look).
    static MarkdownLivePreview.LineInfo AlertLine(SourceEditor editor, MarkdownLivePreview.Session session, string text, int number) {
        editor.Text = text;
        Pump(editor);
        return session.Info(editor.Document.GetLineByNumber(number));
    }
    static bool AlertMarkerOf(MarkdownLivePreview.LineInfo info, out MarkdownLivePreview.Replacement found) {
        found = default(MarkdownLivePreview.Replacement);
        foreach (MarkdownLivePreview.Replacement replacement in info.Replacements)
            if (replacement.Kind == MarkdownLivePreview.ReplacementKind.Alert) { found = replacement; return true; }
        return false;
    }
    static bool HasAlertElement(SourceEditor editor, int number) {
        ICSharpCode.AvalonEdit.Rendering.TextView view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        VisualLine visual = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(number));
        foreach (VisualLineElement element in visual.Elements) if (element is MarkdownLivePreview.AlertElement) return true;
        return false;
    }
    static string AlertDetail(MarkdownLivePreview.LineInfo info) {
        MarkdownLivePreview.Replacement marker;
        bool found = AlertMarkerOf(info, out marker);
        return "alert=" + info.Alert + " level=" + info.AlertLevel + " head=" + info.AlertHead + " quote=" + info.Quote + " lazy=" + info.LazyQuote +
            (found ? " marker=" + marker.Start + "+" + marker.Length + " label='" + marker.Label + "'" : " no marker");
    }
    static void AlertChecks(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session) {
        string[] types = { "NOTE", "TIP", "IMPORTANT", "WARNING", "CAUTION" };
        string[] titles = { "Note", "Tip", "Important", "Warning", "Caution" };
        for (int t = 0; t < types.Length; t++) {
            string source = "> [!" + types[t] + "]\n> body";
            MarkdownLivePreview.LineInfo head = AlertLine(editor, session, source, 1);
            MarkdownLivePreview.LineInfo body = session.Info(editor.Document.GetLineByNumber(2));
            MarkdownLivePreview.Replacement marker;
            bool found = AlertMarkerOf(head, out marker);
            bool shown = HasAlertElement(editor, 1);
            Check(ref all, report, "alert " + types[t] + ": marker hidden, title line, bar state",
                head.AlertHead && head.Alert == (AlertKind)(t + 1) && head.AlertLevel == 1 && found && marker.Start == 2 && marker.Length == head.Text.Length - 2 &&
                marker.Label == titles[t] && shown && body.Alert == head.Alert && body.AlertLevel == 1 && !body.AlertHead && editor.Text == source,
                AlertDetail(head) + " shown=" + shown + " | body " + AlertDetail(body));
        }
        MarkdownLivePreview.LineInfo lower = AlertLine(editor, session, "> [!tip]\n> a", 1);
        Check(ref all, report, "alert: lowercase type keyword", lower.AlertHead && lower.Alert == AlertKind.Tip, AlertDetail(lower));
        // A title typed after the marker stays ordinary text (semi-bold, the type's colour); only the marker is the label.
        MarkdownLivePreview.LineInfo custom = AlertLine(editor, session, "> [!tip] good\n> a", 1);
        MarkdownLivePreview.Replacement customMarker;
        bool customFound = AlertMarkerOf(custom, out customMarker);
        bool customStyled = false;
        foreach (MarkdownLivePreview.StyledPart part in custom.Styles)
            if (part.Start == 9 && part.Length == 4 && (part.Style & MarkdownLivePreview.Style.SemiBold) != 0 && part.Color != null) customStyled = true;
        Check(ref all, report, "alert: custom title after the marker",
            custom.AlertHead && custom.Alert == AlertKind.Tip && customFound && customMarker.Start == 2 && customMarker.Length == 7 && customMarker.Label == "" && customStyled,
            AlertDetail(custom) + " styled=" + customStyled);
        MarkdownLivePreview.LineInfo alias = AlertLine(editor, session, "> [!info]\n> a", 1);
        MarkdownLivePreview.Replacement aliasMarker;
        bool aliasFound = AlertMarkerOf(alias, out aliasMarker);
        Check(ref all, report, "alert: Obsidian alias maps to the note colour with a capitalised title",
            alias.Alert == AlertKind.Note && aliasFound && aliasMarker.Label == "Info", AlertDetail(alias));
        MarkdownLivePreview.LineInfo unknown = AlertLine(editor, session, "> [!foo]\n> a", 1);
        MarkdownLivePreview.Replacement unknownMarker;
        bool unknownFound = AlertMarkerOf(unknown, out unknownMarker);
        Check(ref all, report, "alert: unknown type is a note titled with the word",
            unknown.Alert == AlertKind.Note && unknownFound && unknownMarker.Label == "Foo", AlertDetail(unknown));
        MarkdownLivePreview.LineInfo fold = AlertLine(editor, session, "> [!tip]-\n> a", 1);
        MarkdownLivePreview.Replacement foldMarker;
        bool foldFound = AlertMarkerOf(fold, out foldMarker);
        Check(ref all, report, "alert: fold sign is hidden with the marker",
            fold.Alert == AlertKind.Tip && foldFound && foldMarker.Start == 2 && foldMarker.Length == 7 && foldMarker.Label == "Tip", AlertDetail(fold));
        // Nested quote: only the level whose first line has the marker is the alert.
        MarkdownLivePreview.LineInfo outer = AlertLine(editor, session, "> a\n> > [!NOTE]\n> > b\n> c", 1);
        MarkdownLivePreview.LineInfo innerHead = session.Info(editor.Document.GetLineByNumber(2));
        MarkdownLivePreview.LineInfo innerBody = session.Info(editor.Document.GetLineByNumber(3));
        MarkdownLivePreview.LineInfo outerAgain = session.Info(editor.Document.GetLineByNumber(4));
        Check(ref all, report, "alert: nested quote, the inner level only",
            outer.Alert == AlertKind.None && innerHead.AlertHead && innerHead.Alert == AlertKind.Note && innerHead.AlertLevel == 2 &&
            innerBody.Alert == AlertKind.Note && innerBody.AlertLevel == 2 && outerAgain.Alert == AlertKind.None,
            AlertDetail(outer) + " | " + AlertDetail(innerHead) + " | " + AlertDetail(innerBody) + " | " + AlertDetail(outerAgain));
        MarkdownLivePreview.LineInfo outerAlert = AlertLine(editor, session, "> [!WARNING]\n> > inner", 1);
        MarkdownLivePreview.LineInfo innerOfAlert = session.Info(editor.Document.GetLineByNumber(2));
        Check(ref all, report, "alert: a quote inside an alert keeps the alert's bar at level 1",
            outerAlert.AlertLevel == 1 && innerOfAlert.Alert == AlertKind.Warning && innerOfAlert.AlertLevel == 1 && innerOfAlert.QuoteLevels == 2,
            AlertDetail(outerAlert) + " | " + AlertDetail(innerOfAlert));
        // Lazy continuation line: no ">" of its own, still inside the alert.
        MarkdownLivePreview.LineInfo lazyHead = AlertLine(editor, session, "> [!NOTE]\n> a\nlazy", 1);
        MarkdownLivePreview.LineInfo lazyLine = session.Info(editor.Document.GetLineByNumber(3));
        Check(ref all, report, "alert: lazy continuation line takes the alert bar",
            lazyHead.AlertHead && lazyLine.LazyQuote && lazyLine.Alert == AlertKind.Note && lazyLine.AlertLevel == 1 && !lazyLine.AlertHead,
            AlertDetail(lazyLine));
        // A normal quote is untouched, and a marker that is not on the quote's first line stays text.
        MarkdownLivePreview.LineInfo plain = AlertLine(editor, session, "> hello\n> world", 1);
        MarkdownLivePreview.LineInfo plainSecond = session.Info(editor.Document.GetLineByNumber(2));
        Check(ref all, report, "alert: normal quote unchanged", plain.Alert == AlertKind.None && plainSecond.Alert == AlertKind.None && plain.Quote && !HasAlertElement(editor, 1),
            AlertDetail(plain) + " | " + AlertDetail(plainSecond));
        MarkdownLivePreview.LineInfo late = AlertLine(editor, session, "> a\n> [!NOTE]", 2);
        MarkdownLivePreview.Replacement lateMarker;
        Check(ref all, report, "alert: marker not on the first line stays text", late.Alert == AlertKind.None && !AlertMarkerOf(late, out lateMarker), AlertDetail(late));
        MarkdownLivePreview.LineInfo glued = AlertLine(editor, session, "> [!NOTE]text", 1);
        Check(ref all, report, "alert: marker glued to text stays a quote", glued.Alert == AlertKind.None, AlertDetail(glued));
        // A quote inside a list item: at least the marker line.
        MarkdownLivePreview.LineInfo listed = AlertLine(editor, session, "- > [!TIP]", 1);
        Check(ref all, report, "alert: quote inside a list item", listed.AlertHead && listed.Alert == AlertKind.Tip && listed.AlertLevel == 1 && HasAlertElement(editor, 1), AlertDetail(listed));
        // Editing the marker line re-parses the lines below it (the cache compares the alert state).
        editor.Text = "> [!NOTE]\n> body";
        Pump(editor);
        session.Info(editor.Document.GetLineByNumber(2));
        editor.Document.Replace(3, 1, "");   // "[!NOTE]" -> "[NOTE]": no longer a marker
        Pump(editor);
        MarkdownLivePreview.LineInfo brokenHead = session.Info(editor.Document.GetLineByNumber(1));
        MarkdownLivePreview.LineInfo brokenBody = session.Info(editor.Document.GetLineByNumber(2));
        Check(ref all, report, "alert: breaking the marker clears the alert below it", !brokenHead.AlertHead && brokenBody.Alert == AlertKind.None && editor.Text == "> [NOTE]\n> body",
            "text='" + Flat(editor.Text) + "' " + AlertDetail(brokenHead) + " | " + AlertDetail(brokenBody));
        editor.Document.Replace(3, 0, "!");   // "[NOTE]" -> "[!NOTE]" again
        Pump(editor);
        MarkdownLivePreview.LineInfo mendedHead = session.Info(editor.Document.GetLineByNumber(1));
        MarkdownLivePreview.LineInfo mendedBody = session.Info(editor.Document.GetLineByNumber(2));
        Check(ref all, report, "alert: restoring the marker brings the alert back", mendedHead.AlertHead && mendedBody.Alert == AlertKind.Note && editor.Text == "> [!NOTE]\n> body" && HasAlertElement(editor, 1),
            "text='" + Flat(editor.Text) + "' " + AlertDetail(mendedHead) + " | " + AlertDetail(mendedBody));
    }

    // ---- a quote line that continues an item's quote ("  > text" under "- > text") ----
    // The x of the character at `offset` on line `number`, read from that line's own visual line.
    static double ItemQuoteX(SourceEditor editor, int number, int offset) {
        ICSharpCode.AvalonEdit.Rendering.TextView view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        VisualLine visual = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(number));
        return visual.GetVisualPosition(visual.GetVisualColumn(offset), VisualYPosition.LineTop).X;
    }
    static string ItemQuoteN(double value) { return value.ToString("0.##", CultureInfo.InvariantCulture); }
    // Quote bar x and text x of line 2 equal line 1's (the ">" marker element is where the bar is drawn), the item
    // keeps its list across the line, and the cases that are not an item's quote stay what they were. Basic and live.
    static void ListQuoteChecks(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        string[] sources = { "- > a\n  > b\n- c", "1. > a\n   > b\n1. c", "- x\n  - > a\n    > b\n  - c", "- > ### 목록 안 인용 3단계 제목\n  > 목록 안 인용 본문.\n\n> - ##### 인용 안 목록 5단계 제목\n>   인용 안 목록 본문.\n", "- [ ] > a\n      > b\n- c" };
        int[] firstLine = { 1, 1, 2, 1, 1 };
        int[] markerAt = { 2, 3, 4, 2, 6 };
        int[] textAt = { 4, 5, 6, -1, 8 };
        bool previousHide = settings.HideMarkers;
        foreach (bool hide in new[] { true, false }) {
            settings.HideMarkers = hide;
            session.Update(settings);
            string mode = hide ? "basic" : "live";
            for (int c = 0; c < sources.Length; c++) {
                editor.Text = sources[c];
                editor.Select(editor.Text.Length, 0);
                Pump(editor);
                MarkdownLivePreview.LineInfo head = session.Info(editor.Document.GetLineByNumber(firstLine[c]));
                MarkdownLivePreview.LineInfo next = session.Info(editor.Document.GetLineByNumber(firstLine[c] + 1));
                double headBar = ItemQuoteX(editor, firstLine[c], markerAt[c]), nextBar = ItemQuoteX(editor, firstLine[c] + 1, markerAt[c]);
                bool barOk = headBar > 1 && Math.Abs(headBar - nextBar) <= 0.75;
                double headText = textAt[c] < 0 ? 0 : ItemQuoteX(editor, firstLine[c], textAt[c]), nextText = textAt[c] < 0 ? 0 : ItemQuoteX(editor, firstLine[c] + 1, textAt[c]);
                bool textOk = textAt[c] < 0 || Math.Abs(headText - nextText) <= 0.75;
                MarkdownLivePreview.LineInfo after = session.Info(editor.Document.GetLineByNumber(firstLine[c] + 2));
                bool listOk = c == 3 || (after.List != null && (c != 1 || after.List.Number == 2));
                Check(ref all, report, "list quote " + mode + " case " + c + ": the second quote line sits in the item's quote",
                    head.Quote && head.List != null && next.Quote && next.QuoteLevels == 1 && next.ItemList != null && next.List == null && barOk && textOk && listOk,
                    "bar " + ItemQuoteN(headBar) + "/" + ItemQuoteN(nextBar) + " text " + ItemQuoteN(headText) + "/" + ItemQuoteN(nextText) + " itemList=" + (next.ItemList != null) + " nextList=" + (next.List != null) + " after.Number=" + (after.List == null ? "none" : after.List.Number.ToString(CultureInfo.InvariantCulture)));
            }
            // The second example of the report (a quote that holds a list) keeps its reading: no item quote.
            editor.Text = sources[3];
            Pump(editor);
            MarkdownLivePreview.LineInfo quoteList = session.Info(editor.Document.GetLineByNumber(4));
            MarkdownLivePreview.LineInfo quoteListBody = session.Info(editor.Document.GetLineByNumber(5));
            Check(ref all, report, "list quote " + mode + ": a quote holding a list is unchanged",
                quoteList.Quote && quoteList.List != null && quoteList.ItemList == null && quoteListBody.ItemList == null,
                "list=" + (quoteList.List != null) + " item=" + (quoteList.ItemList != null) + "/" + (quoteListBody.ItemList != null));
            // Not an item's quote: column 0, left of the content column, no item above, a list marker as the quote body.
            string[] outside = { "- a\n> q", "1. a\n  > q", "a\n  > q", "- a\n  > - q" };
            for (int o = 0; o < outside.Length; o++) {
                editor.Text = outside[o];
                Pump(editor);
                MarkdownLivePreview.LineInfo second = session.Info(editor.Document.GetLineByNumber(2));
                Check(ref all, report, "list quote " + mode + ": " + Flat(outside[o]) + " is not an item's quote", second.ItemList == null && second.Quote, "item=" + (second.ItemList != null) + " quote=" + second.Quote);
            }
            // The cache follows the item above: breaking the item's marker drops the second line's item, mending it brings it back.
            editor.Text = "- > a\n  > b";
            Pump(editor);
            session.Info(editor.Document.GetLineByNumber(2));
            editor.Document.Replace(0, 1, "x");
            Pump(editor);
            bool dropped = session.Info(editor.Document.GetLineByNumber(2)).ItemList == null;
            editor.Document.Replace(0, 1, "-");
            Pump(editor);
            bool mended = session.Info(editor.Document.GetLineByNumber(2)).ItemList != null && editor.Text == "- > a\n  > b";
            Check(ref all, report, "list quote " + mode + ": editing the item above updates the quote line below", dropped && mended, "dropped=" + dropped + " mended=" + mended);
        }
        settings.HideMarkers = previousHide;
        session.Update(settings);
        Pump(editor);
    }

    // "- > [!NOTE]" / "  > [!NOTE]" under an item open an alert inside the item and the item's later quote lines inherit it (the
    // block cache's ItemQuote / ItemAlert state), while the same marker on a line right under another quote line of that item is
    // plain text and any other line (blank, a new item, a paragraph) starts a quote of its own. "- a" / "  b" / "  ===" keeps the
    // list open on all three lines, the "---" underline too (it used to end the list there as a thematic break).
    static void ItemAlertChecks(ref bool all, StringBuilder report, SourceEditor editor, MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings) {
        bool previousHide = settings.HideMarkers;
        foreach (bool hide in new[] { true, false }) {
            settings.HideMarkers = hide;
            session.Update(settings);
            string mode = hide ? "basic" : "live";
            editor.Text = "- > [!NOTE]\n  > body\n- c\n  > plain";
            editor.Select(editor.Text.Length, 0);
            Pump(editor);
            MarkdownLivePreview.LineInfo head = session.Info(editor.Document.GetLineByNumber(1));
            MarkdownLivePreview.LineInfo body = session.Info(editor.Document.GetLineByNumber(2));
            MarkdownLivePreview.LineInfo sibling = session.Info(editor.Document.GetLineByNumber(3));
            MarkdownLivePreview.LineInfo own = session.Info(editor.Document.GetLineByNumber(4));
            Check(ref all, report, "item alert " + mode + ": '- > [!NOTE]' then '  > body' is one alert in the item",
                head.Alert == AlertKind.Note && head.AlertHead && body.Alert == AlertKind.Note && !body.AlertHead && body.ItemList != null && body.Quote &&
                sibling.Alert == AlertKind.None && own.Alert == AlertKind.None && own.ItemList != null,
                "head=" + head.Alert + "/" + head.AlertHead + " body=" + body.Alert + "/" + body.AlertHead + " item=" + (body.ItemList != null) + " sibling=" + sibling.Alert + " own=" + own.Alert);
            editor.Text = "- a\n  > [!TIP]\n  > body\n  > > deeper";
            editor.Select(editor.Text.Length, 0);
            Pump(editor);
            MarkdownLivePreview.LineInfo tip = session.Info(editor.Document.GetLineByNumber(2));
            MarkdownLivePreview.LineInfo tipBody = session.Info(editor.Document.GetLineByNumber(3));
            MarkdownLivePreview.LineInfo tipDeeper = session.Info(editor.Document.GetLineByNumber(4));
            Check(ref all, report, "item alert " + mode + ": '  > [!TIP]' under a plain item opens an alert and the next quote lines inherit it",
                tip.Alert == AlertKind.Tip && tip.AlertHead && tipBody.Alert == AlertKind.Tip && !tipBody.AlertHead && tipDeeper.Alert == AlertKind.Tip,
                "tip=" + tip.Alert + "/" + tip.AlertHead + " body=" + tipBody.Alert + "/" + tipBody.AlertHead + " deeper=" + tipDeeper.Alert);
            editor.Text = "- > x\n  > [!NOTE]\n  > y";
            editor.Select(editor.Text.Length, 0);
            Pump(editor);
            MarkdownLivePreview.LineInfo joined = session.Info(editor.Document.GetLineByNumber(2));
            MarkdownLivePreview.LineInfo joinedBody = session.Info(editor.Document.GetLineByNumber(3));
            Check(ref all, report, "item alert " + mode + ": '[!NOTE]' joined to the item's open quote is plain text",
                joined.Alert == AlertKind.None && !joined.AlertHead && joinedBody.Alert == AlertKind.None && joined.Quote && joined.ItemList != null,
                "joined=" + joined.Alert + "/" + joined.AlertHead + " body=" + joinedBody.Alert);
            editor.Text = "- > x\n\n  > [!NOTE]\n  > y";
            editor.Select(editor.Text.Length, 0);
            Pump(editor);
            MarkdownLivePreview.LineInfo afterBlank = session.Info(editor.Document.GetLineByNumber(3));
            MarkdownLivePreview.LineInfo afterBlankBody = session.Info(editor.Document.GetLineByNumber(4));
            Check(ref all, report, "item alert " + mode + ": after a blank line '  > [!NOTE]' opens a quote of its own",
                afterBlank.Alert == AlertKind.Note && afterBlank.AlertHead && afterBlankBody.Alert == AlertKind.Note,
                "line3=" + afterBlank.Alert + "/" + afterBlank.AlertHead + " line4=" + afterBlankBody.Alert);
            // Editing the marker line below updates the quote lines under it (the cache follows ItemAlert).
            editor.Text = "- > x\n  > y";
            editor.Select(editor.Text.Length, 0);
            Pump(editor);
            session.Info(editor.Document.GetLineByNumber(2));
            editor.Document.Replace(4, 1, "[!NOTE]");
            Pump(editor);
            MarkdownLivePreview.LineInfo typed = session.Info(editor.Document.GetLineByNumber(1));
            MarkdownLivePreview.LineInfo typedBody = session.Info(editor.Document.GetLineByNumber(2));
            bool typedOk = typed.Alert == AlertKind.Note && typedBody.Alert == AlertKind.Note;
            editor.Document.Replace(4, 7, "x");
            Pump(editor);
            bool typedBack = session.Info(editor.Document.GetLineByNumber(2)).Alert == AlertKind.None && session.Info(editor.Document.GetLineByNumber(1)).Alert == AlertKind.None;
            Check(ref all, report, "item alert " + mode + ": typing and removing the marker on the item's first line recolours the line below", typedOk && typedBack,
                "typed=" + typed.Alert + "/" + typedBody.Alert + " back=" + typedBack);
            // A space typed strictly between the characters of a run that pairs with nothing ("**2." with no closer) lands before the
            // run, like the space typed inside a real pair's opener: the run stays one run (FormatAbuseProbe f: "* *2." was left behind).
            string[] lone = { "    1. **2. 둘째", "a __b", "~~ 취소선 없음" };
            string[] loneWant = { "    1.  **2. 둘째", "a  __b", " ~~ 취소선 없음" };
            int[] loneAt = { 8, 3, 1 };
            int[] loneCaret = { 8, 3, 1 };
            for (int s = 0; s < lone.Length; s++) {
                editor.Text = lone[s];
                editor.Select(loneAt[s], 0);
                Pump(editor);
                editor.TextArea.PerformTextInput(" ");
                Pump(editor);
                Check(ref all, report, "lone marker run " + mode + " case " + s + ": a space typed inside the run goes before it",
                    editor.Document.Text == loneWant[s] && editor.CaretOffset == loneCaret[s],
                    "text=[" + Flat(editor.Document.Text) + "] caret=" + editor.CaretOffset);
            }
            // A setext heading inside an item: the heading is line 2, its underline folds, and the list goes on.
            string[] setext = { "- a\n  b\n  ===\n- c", "1. a\n   b\n   ---\n1. c" };
            for (int s = 0; s < setext.Length; s++) {
                editor.Text = setext[s];
                editor.Select(editor.Text.Length, 0);
                Pump(editor);
                MarkdownLivePreview.LineInfo title = session.Info(editor.Document.GetLineByNumber(2));
                MarkdownLivePreview.LineInfo underline = session.Info(editor.Document.GetLineByNumber(3));
                MarkdownLivePreview.LineInfo next = session.Info(editor.Document.GetLineByNumber(4));
                Check(ref all, report, "item setext " + mode + " case " + s + ": the heading line and its underline stay in the item and the list goes on",
                    title.Setext && title.Heading > 0 && underline.SetextUnderline == title.Heading && next.List != null && next.List.Depth == 0 && (s == 0 || next.List.Number == 2),
                    "setext=" + title.Setext + " heading=" + title.Heading + " underline=" + underline.SetextUnderline + " next=" + (next.List == null ? "none" : next.List.Depth + "/" + next.List.Number));
            }
        }
        settings.HideMarkers = previousHide;
        session.Update(settings);
        Pump(editor);
    }

    // The centre of a formatted table row's cell box must place the caret inside that cell;
    // the cell range and the placement are reported so a failure names both.
    static string TableCellClick(SourceEditor editor, MarkdownLivePreview.Session session, int number, int cell, out int placedAt) {
        ICSharpCode.AvalonEdit.Document.DocumentLine line = editor.Document.GetLineByNumber(number);
        MarkdownLivePreview.LineInfo info = session.Info(line);
        editor.Select(0, 0);
        Pump(editor);
        ICSharpCode.AvalonEdit.Rendering.TextView view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        ICSharpCode.AvalonEdit.Rendering.VisualLine visual = view.GetOrConstructVisualLine(line);
        Rect box = session.TableCellBox(visual, cell);
        bool placed = false;
        placedAt = -1;
        session.BeginPress();
        try {
            placed = session.PlaceTableCaret(new Point(box.Left + box.Width / 2, box.Top + box.Height / 2), false);
            placedAt = editor.CaretOffset - line.Offset;
        } finally { session.EndPress(); }
        Pump(editor);
        return "placed=" + placed + " range=" + info.Cells[cell].Start + ".." + info.Cells[cell].End +
            " box=" + box.Left.ToString("0.#", CultureInfo.InvariantCulture) + ".." + box.Right.ToString("0.#", CultureInfo.InvariantCulture);
    }

    // One paste case: the selection (a zero length places a bare caret) is set, the clipboard
    // carries the text, and Paste runs through the command the editor itself binds.
    static void PasteCase(ref bool all, StringBuilder report, SourceEditor editor,
        string name, string text, int start, int length, string paste, string expected) {
        // The paste command reads the system clipboard once and gives up silently when another program holds it for a moment
        // (AvalonEdit's OnPaste returns without inserting), so an untouched document is retried a few times with the clipboard set
        // again; a paste the editor really refuses stays untouched on every attempt and still fails. The attempt count is reported.
        string actual = null;
        int attempts = 0;
        for (; attempts < 4; attempts++) {
            editor.Text = text;
            Pump(editor);
            editor.Select(start, length);
            editor.TextArea.Caret.Offset = start + length;
            Pump(editor);
            if (!SetClipboard(paste)) {
                report.Append("FAIL ").Append(name).Append(": clipboard unavailable\n");
                all = false;
                return;
            }
            try { ApplicationCommands.Paste.Execute(null, editor.TextArea); }
            catch (Exception ex) { report.Append("FAIL ").Append(name).Append(" threw ").Append(ex.GetType().Name).Append('\n'); all = false; return; }
            Pump(editor);
            actual = editor.Document.Text;
            if (actual != text || expected == text) break;
            System.Threading.Thread.Sleep(150);
        }
        bool ok = actual == expected;
        report.Append(ok ? "PASS " : "FAIL ").Append(name).Append(": '").Append(text).Append("' -> '").Append(actual).Append("' expected '").Append(expected).Append(attempts > 0 ? "' (attempt " + Math.Min(attempts + 1, 4) + ")\n" : "'\n");
        if (!ok) all = false;
    }

    // The system clipboard can be held by another process for a moment; retry instead of
    // turning a transient failure into a probe FAIL.
    static bool SetClipboard(string value) {
        for (int attempt = 0; attempt < 12; attempt++) {
            try { System.Windows.Clipboard.SetText(value); return true; }
            catch (System.Runtime.InteropServices.ExternalException) { }
            System.Threading.Thread.Sleep(100);
        }
        return false;
    }

    static void Trace(string text) {
        try { System.Diagnostics.Trace.WriteLine(text); }
        catch (Exception) { }
        try { Console.WriteLine(text); }
        catch (Exception) { }
    }

    static void Check(ref bool all, StringBuilder report, string name, bool ok, string detail) {
        report.Append(ok ? "PASS " : "FAIL ").Append(name);
        if (detail != null) report.Append(": ").Append(detail);
        report.Append('\n');
        if (!ok) all = false;
    }

    // A small solid picture, so the cell-image checks use the real decode/cache path without
    // depending on any file outside the probe folder.
    static void WriteProbePng(string path, int width, int height) {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4) {
            pixels[i] = 40; pixels[i + 1] = 90; pixels[i + 2] = 200; pixels[i + 3] = 255;
        }
        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write)) encoder.Save(stream);
    }

    // The picture decodes on a worker and a later dispatcher pass redraws the row, so the
    // probe pumps until a cell layout has drawn one (or gives up after ~a second).
    static void PumpImages(SourceEditor editor) {
        long before = MarkdownLivePreview.DiagImageRuns;
        for (int i = 0; i < 60 && MarkdownLivePreview.DiagImageRuns == before; i++) {
            Pump(editor);
            System.Threading.Thread.Sleep(10);
        }
        Pump(editor);
    }

    static MarkdownLivePreview.TableRowElement RowElement(VisualLine visual) {
        if (visual == null) return null;
        foreach (VisualLineElement element in visual.Elements) {
            var row = element as MarkdownLivePreview.TableRowElement;
            if (row != null) return row;
        }
        return null;
    }

    static string Glyphs(VisualLine visual) {
        var text = new StringBuilder();
        if (visual == null) return "";
        foreach (TextLine line in visual.TextLines)
            foreach (IndexedGlyphRun run in line.GetIndexedGlyphRuns())
                if (run.GlyphRun.Characters != null) text.Append(new string(new List<char>(run.GlyphRun.Characters).ToArray()));
        return text.ToString();
    }

    static string Num(double value) {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    // Findings from the two hidden-marker reviews (A1, A3, A5, S1, S2, A2, A4, S4, S6, S3,
    // A6). Every check states the contract; on the unfixed build a FAIL is the reproduction.
    static void FixedFindings(ref bool all, StringBuilder report, SourceEditor editor,
        MarkdownLivePreview.Session session, MarkdownLivePreview.Settings settings, string dir) {
        report.Append("\n## hidden-marker review findings\n");

        // A1: a folded "[id]: url" line is collapsed through the height tree. An edit that
        // touches it or its host line must release the fold before AvalonEdit validates
        // anything, or the view builds a visual line from a collapsed line (InvalidOperationException).
        string a1 = "# title\n\nhost paragraph\n[id]: https://example.invalid/def\n[other]: https://example.invalid/y\n\nafter\n";
        editor.Text = a1; Pump(editor);
        editor.TextArea.Caret.Line = 3; Pump(editor); Pump(editor);
        DocumentLine a1Host = editor.Document.GetLineByNumber(3);
        bool a1Folded = !OwnVisualLine(editor.TextArea.TextView, 4) && session.ReferenceBelow(a1Host) != null;
        report.Append("- A1 fold before edits: ").Append(a1Folded).Append('\n');
        StructuralCase(ref all, report, editor, "A1 type on the host line above a folded reference",
            a1, 3, delegate(SourceEditor e) {
                e.Document.Insert(e.Document.GetLineByNumber(3).EndOffset, "X");
            }, "# title\n\nhost paragraphX\n[id]: https://example.invalid/def\n[other]: https://example.invalid/y\n\nafter\n");
        StructuralCase(ref all, report, editor, "A1 delete the host line above a folded reference",
            a1, 3, delegate(SourceEditor e) {
                DocumentLine host = e.Document.GetLineByNumber(3);
                e.Document.Remove(host.Offset, host.Length + host.DelimiterLength);
            }, "# title\n\n[id]: https://example.invalid/def\n[other]: https://example.invalid/y\n\nafter\n");
        StructuralCase(ref all, report, editor, "A1 host line becomes a table header and delimiter",
            a1, 3, delegate(SourceEditor e) {
                DocumentLine host = e.Document.GetLineByNumber(3);
                DocumentLine reference = host.NextLine;
                e.Document.Replace(reference.Offset, reference.Length, "| --- | --- |");
                e.Document.Replace(host.Offset, host.Length, "| a | b |");
            }, "# title\n\n| a | b |\n| --- | --- |\n[other]: https://example.invalid/y\n\nafter\n");
        StructuralCase(ref all, report, editor, "A1 select the host line and the folded reference and delete",
            a1, 3, delegate(SourceEditor e) {
                DocumentLine host = e.Document.GetLineByNumber(3);
                DocumentLine reference = host.NextLine;
                e.Select(host.Offset, reference.EndOffset - host.Offset);
                e.TextArea.Caret.Offset = reference.EndOffset;
                Pump(e);
                EditingCommands.Delete.Execute(null, e.TextArea);
            }, "# title\n\n\n[other]: https://example.invalid/y\n\nafter\n");
        StructuralCase(ref all, report, editor, "A1 backspace at the start of the host line above a fold",
            a1, 3, delegate(SourceEditor e) {
                DocumentLine host = e.Document.GetLineByNumber(3);
                e.Select(host.Offset, 0);
                e.TextArea.Caret.Offset = host.Offset;
                Pump(e);
                EditingCommands.Backspace.Execute(null, e.TextArea);
            }, "# title\nhost paragraph\n[id]: https://example.invalid/def\n[other]: https://example.invalid/y\n\nafter\n");

        // The fold is released for the host edit and installed again before the pass ends:
        // typing on the host line must not leave the definition line permanently unfolded.
        string a1Typed = a1.Replace("host paragraph", "host paragraphX");
        string a1FoldError = null; bool a1Refolded = false;
        try {
            editor.Text = a1; Pump(editor);
            editor.TextArea.Caret.Line = 3; Pump(editor); Pump(editor);
            editor.Document.Insert(editor.Document.GetLineByNumber(3).EndOffset, "X");
            Pump(editor); Pump(editor);
            a1Refolded = editor.Document.Text == a1Typed && !OwnVisualLine(editor.TextArea.TextView, 4) &&
                session.ReferenceBelow(editor.Document.GetLineByNumber(3)) != null;
        } catch (Exception ex) { a1FoldError = ex.GetType().Name + ": " + ex.Message; }
        Check(ref all, report, "A1 typing on the host line keeps the reference folded", a1FoldError == null && a1Refolded,
            "folded=" + a1Refolded + " text=" + (editor.Document.Text == a1Typed) + " error=" + a1FoldError);

        // A5: Delete/Backspace at a line boundary joins lines through the newline. That is the
        // normal structural path; HiddenTextDelete must decline there (it must not run its own
        // selection replace across the boundary). The folded reference below is the crash case.
        string a5 = "본문 **강조**\n[id]: https://example.invalid/def\nafter\n";
        StructuralCase(ref all, report, editor, "A5 delete at the end of a line above a folded reference",
            a5, 1, delegate(SourceEditor e) {
                DocumentLine line = e.Document.GetLineByNumber(1);
                e.Select(line.EndOffset, 0);
                e.TextArea.Caret.Offset = line.EndOffset;
                Pump(e);
                EditingCommands.Delete.Execute(null, e.TextArea);
            }, a5);
        StructuralCase(ref all, report, editor, "A5 delete at the end of a line above a heading",
            "본문 **강조**\n# 제목\nafter\n", 1, delegate(SourceEditor e) {
                DocumentLine line = e.Document.GetLineByNumber(1);
                e.Select(line.EndOffset, 0);
                e.TextArea.Caret.Offset = line.EndOffset;
                Pump(e);
                EditingCommands.Delete.Execute(null, e.TextArea);
            }, "본문 **강조**# 제목\nafter\n");
        StructuralCase(ref all, report, editor, "A5 delete at the end of a line above a list item",
            "본문 **강조**\n- 항목\nafter\n", 1, delegate(SourceEditor e) {
                DocumentLine line = e.Document.GetLineByNumber(1);
                e.Select(line.EndOffset, 0);
                e.TextArea.Caret.Offset = line.EndOffset;
                Pump(e);
                EditingCommands.Delete.Execute(null, e.TextArea);
            }, "본문 **강조**- 항목\nafter\n");
        StructuralCase(ref all, report, editor, "A5 backspace at the start of a line below a folded reference",
            "before\n[id]: https://example.invalid/def\nafter\n", 3, delegate(SourceEditor e) {
                DocumentLine line = e.Document.GetLineByNumber(3);
                e.Select(line.Offset, 0);
                e.TextArea.Caret.Offset = line.Offset;
                Pump(e);
                EditingCommands.Backspace.Execute(null, e.TextArea);
            }, "before\n[id]: https://example.invalid/def\nafter\n");

        // S1: Home must reach offset 0 on a line that starts with an inline marker; only a
        // structural prefix (heading, quote, list) owns a hidden leading run.
        foreach (string s1 in new[] { "**굵게** 본문", "*기울임* 본문", "~~취소~~ 본문", "`코드` 본문", "__밑줄__ 본문" }) {
            editor.Text = s1 + "\nplain line\n"; Pump(editor);
            DocumentLine line = editor.Document.GetLineByNumber(1);
            editor.Select(0, 0);
            editor.TextArea.Caret.Offset = line.EndOffset; Pump(editor);
            EditingCommands.MoveToLineStart.Execute(null, editor.TextArea); Pump(editor);
            int home = editor.TextArea.Caret.Offset - line.Offset;
            editor.TextArea.Caret.Offset = line.Offset; Pump(editor);
            string typed = null; string error = null;
            try { editor.TextArea.PerformTextInput("x"); } catch (Exception ex) { error = ex.GetType().Name; }
            Pump(editor);
            typed = editor.Document.Text;
            string expectedTyped = s1.StartsWith("__", StringComparison.Ordinal) ? "x**밑줄** 본문\nplain line\n" : "x" + s1 + "\nplain line\n";
            bool ok = error == null && home == 0 && typed == expectedTyped;
            Check(ref all, report, "S1 Home reaches the line start before an inline marker: " + s1, ok,
                "home=" + home + " typed='" + Flat(typed) + "' error=" + error);
        }
        editor.Text = "# 제목\n"; Pump(editor);
        editor.TextArea.Caret.Offset = editor.Document.GetLineByNumber(1).EndOffset; Pump(editor);
        EditingCommands.MoveToLineStart.Execute(null, editor.TextArea); Pump(editor);
        int headingHome = editor.TextArea.Caret.Offset - editor.Document.GetLineByNumber(1).Offset;
        Check(ref all, report, "S1 heading Home still stops after the hidden prefix", headingHome == 2,
            "home=" + headingHome);

        // S2: the overlap guard in HiddenTextDelete must fall through to the unit-delete path
        // for an inline pair (a structural neighbour is not a reason to swallow the key), and
        // must still refuse to delete across a table column separator. b55: the caret on the far
        // side of the opening pair is the plain line's text start, so the line's own marker goes
        // first and the pair keeps its text (the user's real Backspace case).
        StructuralCase(ref all, report, editor, "S2 backspace before bold text in a list item removes the marker",
            "- **abc**\n", 1, delegate(SourceEditor e) {
                e.Select(4, 0);
                e.TextArea.Caret.Offset = 4;
                Pump(e);
                EditingCommands.Backspace.Execute(null, e.TextArea);
            }, "**abc**\n");
        StructuralCase(ref all, report, editor, "S2 backspace before bold text in a heading removes the marker",
            "# **abc**\n", 1, delegate(SourceEditor e) {
                e.Select(4, 0);
                e.TextArea.Caret.Offset = 4;
                Pump(e);
                EditingCommands.Backspace.Execute(null, e.TextArea);
            }, "**abc**\n");
        StructuralCase(ref all, report, editor, "S2 backspace before bold text in a table cell keeps the row",
            "| a | **b** |\n| --- | --- |\n| x | y |\n", 1, delegate(SourceEditor e) {
                DocumentLine row = e.Document.GetLineByNumber(1);
                e.Select(row.Offset + row.Length - 5, 0);
                e.TextArea.Caret.Offset = row.Offset + row.Length - 5;
                Pump(e);
                EditingCommands.Backspace.Execute(null, e.TextArea);
            }, "| a | **b** |\n| --- | --- |\n| x | y |\n");

        // A2: deleting the only visible text of a (possibly nested) inline pair takes the
        // markup with it, in one edit, so no bare "****" / empty span is left behind.
        EmptyPairCase(ref all, report, editor, "A2 nested bold+italic three stars", "***가***", "가", "");
        EmptyPairCase(ref all, report, editor, "A2 nested strike inside bold", "**~~가~~**", "가", "");
        // The live parser does not re-parse markdown inside a span, so the span case is the
        // tag pair itself (a "**" there would be literal text, not hidden markup).
        EmptyPairCase(ref all, report, editor, "A2 colour span around the only text on a line", "<span style=\"color:red\">가</span>", "가", "");
        EmptyPairCase(ref all, report, editor, "A2 span around the only text on a line", "a <span style=\"color:red\">가</span> b", "가", "a  b");

        // A4: a table cell image is measured before its bitmap decodes. Once the pixels
        // arrive the table has to re-sample its columns so the picture gets its natural width
        // (up to the column cap) instead of the width of the "![..](..)" source text.
        string wideImage = Path.Combine(dir, "fix6-wide.png");
        WriteProbePng(wideImage, 400, 80);
        string wideTable = "| left | right |\n| --- | --- |\n| one | ![shot](fix6-wide.png) |\ntail\n";
        MarkdownLivePreview.DiagImageWidth = 0; MarkdownLivePreview.DiagImageHeight = 0;
        MarkdownLivePreview.ProbeImageDecodeDelay = 600;
        try {
            editor.Text = wideTable;
            editor.TextArea.Caret.Line = 4;
            Pump(editor);
            double early = MarkdownLivePreview.DiagImageWidth;
            double best = 0;
            for (int attempt = 0; attempt < 300 && best < 340; attempt++) {
                Pump(editor);
                if (MarkdownLivePreview.DiagImageWidth > best) best = MarkdownLivePreview.DiagImageWidth;
                System.Threading.Thread.Sleep(10);
            }
            Check(ref all, report, "A4 a decoded table cell image widens its column", best >= 340 && editor.Document.Text == wideTable,
                "drawn=" + Num(best) + " early=" + Num(early) + " text=" + (editor.Document.Text == wideTable));
        } catch (Exception ex) {
            report.Append("FAIL A4 a decoded table cell image widens its column threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            all = false;
        } finally {
            MarkdownLivePreview.ProbeImageDecodeDelay = 0;
        }

        // S4: a scroll that re-syncs the visible reference lines must reuse the folded run,
        // not walk the whole run again for every visible line.
        StringBuilder runText = new StringBuilder("host paragraph\n");
        for (int i = 0; i < 800; i++) runText.Append("[id").Append(i).Append("]: https://example.invalid/def").Append(i).Append('\n');
        runText.Append("\ntail\n");
        editor.Text = runText.ToString(); Pump(editor); Pump(editor);
        for (int attempt = 0; attempt < 150 && OwnVisualLine(editor.TextArea.TextView, 2); attempt++) {
            System.Threading.Thread.Sleep(10);
            Pump(editor);
        }
        bool runFolded = !OwnVisualLine(editor.TextArea.TextView, 2);
        MarkdownLivePreview.DiagReferenceScanLines = 0;
        editor.ScrollToVerticalOffset(editor.VerticalOffset + 40); Pump(editor); Pump(editor);
        long scanned = MarkdownLivePreview.DiagReferenceScanLines;
        Check(ref all, report, "S4 a scroll reuses the reference run instead of rescanning it",
            runFolded && scanned <= 400, "folded=" + runFolded + " scanned=" + scanned + " run=800");

        // S6: a composition message for another window (the find box) must not start the
        // editor's composition machinery while the text area is not focused.
        MethodInfo composition = typeof(MarkdownLivePreview.Session).GetMethod("CompositionMessage", BindingFlags.Instance | BindingFlags.NonPublic);
        if (composition == null) throw new MissingMemberException("probe: Session has no method 'CompositionMessage'");
        // Another control (the find box) owns the keyboard in the reported case; a disabled
        // editor cannot hold keyboard focus, so the same guard is measured without a user.
        bool wasEnabled = editor.IsEnabled;
        bool unfocused = false; long callbacksBefore = 0, callbacksAfter = 0;
        try {
            editor.IsEnabled = false;
            Pump(editor);
            unfocused = !editor.TextArea.IsKeyboardFocused && !editor.ImeBusy;
            callbacksBefore = session.CompositionCallbacks;
            object[] startArgs = new object[] { IntPtr.Zero, 0x010D, IntPtr.Zero, IntPtr.Zero, false };
            composition.Invoke(session, startArgs);
            Pump(editor); Pump(editor);
            callbacksAfter = session.CompositionCallbacks;
            object[] endArgs = new object[] { IntPtr.Zero, 0x010E, IntPtr.Zero, IntPtr.Zero, false };
            composition.Invoke(session, endArgs);
            Pump(editor);
        } finally {
            editor.IsEnabled = wasEnabled;
            Pump(editor);
        }
        Check(ref all, report, "S6 an unfocused composition message is ignored",
            unfocused && callbacksAfter == callbacksBefore,
            "unfocused=" + unfocused + " callbacks=" + (callbacksAfter - callbacksBefore));

        // S3: widening a selection keeps its direction: a caret that sat at the start keeps
        // the anchor at the far end (shift extension then grows from that end).
        MethodInfo widen = typeof(MarkdownLivePreview.Session).GetMethod("WidenHiddenSelection", BindingFlags.Instance | BindingFlags.NonPublic);
        if (widen == null) throw new MissingMemberException("probe: Session has no method 'WidenHiddenSelection'");
        editor.Text = "a **bold** b"; Pump(editor);
        editor.Select(3, 1); editor.TextArea.Caret.Offset = 3; Pump(editor);
        widen.Invoke(session, null); Pump(editor);
        int backAnchor = editor.Document.GetOffset(editor.TextArea.Selection.StartPosition.Location);
        bool backDirection = editor.SelectionStart == 2 && editor.SelectionLength == 2 && editor.CaretOffset == 2 && backAnchor == 4;
        editor.Text = "a **bold** b"; Pump(editor);
        editor.Select(2, 1); editor.TextArea.Caret.Offset = 3; Pump(editor);
        widen.Invoke(session, null); Pump(editor);
        int forwardAnchor = editor.Document.GetOffset(editor.TextArea.Selection.StartPosition.Location);
        bool forwardDirection = editor.SelectionStart == 2 && editor.SelectionLength == 2 && editor.CaretOffset == 4 && forwardAnchor == 2;
        Check(ref all, report, "S3 widening keeps the selection direction", backDirection && forwardDirection,
            "back caret/start/anchor=" + editor.CaretOffset + "/" + editor.SelectionStart + "/" + backAnchor +
            " forward=" + forwardAnchor + " ok=" + backDirection + "/" + forwardDirection);

        // S3b: an endpoint inside the invisible line prefix widens OUTWARD (the start to the
        // prefix's own start), never forward to the text, and a selection wholly inside the
        // prefix cannot collapse to nothing.
        editor.Text = "## 제목\n본문"; Pump(editor);
        editor.Select(1, 1); editor.TextArea.Caret.Offset = 2; Pump(editor);
        widen.Invoke(session, null); Pump(editor);
        bool prefixOutward = editor.SelectionStart == 0 && editor.SelectionLength == 3 && editor.CaretOffset == 3;
        editor.Text = "## 제목\n본문"; Pump(editor);
        editor.Select(1, 2); editor.TextArea.Caret.Offset = 3; Pump(editor);
        widen.Invoke(session, null); Pump(editor);
        bool prefixNotCollapsed = editor.SelectionStart == 0 && editor.SelectionLength == 3;
        Check(ref all, report, "S3b a prefix endpoint widens outward and never collapses",
            prefixOutward && prefixNotCollapsed,
            "outward start/length/caret=" + editor.SelectionStart + "/" + editor.SelectionLength + "/" + editor.CaretOffset +
            " ok=" + prefixOutward + "/" + prefixNotCollapsed);

        // A6: a multi-line drag that ends at the left edge of a hidden "# " prefix lands
        // inside the prefix; the whole prefix belongs to the selection (line.Offset), so
        // deleting the lines cannot leave a bare "#".
        editor.Text = "one\n# 제목\ntail line\n"; Pump(editor);
        DocumentLine a6Second = editor.Document.GetLineByNumber(2);
        DocumentLine a6Third = editor.Document.GetLineByNumber(3);
        editor.Select(a6Second.Offset + 1, a6Third.Offset - (a6Second.Offset + 1));
        editor.TextArea.Caret.Offset = a6Third.Offset;
        Pump(editor);
        string a6Error = null;
        try { session.SnapHiddenPrefixes(); } catch (Exception ex) { a6Error = ex.GetType().Name; }
        Pump(editor);
        int a6Start = editor.SelectionStart;
        bool a6Snapped = a6Error == null && a6Start == a6Second.Offset;
        string a6Text = null;
        if (a6Error == null) {
            try { EditingCommands.Delete.Execute(null, editor.TextArea); } catch (Exception ex) { a6Error = ex.GetType().Name; }
            Pump(editor);
            a6Text = editor.Document.Text;
        }
        Check(ref all, report, "A6 a multi-line selection includes the whole hidden prefix",
            a6Snapped && a6Error == null && a6Text == "one\ntail line\n",
            "start=" + (a6Start - a6Second.Offset) + " text='" + Flat(a6Text) + "' error=" + a6Error);

        // A3: attach/dispose cycles return every hook they install. The product counts the
        // installed handler sets; a leaked PreviewExecuted/TextEntering handler keeps it high.
        int setsBefore = MarkdownLivePreview.Session.LiveHandlerSets;
        string a3Error = null; bool attached = false, released = false;
        try {
            var scratch = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = true };
            scratch.Text = "a **bold** b\n";
            var scratchSettings = new MarkdownLivePreview.Settings {
                FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, Dark = false, WordWrap = true, BaseDirectory = dir
            };
            var scratchSession = MarkdownLivePreview.Attach(scratch, scratchSettings);
            attached = MarkdownLivePreview.Session.LiveHandlerSets == setsBefore + 1;
            scratchSession.Dispose();
            released = MarkdownLivePreview.Session.LiveHandlerSets == setsBefore;
        } catch (Exception ex) { a3Error = ex.GetType().Name + ": " + ex.Message; }
        Check(ref all, report, "A3 a disposed session releases its attach count", a3Error == null && attached && released,
            "attached=" + attached + " released=" + released + " error=" + a3Error);

        Wave293Cases(ref all, report, dir);
    }

    static void Wave293Cases(ref bool all, StringBuilder report, string dir) {
        const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        // N31: keyboard delete during active table drag rebases anchor without crashing.
        {
            var e = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = false, Background = Brushes.White, Foreground = Brushes.Black };
            e.Text = "| a | b |\n| --- | --- |\n| c | d |\n";
            var s = new MarkdownLivePreview.Settings { FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, Dark = false, WordWrap = false, BaseDirectory = dir, HideMarkers = true };
            var sess = MarkdownLivePreview.Attach(e, s);
            var w = new Window { Left = -20000, Top = 0, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = e };
            string err = null;
            bool active = false;
            try {
                w.Show(); Pump(e);
                sess.BeginTableDrag(e.Document.TextLength - 2);
                e.Document.Remove(0, 6);
                Pump(e);
                active = sess.TableDragActive;
                sess.EndTableDrag();
            } catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            try { sess.Dispose(); } catch (Exception) { }
            try { w.Close(); } catch (Exception) { }
            Check(ref all, report, "N31 table drag anchor rebases on edit without crashing", err == null && active, "active=" + active + " err=" + err);
        }
        // N43: hovering right margin of unwrapped code block keeps copy hover active.
        {
            var e = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = false, Background = Brushes.White, Foreground = Brushes.Black };
            e.Text = "```txt\nhi\n```\n";
            var s = new MarkdownLivePreview.Settings { FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, Dark = false, WordWrap = false, BaseDirectory = dir, HideMarkers = true };
            var sess = MarkdownLivePreview.Attach(e, s);
            var w = new Window { Left = -20000, Top = 0, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = e };
            string err = null;
            int opener = -1;
            try {
                w.Show(); Pump(e);
                e.TextArea.TextView.EnsureVisualLines();
                VisualLine line2 = e.TextArea.TextView.GetVisualLine(2);
                MethodInfo refresh = typeof(MarkdownLivePreview.Session).GetMethod("RefreshHoverAt", Members);
                if (line2 != null && refresh != null) {
                    Point rightMargin = new Point(Math.Max(300, e.TextArea.TextView.ActualWidth - 40), line2.VisualTop - e.TextArea.TextView.VerticalOffset + line2.Height / 2);
                    refresh.Invoke(sess, new object[] { rightMargin, false, false });
                    opener = sess.CodeCopyOpener;
                }
            } catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            try { sess.Dispose(); } catch (Exception) { }
            try { w.Close(); } catch (Exception) { }
            Check(ref all, report, "N43 hover over right margin of unwrapped code block keeps copy hover", err == null && opener == 1, "opener=" + opener + " err=" + err);
        }
        // N28/N34/N36/N67: hidden-row caret targets and tri-state mark navigation.
        {
            var e = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = true, Background = Brushes.White, Foreground = Brushes.Black };
            e.Text = "---\ntitle: x\n---";
            var s = new MarkdownLivePreview.Settings { FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, Dark = false, WordWrap = true, BaseDirectory = dir, HideMarkers = true };
            var sess = MarkdownLivePreview.Attach(e, s);
            var w = new Window { Left = -20000, Top = 0, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = e };
            string err = null;
            bool okFmEof = false, okFenceAfterFm = false, okSetext = false, okDetails = false;
            try {
                w.Show(); Pump(e);
                int t;
                int st = sess.TryHiddenMarkCaretTargetState(e.Document.GetLineByNumber(3), out t, true);
                okFmEof = st == 1 && t == e.Document.GetLineByNumber(2).EndOffset;

                e.Text = "---\ntitle: x\n---\n```txt\ncode\n```\n";
                Pump(e);
                st = sess.TryHiddenMarkCaretTargetState(e.Document.GetLineByNumber(3), out t, true);
                okFenceAfterFm = st == 1 && t == e.Document.GetLineByNumber(5).Offset;

                e.Text = "Title\n===\nbody\n";
                Pump(e);
                MethodInfo clamp = typeof(MarkdownLivePreview.Session).GetMethod("ClampCommitOffset", Members);
                int clamped = clamp == null ? -1 : (int)clamp.Invoke(sess, new object[] { e.Document.GetLineByNumber(2).Offset });
                okSetext = clamped >= e.Document.GetLineByNumber(3).Offset || clamped == e.Document.GetLineByNumber(1).EndOffset;

                e.Text = "```txt\ncode\n```\n<details>\n<summary>s</summary>\nhidden\n</details>\nafter\n";
                Pump(e);
                st = sess.TryHiddenMarkCaretTargetState(e.Document.GetLineByNumber(3), out t, true);
                okDetails = st == 1 && e.Document.GetLineByOffset(t).LineNumber != 6;
            } catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            try { sess.Dispose(); } catch (Exception) { }
            try { w.Close(); } catch (Exception) { }
            Check(ref all, report, "N28/N34/N36/N67 hidden-row caret targets skip fences/front-matter/setext/details",
                err == null && okFmEof && okFenceAfterFm && okSetext && okDetails,
                "fmEof=" + okFmEof + " fenceAfterFm=" + okFenceAfterFm + " setext=" + okSetext + " details=" + okDetails + " err=" + err);
        }
        // N44: fence inside expanded HTML table is not treated as markdown code fence.
        {
            var e = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = true, Background = Brushes.White, Foreground = Brushes.Black };
            e.Text = "<table>\n<tr><td>\n```txt\ncode\n```\n</td></tr>\n</table>\n";
            var s = new MarkdownLivePreview.Settings { FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, Dark = false, WordWrap = true, BaseDirectory = dir, HideMarkers = true };
            var sess = MarkdownLivePreview.Attach(e, s);
            var w = new Window { Left = -20000, Top = 0, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = e };
            string err = null;
            bool ok = false;
            try {
                w.Show(); Pump(e);
                MarkdownLivePreview.LineInfo line3 = sess.Info(e.Document.GetLineByNumber(3));
                ok = line3 != null && !line3.FenceLine && !line3.Code;
            } catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            try { sess.Dispose(); } catch (Exception) { }
            try { w.Close(); } catch (Exception) { }
            Check(ref all, report, "N44 fence inside HTML table is not parsed as code fence", err == null && ok, "ok=" + ok + " err=" + err);
        }
        // N47/N48: InsertPartialClose keeps non-code armed markers outside code and escapes trailing backslash.
        {
            var e = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = true, Background = Brushes.White, Foreground = Brushes.Black };
            var s = new MarkdownLivePreview.Settings { FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, Dark = false, WordWrap = true, BaseDirectory = dir, HideMarkers = true };
            var sess = MarkdownLivePreview.Attach(e, s);
            var w = new Window { Left = -20000, Top = 0, Width = 800, Height = 600, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Content = e };
            string err = null;
            string afterCode = null, afterEsc = null;
            try {
                w.Show();
                MethodInfo insertPartial = typeof(MarkdownLivePreview.Session).GetMethod("InsertPartialClose", Members);
                if (insertPartial != null) {
                    e.Text = "`abc`"; Pump(e);
                    DocumentLine l1 = e.Document.GetLineByNumber(1);
                    var i1 = sess.Info(l1);
                    var sp1 = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseInlineText(i1.Text, false, true), i1.Text);
                    object[] args1 = new object[] { l1, i1, sp1, 4, "`", "**", "x", "**", "`", "", 0, false };
                    insertPartial.Invoke(sess, args1);
                    afterCode = e.Document.Text;

                    e.Text = "**ab** "; Pump(e);
                    DocumentLine l2 = e.Document.GetLineByNumber(1);
                    var i2 = sess.Info(l2);
                    var sp2 = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseInlineText(i2.Text, false, true), i2.Text);
                    object[] args2 = new object[] { l2, i2, sp2, 7, "**", "", "\\", "", "**", "", 0, false };
                    insertPartial.Invoke(sess, args2);
                    afterEsc = e.Document.Text;
                }
            } catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            try { sess.Dispose(); } catch (Exception) { }
            try { w.Close(); } catch (Exception) { }
            Check(ref all, report, "N47/N48 InsertPartialClose avoids code nesting and escapes trailing backslash",
                err == null && afterCode == "`abc`**x**" && afterEsc != null && afterEsc.Contains("\\\\**"),
                "code='" + Flat(afterCode) + "' esc='" + Flat(afterEsc) + "' err=" + err);
        }
    }

    static string Flat(string text) {
        return text == null ? "null" : text.Replace("\r", "").Replace("\n", "\\n");
    }

    // Runs one generated edit on its own editor and compares the whole source afterwards.
    // A collapsed-line layout failure leaves the visual line list mid-construction, so a
    // shared view could not run the next case; every case builds and drops its own session.
    static void StructuralCase(ref bool all, StringBuilder report, SourceEditor editor, string name,
        string text, int caretLine, Action<SourceEditor> edit, string expected) {
        SourceEditor caseEditor = new SourceEditor {
            FontFamily=new FontFamily("Malgun Gothic"), FontSize=16, WordWrap=true,
            Background=Brushes.White, Foreground=Brushes.Black
        };
        caseEditor.TextArea.TextView.LineHeight = double.NaN;
        Window caseWindow = null;
        MarkdownLivePreview.Session caseSession = null;
        string error = null, actual = null;
        try {
            caseEditor.Text = text;
            var caseSettings = new MarkdownLivePreview.Settings {
                FontSize=16, Family="Malgun Gothic", LinePercent=150, Dark=false,
                WordWrap=true, BaseDirectory=String.Empty, HideMarkers=true
            };
            caseSession = MarkdownLivePreview.Attach(caseEditor, caseSettings);
            caseWindow = new Window {
                Left=-20000, Top=0, Width=900, Height=1100, ShowInTaskbar=false,
                ShowActivated=false, WindowStyle=WindowStyle.None, Content=caseEditor
            };
            caseWindow.Show();
            Pump(caseEditor);
            caseEditor.TextArea.Caret.Line = caretLine;
            Pump(caseEditor); Pump(caseEditor);
            edit(caseEditor);
            Pump(caseEditor);
            caseEditor.TextArea.TextView.EnsureVisualLines();
            actual = caseEditor.Document.Text;
        } catch (Exception ex) {
            error = ex.GetType().Name + ": " + ex.Message;
        }
        if (error == null) {
            try { actual = caseEditor.Document.Text; } catch (Exception) { }
        }
        try { if (caseSession != null) caseSession.Dispose(); } catch (Exception) { }
        try { if (caseWindow != null) caseWindow.Close(); } catch (Exception) { }
        bool ok = error == null && actual == expected;
        report.Append(ok ? "PASS " : "FAIL ").Append(name).Append(": ");
        if (error != null) report.Append("threw ").Append(error).Append("; ");
        report.Append("text='").Append(Flat(actual)).Append("' expected='").Append(Flat(expected)).Append("'\n");
        if (!ok) all = false;
    }

    // Selects the visible text of one inline pair, deletes it and expects the source that
    // remains; one undo has to bring back the exact original.
    static void EmptyPairCase(ref bool all, StringBuilder report, SourceEditor editor, string name,
        string text, string visible, string expected) {
        editor.Text = text;
        Pump(editor);
        int at = text.IndexOf(visible, StringComparison.Ordinal);
        string error = null, actual = null, restored = null;
        ICSharpCode.AvalonEdit.Document.UndoStack undo = editor.Document.UndoStack;
        int limit = undo.SizeLimit;
        undo.SizeLimit = 20;
        try {
            editor.Select(at, visible.Length);
            editor.TextArea.Caret.Offset = at + visible.Length;
            Pump(editor);
            EditingCommands.Backspace.Execute(null, editor.TextArea);
            Pump(editor);
            actual = editor.Document.Text;
            if (undo.CanUndo) undo.Undo();
            Pump(editor);
            restored = editor.Document.Text;
        } catch (Exception ex) {
            error = ex.GetType().Name + ": " + ex.Message;
        } finally {
            undo.SizeLimit = limit;
        }
        bool ok = error == null && actual == expected && restored == text;
        report.Append(ok ? "PASS " : "FAIL ").Append(name).Append(": ");
        if (error != null) report.Append("threw ").Append(error).Append("; ");
        report.Append("text='").Append(Flat(actual)).Append("' expected='").Append(expected)
            .Append("' undo='").Append(Flat(restored)).Append("'\n");
        if (!ok) all = false;
    }

    // A visual line that starts at this document line. A folded line has none of its own.
    static bool OwnVisualLine(TextView view, int lineNumber) {
        VisualLine line = view.GetVisualLine(lineNumber);
        return line != null && line.FirstDocumentLine.LineNumber == lineNumber;
    }
}
}
