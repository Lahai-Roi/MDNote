using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
// --html-table-probe <folder>: tests HtmlTableModel.Parse, live view (basic + live + reading),
// editing + undo, print FlowDocument, and HTML export. Report <folder>\html-table-probe.txt.
static class HtmlTableProbe {
    static bool all = true;
    static readonly StringBuilder report = new StringBuilder();
    static string folder;

    static void Check(string name, bool ok, string detail) {
        report.Append(ok ? "PASS " : "FAIL ").Append(name);
        if (detail != null && detail.Length > 0) report.Append(": ").Append(detail);
        report.Append('\n');
        if (!ok) all = false;
    }

    static void Note(string text) { report.Append("INFO ").Append(text).Append('\n'); }
    static string N(double value) { return value.ToString("0.##", CultureInfo.InvariantCulture); }

    sealed class Env : IDisposable {
        internal SourceEditor Editor;
        internal MarkdownLivePreview.Session Session;
        internal MarkdownLivePreview.Settings Settings;
        internal Window Window;
        public void Dispose() {
            try { if (Session != null) Session.Dispose(); } catch (Exception) { }
            try { if (Window != null) Window.Close(); } catch (Exception) { }
        }
    }

    static MarkdownLivePreview.Settings NewSettings(bool hideMarkers, bool dark, bool readOnly) {
        return new MarkdownLivePreview.Settings {
            FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, Dark = dark, WordWrap = true,
            BaseDirectory = folder, HideMarkers = hideMarkers, ReadOnly = readOnly
        };
    }

    static void Pump(Env env) {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
        env.Editor.UpdateLayout();
        env.Editor.TextArea.TextView.EnsureVisualLines();
    }

    static bool WaitFor(Env env, Func<bool> condition, int milliseconds) {
        Stopwatch watch = Stopwatch.StartNew();
        while (true) {
            Pump(env);
            if (condition()) return true;
            if (watch.ElapsedMilliseconds >= milliseconds) return false;
            Thread.Sleep(10);
        }
    }

    static void PumpFor(Env env, int milliseconds) {
        WaitFor(env, delegate { return false; }, milliseconds);
    }

    static Env Open(string text, bool hideMarkers, bool dark, double width) {
        var env = new Env();
        env.Editor = new SourceEditor {
            FontFamily = new FontFamily("Malgun Gothic"), FontSize = 16, WordWrap = true,
            Background = dark ? new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x24)) : Brushes.White,
            Foreground = dark ? Brushes.White : Brushes.Black
        };
        env.Editor.TextArea.TextView.LineHeight = double.NaN;
        env.Editor.Text = text;
        env.Settings = NewSettings(hideMarkers, dark, false);
        env.Session = MarkdownLivePreview.Attach(env.Editor, env.Settings);
        env.Window = new Window {
            Left = -20000, Top = 0, Width = width, Height = 1000, ShowInTaskbar = false, ShowActivated = false,
            WindowStyle = WindowStyle.None, Content = env.Editor
        };
        env.Window.Show();
        Pump(env);
        return env;
    }

    static void Caret(Env env, int line, int column) {
        env.Editor.TextArea.Caret.Line = line;
        env.Editor.TextArea.Caret.Column = column;
        Pump(env);
    }

    static HtmlTableElement TableElem(Env env, int number) {
        VisualLine visual = env.Editor.TextArea.TextView.GetVisualLine(number);
        if (visual == null) return null;
        foreach (VisualLineElement element in visual.Elements) {
            var table = element as HtmlTableElement;
            if (table != null) return table;
        }
        return null;
    }

    static bool Shown(Env env, int number) { return TableElem(env, number) != null; }

    static bool Folded(Env env, int opener, int last) {
        VisualLine visual = env.Editor.TextArea.TextView.GetVisualLine(opener);
        return visual != null && visual.FirstDocumentLine.LineNumber == opener && visual.LastDocumentLine.LineNumber == last;
    }

    static bool OwnLine(Env env, int number) {
        VisualLine visual = env.Editor.TextArea.TextView.GetVisualLine(number);
        return visual != null && visual.FirstDocumentLine.LineNumber == number;
    }

    internal static int Run(string outDir) {
        folder = Path.GetFullPath(outDir);
        Directory.CreateDirectory(folder);
        string pass = Path.Combine(folder, "html-table-probe-PASS.txt");
        string fail = Path.Combine(folder, "html-table-probe-FAIL.txt");
        report.Append("# HtmlTableProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
        Check("fb18r15-linesig-extra-gt", HtmlTableModel.TableCloseScanner.LineSignature("  data-arrow=\"->\"") != HtmlTableModel.TableCloseScanner.LineSignature("  data-arrow=\"->\">"), "multiline tag close");
        Check("fb18r15-linesig-script-delim", HtmlTableModel.TableCloseScanner.LineSignature("</scriptx>") != HtmlTableModel.TableCloseScanner.LineSignature("</script>"), "closing rawtext tag delim");
        Check("fb18r15-linesig-quote-gt-order", HtmlTableModel.TableCloseScanner.LineSignature("x>\"\"") != HtmlTableModel.TableCloseScanner.LineSignature("x\">\""), "quote vs gt order");
        Check("fb18r15-linesig-comment-overlap", HtmlTableModel.TableCloseScanner.LineSignature("<!-->") != HtmlTableModel.TableCloseScanner.LineSignature("<!--x>"), "comment close overlap");
        Check("fb18r15-linesig-comment-3vs4-dash", HtmlTableModel.TableCloseScanner.LineSignature("<!--->") != HtmlTableModel.TableCloseScanner.LineSignature("<!---->"), "comment 3 vs 4 dashes");
        Check("fb18r16-linesig-gt-trailing-nonspace",
            HtmlTableModel.TableCloseScanner.LineSignature(">x") != HtmlTableModel.TableCloseScanner.LineSignature(">") &&
            HtmlTableModel.TableCloseScanner.LineSignature(">   ") == HtmlTableModel.TableCloseScanner.LineSignature(">") &&
            HtmlTableModel.TableCloseScanner.LineSignature("</table><!-- c -->") == HtmlTableModel.TableCloseScanner.LineSignature("</table><!-- d -->") &&
            HtmlTableModel.TableCloseScanner.LineSignature("</table><!-- c -->x") != HtmlTableModel.TableCloseScanner.LineSignature("</table><!-- c -->") &&
            HtmlTableModel.TableCloseScanner.LineSignature("<td>a</td>") == HtmlTableModel.TableCloseScanner.LineSignature("<td>b</td>"),
            "trailing non-space after > distinguishes invalid close tail");
        Check("fb18r15-tokenizer-selfclosing-quote",
            HtmlTableModel.FindCloseLine(new string[] { "<table>", "<tr><td><script /\"\">a</td></tr>", "</table>" }, 0) < 0 &&
            HtmlTableModel.FindCloseLine(new string[] { "<table>", "<tr><td><script />a</td></tr>", "</table>" }, 0) == 2 &&
            HtmlTableModel.FindCloseLine(new string[] { "<table>", "<tr><td><script/", ">a</td></tr>", "</table>" }, 0) < 0,
            "self-closing resets on quote and line end");
        int exit = 0;
        Stopwatch total = Stopwatch.StartNew();
        try {
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            long guardsBefore = MarkdownLivePreview.DiagFoldGuards;
            ParseChecks();
            NoTableCase();
            LiveViewCases(true);
            LiveViewCases(false);
            InvalidatePerfAndPreCase();
            OverlappingFoldsCase();
            OffScreenTopCases();
            EditAndUndoCase();
            PrintChecks();
            HtmlExportChecks();
            CommentAndQuoteCloseChecks();
            PipeTableTypingCostCase();
            ManyHtmlTablesCaretCostCase();
            OpenerAttributeEditPreservesDownstreamCase();
            VisibleTablesKeepLiveLayoutsCase();
            InvalidatePastCommentedCloseCase();
            ForgetTableKeySourceClearsLiveExtentCase();
            BasicSearchHtmlTableCase();
            TrailingHtmlAfterTableAndFencedShortcutCase();
            TableExtentSingleOwnerCase();
            OneLineTableCases();
            ShiftSelectBoundaryCase();
            Check("no fold guards tripped", MarkdownLivePreview.DiagFoldGuards == guardsBefore,
                "guards+" + (MarkdownLivePreview.DiagFoldGuards - guardsBefore));
        } catch (Exception ex) {
            exit = 1;
            all = false;
            report.Append("FAIL probe exception: ").Append(ex).Append('\n');
        }
        Note("probe time " + total.ElapsedMilliseconds + " ms");
        report.Append("\n").Append(all ? "RESULT PASS" : "RESULT FAIL").Append('\n');
        string text = report.ToString();
        File.WriteAllText(Path.Combine(folder, "html-table-probe.txt"), text, new UTF8Encoding(false));
        File.WriteAllText(all && exit == 0 ? pass : fail, text, new UTF8Encoding(false));
        return all && exit == 0 ? 0 : 1;
    }

    static string PlainRuns(HtmlTableRun[] runs) {
        if (runs == null) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < runs.Length; i++) sb.Append(runs[i].Break ? "\n" : (runs[i].Text ?? ""));
        return sb.ToString();
    }

    static void ParseChecks() {
        Check("parse opener rules",
            HtmlTableModel.IsTableOpener("<table>") &&
            HtmlTableModel.IsTableOpener("   <TABLE border=\"1\">") &&
            HtmlTableModel.IsTableOpener("<table") &&
            !HtmlTableModel.IsTableOpener("    <table>") &&
            !HtmlTableModel.IsTableOpener("\t<table>") &&
            !HtmlTableModel.IsTableOpener("<tablex>"), null);
        HtmlTableModel slashAttr = HtmlTableModel.Parse("<table><tr><td align=center/>x</td></tr></table>");
        Check("r52 unquoted attribute trailing slash",
            slashAttr != null && slashAttr.Rows.Length == 1 && slashAttr.Rows[0].Cells.Length == 1 &&
            slashAttr.Rows[0].Cells[0].Align == HtmlTableAlign.Center,
            slashAttr == null ? "null" : "align=" + slashAttr.Rows[0].Cells[0].Align);

        string sample =
            "<table>\n" +
            "  <caption><b>Cap</b> &amp; &lt;1&gt; &#39;x&#39; &#65;&#x42;&nbsp;y</caption>\n" +
            "  <thead>\n" +
            "    <tr align=\"right\">\n" +
            "      <th colspan=\"2\" style=\"text-align:center\">Head<br>Two</th>\n" +
            "      <th>Def</th>\n" +
            "    </tr>\n" +
            "  </thead>\n" +
            "  <tbody>\n" +
            "    <tr>\n" +
            "      <td rowspan=\"2\" align=\"left\"><b>B</b> <i>I</i> <code>C</code> <s>S</s></td>\n" +
            "      <td><a href=\"https://x\">Link</a></td>\n" +
            "      <td><img src=\"x.png\" alt=\"AltImg\"></td>\n" +
            "    </tr>\n" +
            "    <tr>\n" +
            "      <td style=\"color:red; text-align:right\">R1</td>\n" +
            "      <td>R2</td>\n" +
            "    </tr>\n" +
            "  </tbody>\n" +
            "</table>";
        HtmlTableModel m = HtmlTableModel.Parse(sample);
        Check("parse rich sample succeeds", m != null && m.Rows.Length == 3 && m.ColumnCount == 3,
            m == null ? "null" : "rows=" + m.Rows.Length + " cols=" + m.ColumnCount);
        if (m != null) {
            string cap = PlainRuns(m.Caption);
            Check("parse caption + entities + nbsp", cap == "Cap & <1> 'x' AB\u00A0y", "cap=[" + cap + "]");
            HtmlTableCell h0 = m.Rows[0].Cells[0];
            HtmlTableCell h1 = m.Rows[0].Cells[1];
            Check("parse th + colspan + br + align",
                h0.IsTh && h0.IsHeader && h0.ColSpan == 2 && h0.Align == HtmlTableAlign.Center && PlainRuns(h0.Runs) == "Head\nTwo",
                "span=" + h0.ColSpan + " align=" + h0.Align + " text=[" + PlainRuns(h0.Runs) + "]");
            Check("parse tr align inherited by th", h1.IsTh && h1.Align == HtmlTableAlign.Right, "align=" + h1.Align);
            HtmlTableCell c0 = m.Rows[1].Cells[0];
            Check("parse rowspan + inline tags",
                c0.RowSpan == 2 && !c0.IsTh && c0.Runs.Length >= 4 && c0.Runs[0].Bold && c0.Runs[2].Italic && c0.Runs[4].Code && c0.Runs[6].Strike,
                "rowspan=" + c0.RowSpan + " runs=" + c0.Runs.Length);
            Check("parse a and img alt",
                PlainRuns(m.Rows[1].Cells[1].Runs) == "Link" && PlainRuns(m.Rows[1].Cells[2].Runs) == "AltImg",
                "a=" + PlainRuns(m.Rows[1].Cells[1].Runs) + " img=" + PlainRuns(m.Rows[1].Cells[2].Runs));
            HtmlTableCell r2c0 = m.Rows[2].Cells[0];
            Check("parse rowspan shifts next row col + style text-align",
                r2c0.Col == 1 && r2c0.Align == HtmlTableAlign.Right && PlainRuns(r2c0.Runs) == "R1",
                "col=" + r2c0.Col + " align=" + r2c0.Align);
        }

        // R42-06: block elements inside td/th keep line boundaries without leading or trailing breaks.
        string blockSample =
            "<table><tr>" +
            "<td><p>First</p><p>Second</p></td>" +
            "<td><p>Only</p></td>" +
            "<td><ul><li>One</li><li>Two</li></ul></td>" +
            "<td><p>Trim </p> \n <p> Next</p></td>" +
            "</tr></table>";
        HtmlTableVisibleMap blockMap;
        HtmlTableModel bm = HtmlTableModel.Parse(blockSample);
        bool bmVis = HtmlTableModel.ParseVisible(blockSample, 0, out blockMap);
        Check("R42-06 block tags inside table cells keep line breaks",
            bm != null && bmVis && blockMap != null && bm.Rows.Length == 1 && bm.Rows[0].Cells.Length == 4 &&
            PlainRuns(bm.Rows[0].Cells[0].Runs) == "First\nSecond" &&
            PlainRuns(bm.Rows[0].Cells[1].Runs) == "Only" &&
            PlainRuns(bm.Rows[0].Cells[2].Runs) == "One\nTwo" &&
            PlainRuns(bm.Rows[0].Cells[3].Runs) == "Trim\nNext",
            bm == null ? "null" : PlainRuns(bm.Rows[0].Cells[0].Runs) + " | " + PlainRuns(bm.Rows[0].Cells[1].Runs) + " | " + PlainRuns(bm.Rows[0].Cells[2].Runs) + " | " + PlainRuns(bm.Rows[0].Cells[3].Runs));

        // R43-08: explicit <br> after </p> keeps the blank line in model and visible map.
        const string pBrSample = "<table><tr><td><p>First</p><br>Second</td></tr></table>";
        HtmlTableVisibleMap pBrMap;
        HtmlTableModel pBrModel = HtmlTableModel.Parse(pBrSample);
        bool pBrVis = HtmlTableModel.ParseVisible(pBrSample, 0, out pBrMap);
        Check("R43-08 p followed by br keeps blank line inside table cell",
            pBrModel != null && pBrVis && pBrMap != null && pBrModel.Rows.Length == 1 && pBrModel.Rows[0].Cells.Length == 1 &&
            PlainRuns(pBrModel.Rows[0].Cells[0].Runs) == "First\n\nSecond" && pBrMap.Text == "First\n\nSecond",
            pBrModel == null ? "null" : PlainRuns(pBrModel.Rows[0].Cells[0].Runs).Replace("\n", "\\n") + " / " + (pBrMap == null ? "null" : pBrMap.Text.Replace("\n", "\\n")));

        const string unclosedTdCap1 = "<table><tr><td>first<caption>Cap<tr><td>second</table>";
        const string unclosedTdCap2 = "<table><tr><td>first</td><caption>Cap<td>second</table>";
        HtmlTableModel utc1 = HtmlTableModel.Parse(unclosedTdCap1);
        HtmlTableModel utc2 = HtmlTableModel.Parse(unclosedTdCap2);
        Check("fb18r7-sol2 caption closes open td and row uniformly",
            utc1 != null && utc1.Caption != null && PlainRuns(utc1.Caption) == "Cap" &&
            utc1.Rows.Length == 2 && PlainRuns(utc1.Rows[0].Cells[0].Runs) == "first" && PlainRuns(utc1.Rows[1].Cells[0].Runs) == "second" &&
            utc2 != null && utc2.Caption != null && PlainRuns(utc2.Caption) == "Cap" &&
            utc2.Rows.Length == 2 && PlainRuns(utc2.Rows[0].Cells[0].Runs) == "first" && PlainRuns(utc2.Rows[1].Cells[0].Runs) == "second",
            "utc1=" + (utc1 == null ? "null" : utc1.Rows.Length + "/" + PlainRuns(utc1.Caption)) +
            " utc2=" + (utc2 == null ? "null" : utc2.Rows.Length + "/" + PlainRuns(utc2.Caption)));

        Check("parse nested table -> null",
            HtmlTableModel.Parse("<table><tr><td><table><tr><td>x</td></tr></table></td></tr></table>") == null, null);
        Check("parse unterminated -> null",
            HtmlTableModel.Parse("<table><tr><td>x</td></tr>") == null, null);
        Check("parse trailing text -> null",
            HtmlTableModel.Parse("<table><tr><td>x</td></tr></table> trailing") == null, null);
        var tooManyLines = new StringBuilder("<table>\n");
        for (int i = 0; i < 405; i++) tooManyLines.Append("<tr><td>1</td></tr>\n");
        tooManyLines.Append("</table>");
        Check("parse > 400 lines -> null", HtmlTableModel.Parse(tooManyLines.ToString()) == null, null);
        string tooLong = "<table><tr><td>" + new string('a', 20010) + "</td></tr></table>";
        Check("parse > 20000 chars -> null", HtmlTableModel.Parse(tooLong) == null, null);
        var tooManyCols = new StringBuilder("<table><tr>");
        for (int i = 0; i < 65; i++) tooManyCols.Append("<td>1</td>");
        tooManyCols.Append("</tr></table>");
        Check("parse > 64 cols -> null", HtmlTableModel.Parse(tooManyCols.ToString()) == null, null);

        // Finding 5: colspan does not collide with active rowspan from row above.
        HtmlTableModel colSpanClamp = HtmlTableModel.Parse("<table><tr><td>A</td><td rowspan=\"2\">B</td></tr><tr><td colspan=\"2\">C</td></tr></table>");
        Check("parse colspan clamped before rowspan collision",
            colSpanClamp != null && colSpanClamp.Rows.Length == 2 &&
            colSpanClamp.Rows[1].Cells[0].Col == 0 && colSpanClamp.Rows[1].Cells[0].ColSpan == 1 &&
            colSpanClamp.Rows[0].Cells[1].Col == 1,
            colSpanClamp == null ? "null" : "cCol=" + colSpanClamp.Rows[1].Cells[0].Col + " cSpan=" + colSpanClamp.Rows[1].Cells[0].ColSpan);

        // Finding 10: unclosed <th> exits <thead> when <tbody> or <tfoot> opens.
        HtmlTableModel optClose = HtmlTableModel.Parse("<table>\n<thead><tr><th>A<th>B\n<tbody><tr><td>1<td>2\n<tfoot><tr><td>F1<td>F2\n</table>");
        Check("parse unclosed th exits thead on tbody/tfoot",
            optClose != null && optClose.Rows.Length == 3 &&
            optClose.Rows[0].InHead && !optClose.Rows[1].InHead && !optClose.Rows[1].Cells[0].IsHeader && !optClose.Rows[2].InHead,
            optClose == null ? "null" : "r0=" + optClose.Rows[0].InHead + " r1=" + optClose.Rows[1].InHead + " r2=" + optClose.Rows[2].InHead);

        // Finding 14: unquoted attribute before /> and empty <tr></tr> skipped.
        HtmlTableModel unquoted = HtmlTableModel.Parse("<table><tr><td align=right><img src=a alt=Logo/></td></tr><tr></tr><tr><td>B</td></tr></table>");
        Check("parse unquoted attr before /> and skip empty tr",
            unquoted != null && unquoted.Rows.Length == 2 &&
            unquoted.Rows[0].Cells[0].Align == HtmlTableAlign.Right &&
            PlainRuns(unquoted.Rows[0].Cells[0].Runs) == "Logo" &&
            PlainRuns(unquoted.Rows[1].Cells[0].Runs) == "B",
            unquoted == null ? "null" : "rows=" + unquoted.Rows.Length + " align=" + unquoted.Rows[0].Cells[0].Align + " text=" + PlainRuns(unquoted.Rows[0].Cells[0].Runs));
    }

    static void NoTableCase() {
        var text = new StringBuilder();
        for (int n = 1; n <= 2000; n++) {
            int kind = n % 100;
            if (kind == 10) text.Append("```html\n");
            else if (kind == 11) text.Append("<table><tr><td>inside fence</td></tr></table>\n");
            else if (kind == 12) text.Append("```\n");
            else if (kind == 40) text.Append("<pre>\n<table><tr><td>in pre</td></tr></table>\n</pre>\n");
            else if (kind == 70) text.Append("    <table><tr><td>indented</td></tr></table>\n");
            else text.Append("Paragraph ").Append(n).Append(" talks about <table> without opening one.\n");
        }
        long parsesBefore = HtmlTableRender.DiagParses;
        long layoutsBefore = HtmlTableRender.DiagLayouts;
        long scansBefore = HtmlTableRender.DiagScans;
        long walksBefore = HtmlTableRender.DiagInvalidateWalks;
        using (Env env = Open(text.ToString(), true, false, 900)) {
            Caret(env, 5, 1);
            env.Editor.TextArea.Caret.Offset = env.Editor.Document.GetLineByNumber(5).EndOffset;
            Pump(env);
            for (int i = 0; i < 40; i++) {
                env.Editor.TextArea.PerformTextInput("a");
                if (i % 10 == 9) Pump(env);
            }
            env.Editor.ScrollToVerticalOffset(env.Editor.ExtentHeight / 2);
            Pump(env);
            env.Editor.ScrollToVerticalOffset(env.Editor.ExtentHeight);
            Pump(env);
            PumpFor(env, 350);
            Check("no table: zero HtmlTable blocks, zero parses, zero layouts, zero invalidate walks",
                env.Session.HtmlTableBlockCount == 0 &&
                HtmlTableRender.DiagParses == parsesBefore &&
                HtmlTableRender.DiagLayouts == layoutsBefore &&
                HtmlTableRender.DiagScans == scansBefore &&
                HtmlTableRender.DiagInvalidateWalks == walksBefore,
                "blocks=" + env.Session.HtmlTableBlockCount +
                " parses+" + (HtmlTableRender.DiagParses - parsesBefore) +
                " layouts+" + (HtmlTableRender.DiagLayouts - layoutsBefore) +
                " walks+" + (HtmlTableRender.DiagInvalidateWalks - walksBefore));
        }
    }

    const string LiveDoc =
        "앞 문단\n\n" +
        "<table>\n" +
        "  <caption>표 제목</caption>\n" +
        "  <tr><th colspan=\"2\">머리</th></tr>\n" +
        "  <tr><td align=\"center\">가</td><td style=\"text-align:right\">나</td></tr>\n" +
        "</table>\n\n" +
        "<table><tr><td>한줄</td></tr></table>\n\n" +
        "끝 문단\n";

    static void LiveViewCases(bool hide) {
        string mode = hide ? "basic" : "live";
        using (Env env = Open(LiveDoc, hide, false, 900)) {
            Caret(env, 11, 1);
            HtmlTableElement elem = TableElem(env, 3);
            Check(mode + ": multi-line table folded and drawn", Shown(env, 3) && Folded(env, 3, 7) && elem != null && elem.Layout != null && elem.Layout.Height > 0,
                "shown=" + Shown(env, 3) + " folded=" + Folded(env, 3, 7));
            Check(mode + ": one-line table drawn", Shown(env, 9), "shown9=" + Shown(env, 9));
            // Finding 18: narrow resize where room < 80 builds each table at most once (no double build; 0 when Placement matches).
            long layoutsBeforeResize = HtmlTableRender.DiagLayouts;
            env.Window.Width = 100;
            Pump(env);
            Check(mode + ": single layout build per table on narrow resize", HtmlTableRender.DiagLayouts <= layoutsBeforeResize + 2,
                "layouts+" + (HtmlTableRender.DiagLayouts - layoutsBeforeResize));
            env.Window.Width = 900;
            Pump(env);
            elem = TableElem(env, 3);
            // Finding 16: ComputeBoundingBox sits above baseline (top == -height).
            if (elem != null && elem.Layout != null) {
                var run = elem.CreateTextRun(elem.VisualColumn, null) as HtmlTableObjectRun;
                if (run != null) {
                    run.Format(900);
                    Rect bb = run.ComputeBoundingBox(false, false);
                    Check(mode + ": ComputeBoundingBox aligns above baseline",
                        bb.Top < 0 && Math.Abs(bb.Top + bb.Height) < 0.01 && Math.Abs(bb.Height - elem.Layout.Height) < 0.01,
                        "bb=" + bb);
                }
            }

            long layouts = HtmlTableRender.DiagLayouts;
            Pump(env);
            Check(mode + ": layout cached across idle pump", HtmlTableRender.DiagLayouts == layouts,
                "layouts+" + (HtmlTableRender.DiagLayouts - layouts));

            long parses = HtmlTableRender.DiagParses;
            Caret(env, 5, 3);
            Check(mode + ": caret inside shows source", !Shown(env, 3) && OwnLine(env, 4) && OwnLine(env, 5) && OwnLine(env, 7) && Shown(env, 9),
                "shown3=" + Shown(env, 3) + " own4=" + OwnLine(env, 4) + " own5=" + OwnLine(env, 5) + " shown9=" + Shown(env, 9));

            Caret(env, 11, 1);
            Check(mode + ": caret outside folds and draws table without reparse", Shown(env, 3) && Folded(env, 3, 7) && HtmlTableRender.DiagParses == parses,
                "shown=" + Shown(env, 3) + " parses+" + (HtmlTableRender.DiagParses - parses));

            // Click on the drawn table opens source.
            HtmlTableElement drawn = TableElem(env, 3);
            if (drawn != null) {
                TextView view = env.Editor.TextArea.TextView;
                VisualLine row = view.GetVisualLine(3);
                TextLine tl = row.GetTextLine(drawn.VisualColumn);
                double slotLeft = row.GetTextLineVisualXPosition(tl, drawn.VisualColumn);
                double y = view.GetVisualTopByDocumentLine(3) + row.Height / 2;
                int target = env.Session.HtmlTablePressTarget(new Point(slotLeft + 10, y));
                int want = env.Editor.Document.GetLineByNumber(4).Offset;
                Check(mode + ": press target lands inside table source", target == want, "target=" + target + " want=" + want);
                // Finding 15: real PreviewMouseLeftButtonDown unfolds immediately on press (without mouse-up).
                HtmlTableRender.ProbeMousePoint = new Point(slotLeft + 10 - view.HorizontalOffset, y - view.VerticalOffset);
                var pressArgs = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) {
                    RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent,
                    Source = env.Editor.TextArea
                };
                try { env.Editor.TextArea.RaiseEvent(pressArgs); }
                finally { HtmlTableRender.ProbeMousePoint = null; }
                Pump(env);
                Check(mode + ": PreviewMouseLeftButtonDown opens source immediately",
                    pressArgs.Handled && !env.Session.HtmlTableIsFrozen && !Shown(env, 3) && OwnLine(env, 4) && env.Editor.TextArea.Caret.Line == 4,
                    "handled=" + pressArgs.Handled + " frozen=" + env.Session.HtmlTableIsFrozen + " shown=" + Shown(env, 3) + " caretLine=" + env.Editor.TextArea.Caret.Line);
            }

            // Reading mode keeps table drawn even with caret inside.
            env.Settings = NewSettings(hide, false, true);
            env.Session.Update(env.Settings);
            Pump(env);
            Check(mode + ": reading mode draws table with caret inside", Shown(env, 3) && Folded(env, 3, 7),
                "shown=" + Shown(env, 3) + " folded=" + Folded(env, 3, 7));

            // Exit reading mode, move caret out, test dark theme + zoom + narrow wrap.
            env.Settings = NewSettings(hide, false, false);
            env.Session.Update(env.Settings);
            Pump(env);
            Caret(env, 11, 1);
            long beforeDark = HtmlTableRender.DiagLayouts;
            env.Editor.Foreground = Brushes.White;
            env.Editor.Background = new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x24));
            env.Settings = NewSettings(hide, true, false);
            env.Settings.FontSize = 22;
            env.Session.Update(env.Settings);
            env.Window.Width = 260;
            Pump(env);
            HtmlTableElement darkElem = TableElem(env, 3);
            Check(mode + ": dark + zoom + narrow rebuilds layout within view",
                darkElem != null && darkElem.Layout != null && HtmlTableRender.DiagLayouts > beforeDark && darkElem.Layout.Width <= 260,
                "layouts+" + (HtmlTableRender.DiagLayouts - beforeDark) + " width=" + (darkElem != null && darkElem.Layout != null ? N(darkElem.Layout.Width) : "null"));

            // Typing elsewhere does not reparse or rebuild layout.
            long pTyping = HtmlTableRender.DiagParses;
            long lTyping = HtmlTableRender.DiagLayouts;
            env.Window.Width = 900;
            Pump(env);
            pTyping = HtmlTableRender.DiagParses;
            lTyping = HtmlTableRender.DiagLayouts;
            for (int i = 0; i < 10; i++) {
                env.Editor.TextArea.PerformTextInput("z");
                env.Editor.UpdateLayout();
            }
            PumpFor(env, 400);
            Check(mode + ": typing elsewhere does not reparse or rebuild table",
                HtmlTableRender.DiagParses == pTyping && HtmlTableRender.DiagLayouts == lTyping && Shown(env, 3),
                "parses+" + (HtmlTableRender.DiagParses - pTyping) + " layouts+" + (HtmlTableRender.DiagLayouts - lTyping));
        }

        // Invalid / unterminated / nested stay plain source.
        using (Env env = Open("앞\n\n<table>\n<tr><td>unterminated</td></tr>\n\n뒤\n", hide, false, 900)) {
            Caret(env, 6, 1);
            PumpFor(env, 350);
            Check(mode + ": unterminated table stays plain source", !Shown(env, 3) && OwnLine(env, 4), null);
        }
        using (Env env = Open("앞\n\n<table><tr><td><table><tr><td>x</td></tr></table></td></tr></table>\n\n뒤\n", hide, false, 900)) {
            Caret(env, 5, 1);
            PumpFor(env, 350);
            Check(mode + ": nested table stays plain source", !Shown(env, 3), null);
        }
        // Finding 14: invalid <table> inside <blockquote> keeps container indent and quote bar.
        using (Env env = Open("<blockquote>\n<table>\n<tr><td>unterminated\n</blockquote>\n", hide, false, 900)) {
            Caret(env, 4, 1);
            Pump(env);
            var line2 = env.Session.Info(env.Editor.Document.GetLineByNumber(2));
            Check(mode + ": invalid table in blockquote keeps HtmlQuote indent", line2.HtmlTable && line2.HtmlQuote == 1 && line2.HtmlIndentEm > 0,
                "quote=" + line2.HtmlQuote + " indent=" + line2.HtmlIndentEm);
        }
        // Finding 21: wide caption centers cleanly alongside narrow table.
        using (Env env = Open("<table>\n  <caption>This is a much wider caption than the table itself</caption>\n  <tr><td>A</td><td>B</td></tr>\n</table>\n", hide, false, 900)) {
            Caret(env, 5, 1);
            Pump(env);
            HtmlTableElement capElem = TableElem(env, 1);
            Check(mode + ": wide caption + narrow table renders",
                capElem != null && capElem.Layout != null && capElem.Layout.Drawing != null && capElem.Layout.Width > 100,
                capElem == null ? "elem=null" : "layout=" + (capElem.Layout != null));
        }
    }

    // Findings A1 & A2: multi-line <pre> suppresses <table> without leaking past </pre>,
    // and HtmlTableInvalidate does zero backward line walks on normal edits (both in a
    // table-free document after earlier tabs saw tables, and below a closed <table>).
    static void InvalidatePerfAndPreCase() {
        // A1: interleaved <pre> / <table> must not drop <pre> styling or leak <pre> past </pre>.
        string preLeak = "<pre>\n<table>\n</pre>\n</table>\nnormal paragraph\n";
        using (Env env = Open(preLeak, true, false, 900)) {
            Caret(env, 5, 1);
            Pump(env);
            var info2 = env.Session.Info(env.Editor.Document.GetLineByNumber(2));
            var info5 = env.Session.Info(env.Editor.Document.GetLineByNumber(5));
            Check("A1: <table> inside <pre> does not eat </pre> or leak code styling",
                !Shown(env, 2) && !info2.HtmlTable && info2.Code && !info5.Code && !info5.HtmlInPre,
                "shown2=" + Shown(env, 2) + " htmlTable2=" + info2.HtmlTable + " code2=" + info2.Code + " code5=" + info5.Code + " inPre5=" + info5.HtmlInPre);
        }
        string preWhole = "<pre>\n<table>\n<tr><td>x</td></tr>\n</table>\n</pre>\nnormal paragraph\n";
        using (Env env = Open(preWhole, true, false, 900)) {
            Caret(env, 6, 1);
            Pump(env);
            var info2 = env.Session.Info(env.Editor.Document.GetLineByNumber(2));
            var info3 = env.Session.Info(env.Editor.Document.GetLineByNumber(3));
            var info6 = env.Session.Info(env.Editor.Document.GetLineByNumber(6));
            Check("A1: full multi-line <table> inside <pre> keeps code styling and ends cleanly",
                !Shown(env, 2) && info2.Code && info3.Code && !info6.Code && !info6.HtmlInPre,
                "shown2=" + Shown(env, 2) + " code2=" + info2.Code + " code3=" + info3.Code + " code6=" + info6.Code);
        }

        // A2: long table-free document AFTER LiveViewCases set static HtmlTableRender.Seen.
        var plainDoc = new StringBuilder();
        for (int i = 1; i <= 2000; i++) plainDoc.Append("Plain paragraph ").Append(i).Append(" with no tables.\n");
        using (Env env = Open(plainDoc.ToString(), true, false, 900)) {
            Caret(env, 500, 1);
            env.Editor.TextArea.Caret.BringCaretToView();
            Pump(env);
            long walksBefore = HtmlTableRender.DiagInvalidateWalks;
            for (int i = 0; i < 30; i++) {
                env.Editor.TextArea.PerformTextInput("a");
                env.Editor.UpdateLayout();
            }
            Pump(env);
            Check("A2: typing in long no-table doc after Seen=true walks zero lines",
                HtmlTableRender.DiagInvalidateWalks == walksBefore,
                "walks+" + (HtmlTableRender.DiagInvalidateWalks - walksBefore));
        }

        // A2: typing below a closed <table> walks zero lines; stray </table> stops at closed </table>.
        var belowDoc = new StringBuilder();
        belowDoc.Append("앞\n\n<table>\n<tr><td>a</td></tr>\n</table>\n\n");
        for (int i = 1; i <= 80; i++) belowDoc.Append("본문 줄 ").Append(i).Append('\n');
        using (Env env = Open(belowDoc.ToString(), true, false, 900)) {
            Caret(env, 60, 1);
            env.Editor.TextArea.Caret.BringCaretToView();
            Pump(env);
            long walksBefore = HtmlTableRender.DiagInvalidateWalks;
            long parsesBefore = HtmlTableRender.DiagParses;
            for (int i = 0; i < 20; i++) {
                env.Editor.TextArea.PerformTextInput("z");
                env.Editor.UpdateLayout();
            }
            Pump(env);
            Check("A2: typing within 400 lines below closed table walks zero lines",
                HtmlTableRender.DiagInvalidateWalks == walksBefore && HtmlTableRender.DiagParses == parsesBefore,
                "walks+" + (HtmlTableRender.DiagInvalidateWalks - walksBefore) + " parses+" + (HtmlTableRender.DiagParses - parsesBefore));

            long strayBefore = HtmlTableRender.DiagInvalidateWalks;
            DocumentLine strayLine = env.Editor.Document.GetLineByNumber(60);
            env.Editor.Document.Insert(strayLine.EndOffset, "</table>");
            Pump(env);
            long strayWalks = HtmlTableRender.DiagInvalidateWalks - strayBefore;
            // Line 60 -> line 5 ("</table>") is 55 lines; stopping at line 5 prevents walking to line 3 ("<table>").
            Check("A2: stray </table> below closed table stops at </table>",
                strayWalks > 0 && strayWalks <= 55,
                "walks+" + strayWalks);
        }

        // A2: typing </table> below an unterminated <table> walks back and folds the newly closed table.
        using (Env env = Open("앞\n\n<table>\n<tr><td>x</td></tr>\n\n뒤\n", true, false, 900)) {
            Caret(env, 6, 1);
            Pump(env);
            bool openBefore = !Shown(env, 3);
            DocumentLine closeLine = env.Editor.Document.GetLineByNumber(5);
            env.Editor.Document.Insert(closeLine.Offset, "</table>");
            bool foldedAfter = WaitFor(env, delegate { return Shown(env, 3) && Folded(env, 3, 5); }, 1500);
            Check("A2: inserting </table> closes and folds previously unterminated table",
                openBefore && foldedAfter, "openBefore=" + openBefore + " foldedAfter=" + foldedAfter);
        }
    }

    static void OverlappingFoldsCase() {
        long guardsBefore = MarkdownLivePreview.DiagFoldGuards;
        // Finding 1 Trigger A: HTML table immediately followed by [ref]: url in Basic mode.
        string docA = "앞\n\n<table>\n<tr><td>a</td></tr>\n</table>\n[ref]: https://example.com\n\n뒤\n";
        using (Env env = Open(docA, true, false, 900)) {
            Caret(env, 8, 1);
            Pump(env);
            Check("overlap A: table folded and no fold guard",
                Shown(env, 3) && Folded(env, 3, 5) && MarkdownLivePreview.DiagFoldGuards == guardsBefore,
                "shown=" + Shown(env, 3) + " folded=" + Folded(env, 3, 5) + " guards+" + (MarkdownLivePreview.DiagFoldGuards - guardsBefore));
            Caret(env, 4, 1);
            Caret(env, 8, 1);
            Check("overlap A: unfold/refold preserves zero guards",
                Shown(env, 3) && Folded(env, 3, 5) && MarkdownLivePreview.DiagFoldGuards == guardsBefore,
                "guards+" + (MarkdownLivePreview.DiagFoldGuards - guardsBefore));
        }

        // Finding 1 Trigger B: inner pipe-table + inner code fence do not leak or strand inner folds.
        string docB =
            "앞\n\n<table>\n<tr><td>\n" +
            "| a | b |\n|---|---|\n| 1 | 2 |\n" +
            "```\n" +
            "</td></tr>\n</table>\n\n뒤 문단\n";
        using (Env env = Open(docB, true, false, 900)) {
            Caret(env, 12, 1);
            Pump(env);
            var afterInfo = env.Session.Info(env.Editor.Document.GetLineByNumber(12));
            Check("overlap B: initial fold & inner fence contained",
                Shown(env, 3) && Folded(env, 3, 10) && !afterInfo.Code && MarkdownLivePreview.DiagFoldGuards == guardsBefore,
                "shown=" + Shown(env, 3) + " code=" + afterInfo.Code + " guards+" + (MarkdownLivePreview.DiagFoldGuards - guardsBefore));
            Caret(env, 6, 2);
            Pump(env);
            Caret(env, 12, 1);
            Pump(env);
            Check("overlap B: leaving unfolded table with inner pipe/fence refolds cleanly",
                Shown(env, 3) && Folded(env, 3, 10) && MarkdownLivePreview.DiagFoldGuards == guardsBefore,
                "shown=" + Shown(env, 3) + " folded=" + Folded(env, 3, 10) + " guards+" + (MarkdownLivePreview.DiagFoldGuards - guardsBefore));
        }
    }

    static void OffScreenTopCases() {
        var sb = new StringBuilder();
        // 60 preamble lines (> 1000 px initial Open height at 24 px/line) so the opener stays unseen on Open.
        for (int i = 1; i <= 60; i++) sb.Append("서두 ").Append(i).Append('\n');
        int opener = 61;
        sb.Append("<table>\n<tr><td>\n");
        for (int r = 1; r <= 20; r++) sb.Append("줄 내용 ").Append(r).Append('\n');
        sb.Append("</td></tr>\n</table>\n");
        int closer = 84;
        for (int k = 1; k <= 45; k++) sb.Append("후속 ").Append(k).Append('\n');

        // Findings 8 & 9: scroll straight onto middle plain-text lines inside <td>.
        using (Env env = Open(sb.ToString(), true, false, 900)) {
            bool unseenBefore = env.Session.HtmlTableBlockCount == 0 && env.Session.HtmlTableFoldCount == 0;
            env.Window.Height = 300;
            Caret(env, 1, 1);
            TextView view = env.Editor.TextArea.TextView;
            double midTop = view.GetVisualTopByDocumentLine(opener + 8);
            env.Editor.ScrollToVerticalOffset(midTop);
            Pump(env);
            bool seen = WaitFor(env, delegate { return Shown(env, opener) && Folded(env, opener, closer); }, 1500);
            Check("offscreen top (8/9): plain-text td top folds unseen table",
                unseenBefore && seen && Shown(env, opener) && Folded(env, opener, closer),
                "unseen=" + unseenBefore + " seen=" + seen + " shown=" + Shown(env, opener) + " folded=" + Folded(env, opener, closer));
        }

        // Finding A12: when closer+1 is visible, HtmlTableSeeTopNow -> HtmlTableApply keeps closer+1 steady.
        using (Env env = Open(sb.ToString(), true, false, 900)) {
            bool unseenBefore = env.Session.HtmlTableBlockCount == 0 && env.Session.HtmlTableFoldCount == 0;
            env.Window.Height = 300;
            Caret(env, 1, 1);
            TextView view = env.Editor.TextArea.TextView;
            double nearBottom = view.GetVisualTopByDocumentLine(closer - 1);
            env.Editor.ScrollToVerticalOffset(nearBottom);
            // Apply the ScrollViewer offset synchronously without pumping DispatcherPriority.Loaded,
            // so yBefore is measured after scrolling onto closer-1 but before HtmlTableSeeTopNow folds.
            env.Editor.UpdateLayout();
            view.EnsureVisualLines();
            double yBefore = view.GetVisualTopByDocumentLine(closer + 1) - view.VerticalOffset;
            bool scrolledBefore = view.VerticalOffset > 0 && env.Session.HtmlTableFoldCount == 0 && yBefore > 0 && yBefore < 100;
            bool seen = WaitFor(env, delegate { return Shown(env, opener) && Folded(env, opener, closer); }, 1500);
            double yAfter = view.GetVisualTopByDocumentLine(closer + 1) - view.VerticalOffset;
            double delta = Math.Abs(yAfter - yBefore);
            Check("offscreen top (A12 anchor): closer+1 stays anchored on off-screen fold",
                unseenBefore && scrolledBefore && seen && delta <= 2.0,
                "unseen=" + unseenBefore + " scrolled=" + scrolledBefore + " seen=" + seen + " yBefore=" + N(yBefore) + " yAfter=" + N(yAfter) + " delta=" + N(delta));
        }

        // Findings 7A, 7B, A9, A10: off-screen opener during Session.Update and adjacent closer+1 edits.
        using (Env env = Open(sb.ToString(), true, false, 900)) {
            env.Window.Height = 300;
            Pump(env);
            TextView view = env.Editor.TextArea.TextView;
            Caret(env, closer + 5, 1);
            env.Editor.TextArea.Caret.BringCaretToView();
            Pump(env);
            bool initial = WaitFor(env, delegate { return Shown(env, opener) && Folded(env, opener, closer); }, 1500);
            double openerTop = view.GetVisualTopByDocumentLine(opener);
            env.Editor.ScrollToVerticalOffset(openerTop + 260);
            Pump(env);
            // Trigger 7B: Session.Update clears mathSections while opener sits above viewport after uncollapse.
            env.Settings = NewSettings(true, true, false);
            env.Session.Update(env.Settings);
            bool afterUpdate = WaitFor(env, delegate { return Shown(env, opener) && Folded(env, opener, closer); }, 1500);
            Check("offscreen top (7B): Session.Update refolds table when opener is off-screen",
                initial && afterUpdate, "initial=" + initial + " afterUpdate=" + afterUpdate);

            // Trigger A9: Session.Update while entire table (opener..closer) stays completely above viewport.
            env.Editor.ScrollToVerticalOffset(openerTop + 620);
            Pump(env);
            env.Settings = NewSettings(true, false, false);
            env.Session.Update(env.Settings);
            bool refoldedAbove = WaitFor(env, delegate { return env.Session.HtmlTableFoldCount == 1; }, 2000);
            Check("offscreen top (A9): Session.Update refolds table completely above viewport",
                refoldedAbove, "folds=" + env.Session.HtmlTableFoldCount);

            // Trigger A10: in-line typing on closer+1 keeps fold intact without uncollapse or scroll thrash.
            env.Editor.ScrollToVerticalOffset(openerTop + 260);
            Pump(env);
            double offBefore = view.VerticalOffset;
            DocumentLine adj = env.Editor.Document.GetLineByNumber(closer + 1);
            env.Editor.Document.Insert(adj.Offset, "x");
            bool keptSync = env.Session.HtmlTableFoldCount == 1;
            Pump(env);
            bool keptAfter = env.Session.HtmlTableFoldCount == 1 && Math.Abs(view.VerticalOffset - offBefore) <= 0.5;
            Check("offscreen top (A10): in-line edit on closer+1 keeps fold intact without jump",
                keptSync && keptAfter, "keptSync=" + keptSync + " folds=" + env.Session.HtmlTableFoldCount + " drift=" + N(Math.Abs(view.VerticalOffset - offBefore)));

            // Trigger 7A: line-break edit on closer+1 releases mathSections via PrepareMathSections and refolds cleanly.
            env.Editor.Document.Insert(adj.Offset, "\n");
            bool afterAdj = WaitFor(env, delegate { return Shown(env, opener) && Folded(env, opener, closer); }, 1500);
            Check("offscreen top (7A): line-break edit on closer+1 refolds table", afterAdj,
                "shown=" + Shown(env, opener) + " folded=" + Folded(env, opener, closer));
        }
    }

    static void EditAndUndoCase() {
        string doc = "앞\n\n<table>\n<tr><td>원본</td></tr>\n</table>\n\n뒤\n";
        // Drive real MainWindow + DocumentHistory Undo instead of raw Document.Replace.
        var win = new MainWindow();
        try {
            win.Show();
            win.SetText(doc);
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            SourceEditor editor = win.HtmlProbeEditor;
            editor.UpdateLayout();
            editor.TextArea.TextView.EnsureVisualLines();

            bool okShown = false;
            Stopwatch sw = Stopwatch.StartNew();
            editor.TextArea.Caret.Line = 7;
            editor.TextArea.Caret.Column = 1;
            while (sw.ElapsedMilliseconds < 1500) {
                var f2 = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { f2.Continue = false; }));
                Dispatcher.PushFrame(f2);
                editor.UpdateLayout();
                editor.TextArea.TextView.EnsureVisualLines();
                VisualLine v = editor.TextArea.TextView.GetVisualLine(3);
                if (v != null && v.FirstDocumentLine.LineNumber == 3 && v.LastDocumentLine.LineNumber == 5) {
                    foreach (VisualLineElement e in v.Elements) if (e is HtmlTableElement) okShown = true;
                }
                if (okShown) break;
                Thread.Sleep(10);
            }
            Check("edit MainWindow: initially drawn", okShown, null);

            // Click/enter line 4 inside cell "원본", wait for unfold, then type "!".
            editor.TextArea.Caret.Line = 4;
            var fUnfold = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { fUnfold.Continue = false; }));
            Dispatcher.PushFrame(fUnfold);
            editor.UpdateLayout();
            editor.TextArea.TextView.EnsureVisualLines();
            editor.TextArea.Caret.Column = 11;
            editor.TextArea.PerformTextInput("!");
            editor.UpdateLayout();
            long parses = HtmlTableRender.DiagParses;
            editor.TextArea.Caret.Line = 7;
            editor.TextArea.Caret.Column = 1;
            var fLeave = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { fLeave.Continue = false; }));
            Dispatcher.PushFrame(fLeave);
            editor.UpdateLayout();
            editor.TextArea.TextView.EnsureVisualLines();
            Check("edit MainWindow: typed edit re-parses on leave",
                editor.Document.Text.IndexOf("원본!", StringComparison.Ordinal) >= 0 && HtmlTableRender.DiagParses > parses,
                "parses+" + (HtmlTableRender.DiagParses - parses));

            // Real Ctrl+Z / MainWindow.Undo restores "원본" via DocumentHistory.
            win.HtmlProbeUndo();
            editor.TextArea.Caret.Line = 7;
            editor.TextArea.Caret.Column = 1;
            bool restoredShown = false;
            Stopwatch sw2 = Stopwatch.StartNew();
            while (sw2.ElapsedMilliseconds < 1500) {
                var f3 = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { f3.Continue = false; }));
                Dispatcher.PushFrame(f3);
                editor.UpdateLayout();
                editor.TextArea.TextView.EnsureVisualLines();
                VisualLine v = editor.TextArea.TextView.GetVisualLine(3);
                if (v != null && v.FirstDocumentLine.LineNumber == 3 && v.LastDocumentLine.LineNumber == 5) {
                    foreach (VisualLineElement e in v.Elements) if (e is HtmlTableElement) restoredShown = true;
                }
                if (restoredShown) break;
                Thread.Sleep(10);
            }
            Check("edit MainWindow: real Undo restores original text and drawn table",
                restoredShown && editor.Document.Text.IndexOf("<tr><td>원본</td></tr>", StringComparison.Ordinal) >= 0,
                "restoredShown=" + restoredShown + " text=" + editor.Document.GetText(editor.Document.GetLineByNumber(4)));
        } finally {
            win.HtmlProbeDiscard();
            try { win.Close(); } catch (Exception) { }
        }
    }

    static void PrintChecks() {
        string md =
            "앞 문단\n\n" +
            "<table>\n" +
            "  <caption>Print Cap</caption>\n" +
            "  <thead><tr><th colspan=\"2\">Header</th></tr></thead>\n" +
            "  <tbody>\n" +
            "    <tr><td rowspan=\"2\" align=\"right\">SpanR</td><td><b>Bold</b></td></tr>\n" +
            "    <tr><td style=\"text-align:center\">Ctr</td></tr>\n" +
            "  </tbody>\n" +
            "</table>\n\n" +
            "뒤 문단\n";
        FlowDocument doc = Markdown.Parse(md, 16, "Malgun Gothic", Brushes.Black, false, "");
        Table foundTable = null;
        bool foundCaption = false;
        foreach (Block b in doc.Blocks) {
            var p = b as Paragraph;
            if (p != null && new TextRange(p.ContentStart, p.ContentEnd).Text.Trim() == "Print Cap") foundCaption = true;
            var t = b as Table;
            if (t != null) foundTable = t;
        }
        Check("print: FlowDocument contains Table and caption", foundTable != null && foundCaption,
            "table=" + (foundTable != null) + " caption=" + foundCaption);
        if (foundTable != null) {
            TableRow r0 = foundTable.RowGroups[0].Rows[0];
            TableRow r1 = foundTable.RowGroups[0].Rows[1];
            TableRow r2 = foundTable.RowGroups[0].Rows[2];
            TableCell th = r0.Cells[0];
            TableCell spanR = r1.Cells[0];
            TableCell ctr = r2.Cells[0];
            Check("print: ColumnSpan, RowSpan, th bold, alignment",
                th.ColumnSpan == 2 && th.FontWeight == FontWeights.Bold && th.TextAlignment == TextAlignment.Center &&
                spanR.RowSpan == 2 && spanR.TextAlignment == TextAlignment.Right &&
                ctr.TextAlignment == TextAlignment.Center,
                "colSpan=" + th.ColumnSpan + " rowSpan=" + spanR.RowSpan + " thWeight=" + th.FontWeight);
        }

        Markdown.RichCopy = true;
        try {
            FlowDocument rich = Markdown.Parse(md, 16, "Malgun Gothic", Brushes.Black, false, "");
            bool richTable = false;
            foreach (Block b in rich.Blocks) if (b is Table) richTable = true;
            Check("print rich copy: contains Table", richTable, null);
        } finally {
            Markdown.RichCopy = false;
        }

        FlowDocument broken = Markdown.Parse("<table><tr><td>unterminated\n", 16, "Malgun Gothic", Brushes.Black, false, "");
        bool brokenHasTable = false;
        foreach (Block b in broken.Blocks) if (b is Table) brokenHasTable = true;
        Check("print: unterminated table creates no Table", !brokenHasTable, null);

        // Finding 21: > <table> in blockquote matches live preview (no Table created).
        FlowDocument quoted = Markdown.Parse("> <table>\n> <tr><td>q</td></tr>\n> </table>\n", 16, "Malgun Gothic", Brushes.Black, false, "");
        bool quotedHasTable = false;
        foreach (Block b in quoted.Blocks) {
            var sec = b as Section;
            if (sec != null) foreach (Block inner in sec.Blocks) if (inner is Table) quotedHasTable = true;
            if (b is Table) quotedHasTable = true;
        }
        Check("print: > <table> stays quoted text, not Table", !quotedHasTable, null);
    }

    static void HtmlExportChecks() {
        string md =
            "# 제목\n\n" +
            "<table border=\"5\" width=\"999\" class=\"evil\" onclick=\"alert(1)\">\n" +
            "  <caption>Cap &amp; Co</caption>\n" +
            "  <tr><th colspan=\"2\" style=\"color:red; text-align:center\">H &lt;1&gt;</th></tr>\n" +
            "  <tr><td rowspan=\"2\" align=\"right\">R</td><td><i>I</i></td></tr>\n" +
            "  <tr><td>B<script>bad()</script></td></tr>\n" +
            "</table>\n";
        string html = HtmlExporter.Convert(md, "", Path.Combine(folder, "export.html"), "ko");
        Check("export: wrapped in div.table-wrap", html.IndexOf("<div class=\"table-wrap\"><table>", StringComparison.Ordinal) >= 0, null);
        Check("export: keeps caption, colspan, rowspan, text-align, escaped text",
            html.IndexOf("<caption>Cap &amp; Co</caption>", StringComparison.Ordinal) >= 0 &&
            html.IndexOf("colspan=\"2\"", StringComparison.Ordinal) >= 0 &&
            html.IndexOf("rowspan=\"2\"", StringComparison.Ordinal) >= 0 &&
            html.IndexOf("style=\"text-align:center\"", StringComparison.Ordinal) >= 0 &&
            html.IndexOf("style=\"text-align:right\"", StringComparison.Ordinal) >= 0 &&
            html.IndexOf("H &lt;1&gt;", StringComparison.Ordinal) >= 0, null);
        Check("export: strips disallowed attrs and script",
            html.IndexOf("onclick", StringComparison.OrdinalIgnoreCase) < 0 &&
            html.IndexOf("color:red", StringComparison.OrdinalIgnoreCase) < 0 &&
            html.IndexOf("width=\"999\"", StringComparison.OrdinalIgnoreCase) < 0 &&
            html.IndexOf("border=\"5\"", StringComparison.OrdinalIgnoreCase) < 0 &&
            html.IndexOf("class=\"evil\"", StringComparison.OrdinalIgnoreCase) < 0 &&
            html.IndexOf("bad()", StringComparison.OrdinalIgnoreCase) < 0, null);

        string broken = HtmlExporter.Convert("<table><tr><td>unterminated\n", "", Path.Combine(folder, "broken.html"), "ko");
        Check("export: unterminated table falls back", broken.IndexOf("<div class=\"table-wrap\">", StringComparison.Ordinal) < 0, null);

        // Finding 21: th centered by default, thead td styled, > <table> not table-wrapped.
        string parity = HtmlExporter.Convert("<table><thead><tr><th>H</th><td>D</td></tr></thead><tbody><tr><td>B</td></tr></tbody></table>\n\n> <table>\n> <tr><td>q</td></tr>\n> </table>\n", "", Path.Combine(folder, "parity.html"), "ko");
        int art = parity.IndexOf("<article>", StringComparison.Ordinal);
        string body = art >= 0 ? parity.Substring(art) : parity;
        Check("export: th centered by default and thead td css present",
            parity.IndexOf("th,thead td{background:#eef1f5}", StringComparison.Ordinal) >= 0 &&
            body.IndexOf("<th style=\"text-align:center\">H</th>", StringComparison.Ordinal) >= 0,
            null);
        Check("export: > <table> stays quoted text",
            CountTableWraps(body) == 1 && body.IndexOf("<blockquote>", StringComparison.Ordinal) >= 0,
            null);
        TableLinkExportChecks();
    }

    static void TableLinkExportChecks() {
        string cells =
            "<table><caption><a href=\"cap.md\">Cap</a></caption>" +
            "<tr><th><a href=\"https://example.com/h\">H</a></th>" +
            "<td><a href=\"https://example.com\">plain</a></td>" +
            "<td>pre <a href=\"https://example.com/f\">aa <b>bold</b> <code>x</code><br>next<img src=\"https://example.com/p.png\" alt=\"pic\"></a> post</td>" +
            "<td><a href=\"https://example.com/?a=1&amp;b=&quot;2&quot;&amp;c='3'\">ent</a></td>" +
            "<td><a href=\"javascript&#58;alert(1)\">blocked</a></td>" +
            "<td><a href=\"other.md?x=1#h\">rel</a><br>tail</td></tr>" +
            "<tr><td><a href=\"https://example.com/u\">open <b>deep</td><td>after</td>" +
            "<td><a href=\"https://example.com/1\">one <a href=\"https://example.com/2\">two</a> three</a></td>" +
            "<td><a href=https://example.com/s/>slash</a></td><td><a name=\"n\">bare</a></td></tr></table>";
        string html = HtmlExporter.Convert(cells + "\n", "C:\\docs\\src\\a.md", "C:\\docs\\out\\a.html", "ko");
        string[,] expected = {
            { "plain", "<td><a href=\"https://example.com\">plain</a></td>" },
            { "formatted", "<td>pre <a href=\"https://example.com/f\">aa <strong>bold</strong> <code>x</code><br>next<img src=\"https://example.com/p.png\" alt=\"pic\"></a> post</td>" },
            { "entities and quotes", "<td><a href=\"https://example.com/?a=1&amp;b=&quot;2&quot;&amp;c=&#39;3&#39;\">ent</a></td>" },
            { "blocked scheme", "<td>blocked</td>" },
            { "relative address and following break", "<td><a href=\"../src/other.md?x=1#h\">rel</a><br>tail</td>" },
            { "header cell", "<th style=\"text-align:center\"><a href=\"https://example.com/h\">H</a></th>" },
            { "caption", "<caption><a href=\"../src/cap.md\">Cap</a></caption>" },
            { "unclosed ends with its cell", "<td><a href=\"https://example.com/u\">open <strong>deep</strong></a></td><td>after</td>" },
            { "nested becomes siblings", "<td><a href=\"https://example.com/1\">one </a><a href=\"https://example.com/2\">two</a><a href=\"https://example.com/1\"> three</a></td>" },
            { "unquoted trailing slash", "<td><a href=\"https://example.com/s/\">slash</a></td>" },
            { "without address", "<td>bare</td>" }
        };
        for (int i = 0; i < expected.GetLength(0); i++)
            Check("export table link: " + expected[i, 0], html.IndexOf(expected[i, 1], StringComparison.Ordinal) >= 0, null);

        HtmlTableModel shown = HtmlTableModel.Parse(cells), exported = HtmlTableModel.Parse(cells, true);
        bool addressFree = shown != null, sameText = shown != null && exported != null;
        for (int r = 0; shown != null && r < shown.Rows.Length; r++)
            for (int c = 0; c < shown.Rows[r].Cells.Length; c++) {
                foreach (HtmlTableRun run in shown.Rows[r].Cells[c].Runs) addressFree &= run.Href == null;
                if (r != 0 || c != 2) sameText &= exported != null && PlainRuns(shown.Rows[r].Cells[c].Runs) == PlainRuns(exported.Rows[r].Cells[c].Runs);
            }
        HtmlTableModel merged = HtmlTableModel.Parse("<table><tr><td>a <a href=\"x\">b</a> c</td></tr></table>");
        Check("export table link: default parse carries no address and splits no run",
            addressFree && sameText && merged != null && merged.Rows[0].Cells[0].Runs.Length == 1 && merged.Rows[0].Cells[0].Runs[0].Text == "a b c", null);
    }

    static void CommentAndQuoteCloseChecks() {
        HtmlTableModel c1 = HtmlTableModel.Parse("<table><!-- </table> --><tr><td>A</td></tr></table>");
        Check("close13: single-line comment </table> ignored by Parse",
            c1 != null && c1.Rows.Length == 1 && PlainRuns(c1.Rows[0].Cells[0].Runs) == "A",
            c1 == null ? "null" : "rows=" + c1.Rows.Length);

        HtmlTableModel c2 = HtmlTableModel.Parse("<table>\n<!--\n</table>\n-->\n<tr><td>M</td></tr>\n</table>");
        Check("close13: multi-line comment </table> ignored by Parse",
            c2 != null && c2.Rows.Length == 1 && PlainRuns(c2.Rows[0].Cells[0].Runs) == "M",
            c2 == null ? "null" : "rows=" + c2.Rows.Length);

        HtmlTableModel c3 = HtmlTableModel.Parse("<table>\n<!--\n<table>\n-->\n<tr><td>N</td></tr>\n</table>");
        Check("close13: multi-line comment <table> ignored by Parse",
            c3 != null && c3.Rows.Length == 1 && PlainRuns(c3.Rows[0].Cells[0].Runs) == "N",
            c3 == null ? "null" : "rows=" + c3.Rows.Length);

        HtmlTableModel q1 = HtmlTableModel.Parse("<table><tr><td title=\"</table>\">Q</td></tr></table>");
        Check("close13: quoted attr </table> ignored by Parse",
            q1 != null && q1.Rows.Length == 1 && PlainRuns(q1.Rows[0].Cells[0].Runs) == "Q",
            q1 == null ? "null" : "rows=" + q1.Rows.Length);

        string exportMd =
            "<table>\n<!--\n</table>\n-->\n<tr><td>E1</td></tr>\n</table>\n\n" +
            "<table>\n<tr><td title=\"</table>\">E2</td></tr>\n</table>\n";
        string exportHtml = HtmlExporter.Convert(exportMd, "", Path.Combine(folder, "close13.html"), "ko");
        int art = exportHtml.IndexOf("<article>", StringComparison.Ordinal);
        string exportBody = art >= 0 ? exportHtml.Substring(art) : exportHtml;
        Check("close13: HtmlExporter renders both tables past commented/quoted closes",
            CountTableWraps(exportBody) == 2 &&
            exportBody.IndexOf("E1", StringComparison.Ordinal) >= 0 &&
            exportBody.IndexOf("E2", StringComparison.Ordinal) >= 0,
            "wraps=" + CountTableWraps(exportBody));

        string liveDoc =
            "앞\n\n<table>\n<!--\n</table>\n-->\n<tr><td>L1</td></tr>\n</table>\n\n" +
            "<table>\n<tr><td title=\"</table>\">L2</td></tr>\n</table>\n\n뒤\n";
        using (Env env = Open(liveDoc, true, false, 900)) {
            Caret(env, 1, 1);
            bool foldedComment = WaitFor(env, delegate { return Shown(env, 3) && Folded(env, 3, 8); }, 1500);
            bool foldedQuote = WaitFor(env, delegate { return Shown(env, 10) && Folded(env, 10, 12); }, 1500);
            Check("close13: live preview scans past commented and quoted closes",
                foldedComment && foldedQuote,
                "comment=" + foldedComment + " quote=" + foldedQuote);
        }
    }

    static void PumpEditor(SourceEditor editor) {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
        editor.UpdateLayout();
        editor.TextArea.TextView.EnsureVisualLines();
    }

    static void PipeTableTypingCostCase() {
        var sb = new StringBuilder();
        sb.Append("| ColA | ColB |\n|---|---|\n");
        for (int i = 0; i < 1998; i++) sb.Append("| a | b |\n");
        var win = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700 };
        try {
            win.Show();
            win.SetText(sb.ToString());
            win.SetMode(true);
            SourceEditor editor = win.HtmlProbeEditor;
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 1000;
            editor.TextArea.Caret.Column = 4;
            PumpEditor(editor);
            win.HtmlProbeRefreshTableTools();
            PumpEditor(editor);
            Check("perf15a: table toolbar active on 2000-row pipe table", win.HtmlProbeTableToolsVisible, null);

            long callsBefore = MarkdownTableCommands.DiagFindTableCalls;
            long linesBefore = MarkdownTableCommands.DiagFindTableLines;
            for (int i = 0; i < 20; i++) {
                editor.TextArea.PerformTextInput("x");
                PumpEditor(editor);
            }
            long callsDelta = MarkdownTableCommands.DiagFindTableCalls - callsBefore;
            long linesDelta = MarkdownTableCommands.DiagFindTableLines - linesBefore;
            Check("perf15a: typing inside 2000-row pipe table triggers zero FindTable rescans",
                callsDelta == 0 && linesDelta == 0,
                "calls+" + callsDelta + " lines+" + linesDelta);

            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 4;
            PumpEditor(editor);
            long headCallsBefore = MarkdownTableCommands.DiagFindTableCalls;
            editor.TextArea.PerformTextInput("h");
            PumpEditor(editor);
            Check("perf15a: typing in header cell stays O(1) without full FindTable scan",
                MarkdownTableCommands.DiagFindTableCalls == headCallsBefore,
                "calls+" + (MarkdownTableCommands.DiagFindTableCalls - headCallsBefore));
        } finally {
            win.HtmlProbeDiscard();
            try { win.Close(); } catch (Exception) { }
        }
    }

    static void ManyHtmlTablesCaretCostCase() {
        var sb = new StringBuilder();
        for (int i = 1; i <= 120; i++) {
            sb.Append("단락 ").Append(i).Append("\n\n<table>\n<tr><td>T").Append(i).Append("</td></tr>\n</table>\n\n");
        }
        using (Env env = Open(sb.ToString(), true, false, 900)) {
            int totalLines = env.Editor.Document.LineCount;
            for (int line = 1; line <= totalLines; line += 20) {
                env.Editor.ScrollToLine(line);
                Pump(env);
            }
            env.Editor.ScrollToLine(totalLines);
            Pump(env);
            int blocks = env.Session.HtmlTableBlockCount;
            Check("perf15b: visited >= 100 HTML tables", blocks >= 100, "blocks=" + blocks);

            Caret(env, 1, 1);
            long checksBefore = HtmlTableRender.DiagCaretChecks;
            for (int k = 0; k < 10; k++) {
                int tableIndex = 5 + k * 11;
                int opener = (tableIndex - 1) * 6 + 3;
                Caret(env, opener + 1, 1);
                Caret(env, opener + 4, 1);
            }
            long checksDelta = HtmlTableRender.DiagCaretChecks - checksBefore;
            int sampleOpener = (50 - 1) * 6 + 3;
            env.Editor.ScrollToLine(sampleOpener);
            Pump(env);
            Caret(env, sampleOpener + 1, 1);
            bool unfoldedInside = !Shown(env, sampleOpener) && OwnLine(env, sampleOpener + 1) && !Folded(env, sampleOpener, sampleOpener + 2);
            Caret(env, sampleOpener + 4, 1);
            bool refoldedOutside = Shown(env, sampleOpener) && Folded(env, sampleOpener, sampleOpener + 2);
            Check("perf15b: 20 caret moves across >= 100 visited tables stay O(1)",
                checksDelta <= 80 && unfoldedInside && refoldedOutside,
                "checks+" + checksDelta + " blocks=" + blocks + " unfold=" + unfoldedInside + " refold=" + refoldedOutside);
        }
    }

    static void VisibleTablesKeepLiveLayoutsCase() {
        var sb = new StringBuilder();
        for (int i = 1; i <= 30; i++) sb.Append("<table>\n<tr><td>T").Append(i).Append("</td></tr>\n</table>\n\n");
        using (Env env = Open(sb.ToString(), true, false, 900)) {
            int totalLines = env.Editor.Document.LineCount;
            Caret(env, totalLines, 1);
            for (int line = 1; line <= totalLines; line += 4) {
                env.Editor.ScrollToLine(line);
                Pump(env);
            }
            env.Editor.ScrollToLine(1);
            Pump(env);
            Pump(env);
            int visible = 0, released = 0;
            for (int number = 1; number <= totalLines; number += 4) {
                HtmlTableElement elem = TableElem(env, number);
                if (elem == null || elem.Layout == null) continue;
                visible++;
                if (elem.Layout.IsReleased) released++;
            }
            Check("b29a: visible tables among 30 keep live layouts", visible > 0 && released == 0 && Shown(env, 1),
                "visible=" + visible + " released=" + released);
            long layoutsBefore = HtmlTableRender.DiagLayouts;
            Pump(env);
            Pump(env);
            Pump(env);
            Check("b29a: no re-measure per repaint when table 0 stays visible", HtmlTableRender.DiagLayouts == layoutsBefore,
                "layouts+" + (HtmlTableRender.DiagLayouts - layoutsBefore));
        }
    }

    static void OpenerAttributeEditPreservesDownstreamCase() {
        var sb = new StringBuilder();
        for (int i = 1; i <= 25; i++) {
            sb.Append("<table>\n<tr><td>T").Append(i).Append("</td></tr>\n</table>\n\n");
        }
        using (Env env = Open(sb.ToString(), true, false, 900)) {
            int totalLines = env.Editor.Document.LineCount;
            for (int line = 1; line <= totalLines; line += 15) {
                env.Editor.ScrollToLine(line);
                Pump(env);
            }
            env.Editor.ScrollToLine(1);
            Caret(env, 1, 1);
            Pump(env);
            int foldedBefore = env.Session.HtmlTableFoldCount;
            Check("S#15: downstream tables folded while editing table 1 opener", foldedBefore >= 20, "folded=" + foldedBefore);

            DocumentLine line1 = env.Editor.Document.GetLineByNumber(1);
            long parsesBefore = HtmlTableRender.DiagParses;
            env.Editor.Document.Insert(line1.Offset + 6, " border=\"1\"");
            Pump(env);
            env.Editor.Document.Insert(line1.Offset + 15, "2");
            Pump(env);
            int foldedAfterAttr = env.Session.HtmlTableFoldCount;
            Caret(env, 4, 1);
            bool refolded = WaitFor(env, delegate { return Shown(env, 1) && Folded(env, 1, 3); }, 1500);
            long parsesDelta = HtmlTableRender.DiagParses - parsesBefore;
            Check("S#15: opening-tag attribute edit keeps downstream folds and only reparses edited table",
                foldedAfterAttr == foldedBefore && refolded && parsesDelta <= 2,
                "foldedBefore=" + foldedBefore + " foldedAfterAttr=" + foldedAfterAttr + " refolded=" + refolded + " parses+" + parsesDelta);

            Caret(env, 1, 1);
            Pump(env);
            line1 = env.Editor.Document.GetLineByNumber(1);
            env.Editor.Document.Replace(line1.Offset, line1.Length, "<tablex>");
            Pump(env);
            int foldedAfterBreak = env.Session.HtmlTableFoldCount;
            Check("S#15: invalidating <table> tag still invalidates downstream tables",
                foldedAfterBreak < foldedBefore,
                "foldedBefore=" + foldedBefore + " foldedAfterBreak=" + foldedAfterBreak);
        }
    }

    static void InvalidatePastCommentedCloseCase() {
        Check("S#13-render: comment-aware close scanner ignores commented </table>",
            !HtmlTableModel.ContainsTableClose("</table>", true) &&
            HtmlTableModel.BackwardCommentState("-->", false) &&
            !HtmlTableModel.BackwardCommentState("<!--", true),
            null);

        var docSb = new StringBuilder();
        docSb.Append("앞\n\n<table>\n<tr><td>0</td></tr>\n</table>\n\n");
        for (int i = 0; i < 65; i++) docSb.Append("중간 줄\n");
        int openerLine = 72;
        docSb.Append("<table>\n<!--\n</table>\n-->\n<tr><td>x</td></tr>\n\n뒤\n");
        using (Env env = Open(docSb.ToString(), true, false, 900)) {
            Caret(env, 10, 1);
            Pump(env);
            long walksBefore = HtmlTableRender.DiagInvalidateWalks;
            DocumentLine insertLine = env.Editor.Document.GetLineByNumber(openerLine + 5);
            env.Editor.Document.Insert(insertLine.Offset, "</table>");
            Pump(env);
            long walksDelta = HtmlTableRender.DiagInvalidateWalks - walksBefore;
            // openerLine+4 ("<tr><td>x</td></tr>") up to openerLine ("<table>") is 5 lines; stopping at commented "</table>" would walk <= 3 lines.
            Check("S#13-render: HtmlTableInvalidate walks past commented </table> to <table> opener",
                walksDelta >= 5,
                "walks+" + walksDelta);
        }

        // R43-02: typing a quoted attribute inside an HTML table one char at a time recovers HtmlTable > 0 on closing quote.
        const string quoteTable = "<table>\n<tr>\n<td colspan=>A</td>\n<td>B</td>\n</tr>\n</table>\n";
        using (Env env = Open(quoteTable, false, false, 900)) {
            Caret(env, 3, 1);
            Pump(env);
            DocumentLine tdLine = env.Editor.Document.GetLineByNumber(3);
            int eqPos = tdLine.Offset + "<td colspan=".Length;
            bool beforeOk = env.Session.Info(env.Editor.Document.GetLineByNumber(4)).Before.HtmlTable > 0;
            env.Editor.Document.Insert(eqPos, "\"");
            Pump(env);
            bool brokenDuring = env.Session.Info(env.Editor.Document.GetLineByNumber(4)).Before.HtmlTable == 0;
            env.Editor.Document.Insert(eqPos + 1, "2\"");
            Pump(env);
            bool recoveredLive = env.Session.Info(env.Editor.Document.GetLineByNumber(4)).Before.HtmlTable > 0;
            Check("R43-02 live HtmlTable recovers after typing quoted attribute",
                beforeOk && brokenDuring && recoveredLive,
                "before=" + beforeOk + " broken=" + brokenDuring + " recovered=" + recoveredLive);
        }
        {
            var detDoc = new TextDocument(quoteTable);
            bool detBefore = MarkdownLivePreview.BlockAt(detDoc, detDoc.GetLineByNumber(4), false, 100).Before.HtmlTable > 0;
            int eqPos = detDoc.GetLineByNumber(3).Offset + "<td colspan=".Length;
            detDoc.Insert(eqPos, "\"");
            bool detBroken = MarkdownLivePreview.BlockAt(detDoc, detDoc.GetLineByNumber(4), false, 100).Before.HtmlTable == 0;
            detDoc.Insert(eqPos + 1, "2\"");
            bool detRecovered = MarkdownLivePreview.BlockAt(detDoc, detDoc.GetLineByNumber(4), false, 100).Before.HtmlTable > 0;
            Check("R43-02 detached BlockCache HtmlTable recovers after typing quoted attribute",
                detBefore && detBroken && detRecovered,
                "before=" + detBefore + " broken=" + detBroken + " recovered=" + detRecovered);
        }
    }

    static void ForgetTableKeySourceClearsLiveExtentCase() {
        var win = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700 };
        try {
            win.Show();
            win.SetText("| A | B |\n|---|---|\n| 1 | 2 |\n");
            win.SetMode(true);
            SourceEditor editor = win.HtmlProbeEditor;
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 2;
            editor.TextArea.Caret.Column = 2;
            PumpEditor(editor);
            win.HtmlProbeRefreshTableTools();
            PumpEditor(editor);
            var tab1Doc = editor.Document;
            bool hadExtent = win.HtmlProbeHasLiveExtentFor(tab1Doc);
            win.HtmlProbeCreateTab();
            win.SetText("second tab");
            PumpEditor(win.HtmlProbeEditor);
            win.HtmlProbeMarkClean();
            win.HtmlProbeCloseFirstTab();
            PumpEditor(win.HtmlProbeEditor);
            bool clearedAfterClose = !win.HtmlProbeHasLiveExtentFor(tab1Doc);
            win.HtmlProbeForgetEditor(win.HtmlProbeEditor);
            bool clearedDirect = !win.HtmlProbeHasAnyLiveExtentCache();
            Check("K17: closing tab clears BlockCache extent, liveAlignDocument, and tableLevelDocument caches",
                hadExtent && clearedAfterClose && clearedDirect,
                "had=" + hadExtent + " clearedTab=" + clearedAfterClose + " clearedDirect=" + clearedDirect);
        } finally {
            win.HtmlProbeMarkClean();
            win.HtmlProbeDiscard();
            try { win.Close(); } catch (Exception) { }
        }
    }

    static void BasicSearchHtmlTableCase() {
        const string multiTable = "<table>\n  <tr><td>alpha</td><td>second</td></tr>\n</table>";
        const string singleTable = "<table><tr><td>gamma</td></tr></table>";
        const string richTable = "<table>\n  <tr><td>c &amp; <b>left</b><!-- hidden td --></td></tr>\n</table>";
        const string wsTable = "<table>\n  <tr><td>pair  \n   words</td><td>end<br>line</td></tr>\n</table>";
        const string brokenTable = "<table>\n<tr><td>open\n";
        string doc =
            "outside td one\n\n" +
            multiTable + "\n\n" +
            singleTable + "\n\n" +
            richTable + "\n\n" +
            wsTable + "\n\n" +
            "outside td two\n";
        bool oldHide = MainWindow.HtmlProbeGetHideMarkers();
        var win = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Left = -20000, Width = 900, Height = 700 };
        try {
            win.Show();
            win.SetText(doc);
            win.SetMode(true);
            win.HtmlProbeSetLiveMode(false);
            SourceEditor editor = win.HtmlProbeEditor;
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);

            MarkdownLivePreview.Session session = win.HtmlProbeSession;
            bool basicMode = session != null && session.Options.HideMarkers && session.SearchHiddenMarkup;
            bool foldedMulti = TableElem(new Env { Editor = editor }, 3) != null;
            bool foldedSingle = TableElem(new Env { Editor = editor }, 7) != null;
            bool foldedRich = TableElem(new Env { Editor = editor }, 9) != null;
            int[] offsets;
            string visible = session == null ? "" : session.VisibleText(out offsets);
            bool cellTextPresent = visible.IndexOf("alpha second", StringComparison.Ordinal) >= 0 &&
                visible.IndexOf("gamma", StringComparison.Ordinal) >= 0 &&
                visible.IndexOf("c & left", StringComparison.Ordinal) >= 0 &&
                visible.IndexOf("pair words", StringComparison.Ordinal) >= 0 &&
                visible.IndexOf("end\nline", StringComparison.Ordinal) >= 0;
            bool hiddenTagsAbsent = visible.IndexOf("<td>", StringComparison.Ordinal) < 0 &&
                visible.IndexOf("</td>", StringComparison.Ordinal) < 0 &&
                visible.IndexOf("<table>", StringComparison.Ordinal) < 0 &&
                visible.IndexOf("<b>", StringComparison.Ordinal) < 0 &&
                visible.IndexOf("hidden td", StringComparison.Ordinal) < 0 &&
                visible.IndexOf("&amp;", StringComparison.Ordinal) < 0 &&
                visible.IndexOf("alphasecond", StringComparison.Ordinal) < 0;
            int alphaMatches = win.HtmlProbeSearchMatchCount("alpha", false);
            int entityAmpMatches = win.HtmlProbeSearchMatchCount("&", false);
            int rawEntityMatches = win.HtmlProbeSearchMatchCount("&amp;", false);
            int crossCellConcatMatches = win.HtmlProbeSearchMatchCount("alphasecond", false);
            int crossCellSpaceMatches = win.HtmlProbeSearchMatchCount("alpha second", false);
            int collapsedWsMatches = win.HtmlProbeSearchMatchCount("pair words", false);
            int brMatches = win.HtmlProbeSearchMatchCount("end\nline", false);
            int tdMatches = win.HtmlProbeSearchMatchCount("td", false);

            // Find Next selects "alpha" inside the rendered table, moving caret inside (revealed source).
            win.HtmlProbeFind("alpha", false);
            PumpEditor(editor);
            VisualLine revealedRow = editor.TextArea.TextView.GetVisualLine(3);
            bool unfoldedOnFind = revealedRow != null && revealedRow.FirstDocumentLine.LineNumber == 3 && revealedRow.LastDocumentLine.LineNumber == 3;
            bool findSelectedAlpha = editor.SelectedText == "alpha" && win.HtmlProbeMatchCountText == "1 / 1";
            int tdMatchesRevealed = win.HtmlProbeSearchMatchCount("td", false);

            // Editing while revealed defers rebuild to the search debounce timer (not per keystroke)
            // and picks up the updated cell text once settled without leaving a stale map.
            win.HtmlProbeFind("alpha", false);
            PumpEditor(editor);
            editor.Focus();
            editor.TextArea.Focus();
            editor.TextArea.ClearSelection();
            editor.TextArea.Caret.Offset = editor.Document.GetLineByNumber(4).Offset + 15; // right after "alpha"
            editor.TextArea.PerformTextInput("X");
            bool debouncedBeforeTick = win.HtmlProbeSearchPending && !win.HtmlProbeHasSearchCache && !win.HtmlProbeCheapRefresh();
            var debounceEnv = new Env { Editor = editor };
            // "alphaX" still contains the query "alpha", with no active selection after typing:
            // Search.ApplySearchDisplay formats (current + 1) / count as "0 / 1" once rebuilt.
            bool rebuiltAfterDebounce = WaitFor(debounceEnv, delegate { return !win.HtmlProbeSearchPending && win.HtmlProbeHasSearchCache && win.HtmlProbeMatchCountText == "0 / 1"; }, 1200);
            string debounceCount = win.HtmlProbeMatchCountText;
            int alphaXMatches = win.HtmlProbeSearchMatchCount("alphaX", false);
            editor.Focus();
            editor.TextArea.Focus();
            win.HtmlProbeUndo();
            PumpEditor(editor);

            // Return caret outside so all tables are rendered again before Replace checks.
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            bool refoldedBeforeReplace = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);

            win.HtmlProbeReplaceAll("alpha", "beta", false);
            PumpEditor(editor);
            string afterCellReplace = editor.Document.Text;
            const string expectedMultiBeta = "<table>\n  <tr><td>beta</td><td>second</td></tr>\n</table>";
            bool cellReplacedTagsIntact = afterCellReplace.IndexOf(expectedMultiBeta, StringComparison.Ordinal) >= 0 &&
                afterCellReplace.IndexOf(singleTable, StringComparison.Ordinal) >= 0;

            // Adjacent cells ("beta second") share a protected separator and must be skipped on Replace.
            win.HtmlProbeReplaceAll("beta second", "merged", false);
            PumpEditor(editor);
            bool crossCellSkipped = editor.Document.Text.IndexOf(expectedMultiBeta, StringComparison.Ordinal) >= 0;

            // Collapsed multi-line whitespace ("pair  \n   words") matches "pair words" and replaces the full span.
            win.HtmlProbeReplaceAll("pair words", "tight", false);
            PumpEditor(editor);
            bool collapsedWsReplaced = editor.Document.Text.IndexOf("<tr><td>tight</td><td>end<br>line</td></tr>", StringComparison.Ordinal) >= 0;

            // Replacing decoded entity "&" escapes &, <, > in replacement text so tags are not forged.
            win.HtmlProbeReplaceAll("&", "X&</table>", false);
            PumpEditor(editor);
            bool entityEscapedReplaced = editor.Document.Text.IndexOf("<tr><td>c X&amp;&lt;/table&gt; <b>left</b><!-- hidden td --></td></tr>", StringComparison.Ordinal) >= 0;

            // Replacing across <br> separator is refused cleanly.
            win.HtmlProbeReplaceAll("end\nline", "joined", false);
            PumpEditor(editor);
            bool brSkipped = editor.Document.Text.IndexOf("<td>end<br>line</td>", StringComparison.Ordinal) >= 0;

            // Match spanning an inline tag ("c X&</table> left") is refused rather than breaking <b>.
            win.HtmlProbeReplaceAll("c X&</table> left", "broken", false);
            PumpEditor(editor);
            bool crossTagSkipped = editor.Document.Text.IndexOf("<b>left</b>", StringComparison.Ordinal) >= 0;

            win.HtmlProbeReplaceAll("td", "zz", false);
            PumpEditor(editor);
            string afterTagReplace = editor.Document.Text;
            bool tablesPreserved = afterTagReplace.IndexOf(expectedMultiBeta, StringComparison.Ordinal) >= 0 &&
                afterTagReplace.IndexOf(singleTable, StringComparison.Ordinal) >= 0 &&
                afterTagReplace.IndexOf("<b>left</b>", StringComparison.Ordinal) >= 0;
            bool outsideReplaced = afterTagReplace.IndexOf("outside zz one", StringComparison.Ordinal) >= 0 &&
                afterTagReplace.IndexOf("outside zz two", StringComparison.Ordinal) >= 0;

            win.HtmlProbeReplaceAll("^", "X", true);
            PumpEditor(editor);
            string afterZeroWidth = editor.Document.Text;
            bool zeroWidthPreserved = afterZeroWidth.IndexOf(expectedMultiBeta, StringComparison.Ordinal) >= 0 &&
                afterZeroWidth.IndexOf(singleTable, StringComparison.Ordinal) >= 0 &&
                afterZeroWidth.IndexOf("<b>left</b>", StringComparison.Ordinal) >= 0 &&
                afterZeroWidth.IndexOf("Xoutside zz one", StringComparison.Ordinal) >= 0;

            // Item C: 80-hit large cell ReplaceAll reuses one HTML table map and matches per-hit ReplaceOne.
            var bulkSb = new StringBuilder();
            bulkSb.Append("prefix\n\n<table>\n  <tr><td>");
            for (int hi = 0; hi < 80; hi++) {
                if (hi > 0) bulkSb.Append(" ");
                bulkSb.Append("hit&amp;");
            }
            bulkSb.Append("</td></tr>\n</table>\n");
            string bulkDoc = bulkSb.ToString();
            win.SetText(bulkDoc);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool bulkFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            int bulkMatches = win.HtmlProbeSearchMatchCount("hit&", false);
            long buildsBeforeBulk = HtmlTableRender.DiagVisibleMapBuilds;
            win.HtmlProbeReplaceAll("hit&", "ok<", false);
            long buildsDuringBulk = HtmlTableRender.DiagVisibleMapBuilds - buildsBeforeBulk;
            PumpEditor(editor);
            string afterBulkReplaceAll = editor.Document.Text;

            win.SetText(bulkDoc);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool bulkRefolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            for (int hi = 0; hi < 80; hi++) {
                win.HtmlProbeReplaceOne("hit&", "ok<", false);
            }
            PumpEditor(editor);
            bool bulkParity = afterBulkReplaceAll == editor.Document.Text &&
                afterBulkReplaceAll.IndexOf("ok&lt;", StringComparison.Ordinal) >= 0 &&
                afterBulkReplaceAll.IndexOf("hit&amp;", StringComparison.Ordinal) < 0;

            // Entity longer than 10 chars (&#x0000002233; -> U+2233): rendered model and search/replace agree.
            const string longEntityTable = "<table>\n  <tr><td>&#x0000002233;</td></tr>\n</table>";
            HtmlTableModel longEntityModel = HtmlTableModel.Parse(longEntityTable);
            bool longEntityRendered = longEntityModel != null && longEntityModel.Rows != null &&
                longEntityModel.Rows.Length == 1 && longEntityModel.Rows[0].Cells.Length == 1 &&
                longEntityModel.Rows[0].Cells[0].Runs.Length == 1 &&
                longEntityModel.Rows[0].Cells[0].Runs[0].Text == "\u2233";
            win.SetText("outside\n\n" + longEntityTable + "\n");
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool longEntityFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            int longEntityMatches = win.HtmlProbeSearchMatchCount("\u2233", false);
            int longEntityRawMatches = win.HtmlProbeSearchMatchCount("&#x0000002233;", false);
            win.HtmlProbeReplaceAll("\u2233", "Z", false);
            PumpEditor(editor);
            bool longEntityReplaced = editor.Document.Text.IndexOf("<tr><td>Z</td></tr>", StringComparison.Ordinal) >= 0;

            Check("item4: Basic view rendered HTML tables search/replace cell text without touching tags",
                basicMode && foldedMulti && foldedSingle && foldedRich &&
                cellTextPresent && hiddenTagsAbsent &&
                alphaMatches == 1 && entityAmpMatches == 1 && rawEntityMatches == 0 &&
                crossCellConcatMatches == 0 && crossCellSpaceMatches == 1 &&
                collapsedWsMatches == 1 && brMatches == 1 && tdMatches == 2 &&
                unfoldedOnFind && findSelectedAlpha && tdMatchesRevealed == 2 &&
                debouncedBeforeTick && rebuiltAfterDebounce && alphaXMatches == 1 &&
                refoldedBeforeReplace && cellReplacedTagsIntact && crossCellSkipped &&
                collapsedWsReplaced && entityEscapedReplaced && brSkipped && crossTagSkipped &&
                tablesPreserved && outsideReplaced && zeroWidthPreserved &&
                bulkFolded && bulkRefolded && bulkMatches == 80 && buildsDuringBulk <= 1 && bulkParity &&
                longEntityRendered && longEntityFolded && longEntityMatches == 1 &&
                longEntityRawMatches == 0 && longEntityReplaced,
                "basic=" + basicMode + " folded=" + (foldedMulti && foldedSingle && foldedRich) +
                " cellText=" + cellTextPresent + " hiddenTagsAbsent=" + hiddenTagsAbsent +
                " alpha=" + alphaMatches + " amp=" + entityAmpMatches + " rawAmp=" + rawEntityMatches +
                " crossConcat=" + crossCellConcatMatches + " crossSpace=" + crossCellSpaceMatches +
                " ws=" + collapsedWsMatches + " br=" + brMatches + " td=" + tdMatches +
                " reveal=" + (unfoldedOnFind && findSelectedAlpha && tdMatchesRevealed == 2) +
                " debounce=" + (debouncedBeforeTick && rebuiltAfterDebounce && alphaXMatches == 1) +
                "(pending=" + debouncedBeforeTick + " rebuilt=" + rebuiltAfterDebounce + " count='" + debounceCount + "' alphaX=" + alphaXMatches + ")" +
                " cellReplace=" + cellReplacedTagsIntact + " crossCellSkipped=" + crossCellSkipped +
                " wsReplaced=" + collapsedWsReplaced + " entityEscaped=" + entityEscapedReplaced +
                " brSkipped=" + brSkipped + " crossTagSkipped=" + crossTagSkipped +
                " tablesPreserved=" + tablesPreserved + " outside=" + outsideReplaced +
                " zeroWidth=" + zeroWidthPreserved +
                " bulkFold=" + (bulkFolded && bulkRefolded) + " bulkMatches=" + bulkMatches +
                " bulkMapBuilds=" + buildsDuringBulk + " bulkParity=" + bulkParity +
                " longEntity=" + (longEntityRendered && longEntityFolded && longEntityMatches == 1 && longEntityRawMatches == 0 && longEntityReplaced));

            // R10 Finding 1: HTML-table commit gate blocks markup forging (single + batch) and zero-width inserts.
            const string forgeDoc = "outside\n\n<table><tr><td>&lt;/table&gt;</td><td></ table></td><td>< b>hi</td></tr></table>";
            win.SetText(forgeDoc);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool forgeFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeReplaceAll("(?<=</) (?=table>)", "", true);
            PumpEditor(editor);
            bool closeTableForgedBlocked = editor.Document.Text == forgeDoc;
            win.HtmlProbeReplaceAll("(?<=<) (?=b>)", "", true);
            PumpEditor(editor);
            bool openTagForgedBlocked = editor.Document.Text == forgeDoc;
            const string batchSafeBadDoc = "outside\n\n<table><tr><td>hit</td><td>hit</td><td>< b>hi</td></tr></table>";
            win.SetText(batchSafeBadDoc);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool batchFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeReplaceAll("hit|(?<=<) (?=b>)", "Z", true);
            PumpEditor(editor);
            bool batchPartialSafeKept = editor.Document.Text == "outside\n\n<table><tr><td>Z</td><td>Z</td><td>< b>hi</td></tr></table>";
            win.SetText("outside\n\n<table><tr><td>cell</td></tr></table>\n");
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool zwFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeReplaceAll("^", "Q", true);
            PumpEditor(editor);
            bool zwBlockedOnTable = editor.Document.Text.StartsWith("Qoutside", StringComparison.Ordinal) &&
                editor.Document.Text.IndexOf("<table><tr><td>cell</td></tr></table>", StringComparison.Ordinal) >= 0;
            Check("item4-r10-commit-gate-forging-and-batch",
                forgeFolded && closeTableForgedBlocked && openTagForgedBlocked &&
                batchFolded && batchPartialSafeKept && zwFolded && zwBlockedOnTable,
                "forgeFold=" + forgeFolded + " closeBlock=" + closeTableForgedBlocked +
                " openBlock=" + openTagForgedBlocked + " batchFold=" + batchFolded +
                " batchSafe=" + batchPartialSafeKept + " zwFold=" + zwFolded + " zwBlock=" + zwBlockedOnTable +
                " text=[" + editor.Document.Text.Replace("\r", "").Replace("\n", "\\n") + "]");

            // R10 Finding 4: full projected spans (& -> &amp;), full highlight on <img alt>, never selectable or Esc-selected.
            const string spanDoc = "outside\n\n<table><tr><td>&amp;amp;</td><td><img alt=\"pic\" src=\"x.png\">tail</td></tr></table>";
            win.SetText(spanDoc);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool spanFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeFind("&", false);
            PumpEditor(editor);
            bool ampSelectedFull = editor.SelectedText == "&amp;";
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool spanRefolded1 = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeFind("pic", false);
            PumpEditor(editor);
            int hlStart, hlLen;
            win.HtmlProbeHighlightRange(out hlStart, out hlLen);
            int expectedImgStart = spanDoc.IndexOf("<img", StringComparison.Ordinal);
            int expectedImgLen = "<img alt=\"pic\" src=\"x.png\">".Length;
            bool imgHighlightedFull = hlStart == expectedImgStart && hlLen == expectedImgLen;
            bool imgCaretOnlyOnFind = editor.SelectionLength == 0;
            win.HtmlProbeReplaceOne("pic", "Z", false);
            PumpEditor(editor);
            bool imgReplaceBlocked = editor.Document.Text == spanDoc;
            win.HtmlProbeCloseSearch();
            PumpEditor(editor);
            bool imgNotSelectedOnEsc = editor.SelectionLength == 0;
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool spanRefolded2 = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeFind("tail", false);
            PumpEditor(editor);
            win.HtmlProbeCloseSearch();
            PumpEditor(editor);
            bool editableSelectedOnEsc = editor.SelectedText == "tail";
            Check("item4-r10-full-spans-and-protected-img",
                spanFolded && spanRefolded1 && spanRefolded2 && ampSelectedFull && imgHighlightedFull && imgCaretOnlyOnFind &&
                imgReplaceBlocked && imgNotSelectedOnEsc && editableSelectedOnEsc,
                "fold=" + (spanFolded && spanRefolded1 && spanRefolded2) + " amp=" + ampSelectedFull +
                " hl=(" + hlStart + "," + hlLen + " vs " + expectedImgStart + "," + expectedImgLen + ")" +
                " caretOnly=" + imgCaretOnlyOnFind + " replBlock=" + imgReplaceBlocked +
                " noEsc=" + imgNotSelectedOnEsc + " escEdit=" + editableSelectedOnEsc);

            // R10 Finding 5: caption appearing after rows in source searches and bulk-replaces in descending source order.
            const string capOrderDoc = "outside\n\n<table><tr><td>first</td></tr><caption>Cap</caption></table>";
            win.SetText(capOrderDoc);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool capFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeFind("Cap", false);
            PumpEditor(editor);
            bool capFound = editor.SelectedText == "Cap";
            win.HtmlProbeFind("first", false);
            PumpEditor(editor);
            bool firstFound = editor.SelectedText == "first";
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool capRefolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null; }, 1200);
            win.HtmlProbeReplaceAll("Cap|first", "X", true);
            PumpEditor(editor);
            bool capReplacedOrderOk = editor.Document.Text == "outside\n\n<table><tr><td>X</td></tr><caption>X</caption></table>";
            win.HtmlProbeUndo();
            PumpEditor(editor);
            bool capUndoOk = editor.Document.Text == capOrderDoc;
            Check("item4-r10-out-of-order-caption",
                capFolded && capRefolded && capFound && firstFound && capReplacedOrderOk && capUndoOk,
                "fold=" + (capFolded && capRefolded) + " cap=" + capFound + " first=" + firstFound +
                " replace=" + capReplacedOrderOk + " undo=" + capUndoOk);

            // R10 Finding 6: ignored <script>/<style> subtrees consumed before structure/closer dispatch.
            const string scriptDoc = "outside\n\n<table><tr><td><script>var x = \"</table><td>bad</td>\";</script><style>/* </table> */</style>good</td></tr></table>\n\nafter";
            win.SetText(scriptDoc);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            bool scriptFolded = WaitFor(debounceEnv, delegate { return TableElem(debounceEnv, 3) != null && Folded(debounceEnv, 3, 3) && OwnLine(debounceEnv, 5); }, 1200);
            int scriptBadCount = win.HtmlProbeSearchMatchCount("bad", false);
            int scriptGoodCount = win.HtmlProbeSearchMatchCount("good", false);
            win.HtmlProbeReplaceAll("good", "ok", false);
            PumpEditor(editor);
            bool scriptReplacedClean = editor.Document.Text == "outside\n\n<table><tr><td><script>var x = \"</table><td>bad</td>\";</script><style>/* </table> */</style>ok</td></tr></table>\n\nafter";
            Check("item4-r10-ignored-script-style-subtree",
                scriptFolded && scriptBadCount == 0 && scriptGoodCount == 1 && scriptReplacedClean,
                "fold=" + scriptFolded + " bad=" + scriptBadCount + " good=" + scriptGoodCount +
                " replaced=" + scriptReplacedClean);

            win.SetText("outside td\n\n" + brokenTable);
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            PumpEditor(editor);
            win.HtmlProbeReplaceAll("td", "zz", false);
            PumpEditor(editor);
            string afterBroken = editor.Document.Text;
            Check("item4: unfolded unterminated HTML table remains searchable as plain text",
                afterBroken.IndexOf("outside zz", StringComparison.Ordinal) >= 0 &&
                afterBroken.IndexOf("<tr><zz>open", StringComparison.Ordinal) >= 0,
                "text=[" + afterBroken.Replace("\r", "").Replace("\n", "\\n") + "]");
        } finally {
            win.HtmlProbeMarkClean();
            win.HtmlProbeDiscard();
            try { win.Close(); } catch (Exception) { }
            MainWindow.HtmlProbeSetHideMarkers(oldHide);
        }
    }

    static void TrailingHtmlAfterTableAndFencedShortcutCase() {
        // R8 #2: trailing tags or a second table on the closing line invalidate the HTML table block across
        // HtmlTableModel.Parse, ParseVisible, editor rendering, Basic-view search, Print, and HTML export.
        const string trailingInline = "<table><tr><td>a</td></tr></table><b>important</b>";
        const string twoOnOneLine = "<table><tr><td>1</td></tr></table><table><tr><td>2</td></tr></table>";
        const string multilineTrailing = "<table>\n  <tr><td>1</td></tr>\n</table><b>important</b>";
        const string unclosedTrailing = "<table><tr><td>a</td></tr></table><b";
        HtmlTableVisibleMap visUnused;
        bool parsersReject =
            HtmlTableModel.Parse(trailingInline) == null &&
            !HtmlTableModel.ParseVisible(trailingInline, 0, out visUnused) &&
            HtmlTableModel.Parse(twoOnOneLine) == null &&
            !HtmlTableModel.ParseVisible(twoOnOneLine, 0, out visUnused) &&
            HtmlTableModel.Parse(multilineTrailing) == null &&
            !HtmlTableModel.ParseVisible(multilineTrailing, 0, out visUnused) &&
            HtmlTableModel.Parse(unclosedTrailing) == null &&
            !HtmlTableModel.ParseVisible(unclosedTrailing, 0, out visUnused);

        string doc = "outside\n\n" + trailingInline + "\n\n" + twoOnOneLine + "\n";
        bool oldHide = MainWindow.HtmlProbeGetHideMarkers();
        var win = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Left = -20000, Width = 900, Height = 700 };
        try {
            win.Show();
            win.SetText(doc);
            win.SetMode(true);
            win.HtmlProbeSetLiveMode(false);
            SourceEditor editor = win.HtmlProbeEditor;
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 1;
            editor.TextArea.Caret.Column = 1;
            var env = new Env { Editor = editor };
            PumpFor(env, 400);
            bool renderedNotCollapsed = TableElem(env, 3) == null && TableElem(env, 5) == null;
            int[] offsets;
            string visible = win.HtmlProbeSession == null ? "" : win.HtmlProbeSession.VisibleText(out offsets);
            bool visibleKept = visible.IndexOf("important", StringComparison.Ordinal) >= 0 &&
                visible.IndexOf("1", StringComparison.Ordinal) >= 0 &&
                visible.IndexOf("2", StringComparison.Ordinal) >= 0;
            int importantMatches = win.HtmlProbeSearchMatchCount("important", false);
            int twoMatches = win.HtmlProbeSearchMatchCount("2", false);

            FlowDocument printed = Markdown.Parse(doc, 16, "Malgun Gothic", Brushes.Black, false, "");
            bool printHasTable = false;
            foreach (Block b in printed.Blocks) if (b is Table) printHasTable = true;
            string printText = new TextRange(printed.ContentStart, printed.ContentEnd).Text;
            bool printKept = !printHasTable &&
                printText.IndexOf("important", StringComparison.Ordinal) >= 0 &&
                printText.IndexOf("1", StringComparison.Ordinal) >= 0 &&
                printText.IndexOf("2", StringComparison.Ordinal) >= 0;

            string exported = HtmlExporter.Convert(doc, "", Path.Combine(folder, "r8-trailing.html"), "ko");
            int articleAt = exported.IndexOf("<article>", StringComparison.Ordinal);
            string articleBody = articleAt >= 0 ? exported.Substring(articleAt) : exported;
            bool exportKept = CountTableWraps(exported) == 0 &&
                articleBody.IndexOf("important", StringComparison.Ordinal) >= 0 &&
                articleBody.IndexOf("1", StringComparison.Ordinal) >= 0 &&
                articleBody.IndexOf("2", StringComparison.Ordinal) >= 0;

            Check("r8-2: trailing HTML or second table after </table> stays uncollapsed across parser/search/print/export",
                parsersReject && renderedNotCollapsed && visibleKept &&
                importantMatches == 1 && twoMatches == 1 && printKept && exportKept,
                "parsers=" + parsersReject + " notCollapsed=" + renderedNotCollapsed +
                " vis=" + visibleKept + " imp=" + importantMatches + " two=" + twoMatches +
                " print=" + printKept + " export=" + exportKept);

            // R8 #11: MarkdownTableCommands.FindTable + F-key LiveEditTable ignore pipe tables inside fenced code blocks,
            // while respecting YAML front matter before fences on real tables.
            const string fencedTable = "```md\n| a | b |\n| --- | --- |\n| 1 | 2 |\n```\n";
            var fencedDoc = new TextDocument(fencedTable);
            int fencedCaret = fencedTable.IndexOf("| 1", StringComparison.Ordinal) + 2;
            int fFirst, fLast;
            bool fencedFind = MarkdownTableCommands.FindTable(fencedDoc, fencedCaret, out fFirst, out fLast);
            bool commandsNullInFence =
                MarkdownTableCommands.AddRowBelow(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.AddRowAtEnd(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.RemoveRow(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.AddColumnRight(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.RemoveColumn(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.DeleteTable(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.ParagraphAfter(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.ParagraphAfterGap(fencedDoc, fencedCaret) == null &&
                MarkdownTableCommands.AlignColumn(fencedDoc, fencedCaret, 0) == null &&
                MarkdownTableCommands.IndentTable(fencedDoc, fencedCaret, 0) == null &&
                MarkdownTableCommands.OutdentTable(fencedDoc, fencedCaret, 0) == null;

            const string yamlThenRealTable = "---\nnote: |\n  ```\n---\n| a | b |\n| --- | --- |\n| 1 | 2 |";
            var yamlDoc = new TextDocument(yamlThenRealTable);
            int realCaret = yamlThenRealTable.IndexOf("| 1", StringComparison.Ordinal) + 2;
            int yFirst, yLast;
            bool yamlRealFound = MarkdownTableCommands.FindTable(yamlDoc, realCaret, out yFirst, out yLast) &&
                yFirst == 5 && yLast == 7;

            win.SetText(fencedTable);
            PumpEditor(editor);
            string[] fnIds = new string[] { "tableDelete", "rowAdd", "rowRemove", "columnAdd", "columnRemove", "tableParagraph" };
            bool liveUnchanged = true;
            win.HtmlProbeSetLiveMode(true);
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 4;
            editor.TextArea.Caret.Column = 3;
            PumpEditor(editor);
            for (int i = 0; i < fnIds.Length; i++) {
                win.HtmlProbeExecuteFunction(fnIds[i]);
                PumpEditor(editor);
                if (editor.Document.Text != fencedTable) liveUnchanged = false;
            }
            bool basicUnchanged = true;
            win.HtmlProbeSetLiveMode(false);
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 4;
            editor.TextArea.Caret.Column = 3;
            PumpEditor(editor);
            for (int i = 0; i < 6; i++) {
                win.HtmlProbeLiveEditTable(i);
                PumpEditor(editor);
                if (editor.Document.Text != fencedTable) basicUnchanged = false;
            }

            Check("r8-11: table commands and F-keys ignore pipe tables inside fenced code blocks",
                !fencedFind && commandsNullInFence && yamlRealFound && liveUnchanged && basicUnchanged,
                "fencedFind=" + fencedFind + " cmdsNull=" + commandsNullInFence +
                " yamlReal=" + yamlRealFound + " liveUnchanged=" + liveUnchanged + " basicUnchanged=" + basicUnchanged);
        } finally {
            win.HtmlProbeMarkClean();
            win.HtmlProbeDiscard();
            try { win.Close(); } catch (Exception) { }
            MainWindow.HtmlProbeSetHideMarkers(oldHide);
        }
    }

    static void TableExtentSingleOwnerCase() {
        var win = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700 };
        try {
            win.Show();
            win.SetText("# Head\n\n| A | B |\n|---|---|\n| 1 | 2 |\n| 3 | 4 |\n\nTail\n");
            win.SetMode(true);
            SourceEditor editor = win.HtmlProbeEditor;
            PumpEditor(editor);
            TextDocument doc = editor.Document;

            int f1, l1;
            bool initOk = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(5), MarkdownLivePreview.KeystrokeBlockScanLimit, out f1, out l1) == MarkdownLivePreview.TableExtentStatus.Found && f1 == 3 && l1 == 6;

            // Edits above table: shift lines down, toggle fence above, then restore.
            doc.Insert(0, "p1\np2\n");
            PumpEditor(editor);
            int fAbove, lAbove;
            bool aboveShiftOk = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(7), MarkdownLivePreview.KeystrokeBlockScanLimit, out fAbove, out lAbove) == MarkdownLivePreview.TableExtentStatus.Found && fAbove == 5 && lAbove == 8;

            doc.Insert(0, "```\n");
            PumpEditor(editor);
            int fFence, lFence;
            bool aboveFenceOff = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(8), MarkdownLivePreview.KeystrokeBlockScanLimit, out fFence, out lFence) == MarkdownLivePreview.TableExtentStatus.None &&
                !MarkdownTableCommands.FindTable(doc, doc.GetLineByNumber(8).Offset, out fFence, out lFence) &&
                !MarkdownLivePreview.BlockAt(doc, doc.GetLineByNumber(8), false, MarkdownLivePreview.CommandBlockScanLimit).InTable;

            doc.Remove(0, 4);
            PumpEditor(editor);
            int fRestored, lRestored;
            bool aboveFenceRestore = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(7), MarkdownLivePreview.KeystrokeBlockScanLimit, out fRestored, out lRestored) == MarkdownLivePreview.TableExtentStatus.Found && fRestored == 5 && lRestored == 8;

            // Edits inside table: inline edit keeps extent (and repeats O(1) on same version); splitting drops trailing orphan pipe row.
            doc.Insert(doc.GetLineByNumber(7).Offset + 3, "x");
            PumpEditor(editor);
            int fIn, lIn, fInRepeat, lInRepeat;
            bool insideCellOk = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(7), MarkdownLivePreview.KeystrokeBlockScanLimit, out fIn, out lIn) == MarkdownLivePreview.TableExtentStatus.Found && fIn == 5 && lIn == 8 &&
                MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(6), MarkdownLivePreview.KeystrokeBlockScanLimit, out fInRepeat, out lInRepeat) == MarkdownLivePreview.TableExtentStatus.Found && fInRepeat == 5 && lInRepeat == 8;

            int splitAt = doc.GetLineByNumber(7).EndOffset;
            doc.Insert(splitAt, "\nplain");
            PumpEditor(editor);
            int fSplit, lSplit, fOrphan, lOrphan;
            bool insideSplitOk = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(5), MarkdownLivePreview.KeystrokeBlockScanLimit, out fSplit, out lSplit) == MarkdownLivePreview.TableExtentStatus.Found && fSplit == 5 && lSplit == 7 &&
                MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(9), MarkdownLivePreview.KeystrokeBlockScanLimit, out fOrphan, out lOrphan) == MarkdownLivePreview.TableExtentStatus.None &&
                !MarkdownTableCommands.FindTable(doc, doc.GetLineByNumber(9).Offset, out fOrphan, out lOrphan);

            doc.Remove(splitAt, 6);
            PumpEditor(editor);

            // Edits below table: appending row directly extends table; inserting blank line separates it.
            int belowAt = doc.GetLineByNumber(8).EndOffset;
            doc.Insert(belowAt, "\n| 5 | 6 |");
            PumpEditor(editor);
            int fBelowAdd, lBelowAdd;
            bool belowGrowOk = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(5), MarkdownLivePreview.KeystrokeBlockScanLimit, out fBelowAdd, out lBelowAdd) == MarkdownLivePreview.TableExtentStatus.Found && fBelowAdd == 5 && lBelowAdd == 9;

            doc.Insert(belowAt, "\n");
            PumpEditor(editor);
            int fBelowSep, lBelowSep, fBelowOrphan, lBelowOrphan;
            bool belowShrinkOk = MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(5), MarkdownLivePreview.KeystrokeBlockScanLimit, out fBelowSep, out lBelowSep) == MarkdownLivePreview.TableExtentStatus.Found && fBelowSep == 5 && lBelowSep == 8 &&
                MarkdownLivePreview.TryTableExtent(doc, doc.GetLineByNumber(10), MarkdownLivePreview.KeystrokeBlockScanLimit, out fBelowOrphan, out lBelowOrphan) == MarkdownLivePreview.TableExtentStatus.None;

            // Table immediately after YAML front matter containing ``` (live and detached) + fenced table (detached).
            const string yamlText = "---\ntitle: t\n```\n---\n| H1 | H2 |\n| --- | --- |\n| c1 | c2 |\n";
            win.SetText(yamlText);
            PumpEditor(editor);
            int fYamlLive, lYamlLive;
            bool yamlLiveOk = MarkdownLivePreview.TryTableExtent(editor.Document, editor.Document.GetLineByNumber(7), MarkdownLivePreview.KeystrokeBlockScanLimit, out fYamlLive, out lYamlLive) == MarkdownLivePreview.TableExtentStatus.Found && fYamlLive == 5 && lYamlLive == 7;

            var yamlDetached = new TextDocument(yamlText);
            var yamlFenceInfo = MarkdownLivePreview.BlockAt(yamlDetached, yamlDetached.GetLineByNumber(3), false, MarkdownLivePreview.CommandBlockScanLimit);
            int fYamlDet, lYamlDet, fYamlCmd, lYamlCmd;
            bool yamlDetOk = yamlFenceInfo.InFrontMatter && !yamlFenceInfo.InFence && !yamlFenceInfo.InTable &&
                MarkdownLivePreview.TryTableExtent(yamlDetached, yamlDetached.GetLineByNumber(5), MarkdownLivePreview.CommandBlockScanLimit, out fYamlDet, out lYamlDet) == MarkdownLivePreview.TableExtentStatus.Found && fYamlDet == 5 && lYamlDet == 7 &&
                MarkdownTableCommands.FindTable(yamlDetached, yamlDetached.GetLineByNumber(7).Offset, out fYamlCmd, out lYamlCmd) && fYamlCmd == 5 && lYamlCmd == 7;

            int crossStart = yamlDetached.GetLineByNumber(2).Offset;
            int crossEnd = yamlDetached.GetLineByNumber(5).Offset + 4;
            bool yamlBoundaryNull = MarkdownTableCommands.ClearBoundarySelection(yamlDetached, crossStart, crossEnd - crossStart) == null;

            var fenceDetached = new TextDocument("```md\n| A | B |\n|---|---|\n| 1 | 2 |\n```\n");
            bool detachedFenceOk = true;
            for (int n = 2; n <= 4; n++) {
                var blk = MarkdownLivePreview.BlockAt(fenceDetached, fenceDetached.GetLineByNumber(n), false, MarkdownLivePreview.CommandBlockScanLimit);
                int fd, ld;
                if (!blk.InFence || blk.InTable ||
                    MarkdownLivePreview.TryTableExtent(fenceDetached, fenceDetached.GetLineByNumber(n), MarkdownLivePreview.CommandBlockScanLimit, out fd, out ld) != MarkdownLivePreview.TableExtentStatus.None ||
                    MarkdownTableCommands.FindTable(fenceDetached, fenceDetached.GetLineByNumber(n).Offset, out fd, out ld)) {
                    detachedFenceOk = false;
                }
            }

            // Typing inside a 60-row table must stay O(edited line) without re-walking tableStart..lastLine.
            var bigBuilder = new StringBuilder();
            bigBuilder.Append("| A | B |\n|---|---|\n");
            for (int r = 3; r <= 60; r++) bigBuilder.Append("| r").Append(r).Append(" | v |\n");
            bigBuilder.Append("\nAfter\n");
            win.SetText(bigBuilder.ToString());
            PumpEditor(editor);
            editor.TextArea.Caret.Line = 30;
            editor.TextArea.Caret.Column = 3;
            PumpEditor(editor);
            win.HtmlProbeRefreshTableTools();
            var entryVersion = editor.Document.Version;
            long scansBeforeType = MarkdownLivePreview.DiagBlockScans;
            long findBeforeType = MarkdownTableCommands.DiagFindTableCalls;
            editor.Document.Insert(editor.Document.GetLineByNumber(30).Offset + 3, "z");
            PumpEditor(editor);
            win.HtmlProbeRefreshTableTools();
            editor.TextArea.Caret.Line = 60;
            editor.TextArea.Caret.Column = 3;
            PumpEditor(editor);
            editor.Document.Insert(editor.Document.GetLineByNumber(60).Offset + 3, "q");
            PumpEditor(editor);
            win.HtmlProbeRefreshTableTools();
            long scansDelta = MarkdownLivePreview.DiagBlockScans - scansBeforeType;
            bool findStayedZero = MarkdownTableCommands.DiagFindTableCalls == findBeforeType;
            bool versionNotRewalked = win.HtmlProbeHasExtentVersion(entryVersion);
            bool typingCostOk = scansDelta <= 8 && findStayedZero && versionNotRewalked;

            Check("r11-5: single-owner table extent updates across edits, YAML+ticks, and fences",
                initOk && aboveShiftOk && aboveFenceOff && aboveFenceRestore &&
                insideCellOk && insideSplitOk && belowGrowOk && belowShrinkOk &&
                yamlLiveOk && yamlDetOk && yamlBoundaryNull && detachedFenceOk && typingCostOk,
                "init=" + initOk + " above=" + aboveShiftOk + "/" + aboveFenceOff + "/" + aboveFenceRestore +
                " inside=" + insideCellOk + "/" + insideSplitOk + " below=" + belowGrowOk + "/" + belowShrinkOk +
                " yaml=" + yamlLiveOk + "/" + yamlDetOk + "/" + yamlBoundaryNull + " fenceDet=" + detachedFenceOk +
                " typing=" + typingCostOk + "(scans+" + scansDelta + ",sameVer=" + versionNotRewalked + ")");
        } finally {
            win.HtmlProbeMarkClean();
            win.HtmlProbeDiscard();
            try { win.Close(); } catch (Exception) { }
        }
    }

    static void OneLineTableCases() {
        const string userTable = "<table><tr><td>가</td><td>나</td></tr></table>";

        // 1 & 2: User's exact one-line table renders as a 1x2 table in both Basic and Live,
        // and caret/typing inside reveals source while leaving refolds/renders updated text.
        for (int m = 0; m < 2; m++) {
            bool hide = m == 0;
            string mode = hide ? "basic" : "live";
            string doc = "앞\n\n" + userTable + "\n\n뒤\n";
            using (Env env = Open(doc, hide, false, 900)) {
                Caret(env, 5, 1);
                HtmlTableElement elem = TableElem(env, 3);
                DocumentLine line3 = env.Editor.Document.GetLineByNumber(3);
                HtmlTableVisibleMap map;
                bool mapOk = env.Session.HtmlTableTryBuildVisibleMap(line3, out map) &&
                    map != null && map.Model != null &&
                    map.Opener == line3 && map.Closer == line3 &&
                    map.Model.Rows.Length == 1 && map.Model.ColumnCount == 2 &&
                    PlainRuns(map.Model.Rows[0].Cells[0].Runs) == "가" &&
                    PlainRuns(map.Model.Rows[0].Cells[1].Runs) == "나";
                MarkdownLivePreview.LineBlockInfo blk = MarkdownLivePreview.BlockAt(env.Editor.Document, line3);
                bool blockOk = blk.InHtmlTable &&
                    blk.Kind == MarkdownLivePreview.LineBlockKind.NonInline &&
                    blk.After.HtmlTable == 0 && blk.After.HtmlTableOne && !blk.After.Setext;
                Check("oneline-" + mode + "-render",
                    elem != null && elem.Layout != null && elem.Layout.Drawing != null && elem.Layout.Height > 0 &&
                    Folded(env, 3, 3) && mapOk && blockOk,
                    "elem=" + (elem != null) + " mapOk=" + mapOk + " blockOk=" + blockOk);

                Caret(env, 3, 1);
                bool revealedOnCaret = !Shown(env, 3) && OwnLine(env, 3);
                int insertAt = env.Editor.Document.GetLineByNumber(3).Offset + userTable.IndexOf("가", StringComparison.Ordinal) + 1;
                env.Editor.TextArea.Caret.Offset = insertAt;
                Pump(env);
                env.Editor.TextArea.PerformTextInput("다");
                Pump(env);
                bool rawWhileTyping = !Shown(env, 3) &&
                    env.Editor.Document.GetText(env.Editor.Document.GetLineByNumber(3)).IndexOf("<td>가다</td>", StringComparison.Ordinal) >= 0;
                Caret(env, 5, 1);
                bool refoldedAfterEdit = WaitFor(env, delegate { return Shown(env, 3) && Folded(env, 3, 3); }, 1500);
                HtmlTableVisibleMap editedMap;
                bool editedCellOk = env.Session.HtmlTableTryBuildVisibleMap(env.Editor.Document.GetLineByNumber(3), out editedMap) &&
                    editedMap != null && editedMap.Model != null &&
                    PlainRuns(editedMap.Model.Rows[0].Cells[0].Runs) == "가다" &&
                    PlainRuns(editedMap.Model.Rows[0].Cells[1].Runs) == "나";
                Check("oneline-" + mode + "-caret-edit",
                    revealedOnCaret && rawWhileTyping && refoldedAfterEdit && editedCellOk,
                    "revealed=" + revealedOnCaret + " typing=" + rawWhileTyping + " refolded=" + refoldedAfterEdit + " editedCell=" + editedCellOk);
            }
        }

        // 3: Trailing text/tag/second table and 4-space/tab indented openers stay plain source.
        string trailingDoc =
            "앞\n\n" +
            userTable + " tail\n" +
            userTable + "<b>x</b>\n" +
            userTable + userTable + "\n" +
            "    " + userTable + "\n" +
            "\t" + userTable + "\n\n뒤\n";
        using (Env env = Open(trailingDoc, true, false, 900)) {
            Caret(env, 9, 1);
            PumpFor(env, 350);
            bool allSource = true;
            for (int n = 3; n <= 7; n++) {
                DocumentLine ln = env.Editor.Document.GetLineByNumber(n);
                MarkdownLivePreview.LineBlockInfo b = MarkdownLivePreview.BlockAt(env.Editor.Document, ln);
                if (Shown(env, n) || b.InHtmlTable) { allSource = false; break; }
            }
            Check("oneline-trailing-and-indented-source", allSource, "allSource=" + allSource);
        }

        // 4: Two consecutive one-line tables render independently; caret on one keeps the other rendered.
        string consecDoc =
            "앞\n\n" +
            "<table><tr><td>1A</td><td>1B</td></tr></table>\n" +
            "<table><tr><td>2A</td><td>2B</td></tr></table>\n\n뒤\n";
        using (Env env = Open(consecDoc, true, false, 900)) {
            Caret(env, 6, 1);
            bool bothDrawn = Shown(env, 3) && Shown(env, 4) && Folded(env, 3, 3) && Folded(env, 4, 4);
            Caret(env, 3, 1);
            bool firstRevealedSecondDrawn = !Shown(env, 3) && Shown(env, 4);
            Caret(env, 4, 1);
            bool firstDrawnSecondRevealed = Shown(env, 3) && !Shown(env, 4);
            Caret(env, 6, 1);
            bool bothBack = Shown(env, 3) && Shown(env, 4);
            Check("oneline-consecutive",
                bothDrawn && firstRevealedSecondDrawn && firstDrawnSecondRevealed && bothBack,
                "both=" + bothDrawn + " first=" + firstRevealedSecondDrawn + " second=" + firstDrawnSecondRevealed + " back=" + bothBack);
        }

        // 5: One-line table followed immediately by a normal paragraph (no blank line) or "---":
        // paragraph is not swallowed, and "---" stays a rule rather than a setext underline.
        string nextParaDoc =
            userTable + "\n" +
            "다음 문단\n\n" +
            userTable + "\n" +
            "---\n\n끝\n";
        using (Env env = Open(nextParaDoc, true, false, 900)) {
            Caret(env, 7, 1);
            bool t1Drawn = Shown(env, 1) && Folded(env, 1, 1);
            bool paraVisible = OwnLine(env, 2) && !Shown(env, 2) &&
                !MarkdownLivePreview.BlockAt(env.Editor.Document, env.Editor.Document.GetLineByNumber(2)).InHtmlTable;
            bool t2Drawn = Shown(env, 4) && Folded(env, 4, 4);
            MarkdownLivePreview.LineInfo ruleInfo = env.Session.Info(env.Editor.Document.GetLineByNumber(5));
            bool ruleNotSetext = OwnLine(env, 5) && ruleInfo.Rule && ruleInfo.SetextUnderline == 0 && !ruleInfo.Before.Setext;
            Check("oneline-next-paragraph",
                t1Drawn && paraVisible && t2Drawn && ruleNotSetext,
                "t1=" + t1Drawn + " para=" + paraVisible + " t2=" + t2Drawn + " rule=" + ruleNotSetext);
        }

        // 6: Enter in the middle of a one-line table turns it into a multi-line table and keeps rendering,
        // and joining the lines back keeps rendering as a one-line table.
        for (int m = 0; m < 2; m++) {
            bool hide = m == 0;
            string mode = hide ? "basic" : "live";
            string splitDoc = "앞\n\n" + userTable + "\n\n뒤\n";
            using (Env env = Open(splitDoc, hide, false, 900)) {
                Caret(env, 5, 1);
                bool beforeSplit = Shown(env, 3) && Folded(env, 3, 3);
                Caret(env, 3, 1);
                DocumentLine line3 = env.Editor.Document.GetLineByNumber(3);
                int splitPos = line3.Offset + userTable.IndexOf("<td>나", StringComparison.Ordinal);
                env.Editor.TextArea.Caret.Offset = splitPos;
                Pump(env);
                env.Editor.Document.Insert(splitPos, "\n");
                Pump(env);
                Caret(env, 6, 1);
                bool afterSplit = WaitFor(env, delegate { return Shown(env, 3) && Folded(env, 3, 4); }, 1500);
                HtmlTableVisibleMap splitMap;
                bool splitCellsOk = env.Session.HtmlTableTryBuildVisibleMap(env.Editor.Document.GetLineByNumber(3), out splitMap) &&
                    splitMap != null && splitMap.Model != null &&
                    splitMap.Model.Rows.Length == 1 && splitMap.Model.ColumnCount == 2 &&
                    PlainRuns(splitMap.Model.Rows[0].Cells[0].Runs) == "가" &&
                    PlainRuns(splitMap.Model.Rows[0].Cells[1].Runs) == "나";
                Caret(env, 4, 1);
                DocumentLine line3Now = env.Editor.Document.GetLineByNumber(3);
                env.Editor.Document.Remove(line3Now.EndOffset, line3Now.DelimiterLength);
                Pump(env);
                Caret(env, 5, 1);
                bool rejoined = WaitFor(env, delegate { return Shown(env, 3) && Folded(env, 3, 3); }, 1500);
                Check("oneline-" + mode + "-enter-split",
                    beforeSplit && afterSplit && splitCellsOk && rejoined,
                    "before=" + beforeSplit + " split=" + afterSplit + " cells=" + splitCellsOk + " rejoin=" + rejoined);
            }
        }

        // 7: HTML export writes a real <table> and Print FlowDocument builds a 1x2 Table,
        // while trailing text after </table> stays plain text in both.
        string exportHtml = HtmlExporter.Convert(userTable + "\n다음 문단\n", "", Path.Combine(folder, "oneline-export.html"), "ko");
        bool exportOk = CountTableWraps(exportHtml) == 1 &&
            exportHtml.IndexOf("<td>가</td><td>나</td>", StringComparison.Ordinal) >= 0 &&
            exportHtml.IndexOf("다음 문단", StringComparison.Ordinal) >= 0;
        string exportTrailing = HtmlExporter.Convert(userTable + " tail\n", "", Path.Combine(folder, "oneline-trailing.html"), "ko");
        bool exportTrailingOk = CountTableWraps(exportTrailing) == 0 &&
            exportTrailing.IndexOf("tail", StringComparison.Ordinal) >= 0;
        FlowDocument printDoc = Markdown.Parse(userTable + "\n다음 문단\n", 16, "Malgun Gothic", Brushes.Black, false, "");
        Table printedTable = null;
        foreach (Block b in printDoc.Blocks) {
            var t = b as Table;
            if (t != null) { printedTable = t; break; }
        }
        bool printOk = printedTable != null &&
            printedTable.RowGroups.Count > 0 &&
            printedTable.RowGroups[0].Rows.Count == 1 &&
            printedTable.RowGroups[0].Rows[0].Cells.Count == 2 &&
            new TextRange(printedTable.RowGroups[0].Rows[0].Cells[0].ContentStart, printedTable.RowGroups[0].Rows[0].Cells[0].ContentEnd).Text.Trim() == "가" &&
            new TextRange(printedTable.RowGroups[0].Rows[0].Cells[1].ContentStart, printedTable.RowGroups[0].Rows[0].Cells[1].ContentEnd).Text.Trim() == "나";
        FlowDocument printTrailing = Markdown.Parse(userTable + " tail\n", 16, "Malgun Gothic", Brushes.Black, false, "");
        bool printTrailingHasTable = false;
        foreach (Block b in printTrailing.Blocks) if (b is Table) printTrailingHasTable = true;
        Check("oneline-export-print",
            exportOk && exportTrailingOk && printOk && !printTrailingHasTable,
            "export=" + exportOk + " exportTrail=" + exportTrailingOk + " print=" + printOk + " printTrailTable=" + printTrailingHasTable);
        Issue1SampleCase();
    }

    // GitHub issue #1's exact one-line sample: rowspan/colspan header and bare "<0.05" / ">0.50" cell text.
    static void Issue1SampleCase() {
        const string sample = "<table><tr><td rowspan=\"2\">平均气水比<br>主管长度(m)</td><td colspan=\"4\">沿主管长度的人员密度(人/m)</td></tr><tr><td><0.05</td><td>0.10</td><td>0.20</td><td>>0.50</td></tr><tr><td>500</td><td>3.5～7.0</td><td>3.0～6.0</td><td>2.5～5.0</td><td>2.0～5.0</td></tr><tr><td>1000</td><td>4.0～8.0</td><td>3.5～7.0</td><td>3.0～6.0</td><td>2.5～5.0</td></tr><tr><td>1500</td><td>5.0～9.0</td><td>4.0～8.0</td><td>3.5～7.0</td><td>3.0～6.0</td></tr><tr><td>2000</td><td>6.0～10.0</td><td>5.0～9.0</td><td>4.0～8.0</td><td>3.5～7.0</td></tr></table>";
        for (int m = 0; m < 2; m++) {
            bool hide = m == 0;
            string mode = hide ? "basic" : "live";
            using (Env env = Open("앞\n\n" + sample + "\n\n뒤\n", hide, false, 900)) {
                Caret(env, 5, 1);
                HtmlTableElement elem = TableElem(env, 3);
                HtmlTableVisibleMap map;
                bool mapOk = env.Session.HtmlTableTryBuildVisibleMap(env.Editor.Document.GetLineByNumber(3), out map) &&
                    map != null && map.Model != null;
                string detail = "elem=" + (elem != null) + " map=" + mapOk;
                bool cellsOk = false;
                if (mapOk) {
                    detail += " rows=" + map.Model.Rows.Length + " cols=" + map.Model.ColumnCount;
                    if (map.Model.Rows.Length == 6 && map.Model.ColumnCount == 5 &&
                        map.Model.Rows[0].Cells.Length == 2 && map.Model.Rows[1].Cells.Length == 4) {
                        string head = PlainRuns(map.Model.Rows[0].Cells[0].Runs);
                        string low = PlainRuns(map.Model.Rows[1].Cells[0].Runs);
                        string high = PlainRuns(map.Model.Rows[1].Cells[3].Runs);
                        string last = PlainRuns(map.Model.Rows[5].Cells[4].Runs);
                        detail += " head=" + head + " low=" + low + " high=" + high + " last=" + last;
                        cellsOk = head.IndexOf("平均气水比", StringComparison.Ordinal) >= 0 &&
                            head.IndexOf("主管长度(m)", StringComparison.Ordinal) >= 0 &&
                            low == "<0.05" && high == ">0.50" && last == "3.5～7.0";
                    }
                }
                Check("issue1-sample-" + mode,
                    elem != null && elem.Layout != null && elem.Layout.Height > 0 && Folded(env, 3, 3) && cellsOk,
                    detail);
            }
        }
        string exportHtml = HtmlExporter.Convert(sample + "\n", "", Path.Combine(folder, "issue1-export.html"), "ko");
        Check("issue1-sample-export", CountTableWraps(exportHtml) == 1 && exportHtml.IndexOf("rowspan=\"2\"", StringComparison.Ordinal) >= 0,
            "wraps=" + CountTableWraps(exportHtml));
    }

    static int CountTableWraps(string s) {
        int count = 0, at = 0;
        while ((at = s.IndexOf("<div class=\"table-wrap\">", at, StringComparison.Ordinal)) >= 0) { count++; at += 24; }
        return count;
    }

    static void ShiftSelectBoundaryCase() {
        var sb = new StringBuilder();
        for (int i = 1; i <= 30; i++) sb.Append("Before ").Append(i).Append('\n');
        int opener = 31;
        sb.Append("<table>\n<tr><th>H1</th><th>H2</th></tr>\n<tr><td>A1</td><td>B1</td></tr>\n<tr><td>A2</td><td>B2</td></tr>\n<tr><td>A3</td><td>B3</td></tr>\n<tr><td>A4</td><td>B4</td></tr>\n<tr><td>A5</td><td>B5</td></tr>\n<tr><td>A6</td><td>B6</td></tr>\n<tr><td>A7</td><td>B7</td></tr>\n<tr><td>A8</td><td>B8</td></tr>\n</table>\n");
        int closer = 41;
        for (int i = 1; i <= 30; i++) sb.Append("After ").Append(i).Append('\n');
        string text = sb.ToString();
        foreach (bool hide in new[] { true, false }) {
            string mode = hide ? "basic" : "live";
            using (Env env = Open(text, hide, false, 800)) {
                env.Window.Height = 360;
                Pump(env);
                TextView view = env.Editor.TextArea.TextView;
                Caret(env, closer + 5, 1);
                env.Editor.TextArea.Caret.BringCaretToView();
                Pump(env);
                bool ready = WaitFor(env, delegate { return Shown(env, opener) && Folded(env, opener, closer); }, 2000);
                Caret(env, closer, 1);
                env.Editor.TextArea.ClearSelection();
                env.Editor.ScrollToVerticalOffset(Math.Max(0, view.GetVisualTopByDocumentLine(opener) - 40));
                Pump(env);
                double beforeDown = view.GetVisualTopByDocumentLine(closer) - view.VerticalOffset;
                System.Windows.Documents.EditingCommands.SelectDownByLine.Execute(null, env.Editor.TextArea);
                Pump(env);
                double afterDown = view.GetVisualTopByDocumentLine(closer) - view.VerticalOffset;
                bool downMoved = !env.Editor.TextArea.Selection.IsEmpty && env.Editor.TextArea.Caret.Line == closer + 1;
                Check("shift-select " + mode + " Shift+Down from closer does not jump",
                    ready && downMoved && !Folded(env, opener, closer) && Math.Abs(afterDown - beforeDown) <= 0.5,
                    "ready=" + ready + " moved=" + downMoved + " line=" + env.Editor.TextArea.Caret.Line + " folded=" + Folded(env, opener, closer) + " before=" + beforeDown.ToString("0.0", CultureInfo.InvariantCulture) + " after=" + afterDown.ToString("0.0", CultureInfo.InvariantCulture));

                Caret(env, opener, 1);
                env.Editor.TextArea.ClearSelection();
                env.Editor.ScrollToVerticalOffset(Math.Max(0, view.GetVisualTopByDocumentLine(opener) - 80));
                Pump(env);
                double beforeUp = view.GetVisualTopByDocumentLine(opener) - view.VerticalOffset;
                System.Windows.Documents.EditingCommands.SelectUpByLine.Execute(null, env.Editor.TextArea);
                Pump(env);
                double afterUp = view.GetVisualTopByDocumentLine(opener) - view.VerticalOffset;
                bool upMoved = !env.Editor.TextArea.Selection.IsEmpty && env.Editor.TextArea.Caret.Line == opener - 1;
                Check("shift-select " + mode + " Shift+Up from opener does not jump",
                    ready && upMoved && !Folded(env, opener, closer) && Math.Abs(afterUp - beforeUp) <= 0.5,
                    "ready=" + ready + " moved=" + upMoved + " line=" + env.Editor.TextArea.Caret.Line + " folded=" + Folded(env, opener, closer) + " before=" + beforeUp.ToString("0.0", CultureInfo.InvariantCulture) + " after=" + afterUp.ToString("0.0", CultureInfo.InvariantCulture));
            }
        }

        // Case A: source taller than folded table near top of document (offset 0) -> Shift+Down from closer must not jump.
        var topSb = new StringBuilder("Intro\n<table>\n");
        for (int r = 1; r <= 6; r++) topSb.Append("<tr>\n  <td>R").Append(r).Append("C1</td>\n  <td>R").Append(r).Append("C2</td>\n</tr>\n");
        topSb.Append("</table>\n");
        int topOpener = 2, topCloser = 27;
        for (int i = 1; i <= 40; i++) topSb.Append("Tail ").Append(i).Append('\n');
        using (Env env = Open(topSb.ToString(), true, false, 800)) {
            env.Window.Height = 900;
            Pump(env);
            TextView view = env.Editor.TextArea.TextView;
            Caret(env, topCloser + 2, 1);
            Pump(env);
            bool ready = WaitFor(env, delegate { return Shown(env, topOpener) && Folded(env, topOpener, topCloser); }, 2000);
            double foldedHeight = view.GetVisualTopByDocumentLine(topCloser + 1) - view.GetVisualTopByDocumentLine(topOpener);
            Caret(env, topCloser, 1);
            env.Editor.TextArea.ClearSelection();
            env.Editor.ScrollToVerticalOffset(0);
            Pump(env);
            double sourceHeight = view.GetVisualTopByDocumentLine(topCloser + 1) - view.GetVisualTopByDocumentLine(topOpener);
            double offBefore = view.VerticalOffset;
            double rowBefore = view.GetVisualTopByDocumentLine(topCloser) - view.VerticalOffset;
            System.Windows.Documents.EditingCommands.SelectDownByLine.Execute(null, env.Editor.TextArea);
            Pump(env);
            double offAfter = view.VerticalOffset;
            double rowAfter = view.GetVisualTopByDocumentLine(topCloser) - view.VerticalOffset;
            bool moved = !env.Editor.TextArea.Selection.IsEmpty && env.Editor.TextArea.Caret.Line == topCloser + 1;
            Check("shift-select top-clamp Shift+Down stays at offset 0",
                ready && sourceHeight > foldedHeight + 40 && moved && !Folded(env, topOpener, topCloser) &&
                Math.Abs(offBefore) <= 0.5 && Math.Abs(offAfter - offBefore) <= 0.5 && Math.Abs(rowAfter - rowBefore) <= 0.5,
                "ready=" + ready + " srcH=" + sourceHeight.ToString("0.0", CultureInfo.InvariantCulture) + " foldH=" + foldedHeight.ToString("0.0", CultureInfo.InvariantCulture) +
                " moved=" + moved + " off=" + offBefore.ToString("0.0", CultureInfo.InvariantCulture) + "->" + offAfter.ToString("0.0", CultureInfo.InvariantCulture) +
                " row=" + rowBefore.ToString("0.0", CultureInfo.InvariantCulture) + "->" + rowAfter.ToString("0.0", CultureInfo.InvariantCulture));
        }

        // Case B: upward selection across table A ending above A, then clicking folded table B keeps B's opener at its clicked screen top.
        var twoSb = new StringBuilder();
        for (int i = 1; i <= 40; i++) twoSb.Append("Top ").Append(i).Append('\n');
        int aOpener = 41;
        twoSb.Append("<table>\n");
        for (int r = 1; r <= 6; r++) twoSb.Append("<tr>\n  <td>A").Append(r).Append("</td>\n  <td>B").Append(r).Append("</td>\n</tr>\n");
        twoSb.Append("</table>\n");
        int aCloser = 66;
        twoSb.Append("Between\n");
        int bOpener = 68;
        twoSb.Append("<table>\n<tr><td>Second 1</td><td>Second 2</td></tr>\n<tr><td>Second 3</td><td>Second 4</td></tr>\n</table>\n");
        int bCloser = 71;
        for (int i = 1; i <= 30; i++) twoSb.Append("Bottom ").Append(i).Append('\n');
        using (Env env = Open(twoSb.ToString(), true, false, 800)) {
            env.Window.Height = 900;
            Pump(env);
            TextView view = env.Editor.TextArea.TextView;
            Caret(env, bCloser + 3, 1);
            env.Editor.ScrollToVerticalOffset(Math.Max(0, view.GetVisualTopByDocumentLine(aOpener) - 40));
            Pump(env);
            bool ready = WaitFor(env, delegate {
                return Shown(env, aOpener) && Folded(env, aOpener, aCloser) && Shown(env, bOpener) && Folded(env, bOpener, bCloser);
            }, 2000);
            int selStart = env.Editor.Document.GetLineByNumber(aOpener - 2).Offset;
            int selEnd = env.Editor.Document.GetLineByNumber(aCloser + 1).Offset;
            env.Editor.TextArea.Caret.Offset = selStart;
            env.Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(env.Editor.TextArea, selEnd, selStart);
            Pump(env);
            env.Editor.ScrollToVerticalOffset(Math.Max(0, view.GetVisualTopByDocumentLine(aOpener - 2) - 20));
            Pump(env);
            bool aOpenBFold = !Folded(env, aOpener, aCloser) && Folded(env, bOpener, bCloser);
            double offBefore = view.VerticalOffset;
            double bTopBefore = view.GetVisualTopByDocumentLine(bOpener) - view.VerticalOffset;
            bool pressed = env.Session.HtmlTablePress(new Point(40, bTopBefore + 12));
            Pump(env);
            double offAfter = view.VerticalOffset;
            double bTopAfter = view.GetVisualTopByDocumentLine(bOpener) - view.VerticalOffset;
            Check("shift-select Case B click B while A selected keeps B opener at previous top",
                ready && aOpenBFold && pressed && Folded(env, aOpener, aCloser) && !Folded(env, bOpener, bCloser) &&
                Math.Abs(bTopAfter - bTopBefore) <= view.DefaultLineHeight,
                "ready=" + ready + " aOpenBFold=" + aOpenBFold + " pressed=" + pressed +
                " aFold=" + Folded(env, aOpener, aCloser) + " bFold=" + Folded(env, bOpener, bCloser) +
                " off=" + offBefore.ToString("0.0", CultureInfo.InvariantCulture) + "->" + offAfter.ToString("0.0", CultureInfo.InvariantCulture) +
                " bTop=" + bTopBefore.ToString("0.0", CultureInfo.InvariantCulture) + "->" + bTopAfter.ToString("0.0", CultureInfo.InvariantCulture));

            // Case C: select downward across table A to closer+2, then press plain Up (MoveUpByLine).
            double foldH = view.GetVisualTopByDocumentLine(aCloser + 1) - view.GetVisualTopByDocumentLine(aOpener);
            int downStart = env.Editor.Document.GetLineByNumber(aOpener - 2).Offset;
            int downEnd = env.Editor.Document.GetLineByNumber(aCloser + 2).Offset;
            env.Editor.TextArea.Caret.Offset = downEnd;
            env.Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(env.Editor.TextArea, downStart, downEnd);
            Pump(env);
            double srcH = view.GetVisualTopByDocumentLine(aCloser + 1) - view.GetVisualTopByDocumentLine(aOpener);
            env.Editor.ScrollToVerticalOffset(Math.Max(0, view.GetVisualTopByDocumentLine(aOpener - 2) - 20));
            Pump(env);
            double rowBeforeUp = view.GetVisualTopByDocumentLine(aCloser + 1) - view.VerticalOffset;
            System.Windows.Documents.EditingCommands.MoveUpByLine.Execute(null, env.Editor.TextArea);
            Pump(env);
            double rowAfterUp = view.GetVisualTopByDocumentLine(aCloser + 1) - view.VerticalOffset;
            Check("shift-select Case C downward selection across A then Up keeps closer+1 stable",
                srcH - foldH > 40 && env.Editor.TextArea.Caret.Line == aCloser + 1 && Folded(env, aOpener, aCloser) &&
                Math.Abs(rowAfterUp - rowBeforeUp) <= 0.5,
                "diffH=" + (srcH - foldH).ToString("0.0", CultureInfo.InvariantCulture) + " line=" + env.Editor.TextArea.Caret.Line +
                " aFold=" + Folded(env, aOpener, aCloser) +
                " row=" + rowBeforeUp.ToString("0.0", CultureInfo.InvariantCulture) + "->" + rowAfterUp.ToString("0.0", CultureInfo.InvariantCulture));
        }
    }
}

public partial class MainWindow {
    internal SourceEditor HtmlProbeEditor { get { return source; } }
    internal MarkdownLivePreview.Session HtmlProbeSession { get { return livePreview; } }
    internal bool HtmlProbeTableToolsVisible { get { return tableToolsHost.Visibility == Visibility.Visible; } }
    internal void HtmlProbeRefreshTableTools() { UpdateTableTools(); }
    internal void HtmlProbeDiscard() { queuedSaveChoices.Enqueue(SaveChoice.Discard); }
    internal void HtmlProbeUndo() { Undo(); }
    internal static bool HtmlProbeGetHideMarkers() { return hideMarkers; }
    internal static void HtmlProbeSetHideMarkers(bool value) { hideMarkers = value; }
    internal void HtmlProbeSetLiveMode(bool live) { SetLiveMode(live); }
    internal void HtmlProbeLiveEditTable(int action) { EditTable(action); }
    internal void HtmlProbeExecuteFunction(string id) { ExecuteFunction(id); }
    internal void HtmlProbeFind(string findText, bool regex) {
        ShowSearch();
        query.Text = findText;
        matchCase.IsChecked = false;
        matchRegex.IsChecked = regex;
        Find();
    }
    internal void HtmlProbeFindNext() { FindNext(false); }
    internal void HtmlProbeCloseSearch() { CloseSearch(); }
    internal void HtmlProbeHighlightRange(out int start, out int length) {
        start = sourceHighlight == null ? -1 : sourceHighlight.SourceStart;
        length = sourceHighlight == null ? 0 : sourceHighlight.SourceLength;
    }
    internal string HtmlProbeMatchCountText { get { return matchCount == null ? "" : matchCount.Text; } }
    internal bool HtmlProbeSearchPending { get { return searchTextPending; } }
    internal bool HtmlProbeHasSearchCache { get { return searchCacheMap != null; } }
    internal bool HtmlProbeCheapRefresh() { return RefreshSearchCore("cheap"); }
    internal int HtmlProbeSearchMatchCount(string findText, bool regex) {
        ShowSearch();
        query.Text = findText;
        matchCase.IsChecked = false;
        matchRegex.IsChecked = regex;
        return Matches(Map()).Count;
    }
    internal void HtmlProbeReplaceOne(string findText, string replaceText, bool regex) {
        ShowReplace();
        query.Text = findText;
        replacement.Text = replaceText;
        matchCase.IsChecked = false;
        matchRegex.IsChecked = regex;
        ReplaceOne();
    }
    internal void HtmlProbeReplaceAll(string findText, string replaceText, bool regex) {
        ShowReplace();
        query.Text = findText;
        replacement.Text = replaceText;
        matchCase.IsChecked = false;
        matchRegex.IsChecked = regex;
        ReplaceAll();
    }
    MarkdownLivePreview.BlockCache HtmlProbeLiveBlockCache() {
        if (livePreview == null) return null;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        foreach (var field in typeof(MarkdownLivePreview.Session).GetFields(flags)) {
            if (field.FieldType == typeof(MarkdownLivePreview.BlockCache)) {
                return field.GetValue(livePreview) as MarkdownLivePreview.BlockCache;
            }
        }
        return null;
    }
    internal bool HtmlProbeHasAnyLiveExtentCache() {
        if (liveAlignDocument != null || tableLevelDocument != null) return true;
        var cache = HtmlProbeLiveBlockCache();
        if (cache == null) return false;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var startLine = typeof(MarkdownLivePreview.BlockCache).GetField("tableExtentStart", flags).GetValue(cache) as DocumentLine;
        var version = typeof(MarkdownLivePreview.BlockCache).GetField("tableExtentVersion", flags).GetValue(cache);
        return startLine != null || version != null;
    }
    internal bool HtmlProbeHasLiveExtentFor(TextDocument doc) {
        if (doc == null) return false;
        if (Object.ReferenceEquals(liveAlignDocument, doc) || Object.ReferenceEquals(tableLevelDocument, doc)) return true;
        var cache = HtmlProbeLiveBlockCache();
        if (cache == null) return false;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var cacheDoc = typeof(MarkdownLivePreview.BlockCache).GetField("document", flags).GetValue(cache) as TextDocument;
        if (!Object.ReferenceEquals(cacheDoc, doc)) return false;
        var startLine = typeof(MarkdownLivePreview.BlockCache).GetField("tableExtentStart", flags).GetValue(cache) as DocumentLine;
        var version = typeof(MarkdownLivePreview.BlockCache).GetField("tableExtentVersion", flags).GetValue(cache);
        return startLine != null || version != null;
    }
    internal bool HtmlProbeHasExtentVersion(object expectedVersion) {
        var cache = HtmlProbeLiveBlockCache();
        if (cache == null) return false;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var version = typeof(MarkdownLivePreview.BlockCache).GetField("tableExtentVersion", flags).GetValue(cache);
        return Object.ReferenceEquals(version, expectedVersion);
    }
    internal void HtmlProbeForgetEditor(SourceEditor editor) { ForgetTableKeySource(editor); }
    internal void HtmlProbeCreateTab() { CreateTab(); }
    internal void HtmlProbeCloseFirstTab() {
        if (documents.Count > 1) CloseTab(documents[0]);
    }
    internal void HtmlProbeMarkClean() {
        FlushDocumentChanges();
        if (HasUnsavedChanges) {
            if (savedBaseline != null && source != null && source.Document != null) {
                savedBaseline = SavedBaseline.Capture(source.Document);
                sourceSnapshotDirty = false;
            } else {
                saved = text;
            }
        }
        savedTextMode = PlainText;
        recoveredDocument = false;
        CaptureTab();
        foreach (var document in documents) {
            if (document.SavedBaseline == null && !document.TextElided) document.Saved = document.Text;
            document.Dirty = false;
            document.Recovered = false;
        }
    }
}
}
