using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
public partial class MainWindow {
    internal static int VerifyIndentWidth(string outDir) { return IndentWidthProbe.Run(outDir); }
}

// --indent-width-probe <folder>: 12-03 user ("내어쓰기(tab) 했을 때 빈칸 크기를 점목록, 숫자목록, 체크박스랑
// 통일"). Offscreen editors in the basic (HideMarkers) and the live view, plus a larger font: a line
// indented with k tabs starts its text at the x of a list item at depth k-1, bullet/number/task text
// starts are equal, every level adds one MarkdownLivePreview.IndentStepWidth, a leading tab is one
// caret stop, a revealed (caret) line keeps the same x, a fenced code line keeps its native tab, and
// the document text never changes. MarkerCase (12-03 user, "(   1. 내용)"): a bullet, "1.", "10." and a
// task box at depth 0 and 1 end their ink one MarkerGapEm before the text, on formatted and on revealed
// lines, and the text start is unchanged. No clipboard, no input, no visible window.
// Report <folder>\indent-width-probe.txt and indent-width-probe-PASS.txt / -FAIL.txt.
static class IndentWidthProbe {
    static bool all = true;
    static readonly StringBuilder report = new StringBuilder();
    const double Tolerance = 0.5;

    // Line numbers (1-based) of the fixture below.
    const int LineA = 1, LineD = 2, LineB = 3, LineD2 = 4, LineC = 5, LineC2 = 6, LineNested = 7, LineE = 8,
        LineDeeper = 9, LineF = 10, LineCode = 13, LinePlain = 16, LineBlankTab = 17, LineEnd = 19;
    static readonly string Fixture =
        "- a\n" +            // 1  depth 0 bullet
        "\td\n" +            // 2  one tab under the bullet
        "1. b\n" +           // 3  depth 0 number
        "\td2\n" +           // 4  one tab under the number
        "- [ ] c\n" +        // 5  depth 0 task
        "\tc2\n" +           // 6  one tab under the task
        "  - nested\n" +     // 7  depth 1 bullet (two spaces reach the task's content column)
        "\t\te\n" +          // 8  two tabs
        "    - deeper\n" +   // 9  depth 2 bullet
        "\t\t\tf\n" +        // 10 three tabs
        "\n" +               // 11
        "```\n" +            // 12
        "\tcode\n" +         // 13 fenced code keeps its tab
        "```\n" +            // 14
        "\n" +               // 15
        "\tplain\n" +        // 16 top-level paragraph with one tab
        "\t\n" +             // 17 whitespace-only line (the caret right after pressing Tab)
        "\n" +               // 18
        "end\n";             // 19

    static void Check(string name, bool ok, string detail) {
        report.Append(ok ? "PASS " : "FAIL ").Append(name);
        if (detail != null && detail.Length > 0) report.Append(": ").Append(detail);
        report.Append('\n');
        if (!ok) all = false;
    }
    static string N(double value) { return value.ToString("0.##", CultureInfo.InvariantCulture); }
    static bool Near(double a, double b) { return Math.Abs(a - b) <= Tolerance; }

    sealed class Env : IDisposable {
        internal SourceEditor Editor;
        internal MarkdownLivePreview.Session Session;
        internal Window Window;
        public void Dispose() {
            try { if (Session != null) Session.Dispose(); } catch (Exception) { }
            try { if (Window != null) Window.Close(); } catch (Exception) { }
        }
    }

    static void Pump(Env env) {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
        env.Editor.UpdateLayout();
        env.Editor.TextArea.TextView.EnsureVisualLines();
    }

    static Env Open(bool hideMarkers, double fontSize) { return Open(hideMarkers, fontSize, Fixture, LineEnd); }

    static Env Open(bool hideMarkers, double fontSize, string fixture, int caretLine) {
        var env = new Env();
        env.Editor = new SourceEditor { FontFamily = new FontFamily("Malgun Gothic"), FontSize = fontSize, WordWrap = true, Background = Brushes.White, Foreground = Brushes.Black };
        env.Editor.Text = fixture;
        env.Session = MarkdownLivePreview.Attach(env.Editor, new MarkdownLivePreview.Settings {
            FontSize = fontSize, Family = "Malgun Gothic", LinePercent = 150, WordWrap = true, HideMarkers = hideMarkers
        });
        env.Window = new Window {
            Left = -20000, Top = 0, Width = 900, Height = 1000, ShowInTaskbar = false, ShowActivated = false,
            WindowStyle = WindowStyle.None, Content = env.Editor
        };
        // The app's own CheckBox style (Ui.Styles, the one MainWindow merges), so the task box is the real
        // template with its fixed 15 px "Box" Border, not the bare WPF CheckBox.
        env.Window.Resources[typeof(CheckBox)] = AppCheckBoxStyle();
        env.Window.Show();
        Pump(env);
        CaretTo(env, caretLine, 0);
        return env;
    }

    // Puts the caret on a line (a revealed line in the live view) and lets the view settle.
    static void CaretTo(Env env, int number, int relative) {
        DocumentLine line = env.Editor.Document.GetLineByNumber(number);
        env.Editor.TextArea.Caret.Offset = line.Offset + Math.Min(relative, line.Length);
        Pump(env);
        Pump(env);
    }

    static VisualLine Visual(Env env, int number) {
        return env.Editor.TextArea.TextView.GetOrConstructVisualLine(env.Editor.Document.GetLineByNumber(number));
    }

    static double XAt(Env env, int number, int relative) {
        VisualLine visual = Visual(env, number);
        if (visual == null) return double.NaN;
        return visual.GetVisualPosition(visual.GetVisualColumn(relative), VisualYPosition.LineTop).X;
    }

    // The x of the line's first text character: a list item's body, otherwise the first character
    // after the leading spaces and tabs.
    static double TextX(Env env, int number) {
        DocumentLine line = env.Editor.Document.GetLineByNumber(number);
        MarkdownLivePreview.LineInfo info = env.Session.Info(line);
        int relative;
        if (info.List != null) relative = info.ListBody;
        else {
            string text = env.Editor.Document.GetText(line);
            relative = 0;
            while (relative < text.Length && (text[relative] == ' ' || text[relative] == '\t')) relative++;
        }
        return XAt(env, number, relative);
    }

    static int CountElements(Env env, int number, bool tabs) {
        VisualLine visual = Visual(env, number);
        if (visual == null) return -1;
        int count = 0;
        foreach (VisualLineElement element in visual.Elements) {
            if (tabs ? element is MarkdownLivePreview.TabIndentElement : element is MarkdownLivePreview.MarkerElement) count++;
        }
        return count;
    }

    // Each of the line's first `tabs` characters is one visual column with a Normal-mode caret stop on
    // both edges (the tab keeps its own stop: Right/Left/Backspace step one tab). Null when it holds.
    static string CaretStops(Env env, int number, int tabs) {
        VisualLine visual = Visual(env, number);
        if (visual == null) return "no visual line";
        for (int i = 0; i < tabs; i++) {
            int from = visual.GetVisualColumn(i), to = visual.GetVisualColumn(i + 1);
            if (to - from != 1) return "tab " + i + " spans columns " + from + ".." + to;
            int forward = visual.GetNextCaretPosition(from, System.Windows.Documents.LogicalDirection.Forward, CaretPositioningMode.Normal, false);
            int backward = visual.GetNextCaretPosition(to, System.Windows.Documents.LogicalDirection.Backward, CaretPositioningMode.Normal, false);
            if (forward != to || backward != from)
                return "tab " + i + ": forward " + from + "->" + forward + " (want " + to + "), backward " + to + "->" + backward + " (want " + from + ")";
        }
        return null;
    }

    static void Case(string key, bool hideMarkers, double fontSize) {
        using (Env env = Open(hideMarkers, fontSize)) {
            double step = MarkdownLivePreview.IndentStepWidth(fontSize / 16);
            double a = TextX(env, LineA), b = TextX(env, LineB), c = TextX(env, LineC);
            double d = TextX(env, LineD), d2 = TextX(env, LineD2), c2 = TextX(env, LineC2);
            double nested = TextX(env, LineNested), e = TextX(env, LineE), deeper = TextX(env, LineDeeper), f = TextX(env, LineF);
            double plain = TextX(env, LinePlain), blank = XAt(env, LineBlankTab, 1), start = TextX(env, LineEnd);
            report.Append("INFO ").Append(key).Append(" step=").Append(N(step)).Append(" start=").Append(N(start))
                .Append(" a/b/c=").Append(N(a)).Append('/').Append(N(b)).Append('/').Append(N(c))
                .Append(" d/d2/c2/plain/blank=").Append(N(d)).Append('/').Append(N(d2)).Append('/').Append(N(c2)).Append('/').Append(N(plain)).Append('/').Append(N(blank))
                .Append(" nested/e=").Append(N(nested)).Append('/').Append(N(e))
                .Append(" deeper/f=").Append(N(deeper)).Append('/').Append(N(f)).Append('\n');
            Check(key + " bullet, number and task text start at one x", Near(a, b) && Near(a, c),
                "a=" + N(a) + " b=" + N(b) + " c=" + N(c));
            Check(key + " one tab starts at the depth 0 item text", Near(d, a) && Near(d2, b) && Near(c2, c) && Near(plain, a) && Near(blank, a),
                "d=" + N(d) + " d2=" + N(d2) + " c2=" + N(c2) + " plain=" + N(plain) + " blank=" + N(blank) + " item=" + N(a));
            Check(key + " two tabs start at the depth 1 item text", Near(e, nested), "e=" + N(e) + " nested=" + N(nested));
            Check(key + " three tabs start at the depth 2 item text", Near(f, deeper), "f=" + N(f) + " deeper=" + N(deeper));
            Check(key + " every list level adds one step", Near(a - start, step) && Near(nested - a, step) && Near(deeper - nested, step),
                "steps=" + N(a - start) + "/" + N(nested - a) + "/" + N(deeper - nested) + " want " + N(step));
            Check(key + " every leading tab adds one step", Near(d - start, step) && Near(e - d, step) && Near(f - e, step),
                "steps=" + N(d - start) + "/" + N(e - d) + "/" + N(f - e) + " want " + N(step));
            string stopsD = CaretStops(env, LineD, 1), stopsE = CaretStops(env, LineE, 2), stopsF = CaretStops(env, LineF, 3), stopsBlank = CaretStops(env, LineBlankTab, 1);
            Check(key + " each leading tab is one caret stop", stopsD == null && stopsE == null && stopsF == null && stopsBlank == null,
                "d=" + (stopsD ?? "ok") + " e=" + (stopsE ?? "ok") + " f=" + (stopsF ?? "ok") + " blank=" + (stopsBlank ?? "ok"));
            int tabsD = CountElements(env, LineD, true), tabsE = CountElements(env, LineE, true), tabsF = CountElements(env, LineF, true), tabsPlain = CountElements(env, LinePlain, true);
            Check(key + " one tab element per leading tab", tabsD == 1 && tabsE == 2 && tabsF == 3 && tabsPlain == 1,
                "d=" + tabsD + " e=" + tabsE + " f=" + tabsF + " plain=" + tabsPlain);
            int listTabs = CountElements(env, LineA, true) + CountElements(env, LineNested, true) + CountElements(env, LineDeeper, true);
            Check(key + " list items keep their own indent rule", listTabs == 0, "tab elements on list lines=" + listTabs);
            MarkdownLivePreview.LineInfo code = env.Session.Info(env.Editor.Document.GetLineByNumber(LineCode));
            int codeTabs = CountElements(env, LineCode, true), codeMarkers = CountElements(env, LineCode, false);
            double codeLeadX = XAt(env, LineCode, 0);
            CaretTo(env, LineCode, 0); double codeLeadCaretX = XAt(env, LineCode, 0);
            CaretTo(env, LineEnd, 0);
            double codeLead = MarkdownLivePreview.CodeLeadWidth(fontSize / 16);
            Check(key + " fenced code line keeps its native tab and code lead",
                code.Code && code.TabIndentEnd == 0 && codeTabs == 0 && codeMarkers == 1 && Near(codeLeadX - start, codeLead) && Near(codeLeadCaretX - start, codeLead),
                "code=" + code.Code + " tabEnd=" + code.TabIndentEnd + " tabs=" + codeTabs + " markers=" + codeMarkers + " lead=" + N(codeLeadX - start) + "/" + N(codeLeadCaretX - start) + " want " + N(codeLead));
            // The caret line: the live view reveals its source (raw stops), the basic view keeps it formatted.
            CaretTo(env, LineD, 1); double dRaw = TextX(env, LineD);
            CaretTo(env, LineE, 2); double eRaw = TextX(env, LineE);
            CaretTo(env, LineBlankTab, 1); double blankRaw = XAt(env, LineBlankTab, 1);
            CaretTo(env, LineNested, 0); double nestedRaw = TextX(env, LineNested);
            CaretTo(env, LineEnd, 0);
            Check(key + " caret line keeps its indent x", Near(dRaw, d) && Near(eRaw, e) && Near(blankRaw, blank) && Near(nestedRaw, nested),
                "d=" + N(dRaw) + "/" + N(d) + " e=" + N(eRaw) + "/" + N(e) + " blank=" + N(blankRaw) + "/" + N(blank) + " nested=" + N(nestedRaw) + "/" + N(nested));
            Check(key + " document text unchanged", env.Editor.Text == Fixture, "");
        }
    }

    // ---- 12-03 user ("(   1. 내용)"): a marker sits right before its text. Second fixture: a bullet, a number
    // "1.", a number "10." and a task box at depth 0 and depth 1 (a paragraph between the lists keeps
    // "10." the item's own label). Line numbers (1-based).
    const int MBullet0 = 1, MBullet1 = 2, MNumber1 = 4, MNumber1Deep = 5, MNumber10 = 9, MNumber10Deep = 10, MTask0 = 12, MTask1 = 13, MEnd = 15;
    static readonly string MarkerFixture =
        "- a\n" +            // 1  depth 0 bullet
        "  - b\n" +          // 2  depth 1 bullet
        "\n" +               // 3
        "1. one\n" +         // 4  depth 0 number "1."
        "   1. sub\n" +      // 5  depth 1 number "1."
        "\n" +               // 6
        "mid\n" +            // 7  ends the ordered list
        "\n" +               // 8
        "10. ten\n" +        // 9  depth 0 number "10."
        "    10. sub\n" +    // 10 depth 1 number "10."
        "\n" +               // 11
        "- [ ] t0\n" +       // 12 depth 0 task
        "  - [ ] t1\n" +     // 13 depth 1 task
        "\n" +               // 14
        "end\n";             // 15
    static readonly int[] MLines = { MBullet0, MBullet1, MNumber1, MNumber1Deep, MNumber10, MNumber10Deep, MTask0, MTask1 };
    static readonly int[] MDepths = { 0, 1, 0, 1, 0, 1, 0, 1 };
    static readonly string[] MNames = { "bullet d0", "bullet d1", "1. d0", "1. d1", "10. d0", "10. d1", "task d0", "task d1" };

    // The ink box (view x) of the line's first labelled marker element (the bullet disc, a number, or the
    // raw label of a revealed line), exactly as MarkerRun.Draw paints it. Rect.Empty when there is none.
    static Rect MarkerInk(Env env, int number) {
        VisualLine visual = Visual(env, number);
        if (visual == null) return Rect.Empty;
        foreach (VisualLineElement element in visual.Elements) {
            MarkdownLivePreview.MarkerElement marker = element as MarkdownLivePreview.MarkerElement;
            if (marker == null || marker.Label == null) continue;
            TextEmbeddedObject run = marker.CreateTextRun(element.VisualColumn, null) as TextEmbeddedObject;
            if (run == null) continue;
            run.Format(1000);
            double x = visual.GetVisualPosition(element.VisualColumn, VisualYPosition.LineTop).X;
            var drawing = new DrawingVisual();
            using (DrawingContext context = drawing.RenderOpen()) run.Draw(context, new Point(x, 0), false, false);
            return GlyphInk(drawing.Drawing);
        }
        return Rect.Empty;
    }

    static double MarkerInkRight(Env env, int number) {
        Rect ink = MarkerInk(env, number);
        return ink.IsEmpty ? double.NaN : ink.Right;
    }

    static Rect GlyphInk(Drawing drawing) {
        GlyphRunDrawing glyph = drawing as GlyphRunDrawing;
        // The outline's own bounds (already at the run's baseline origin), the same tight ink the product measures
        // through FormattedText.BuildGeometry. GlyphRun.ComputeInkBoundingBox is padded: it read exactly 1 px
        // further right for every glyph (".", the disc and "]") at 16 and 24 px, a constant, not an em fraction.
        if (glyph != null) {
            Geometry outline = glyph.GlyphRun.BuildGeometry();
            return outline == null ? Rect.Empty : outline.Bounds;
        }
        DrawingGroup group = drawing as DrawingGroup;
        Rect best = Rect.Empty;
        if (group != null) foreach (Drawing child in group.Children) {
            Rect value = GlyphInk(child);
            if (!value.IsEmpty) best = best.IsEmpty ? value : Rect.Union(best, value);
        }
        return best;
    }

    static Style appCheckBoxStyle;
    static Style AppCheckBoxStyle() {
        if (appCheckBoxStyle == null) appCheckBoxStyle = Ui.Styles()[typeof(CheckBox)] as Style;
        return appCheckBoxStyle;
    }

    // The right edge (view x) of the DRAWN task box: the right edge of the template's "Box" Border (not of
    // the CheckBox, whose arranged bounds only equal it when nothing is clipped or offset). NaN when none.
    static double TaskBoxRight(Env env, int number) {
        Rect drawn = TaskBoxDrawn(env, number);
        return drawn.IsEmpty ? double.NaN : drawn.Right;
    }

    // The template "Box" Border's bounds in view coordinates (TranslatePoint applies the LayoutTransform),
    // or Rect.Empty when the line has no task box or the template has no "Box".
    static Rect TaskBoxDrawn(Env env, int number) {
        TextView view = env.Editor.TextArea.TextView;
        CheckBox box = FindTaskBox(view, number);
        if (box == null || box.ActualWidth <= 0) return Rect.Empty;
        box.ApplyTemplate();
        Border border = box.Template == null ? null : box.Template.FindName("Box", box) as Border;
        if (border == null || border.ActualWidth <= 0) return Rect.Empty;
        Point topLeft = border.TranslatePoint(new Point(0, 0), view);
        Point bottomRight = border.TranslatePoint(new Point(border.ActualWidth, border.ActualHeight), view);
        return new Rect(topLeft, bottomRight);
    }

    // The CheckBox's own arranged bounds in view coordinates: its click hit area.
    static Rect TaskBoxArranged(Env env, int number) {
        TextView view = env.Editor.TextArea.TextView;
        CheckBox box = FindTaskBox(view, number);
        if (box == null || box.ActualWidth <= 0) return Rect.Empty;
        return new Rect(box.TranslatePoint(new Point(0, 0), view), box.TranslatePoint(new Point(box.ActualWidth, box.ActualHeight), view));
    }

    // 12-03 (Neon #1 = Sol #8): at 8, 12, 16, 24 and 32 px the drawn Box Border ends one MarkerGapEm before
    // the item text (+-1 px, like bullets and numbers), lies completely inside the arranged CheckBox (no
    // clipped border) and fills it, so the click area is the drawn box. Formatted task lines at depth 0/1.
    static void TaskBoxCase(string key, bool hideMarkers, double fontSize) {
        using (Env env = Open(hideMarkers, fontSize, MarkerFixture, MEnd)) {
            double gap = MarkdownLivePreview.MarkerGapEm * fontSize;
            bool rightOk = true, insideOk = true, fillOk = true, styled = AppCheckBoxStyle() != null;
            var detail = new StringBuilder();
            foreach (int line in new int[] { MTask0, MTask1 }) {
                double textX = TextX(env, line);
                Rect drawn = TaskBoxDrawn(env, line), arranged = TaskBoxArranged(env, line);
                if (drawn.IsEmpty || arranged.IsEmpty) { rightOk = insideOk = fillOk = false; detail.Append(" line").Append(line).Append("=no box"); continue; }
                const double eps = 0.05;
                rightOk &= Math.Abs(drawn.Right - (textX - gap)) <= 1;
                insideOk &= drawn.Left >= arranged.Left - eps && drawn.Right <= arranged.Right + eps
                    && drawn.Top >= arranged.Top - eps && drawn.Bottom <= arranged.Bottom + eps;
                fillOk &= Math.Abs(drawn.Left - arranged.Left) <= 1 && Math.Abs(drawn.Right - arranged.Right) <= 1;
                detail.Append(" line").Append(line).Append(" drawn=").Append(N(drawn.Left)).Append("..").Append(N(drawn.Right))
                    .Append(" arranged=").Append(N(arranged.Left)).Append("..").Append(N(arranged.Right))
                    .Append(" wantRight=").Append(N(textX - gap));
            }
            Check(key + " app CheckBox style found (Ui.Styles)", styled, "");
            Check(key + " task box right edge is one gap before the text (+-1 px)", rightOk, detail.ToString());
            Check(key + " drawn task box is not clipped (inside the arranged CheckBox)", insideOk, detail.ToString());
            Check(key + " drawn task box fills the CheckBox (hit area = drawn box, +-1 px)", fillOk, detail.ToString());
        }
    }

    static CheckBox FindTaskBox(DependencyObject root, int number) {
        int count;
        try { count = VisualTreeHelper.GetChildrenCount(root); }
        catch (InvalidOperationException) { return null; }
        for (int i = 0; i < count; i++) {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            CheckBox box = child as CheckBox;
            if (box != null) {
                MarkdownLivePreview.Session.TaskTag tag = box.Tag as MarkdownLivePreview.Session.TaskTag;
                if (tag != null && !tag.Line.IsDeleted && tag.Line.LineNumber == number) return box;
            }
            CheckBox nested = FindTaskBox(child, number);
            if (nested != null) return nested;
        }
        return null;
    }

    static bool IsTask(int number) { return number == MTask0 || number == MTask1; }

    static void MarkerCase(string key, bool hideMarkers, double fontSize) {
        using (Env env = Open(hideMarkers, fontSize, MarkerFixture, MEnd)) {
            double step = MarkdownLivePreview.IndentStepWidth(fontSize / 16);
            double gap = MarkdownLivePreview.MarkerGapEm * fontSize;
            double start = TextX(env, MEnd);
            bool textOk = true, labels = true;
            var textDetail = new StringBuilder();
            var formattedText = new double[MLines.Length];
            for (int i = 0; i < MLines.Length; i++) {
                int line = MLines[i];
                MarkdownLivePreview.LineInfo info = env.Session.Info(env.Editor.Document.GetLineByNumber(line));
                if (info.List == null || info.List.Depth != MDepths[i]) labels = false;
                double textX = TextX(env, line), want = start + (MDepths[i] + 1) * step;
                formattedText[i] = textX;
                textOk &= Near(textX, want);
                textDetail.Append(' ').Append(MNames[i]).Append('=').Append(N(textX)).Append('/').Append(N(want));
                // 12-03 centre axis: the ink positions are asserted by CenterCase, not here.
            }
            report.Append("INFO ").Append(key).Append(" markers step=").Append(N(step)).Append(" gap=").Append(N(gap)).Append(" start=").Append(N(start))
                .Append(" text(got/want)").Append(textDetail).Append('\n');
            Check(key + " marker lines are lists at the expected depth", labels, "bullet, 1., 10. and task lines at depth 0 and 1");
            Check(key + " list text start unchanged (start + (depth+1) * step)", textOk, textDetail.ToString());
            if (hideMarkers) return;
            // The live view reveals the caret line's source: the text must not move.
            bool rawText = true;
            var rawDetail = new StringBuilder();
            for (int i = 0; i < MLines.Length; i++) {
                int line = MLines[i];
                CaretTo(env, line, env.Session.Info(env.Editor.Document.GetLineByNumber(line)).ListBody);
                double textX = TextX(env, line);
                rawText &= Near(textX, formattedText[i]);
                rawDetail.Append(' ').Append(MNames[i]).Append(" text=").Append(N(textX)).Append('/').Append(N(formattedText[i]));
            }
            CaretTo(env, MEnd, 0);
            Check(key + " revealed caret line keeps the list text x", rawText, rawDetail.ToString());
            Check(key + " marker fixture text unchanged", env.Editor.Text == MarkerFixture, "");
        }
    }

    // ---- 12-03 user ("기호 세개를 다 중앙정렬로, 숫자는 거기서 우측정렬로"): bullet, task box and "1." share one
    // centre axis C = text x - MarkerGapEm*em - (13*em/16)/2; longer numbers end at the right ink edge of "1.".
    // Third fixture (1-based lines): bullets at depth 0/1, "1." at depth 0/1, tasks at depth 0/1, a 12-item list.
    const int CBullet0 = 1, CBullet1 = 2, CNumber1 = 4, CNumber1Deep = 5, CTask0 = 9, CTask1 = 10, CFirstItem = 12, CItems = 12, CEnd = 25;
    static readonly string CenterFixture =
        "- a\n" +            // 1
        "  - b\n" +          // 2
        "\n" +               // 3
        "1. one\n" +         // 4
        "   1. sub\n" +      // 5
        "\n" +               // 6
        "mid\n" +            // 7
        "\n" +               // 8
        "- [ ] t0\n" +       // 9
        "  - [ ] t1\n" +     // 10
        "\n" +               // 11
        "1. i1\n2. i2\n3. i3\n4. i4\n5. i5\n6. i6\n7. i7\n8. i8\n9. i9\n10. i10\n11. i11\n12. i12\n" + // 12..23
        "\n" +               // 24
        "end\n";             // 25

    // Checks one marker line against the axis rule; kind 0 bullet, 1 task, 2 number. Appends to detail and
    // returns whether it holds. numberRight receives a number's ink right edge (NaN otherwise).
    static bool CenterLine(Env env, int line, int kind, bool revealed, double em, StringBuilder detail, out double numberRight) {
        numberRight = double.NaN;
        double scale = em / 16, gap = MarkdownLivePreview.MarkerGapEm * em, tol = Math.Max(0.75, 0.05 * em);
        double textX = TextX(env, line);
        double axis = textX - gap - MarkdownLivePreview.TaskBoxDrawn * scale / 2;
        detail.Append(" L").Append(line).Append('(');
        if (kind == 1 && !revealed) {
            Rect drawn = TaskBoxDrawn(env, line);
            if (drawn.IsEmpty) { detail.Append("no box)"); return false; }
            double centre = (drawn.Left + drawn.Right) / 2;
            bool ok = Math.Abs(centre - axis) <= tol && Math.Abs(drawn.Right - (textX - gap)) <= 0.75
                && Math.Abs(drawn.Width - MarkdownLivePreview.TaskBoxDrawn * scale) <= 0.5 && drawn.Left >= -0.01;
            detail.Append("box ").Append(N(drawn.Left)).Append("..").Append(N(drawn.Right)).Append(" axis=").Append(N(axis)).Append(" w=").Append(N(drawn.Width)).Append(')');
            return ok;
        }
        Rect ink = MarkerInk(env, line);
        if (ink.IsEmpty) { detail.Append("no ink)"); return false; }
        double mid = (ink.Left + ink.Right) / 2;
        detail.Append("ink ").Append(N(ink.Left)).Append("..").Append(N(ink.Right)).Append(" axis=").Append(N(axis)).Append(')');
        if (ink.Left < -0.01) return false;
        if (kind == 1) return Math.Abs(ink.Right - (textX - gap)) <= 1; // the revealed raw "[ ]" label
        if (kind == 0) return Math.Abs(mid - axis) <= tol;
        numberRight = ink.Right;
        // 12-03 user ("시각적으로 중앙 정렬"): a one-digit number's digit cell (not "1." with its period) is centred
        // on the axis: digits end at ink.Right minus the period's own ink right, the cell is "0"'s advance.
        // Longer ones are checked against "1." by the caller (equal ink right edges).
        Typeface face = new Typeface(env.Editor.FontFamily, env.Editor.FontStyle, env.Editor.FontWeight, env.Editor.FontStretch);
        double periodInk = MarkdownLivePreview.MarkerRun.Advance('.', face, em) - MarkdownLivePreview.MarkerRun.RightBearing('.', face, em);
        double cellMid = ink.Right - periodInk - MarkdownLivePreview.MarkerRun.Advance('0', face, em) / 2;
        detail.Append(" cell=").Append(N(cellMid));
        return line != CNumber1 && line != CNumber1Deep && line != CFirstItem || Math.Abs(cellMid - (axis - MarkdownLivePreview.MarkerRun.NumberNudgeEm * em)) <= tol; // 12-03 user test: 1 px left at 16 px
    }

    static void CenterCase(string key, bool hideMarkers, double fontSize) {
        using (Env env = Open(hideMarkers, fontSize, CenterFixture, CEnd)) {
            double start = TextX(env, CEnd);
            bool formattedOk = true, revealedOk = true, equalFormatted = true, equalRevealed = true, textOk = true;
            var detail = new StringBuilder(); var rawDetail = new StringBuilder(); var equalDetail = new StringBuilder();
            int[] lines = { CBullet0, CBullet1, CNumber1, CNumber1Deep, CTask0, CTask1 };
            int[] kinds = { 0, 0, 2, 2, 1, 1 };
            int[] depths = { 0, 1, 0, 1, 0, 1 };
            double step = MarkdownLivePreview.IndentStepWidth(fontSize / 16), numberRight;
            double firstRight = double.NaN, firstRawRight = double.NaN;
            for (int pass = 0; pass < 2; pass++) {
                bool revealed = pass == 1;
                if (revealed && hideMarkers) break;
                var d = revealed ? rawDetail : detail;
                for (int i = 0; i < lines.Length; i++) {
                    if (revealed) CaretTo(env, lines[i], env.Session.Info(env.Editor.Document.GetLineByNumber(lines[i])).ListBody);
                    bool ok = CenterLine(env, lines[i], kinds[i], revealed, fontSize, d, out numberRight);
                    textOk &= Near(TextX(env, lines[i]), start + (depths[i] + 1) * step);
                    if (revealed) revealedOk &= ok; else formattedOk &= ok;
                }
                for (int k = 0; k < CItems; k++) {
                    int line = CFirstItem + k;
                    if (revealed) CaretTo(env, line, env.Session.Info(env.Editor.Document.GetLineByNumber(line)).ListBody);
                    bool ok = CenterLine(env, line, 2, revealed, fontSize, d, out numberRight);
                    if (revealed) revealedOk &= ok; else formattedOk &= ok;
                    textOk &= Near(TextX(env, line), start + step);
                    double reference = revealed ? firstRawRight : firstRight;
                    if (k == 0) { if (revealed) firstRawRight = numberRight; else firstRight = numberRight; reference = numberRight; }
                    bool same = !double.IsNaN(numberRight) && Math.Abs(numberRight - reference) <= 0.5;
                    if (revealed) equalRevealed &= same; else equalFormatted &= same;
                    equalDetail.Append(revealed ? " r" : " f").Append(k + 1).Append('=').Append(N(numberRight));
                }
            }
            if (!hideMarkers) CaretTo(env, CEnd, 0);
            Check(key + " centre axis: bullet, 1. and task box share C (formatted)", formattedOk, detail.ToString());
            Check(key + " centre axis: item numbers 1..12 end at the ink right edge of 1. (formatted, +-0.5)", equalFormatted, equalDetail.ToString());
            Check(key + " centre axis: text x unchanged (start + (depth+1) * step)", textOk, "start=" + N(start) + " step=" + N(step));
            if (!hideMarkers) {
                Check(key + " centre axis: bullet, 1. and raw labels on C (revealed)", revealedOk, rawDetail.ToString());
                Check(key + " centre axis: item numbers 1..12 end at the ink right edge of 1. (revealed, +-0.5)", equalRevealed, equalDetail.ToString());
            }
            Check(key + " centre axis fixture text unchanged", env.Editor.Text == CenterFixture, "");
        }
    }

    // ---- 12-03 user (GitHub-like, "숫자가 세 자리여도 텍스트 열은 그대로"): numbers with 3+ digits keep the slot of
    // a bullet at the same depth, so the text x never depends on the digit count; the label grows LEFT of the slot
    // with every delimiter on one x. Lines (1-based): 1 "- b0", 2 "  - b1" (the bullet references), 4..7 "98." "99."
    // "100." "101." at depth 0, 9 "- p", 10..12 "998." "999." "1000." at depth 1.
    const int WBullet0 = 1, WBullet1 = 2, WFirst0 = 4, WCount0 = 4, WFirst1 = 10, WCount1 = 3, WEnd = 14;
    static readonly string WideFixture =
        "- b0\n" +           // 1
        "  - b1\n" +         // 2
        "\n" +               // 3
        "98. n98\n99. n99\n100. n100\n101. n101\n" + // 4..7
        "\n" +               // 8
        "- p\n" +            // 9
        "  998. a\n  999. b\n  1000. c\n" + // 10..12
        "\n" +               // 13
        "end\n";             // 14

    // Checks one list of numbers: text x equals the bullet's at that depth, the delimiters share one x (+-0.5),
    // and no ink is left of the view's left edge (x >= 0 in TextView coordinates). 12-03 user: the 35 px slot holds
    // a three-digit number at depth 0 (98-101 in the fixture), so no room is allowed at any depth.
    static void WideList(Env env, string key, int first, int count, double bulletTextX, int depth, double em) {
        double room = 0;
        bool textOk = true, delimiterOk = true, inkOk = true;
        var detail = new StringBuilder();
        double reference = double.NaN, minLeft = double.PositiveInfinity;
        for (int k = 0; k < count; k++) {
            int line = first + k;
            double textX = TextX(env, line);
            textOk &= Near(textX, bulletTextX);
            Rect ink = MarkerInk(env, line);
            if (ink.IsEmpty) { textOk = false; detail.Append(" L").Append(line).Append("(no ink)"); continue; }
            if (double.IsNaN(reference)) reference = ink.Right;
            delimiterOk &= Math.Abs(ink.Right - reference) <= 0.5;
            minLeft = Math.Min(minLeft, ink.Left);
            inkOk &= ink.Left >= -room - 0.01;
            detail.Append(" L").Append(line).Append("(text ").Append(N(textX)).Append(" ink ").Append(N(ink.Left)).Append("..").Append(N(ink.Right)).Append(')');
        }
        report.Append("INFO ").Append(key).Append(" wide depth ").Append(depth).Append(" min ink left=").Append(N(minLeft)).Append(" room=").Append(N(room)).Append('\n');
        Check(key + " wide numbers depth " + depth + ": text x equals the bullet's (" + N(bulletTextX) + ")", textOk, detail.ToString());
        Check(key + " wide numbers depth " + depth + ": delimiters share one x (+-0.5)", delimiterOk, detail.ToString());
        Check(key + " wide numbers depth " + depth + ": no ink left of the view's left edge" + (depth == 0 ? " beyond NumberOverhang" : ""), inkOk, "minLeft=" + N(minLeft) + " room=" + N(room));
    }

    static void WideCase(string key, bool hideMarkers, double fontSize) {
        using (Env env = Open(hideMarkers, fontSize, WideFixture, WEnd)) {
            WideList(env, key, WFirst0, WCount0, TextX(env, WBullet0), 0, fontSize);
            WideList(env, key, WFirst1, WCount1, TextX(env, WBullet1), 1, fontSize);
            Check(key + " wide numbers fixture text unchanged", env.Editor.Text == WideFixture, "");
        }
    }

    // Sol r9 #5: a nested number longer than its parent indent ("123456789." at depth 1) widens its own run, as a
    // depth-0 "1000." does: its ink ends before the item text and stays inside the view, formatted and revealed.
    static readonly string LongNestedFixture = "- p\n\n  123456789. q\n\nend\n"; // line 3 (a blank line first: "123456789." cannot interrupt a paragraph)
    static void LongNestedCase(string key, bool hideMarkers, double fontSize) {
        using (Env env = Open(hideMarkers, fontSize, LongNestedFixture, 5)) {
            for (int pass = 0; pass < 2; pass++) {
                bool revealed = pass == 1;
                if (revealed && hideMarkers) break;
                if (revealed) CaretTo(env, 3, env.Session.Info(env.Editor.Document.GetLineByNumber(3)).ListBody);
                Rect ink = MarkerInk(env, 3);
                double textX = TextX(env, 3);
                bool ok = !ink.IsEmpty && ink.Right <= textX + 0.01 && ink.Left >= -0.01;
                Check(key + " long nested number" + (revealed ? " (revealed)" : "") + ": ink ends before its text, inside the view", ok,
                    "ink=" + (ink.IsEmpty ? "empty" : N(ink.Left) + ".." + N(ink.Right)) + " text=" + N(textX));
            }
            Check(key + " long nested fixture text unchanged", env.Editor.Text == LongNestedFixture, "");
        }
    }

    internal static int Run(string outDir) {
        string folder;
        try {
            folder = Path.GetFullPath(outDir);
            Directory.CreateDirectory(folder);
        } catch (Exception) {
            return 2;
        }
        report.Append("# IndentWidthProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
        int exit = 0;
        try {
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Case("basic16", true, 16);
            Case("live16", false, 16);
            Case("basic24", true, 24);
            Case("live24", false, 24);
            MarkerCase("basic16", true, 16);
            MarkerCase("live16", false, 16);
            MarkerCase("live24", false, 24);
            foreach (double size in new double[] { 8, 12, 16, 24, 32 }) {
                TaskBoxCase("taskbox-live" + N(size), false, size);
                TaskBoxCase("taskbox-basic" + N(size), true, size);
                CenterCase("center-live" + N(size), false, size);
                CenterCase("center-basic" + N(size), true, size);
                WideCase("wide-live" + N(size), false, size);
                WideCase("wide-basic" + N(size), true, size);
                LongNestedCase("longnested-live" + N(size), false, size);
                LongNestedCase("longnested-basic" + N(size), true, size);
            }
        } catch (Exception ex) {
            exit = 1;
            all = false;
            report.Append("FAIL probe exception: ").Append(ex).Append('\n');
        }
        report.Append('\n').Append(all && exit == 0 ? "RESULT PASS" : "RESULT FAIL").Append('\n');
        string text = report.ToString();
        File.WriteAllText(Path.Combine(folder, "indent-width-probe.txt"), text, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, all && exit == 0 ? "indent-width-probe-PASS.txt" : "indent-width-probe-FAIL.txt"), text, new UTF8Encoding(false));
        return all && exit == 0 ? 0 : 1;
    }
}
}
