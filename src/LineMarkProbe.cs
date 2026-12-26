#if PROBES
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
public partial class MainWindow {
    string probeMarkFamily;
    internal TextGutter ProbeGutter { get { return textGutter; } }
    internal Grid ProbeEditorArea { get { return area; } }
    internal bool ProbePlainText { get { return PlainText; } }
    internal static bool ProbeHideMarkers { get { return hideMarkers; } set { hideMarkers = value; } }
    internal void ProbeLineMarkView(string value, string view) {
        ProbeLineSortView(value, view == "txt", view == "source");
        if (view == "basic" || view == "live") SetLiveMode(view == "live");
    }
    internal void ProbeLineMarkChange(string kind) {
        switch (kind) {
            case "font": probeMarkFamily = family; SetBaseFont("Consolas", 20); break;
            case "font back": SetBaseFont(probeMarkFamily, 16); break;
            case "zoom in": Zoom(2); break;
            case "zoom out": Zoom(-2); break;
            case "theme": case "theme back": SetDark(!dark); break;
            case "wrap": case "wrap back": SetWrap(!wordWrap); break;
            case "read": SetMode(false); break;
            case "edit": SetMode(true); break;
            case "live": SetLiveMode(true); break;
            case "basic": SetLiveMode(false); break;
            case "source": preview.IsChecked = true; break;
            case "source back": preview.IsChecked = false; break;
            default: throw new ArgumentException(kind);
        }
    }
    internal MenuItem ProbeOpenLineMarkMenu() {
        foreach (object top in topMenu.Items) {
            var parent = top as MenuItem;
            if (parent == null) continue;
            foreach (object entry in parent.Items) {
                var item = entry as MenuItem;
                if (item == null || item.Items.Count != 4) continue;
                var first = item.Items[0] as MenuItem;
                if (first == null || !Object.Equals(first.Tag, "edit.toggleLineMark")) continue;
                parent.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, parent));
                return item;
            }
        }
        return null;
    }
    internal int ProbeLastMarkLine { get { return lastMarkLine; } }
    internal void ProbeToggleTextMode() { ToggleTextModeNow(); }
    internal void ProbeSaveConversionCommit(bool beforeMode, string before, string after, int caret) {
        CommitTextMode(beforeMode, before, after, caret, editing, preview.IsChecked == true, true);
        FinishSaveConversion(activeDocument);
    }
    internal void ProbeSaveConversionRollback(bool beforeMode, string before, string after, int caret) {
        CommitTextMode(beforeMode, before, after, caret, editing, preview.IsChecked == true, true);
        RollbackSaveConversion(activeDocument);
    }
    internal bool ProbeApplyTableGapPlacement(int offset, string payload) {
        CommandResult result = MarkdownLivePreview.Session.PlanBlockPlacement(source.Document, livePreview, offset, 0, payload, "\n", true, false, false);
        if (result == null || result.Edits.Count == 0) return false;
        source.RunBulkUpdate(delegate {
            foreach (SourceEdit edit in result.Edits) source.Document.Replace(edit.Offset, edit.Length, edit.Text);
        });
        return true;
    }
}

internal static class LineMarkProbe {
    static readonly List<string> report = new List<string>();
    static int failures;

    static void Check(string name, bool ok, string detail) {
        report.Add((ok ? "PASS " : "FAIL ") + name + (ok || String.IsNullOrEmpty(detail) ? "" : ": " + detail));
        if (!ok) failures++;
    }
    static string Show(string text) { return text == null ? "(null)" : text.Replace("\r", "\\r").Replace("\n", "\\n"); }
    static void Pump() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
    }
    static void Settle() {
        for (int i = 0; i < 5; i++) { Pump(); Thread.Sleep(20); }
    }

    internal static int Run(string dir) {
        Directory.CreateDirectory(dir);
        report.Clear();
        failures = 0;
        foreach (string stale in new[] { "line-mark-probe-PASS.txt", "line-mark-probe-FAIL.txt" }) File.Delete(Path.Combine(dir, stale));
        if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        bool hidden = MainWindow.ProbeHideMarkers;
        MainWindow window = null;
        try {
            window = new MainWindow { ShowActivated = false, ShowInTaskbar = false, Width = 900, Height = 640 };
            window.Show();
            Pump();
            Section("edits", window, Edits);
            Section("undo", window, Undo);
            Section("typing", window, Typing);
            Section("line moves", window, Moves);
            Section("sort", window, Sort);
            Section("chapter", window, Chapter);
            Section("newlines", window, Newlines);
            Section("tracker", window, Tracker);
            Section("commands", window, Commands);
            Section("folds", window, Folds);
            Section("click", window, Click);
            Section("hover", window, Hover);
            Section("immersion", window, Immersion);
            Section("views", window, Views);
            Section("replace all", window, ReplaceAll);
            Section("tabs", window, Tabs);
            Section("core regressions", window, CoreRegressions);
            Section("format conversion", window, FormatConversion);
            Section("identical line move", window, IdenticalLineMove);
            Section("hidden fence marks", window, HiddenFenceMarks);
            Section("unrendered details", window, UnrenderedDetails);
            Section("table gap", window, TableGap);
            Section("advisor regressions", window, AdvisorRegressions);
        } catch (Exception ex) {
            Check("unhandled exception", false, ex.ToString());
        } finally {
            MainWindow.GutterPointProbe = null;
            if (window != null) {
                window.ProbeMarkClean();
                window.Close();
                Pump();
            }
            MainWindow.ProbeHideMarkers = hidden;
        }
        File.WriteAllLines(Path.Combine(dir, "line-mark-probe.txt"), report.ToArray(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, failures == 0 ? "line-mark-probe-PASS.txt" : "line-mark-probe-FAIL.txt"),
            failures == 0 ? "PASS" : "FAIL (" + failures + ")", new UTF8Encoding(false));
        return failures == 0 ? 0 : 1;
    }
    static void Section(string name, MainWindow window, Action<MainWindow> run) {
        try { run(window); }
        catch (Exception ex) { Check(name + " section", false, ex.ToString()); }
        finally { MainWindow.GutterPointProbe = null; }
    }

    static TextDocument Open(MainWindow window, string text, string view, params int[] marks) {
        window.ProbeLineMarkView(text, view);
        Pump();
        TextDocument document = window.ProbeSource.Document;
        foreach (int number in marks) LineMarks.Toggle(document, document.GetLineByNumber(number));
        return document;
    }
    static string Marks(TextDocument document) {
        return String.Join(",", LineMarks.Numbers(document).ConvertAll(delegate(int number) { return number.ToString(); }).ToArray());
    }
    static string Marked(TextDocument document) {
        return String.Join("|", LineMarks.Numbers(document).ConvertAll(delegate(int number) { return document.GetText(document.GetLineByNumber(number)); }).ToArray());
    }
    static void Expect(string name, TextDocument document, string marks) {
        Check(name, Marks(document) == marks, "marks=" + Marks(document) + " expected=" + marks + " text=" + Show(document.Text));
    }

    static void Edit(MainWindow window, string name, string text, int[] marks, int offset, int removal, string insert, string expected) {
        TextDocument document = Open(window, text, "txt", marks);
        document.Replace(offset, removal, insert);
        Expect("edit " + name, document, expected);
    }
    static void Edits(MainWindow window) {
        const string rows = "aa\nbb\ncc\ndd";
        Edit(window, "break at column 0", rows, new[] { 2 }, 3, 0, "\n", "3");
        Edit(window, "break in the middle", rows, new[] { 2 }, 4, 0, "\n", "2");
        Edit(window, "break at the end", rows, new[] { 2 }, 5, 0, "\n", "2");
        Edit(window, "join onto text", rows, new[] { 2 }, 2, 1, "", "1");
        Edit(window, "join onto an empty line", "aa\n\ncc", new[] { 3 }, 3, 1, "", "2");
        Edit(window, "lines pasted at column 0", rows, new[] { 2 }, 3, 0, "x\ny\n", "4");
        Edit(window, "line retyped", rows, new[] { 2 }, 3, 2, "zz", "2");
        Edit(window, "line deleted with its break", rows, new[] { 2 }, 3, 3, "", "");
        Edit(window, "line deleted above a marked line", rows, new[] { 2, 3 }, 3, 3, "", "2");
        Edit(window, "line deleted from the previous end", rows, new[] { 2 }, 2, 3, "", "");
        Edit(window, "last line deleted from the previous end", rows, new[] { 4 }, 8, 3, "", "");
        Edit(window, "last line emptied", rows, new[] { 4 }, 9, 2, "", "4");
        Edit(window, "line above deleted", rows, new[] { 3 }, 0, 3, "", "2");
        Edit(window, "range up to a line start", rows, new[] { 1, 2, 3, 4 }, 1, 8, "", "1");
        Edit(window, "CRLF line deleted with its break", "aa\r\nbb\r\ncc", new[] { 2 }, 4, 4, "", "");
        Edit(window, "CRLF join", "aa\r\nbb\r\ncc", new[] { 2 }, 2, 2, "", "1");
        Edit(window, "CRLF break at column 0", "aa\r\nbb\r\ncc", new[] { 2 }, 4, 0, "\r\n", "3");
        Edit(window, "whole text replaced", rows, new[] { 1, 4 }, 0, rows.Length, "q\nw\ne", "");
        TextDocument document = Open(window, rows, "txt", 1, 4);
        window.SetText("q\nw");
        Pump();
        Expect("a new text drops every mark", window.ProbeSource.Document, "");
        document = Open(window, rows, "txt", 2);
        document.Insert(0, "z");
        window.ProbeUndo();
        Step("the first edit after a new text brings no old mark", window, "2", "bb");
        document.Remove(3, 3);
        window.ProbeUndo();
        Pump();
        Check("undo brings the dropped mark back", document.Text == rows && Marks(document) == "2", Show(document.Text) + " marks=" + Marks(document));
        window.ProbeRedo();
        Step("redo drops it again", window, "", "");
    }
    static void Undo(MainWindow window) {
        const string rows = "aa\nbb\ncc\ndd";
        foreach (string view in new[] { "txt", "source" }) {
            TextDocument document = Open(window, rows, view, 1, 2, 4);
            document.Replace(3, 3, "");
            Expect(view + " a deleted line drops its mark", document, "1,3");
            LineMarks.Toggle(document, document.GetLineByNumber(2));
            LineMarks.Toggle(document, document.GetLineByNumber(1));
            window.ProbeUndo();
            Step(view + " undo keeps what the user changed since", window, "2,3,4", null);
            window.ProbeRedo();
            Step(view + " redo keeps what the user changed since", window, "2,3", null);

            document = Open(window, rows, view, 2);
            document.Replace(2, 1, "");
            Expect(view + " a joined line carries its mark", document, "1");
            window.ProbeUndo();
            Step(view + " undoing a join", window, "2", "bb");
            window.ProbeRedo();
            Step(view + " redoing a join", window, "1", "aabb");

            document = Open(window, rows, view, 2, 3);
            document.Replace(3, 3, "");
            document.Replace(3, 3, "");
            Expect(view + " two deleted lines", document, "");
            window.ProbeUndo();
            Step(view + " first undo", window, "2", "cc");
            window.ProbeUndo();
            Step(view + " second undo", window, "2,3", "bb|cc");

            document = Open(window, rows, view, 2, 4);
            document.Replace(0, rows.Length, "new");
            Expect(view + " replaced text has no marks", document, "");
            window.ProbeUndo();
            Step(view + " undoing a replaced text", window, "2,4", "bb|dd");

            document = Open(window, rows, view, 2);
            document.Replace(3, 3, "");
            window.ClearLineMarks();
            window.ProbeUndo();
            Step(view + " cleared marks stay cleared", window, "", "");

            document = Open(window, rows, view, 1);
            SourceEditor source = window.ProbeSource;
            source.Select(document.TextLength, 0);
            source.TextArea.PerformTextInput("x");
            window.ToggleCaretLineMark();
            source.TextArea.PerformTextInput("y");
            window.ProbeUndo();
            Step(view + " a mark set between typed letters survives undo", window, "1,4", null);
        }
        foreach (string view in new[] { "basic", "live" }) {
            TextDocument document = Open(window, rows, view, 2);
            window.ProbeSource.Select(3, 3);
            ApplicationCommands.Delete.Execute(null, window.ProbeSource.TextArea);
            Step(view + " deleting a marked line", window, "", "");
            window.ProbeUndo();
            Step(view + " undoing the deletion", window, "2", "bb");
            window.ProbeRedo();
            Step(view + " redoing the deletion", window, "", "");
        }
    }
    static void Typing(MainWindow window) {
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            TextDocument document = Open(window, "aa\nbb\ncc", view, 2);
            SourceEditor source = window.ProbeSource;
            source.Select(3, 0);
            source.TextArea.PerformTextInput("x");
            Expect(view + " typing at column 0", document, "2");
            source.Select(3, 3);
            source.TextArea.PerformTextInput("y");
            Expect(view + " retyping the line", document, "2");
            source.Select(3, 0);
            source.TextArea.PerformTextInput("\n");
            Pump();
            Check(view + " Enter at column 0 keeps the mark on its text", Marked(document) == "y", Marks(document) + " " + Show(document.Text));
            source.Select(document.GetLineByNumber(LineMarks.Numbers(document)[0]).Offset, 0);
            EditingCommands.Backspace.Execute(null, source.TextArea);
            Pump();
            Check(view + " Backspace at column 0 keeps the mark on its text", document.Text == "aa\ny\ncc" && Marks(document) == "2", Marks(document) + " " + Show(document.Text));
        }
    }

    static void Step(string name, MainWindow window, string expected, string marked) {
        Pump();
        TextDocument document = window.ProbeSource.Document;
        Check(name, Marks(document) == expected && (marked == null || Marked(document) == marked),
            "marks=" + Marks(document) + " expected=" + expected + " text=" + Show(document.Text));
    }
    static void Moves(MainWindow window) {
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            TextDocument document = Open(window, "- a\n- b\n- c\n- d", view, 2);
            window.ProbeSource.Select(document.GetLineByNumber(2).EndOffset, 0);
            window.ProbeRunLineMove(false, true);
            Step(view + " marked line up", window, "1", "- b");
            window.ProbeUndo();
            Step(view + " marked line up, undo", window, "2", "- b");
            window.ProbeRedo();
            Step(view + " marked line up, redo", window, "1", "- b");
            window.ProbeUndo();
            Pump();
            window.ProbeSource.Select(document.GetLineByNumber(3).EndOffset, 0);
            window.ProbeRunLineMove(false, true);
            Step(view + " neighbour up", window, "3", "- b");
            window.ProbeUndo();
            Step(view + " neighbour up, undo", window, "2", "- b");
            window.ProbeSource.Select(document.GetLineByNumber(2).EndOffset, 0);
            window.ProbeRunLineMove(false, false);
            window.ProbeRunLineMove(false, false);
            Step(view + " marked line down to the last line", window, "4", "- b");
            window.ProbeUndo();
            window.ProbeUndo();
            Step(view + " marked line down, undo", window, "2", "- b");
            window.ProbeSource.Select(0, 0);
            window.ProbeRunLineMove(true, false);
            Step(view + " duplicate above", window, "3", "- b");
            window.ProbeUndo();
            Step(view + " duplicate above, undo", window, "2", "- b");
        }
    }
    static void Sort(MainWindow window) {
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            TextDocument document = Open(window, "- c\n- a\n- b", view, 1);
            window.ProbeSource.Select(0, document.TextLength);
            window.SortSelectedLines(false);
            Step(view + " sort", window, "3", "- c");
            window.ProbeUndo();
            Step(view + " sort, undo", window, "1", "- c");
            window.ProbeRedo();
            Step(view + " sort, redo", window, "3", "- c");
            window.ProbeSource.Select(document.GetLineByNumber(3).EndOffset, 0);
            window.ProbeRunLineMove(false, true);
            Step(view + " move after sort", window, "2", "- c");
            window.ProbeUndo();
            Step(view + " move after sort, undo", window, "3", "- c");
            window.ProbeUndo();
            Step(view + " both undone", window, "1", "- c");
            window.ProbeRedo();
            Step(view + " sort redone before a pending move", window, "3", "- c");
            window.ProbeRedo();
            Step(view + " move redone", window, "2", "- c");

            document = Open(window, "- d\n- c\n- b\n- a", view, 1);
            window.ProbeSource.Select(document.GetLineByNumber(1).EndOffset, 0);
            window.ProbeRunLineMove(false, false);
            window.ProbeSource.Select(0, document.TextLength);
            window.SortSelectedLines(false);
            Step(view + " sort after a move", window, "4", "- d");
            window.ProbeUndo();
            window.ProbeUndo();
            window.ProbeRedo();
            Step(view + " move redone before a pending sort", window, "2", "- d");

            document = Open(window, "- a\n- b\n- a\n- c", view, 3, 4);
            window.ProbeSource.Select(0, document.TextLength);
            window.RemoveDuplicateLines();
            Step(view + " duplicates removed", window, "3", "- c");
            window.ProbeUndo();
            Step(view + " duplicates removed, undo", window, "3,4", "- a|- c");
            window.ProbeRedo();
            Step(view + " duplicates removed, redo", window, "3", "- c");
        }
    }
    static void Chapter(MainWindow window) {
        window.ProbeShowOutline(true);
        TextDocument document = Open(window, "# A\nx\n# B\ny", "live", 2);
        Settle();
        bool moved = window.ProbeMoveOutlineChapter(0, 1, true);
        Settle();
        Check("chapter move runs", moved && document.Text == "# B\ny\n# A\nx", "moved=" + moved + " " + Show(document.Text));
        Step("chapter move", window, "4", "x");
        window.ProbeUndo();
        Step("chapter move, undo", window, "2", "x");
        window.ProbeRedo();
        Step("chapter move, redo", window, "4", "x");
    }
    static void Newlines(MainWindow window) {
        foreach (string newline in new[] { "\n", "\r\n" }) {
            string name = newline == "\n" ? "LF" : "CRLF";
            TextDocument document = Open(window, String.Join(newline, "a", "", "b", "c", ""), "txt", 1, 2, 3, 5);
            bool changed = false;
            for (int i = 0; i < 2; i++) {
                string before = document.Text;
                window.ToggleDocumentNewline();
                changed |= document.Text != before;
                Step(name + " newline toggle " + i, window, "1,2,3,5", null);
            }
            Check(name + " newline toggle rewrites the breaks", changed, Show(document.Text));
            window.ProbeUndo();
            Step(name + " newline toggle, undo", window, "1,2,3,5", null);
        }
    }
    static void Tracker(MainWindow window) {
        TextDocument document = Open(window, "a\nb\nc", "txt");
        int trackers = document.LineTrackers.Count;
        document.Insert(0, "x\n");
        window.ProbeSource.Select(0, 0);
        window.ProbeRunLineMove(false, false);
        window.GoToLineMark(true);
        window.ClearLineMarks();
        window.ProbeOpenLineMarkMenu();
        Pump();
        Check("an unmarked document has no tracker", document.LineTrackers.Count == trackers, trackers + " became " + document.LineTrackers.Count);
        window.ToggleCaretLineMark();
        int marked = document.LineTrackers.Count;
        window.ToggleCaretLineMark();
        window.ToggleCaretLineMark();
        Check("marking adds at most one tracker", marked <= trackers + 1 && document.LineTrackers.Count == marked, trackers + ", " + marked + " became " + document.LineTrackers.Count);
    }

    static string Rows(int count) {
        var text = new StringBuilder();
        for (int i = 1; i <= count; i++) text.Append("row ").Append(i).Append(i < count ? "\n" : "");
        return text.ToString();
    }
    static void Caret(MainWindow window, int line) { window.ProbeSource.Select(window.ProbeSource.Document.GetLineByNumber(line).Offset, 0); Pump(); }
    static void Jump(string name, MainWindow window, bool forward, int expected) {
        window.GoToLineMark(forward);
        Pump();
        Check(name, window.CaretLineNumber() == expected, "line=" + window.CaretLineNumber() + " expected=" + expected);
    }
    static bool[] Enabled(MenuItem menu) {
        var states = new List<bool> { menu.IsEnabled };
        foreach (object entry in menu.Items) states.Add(((MenuItem)entry).IsEnabled);
        return states.ToArray();
    }
    static void MenuState(string name, MainWindow window, bool menu, bool toggle, bool jump, bool clear) {
        MenuItem item = window.ProbeOpenLineMarkMenu();
        if (item == null) { Check(name, false, "menu not found"); return; }
        bool ok;
        string shown = String.Join(",", Array.ConvertAll(Enabled(item), delegate(bool on) { return on ? "1" : "0"; }));
        if (!menu) ok = !item.IsEnabled;
        else ok = shown == "1," + (toggle ? "1" : "0") + "," + (jump ? "1,1" : "0,0") + "," + (clear ? "1" : "0");
        Check(name, ok, shown);
    }
    static void Commands(MainWindow window) {
        string id;
        Check("Ctrl+F2 toggles a mark by default", ShortcutStore.Defaults.TryGetCommand(ModifierKeys.Control, Key.F2, out id) && id == "edit.toggleLineMark", id);
        Check("Alt+F2 goes to the next mark by default", ShortcutStore.Defaults.TryGetCommand(ModifierKeys.Alt, Key.F2, out id) && id == "edit.nextLineMark", id);
        Check("Shift+F2 goes to the previous mark by default", ShortcutStore.Defaults.TryGetCommand(ModifierKeys.Shift, Key.F2, out id) && id == "edit.previousLineMark", id);
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            TextDocument document = Open(window, Rows(60), view);
            MenuState(view + " menu without marks", window, true, true, false, false);
            Caret(window, 2);
            window.GoToLineMark(true);
            Check(view + " no mark goes nowhere", window.CaretLineNumber() == 2, "line=" + window.CaretLineNumber());
            window.ToggleCaretLineMark();
            Expect(view + " command marks the caret line", document, "2");
            Caret(window, 40);
            window.ToggleCaretLineMark();
            MenuState(view + " menu with marks", window, true, true, true, true);
            Caret(window, 1);
            Jump(view + " next", window, true, 2);
            Check(view + " a jump can be undone with navigate back", window.NavigateBack() && window.CaretLineNumber() == 1, "line=" + window.CaretLineNumber());
            Caret(window, 2);
            Jump(view + " next again", window, true, 40);
            Jump(view + " next wraps", window, true, 2);
            Jump(view + " previous wraps", window, false, 40);
            Jump(view + " previous", window, false, 2);
            window.ClearLineMarks();
            Expect(view + " clear all", document, "");
        }
        window.ProbeLineMarkChange("read");
        MenuState("menu while reading", window, false, false, false, false);
        window.ToggleCaretLineMark();
        Expect("reading refuses the command", window.ProbeSource.Document, "");
        window.ProbeLineMarkChange("edit");
        Pump();
    }
    static void Folds(MainWindow window) {
        TextDocument document = Open(window, "# A\nx\ny\n# B\nz\nw", "live", 2, 5);
        bool folded = window.ProbeHeadingFoldClick(1, true, false);
        Pump();
        folded &= window.ProbeLineFolded(2);
        Check("fold is ready", folded, "");
        Expect("folding keeps the marks", document, "2,5");
        Caret(window, 6);
        Jump("next skips the folded mark", window, true, 5);
        Check("skipping leaves the heading folded", window.ProbeLineFolded(2), "");
        LineMarks.Toggle(document, document.GetLineByNumber(5));
        Caret(window, 6);
        Jump("only a folded mark goes nowhere", window, true, 6);
        Check("the heading stays folded", window.ProbeLineFolded(2), "");
        MenuState("menu with only a folded mark", window, true, true, false, true);
        window.ProbeHeadingFoldClick(1, true, false);
        Pump();
    }

    static GutterNumber Painted(MainWindow window, int line) {
        window.UpdateLayout();
        GutterPainted painted = window.ProbeGutter.Painted;
        for (int i = 0; i < painted.Count; i++) if (painted[i].Line == line) return painted[i];
        throw new InvalidOperationException("line " + line + " is not painted");
    }
    static Point RowPoint(MainWindow window, int line) {
        GutterNumber number = Painted(window, line);
        return new Point(3, (number.RowTop + number.RowBottom) / 2);
    }
    static UIElement Target(MainWindow window, Point point) {
        var target = window.ProbeEditorArea.InputHitTest(window.ProbeGutter.TranslatePoint(point, window.ProbeEditorArea)) as UIElement;
        if (target == null) throw new InvalidOperationException("nothing is hit at " + point);
        return target;
    }
    static bool Raise(MainWindow window, Point point, RoutedEventArgs args) {
        MainWindow.GutterPointProbe = point;
        try { Target(window, point).RaiseEvent(args); }
        finally { MainWindow.GutterPointProbe = null; }
        window.UpdateLayout();
        return args.Handled;
    }
    static bool Press(MainWindow window, Point point) {
        return Raise(window, point, new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
    }
    static void Move(MainWindow window, Point point) {
        Raise(window, point, new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.PreviewMouseMoveEvent });
    }
    static void Wheel(MainWindow window, Point point) {
        if (Raise(window, point, new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent })) return;
        Raise(window, point, new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.MouseWheelEvent });
    }
    static void ClickRow(string name, MainWindow window, int line) {
        SourceEditor source = window.ProbeSource;
        TextDocument document = source.Document;
        int start = source.SelectionStart, length = source.SelectionLength, caret = source.CaretIndex, depth = window.ProbeUndoDepth;
        double top = source.VerticalOffset;
        bool dirty = window.ProbeActiveDirty;
        object keyboard = Keyboard.FocusedElement, focus = FocusManager.GetFocusedElement(window);
        Point point = RowPoint(window, line);
        int passes = window.ProbeGutter.PaintPasses;
        bool handled = Press(window, point);
        GutterNumber number = Painted(window, line);
        Check(name + " click marks the row", handled && Marks(document) == line.ToString() && number.Marked, "handled=" + handled + " marks=" + Marks(document));
        Check(name + " click repaints", window.ProbeGutter.PaintPasses > passes, "");
        Check(name + " mark stays inside its row and strip", number.Fill.Top >= number.RowTop - .5 && number.Fill.Bottom <= number.RowBottom + .5 &&
            number.Fill.Left >= 1 && number.Fill.Right <= window.ProbeGutter.ActualWidth - 2, number.Fill + " row=" + number.RowTop + ".." + number.RowBottom);
        Check(name + " click leaves caret, selection, scroll and focus", source.SelectionStart == start && source.SelectionLength == length && source.CaretIndex == caret &&
            source.VerticalOffset == top && Object.ReferenceEquals(Keyboard.FocusedElement, keyboard) && Object.ReferenceEquals(FocusManager.GetFocusedElement(window), focus), "");
        Check(name + " click leaves modified state and undo", window.ProbeActiveDirty == dirty && window.ProbeUndoDepth == depth, "dirty=" + window.ProbeActiveDirty + " depth=" + window.ProbeUndoDepth);
        handled = Press(window, point);
        Check(name + " second click unmarks the row", handled && Marks(document) == "" && !Painted(window, line).Marked, "handled=" + handled + " marks=" + Marks(document));
        Check(name + " click beside the strip is left alone", !Press(window, new Point(window.ProbeGutter.ActualWidth + 3, point.Y)) && Marks(document) == "", Marks(document));
        source.ScrollToVerticalOffset(0);
        Pump();
        Wheel(window, point);
        Pump();
        Check(name + " wheel over the strip scrolls", source.VerticalOffset > 0, "offset=" + source.VerticalOffset);
        source.ScrollToVerticalOffset(0);
        Pump();
    }
    static void Click(MainWindow window) {
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            Open(window, Rows(200), view);
            window.ProbeSource.Select(window.ProbeSource.Document.GetLineByNumber(3).Offset + 1, 2);
            Pump();
            ClickRow(view, window, 5);
        }
        TextDocument document = Open(window, "a\nb", "txt");
        Point below = RowPoint(window, 2);
        below.Y += 60;
        Check("click below the last row does nothing", !Press(window, below) && Marks(document) == "", Marks(document));
    }
    static void Hover(MainWindow window) {
        Open(window, Rows(200), "txt", 4);
        Point plain = RowPoint(window, 6), marked = RowPoint(window, 4);
        Move(window, plain);
        GutterNumber number = Painted(window, 6);
        Check("hover colours", number.Hovered && Object.ReferenceEquals(number.FillBrush, window.Resources["Ribbon"]) && Object.ReferenceEquals(number.Ink, window.Resources["Ink"]), "");
        Check("hover shows a hand", window.ProbeEditorArea.Cursor == Cursors.Hand && window.ProbeEditorArea.ForceCursor, "");
        window.ProbeSource.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 0) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
        window.ProbeSource.ScrollToVerticalOffset(window.ProbeSource.VerticalOffset + 3 * (number.RowBottom - number.RowTop));
        Pump();
        Check("hover follows the row under a still pointer", !Painted(window, 6).Hovered, "");
        window.ProbeSource.ScrollToVerticalOffset(0);
        Pump();
        Move(window, marked);
        number = Painted(window, 4);
        Check("hover on a mark", number.Hovered && Object.ReferenceEquals(number.FillBrush, window.Resources["PrimaryHover"]) && Object.ReferenceEquals(number.Ink, window.Resources["PrimaryInk"]), "");
        window.ProbeEditorArea.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseLeaveEvent });
        number = Painted(window, 4);
        Check("leaving clears the hover", !number.Hovered && !window.ProbeEditorArea.ForceCursor && window.ProbeEditorArea.Cursor == null, "");
        for (int i = 0; i < 2; i++) {
            window.ProbeLineMarkChange("theme");
            Pump();
            number = Painted(window, 4);
            Check("theme colours the mark " + i, number.Marked && Object.ReferenceEquals(number.FillBrush, window.Resources["Accent"]) && Object.ReferenceEquals(number.Ink, window.Resources["PrimaryInk"]), "");
        }
    }
    static void Immersion(MainWindow window) {
        Open(window, Rows(200), "txt");
        window.SetMode(false);
        Pump();
        window.SetReadingImmersion(true);
        Settle();
        window.SetMode(true);
        Settle();
        try {
            Check("immersion shifts the strip", window.ReadingImmersed && window.ProbeGutter.Margin.Left > 0, "margin=" + window.ProbeGutter.Margin.Left);
            window.ProbeSource.Select(window.ProbeSource.Document.GetLineByNumber(3).Offset + 1, 2);
            Pump();
            ClickRow("immersion", window, 5);
        } finally {
            window.SetMode(false);
            window.SetReadingImmersion(false);
            Settle();
            window.SetMode(true);
            Pump();
        }
    }
    static void Views(MainWindow window) {
        foreach (string view in new[] { "txt", "basic" }) {
            TextDocument document = Open(window, "# A\n\nb\n\nc", view, 1, 3);
            foreach (string kind in new[] { "font", "font back", "zoom in", "zoom out", "theme", "theme back", "wrap", "wrap back", "read", "edit" }) {
                window.ProbeLineMarkChange(kind);
                Pump();
                Check(view + " keeps marks through " + kind, Object.ReferenceEquals(window.ProbeSource.Document, document) && Marks(document) == "1,3", Marks(document));
            }
            if (view == "txt") continue;
            foreach (string kind in new[] { "live", "source", "source back", "basic" }) {
                window.ProbeLineMarkChange(kind);
                Pump();
                Check(view + " keeps marks through " + kind, Object.ReferenceEquals(window.ProbeSource.Document, document) && Marks(document) == "1,3", Marks(document));
            }
        }
    }
    static void ReplaceAll(MainWindow window) {
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            TextDocument document = Open(window, "ab\nxab ab\nplain\nab", view, 1, 2, 3, 4);
            window.HtmlProbeReplaceAll("ab", "qqq", false);
            Settle();
            Check(view + " replace all keeps the marks", document.Text == "qqq\nxqqq qqq\nplain\nqqq" && Marks(document) == "1,2,3,4", Marks(document) + " " + Show(document.Text));
        }
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            TextDocument document = Open(window, "aa,\nbb,\ncc,\ndd\nee", view, 2, 3, 5);
            window.HtmlProbeReplaceAll(",(\\n)", ";$1", true);
            Settle();
            string expected = view == "basic" ? "aa,\nbb,\ncc,\ndd\nee" : "aa;\nbb;\ncc;\ndd\nee";
            Check(view + " line break regex keeps the marks", document.Text == expected && Marks(document) == "2,3,5", Marks(document) + " " + Show(document.Text));
        }
        foreach (string view in new[] { "txt", "source" }) {
            TextDocument document = Open(window, "aa\nbb\ncc\ndd", view, 2, 4);
            window.HtmlProbeReplaceAll("(\\n)", "$1$1", true);
            Settle();
            Check(view + " doubled line breaks move the marks", document.Text == "aa\n\nbb\n\ncc\n\ndd" && Marks(document) == "3,7", Marks(document) + " " + Show(document.Text));
        }
    }
    static void Tabs(MainWindow window) {
        TextDocument document = Open(window, "a\nb\nc", "txt", 2);
        window.ProbeNewTab();
        Pump();
        Check("another tab has no marks", !Object.ReferenceEquals(window.ProbeSource.Document, document) && !LineMarks.HasAny(window.ProbeSource.Document), "");
        window.ProbeActivateTab(0);
        Pump();
        Check("tab switch keeps the marks", Object.ReferenceEquals(window.ProbeSource.Document, document) && Marks(document) == "2", Marks(document));
        MainWindow target = TabTransfer.MoveToNewWindow(window, window.ProbeTabItem(0), null, true);
        try {
            Pump();
            Check("a moved tab keeps the marks", target != null && Object.ReferenceEquals(target.ProbeSource.Document, document) && Marks(document) == "2" && Painted(target, 2).Marked, Marks(document));
            document.Insert(document.GetLineByNumber(2).Offset, "x\n");
            Expect("a moved tab still tracks edits", document, "3");
        } finally {
            if (target != null) {
                target.ProbeMarkClean();
                target.Close();
                Pump();
            }
        }
    }
    static void CoreRegressions(MainWindow window) {
        const string rows = "aa\nbb\ncc\ndd";
        TextDocument document = Open(window, rows, "txt", 1, 2, 4);
        document.Replace(3, 3, "");
        Expect("F1 delete marked line", document, "1,3");
        LineMarks.Toggle(document, document.GetLineByNumber(2));
        LineMarks.Toggle(document, document.GetLineByNumber(1));
        window.ProbeUndo();
        Step("F1 undo keeps new mark and restores deleted mark", window, "2,3,4", null);
        window.ProbeRedo();
        Step("F1 redo keeps dead mark dead and new mark live", window, "2,3", null);

        document = Open(window, "aa\nbb\ncc\ndd", "txt", 2, 4);
        window.ProbeSource.RunBulkUpdate(delegate {
            document.Replace(3, 2, "xx\nyy");
            document.Replace(0, 2, "zz");
        });
        Expect("F3 multi-change compound group", document, "2,5");
        window.ProbeUndo();
        Step("F3 compound undo restores original lines", window, "2,4", "bb|dd");
        window.ProbeRedo();
        Step("F3 compound redo reapplies marks", window, "2,5", null);

        document = Open(window, "aa\nbb\ncc\ndd", "txt", 2, 4);
        window.ProbeSource.RunBulkUpdate(delegate {
            document.Replace(3, 2, "xx\nyy");
            document.Replace(4, 1, "z");
        });
        Expect("F3 overlapping non-parts group", document, "2,5");
        window.ProbeUndo();
        Step("F3 non-parts undo restores original lines", window, "2,4", "bb|dd");
        window.ProbeRedo();
        Step("F3 non-parts redo reapplies marks", window, "2,5", null);

        document = Open(window, rows, "txt", 2);
        int depth = window.ProbeUndoDepth;
        window.ProbeSource.RunBulkUpdate(delegate {
            document.Insert(3, "x");
            document.Remove(3, 1);
        });
        Pump();
        Check("F9 no-op edit group keeps mark and history", Marks(document) == "2" && window.ProbeUndoDepth == depth, "marks=" + Marks(document) + " depth=" + window.ProbeUndoDepth);
        window.ProbeSource.Select(document.TextLength, 0);
        window.ProbeSource.TextArea.PerformTextInput("p");
        window.ToggleCaretLineMark();
        window.ProbeSource.TextArea.PerformTextInput("q");
        window.ProbeUndo();
        Step("F9 typing run sealed by mark toggle", window, "2,4", null);

        document = Open(window, "- c\n- a\n- b\n- c", "txt", 1, 4);
        window.ProbeSource.Select(0, document.TextLength);
        window.RemoveDuplicateLines();
        Step("F26 remove duplicate drops duplicate mark", window, "1", "- c");
        window.ProbeUndo();
        Step("F26 undo restores duplicate mark", window, "1,4", "- c|- c");
        window.ProbeRedo();
        Step("F26 redo drops duplicate mark again", window, "1", "- c");
    }
    static void FormatConversion(MainWindow window) {
        TextDocument document = Open(window, "# A\nbb\ncc", "live", 2);
        window.ProbeToggleTextMode();
        Pump();
        Check("F2 MD to TXT switches mode", window.ProbePlainText, "plain=" + window.ProbePlainText);
        window.ProbeUndo();
        Pump();
        Check("F2 MD to TXT undo restores mode and mark", !window.ProbePlainText && Marks(document) == "2" && Marked(document) == "bb",
            "plain=" + window.ProbePlainText + " marks=" + Marks(document) + " text=" + Show(document.Text));
        window.ProbeRedo();
        Pump();
        Check("F2 MD to TXT redo returns to TXT", window.ProbePlainText && Marks(document) == "",
            "plain=" + window.ProbePlainText + " marks=" + Marks(document));

        document = Open(window, "# A\nbb\ncc", "live", 2);
        window.ProbeToggleTextMode();
        Pump();
        LineMarks.Toggle(document, document.GetLineByNumber(3));
        window.ProbeUndo();
        Pump();
        Check("F2 MD to TXT undo restores pre-conversion mark only", !window.ProbePlainText && Marks(document) == "2",
            "marks=" + Marks(document));
        window.ProbeRedo();
        Pump();
        Check("F2 MD to TXT redo restores post-conversion mark", window.ProbePlainText && Marks(document) == "3",
            "marks=" + Marks(document));

        document = Open(window, "aa\nbb\ncc", "live", 2);
        window.ProbeToggleTextMode();
        Pump();
        Check("F2 identical text MD to TXT keeps mark", window.ProbePlainText && Marks(document) == "2",
            "marks=" + Marks(document));
        LineMarks.Toggle(document, document.GetLineByNumber(3));
        window.ProbeUndo();
        Pump();
        Check("F2 identical text undo keeps both marks", !window.ProbePlainText && Marks(document) == "2,3",
            "marks=" + Marks(document));

        document = Open(window, "# A\nbb\ncc", "live", 2);
        window.ProbeSaveConversionCommit(false, "# A\nbb\ncc", "A\nbb\ncc", 0);
        Pump();
        window.ProbeUndo();
        Pump();
        Check("F2 FinishSaveConversion undo restores mark", !window.ProbePlainText && Marks(document) == "2" && Marked(document) == "bb",
            "plain=" + window.ProbePlainText + " marks=" + Marks(document));
        window.ProbeRedo();
        Pump();
        Check("F2 FinishSaveConversion redo switches back", window.ProbePlainText && Marks(document) == "",
            "plain=" + window.ProbePlainText + " marks=" + Marks(document));

        document = Open(window, "# A\nbb\ncc", "live", 2);
        window.ProbeSaveConversionRollback(false, "# A\nbb\ncc", "A\nbb\ncc", 0);
        Pump();
        Check("F2 RollbackSaveConversion restores mode and mark", !window.ProbePlainText && document.Text == "# A\nbb\ncc" && Marks(document) == "2",
            "plain=" + window.ProbePlainText + " marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "# A\nbb\ncc", "live", 2);
        window.ProbeToggleTextMode();
        Pump();
        window.ClearLineMarks();
        window.ProbeUndo();
        Pump();
        Check("F2 cleared marks stay cleared after conversion undo", !window.ProbePlainText && Marks(document) == "",
            "marks=" + Marks(document));
    }
    static void IdenticalLineMove(MainWindow window) {
        foreach (string view in new[] { "txt", "basic", "live", "source" }) {
            TextDocument document = Open(window, "todo\ntodo\nother", view, 1);
            int depth = window.ProbeUndoDepth;
            Caret(window, 1);
            window.ProbeRunLineMove(false, false);
            Pump();
            Check("S1 " + view + " identical down moves mark", Marks(document) == "2" && window.CaretLineNumber() == 2 && window.ProbeUndoDepth == depth,
                "marks=" + Marks(document) + " caret=" + window.CaretLineNumber() + " depth=" + window.ProbeUndoDepth + "/" + depth);
            window.ProbeRunLineMove(false, true);
            Pump();
            Check("S1 " + view + " identical up moves mark back", Marks(document) == "1" && window.CaretLineNumber() == 1 && window.ProbeUndoDepth == depth,
                "marks=" + Marks(document) + " caret=" + window.CaretLineNumber() + " depth=" + window.ProbeUndoDepth + "/" + depth);
        }
        TextDocument doc = Open(window, "- c\n- c\n- a", "txt", 1);
        window.ProbeSource.Select(0, doc.TextLength);
        window.SortSelectedLines(false);
        Pump();
        window.ProbeUndo();
        Pump();
        Caret(window, 1);
        window.ProbeRunLineMove(false, false);
        Pump();
        Check("S1 identical swap ignores undone sort on redo stack", Marks(doc) == "2",
            "marks=" + Marks(doc) + " caret=" + window.CaretLineNumber());
    }
    static void HiddenFenceMarks(MainWindow window) {
        TextDocument document = Open(window, "intro\n```js\ncode\n```\noutro", "basic", 2);
        Settle();
        MenuState("F5 menu enabled for code fence opener mark", window, true, true, true, true);
        LineMarks.Toggle(document, document.GetLineByNumber(4));
        LineMarks.Toggle(document, document.GetLineByNumber(5));
        Caret(window, 1);
        window.GoToLineMark(true);
        Pump();
        Check("F5 next reaches code fence opener", window.ProbeLastMarkLine == 2 && window.CaretLineNumber() != 1,
            "last=" + window.ProbeLastMarkLine + " caret=" + window.CaretLineNumber());
        window.GoToLineMark(true);
        Pump();
        Check("F5 next advances from opener to closer", window.ProbeLastMarkLine == 4,
            "last=" + window.ProbeLastMarkLine + " caret=" + window.CaretLineNumber());
        window.GoToLineMark(true);
        Pump();
        Check("F5 next advances from closer to outro", window.CaretLineNumber() == 5,
            "caret=" + window.CaretLineNumber());
        window.GoToLineMark(false);
        Pump();
        Check("F5 previous reaches closer", window.ProbeLastMarkLine == 4,
            "last=" + window.ProbeLastMarkLine + " caret=" + window.CaretLineNumber());
        window.GoToLineMark(false);
        Pump();
        Check("F5 previous reaches opener", window.ProbeLastMarkLine == 2,
            "last=" + window.ProbeLastMarkLine + " caret=" + window.CaretLineNumber());

        document = Open(window, "---\ntitle: a\n---\nbody", "basic", 1);
        Settle();
        MenuState("F5 menu enabled for front-matter opener mark", window, true, true, true, true);
        LineMarks.Toggle(document, document.GetLineByNumber(4));
        Caret(window, 4);
        window.GoToLineMark(true);
        Pump();
        Check("F5 next wraps to front-matter opener", window.ProbeLastMarkLine == 1,
            "last=" + window.ProbeLastMarkLine + " caret=" + window.CaretLineNumber());
        window.GoToLineMark(true);
        Pump();
        Check("F5 next advances past front-matter opener", window.CaretLineNumber() == 4,
            "caret=" + window.CaretLineNumber());

        document = Open(window, "intro\n```mermaid\ngraph TD\n  A-->B\n```\noutro", "basic", 2);
        Settle();
        MenuState("F5 menu enabled for mermaid opener mark", window, true, true, true, true);
        LineMarks.Toggle(document, document.GetLineByNumber(6));
        Caret(window, 1);
        window.GoToLineMark(true);
        Pump();
        Check("F5 next reaches mermaid opener", window.ProbeLastMarkLine == 2,
            "last=" + window.ProbeLastMarkLine + " caret=" + window.CaretLineNumber());
        window.GoToLineMark(true);
        Pump();
        Check("F5 next advances past mermaid opener", window.CaretLineNumber() == 6,
            "caret=" + window.CaretLineNumber());
    }
    static void UnrenderedDetails(MainWindow window) {
        var builder = new StringBuilder();
        for (int i = 1; i <= 500; i++) builder.Append("filler ").Append(i).Append('\n');
        builder.Append("<details>\n<summary>Hidden</summary>\nsecret line\n</details>\nafter line\n");
        builder.Append("<details open>\n<summary>Shown</summary>\nvisible inside\n</details>");
        string text = builder.ToString();
        foreach (string view in new[] { "live", "basic" }) {
            TextDocument document = Open(window, text, view, 2, 503, 505, 508);
            Pump();
            Caret(window, 2);
            Jump("F23 " + view + " next skips unrendered collapsed details", window, true, 505);
            Jump("F23 " + view + " next reaches open details body", window, true, 508);
            LineMarks.Toggle(document, document.GetLineByNumber(2));
            LineMarks.Toggle(document, document.GetLineByNumber(505));
            LineMarks.Toggle(document, document.GetLineByNumber(508));
            MenuState("F23 " + view + " menu disabled for only unrendered collapsed details mark", window, true, true, false, true);
            Caret(window, 2);
            Jump("F23 " + view + " stays put when only collapsed details marked", window, true, 2);
        }
    }
    static void TableGap(MainWindow window) {
        const string table = "intro\n\n| a | b |\n| --- | --- |\n| 1 | 2 |";
        foreach (string view in new[] { "live", "basic" }) {
            TextDocument document = Open(window, table, view, 2);
            Pump();
            int offset = document.GetLineByNumber(2).Offset;
            bool ok = window.ProbeApplyTableGapPlacement(offset, "hello");
            Pump();
            Check("table gap " + view + " paste keeps mark on typed line",
                ok && document.GetText(document.GetLineByNumber(2)) == "hello" && Marks(document) == "2",
                "ok=" + ok + " marks=" + Marks(document) + " text=" + Show(document.Text));
            window.ProbeUndo();
            Pump();
            Check("table gap " + view + " undo restores mark on blank line",
                document.Text == table && Marks(document) == "2",
                "marks=" + Marks(document) + " text=" + Show(document.Text));
            window.ProbeRedo();
            Pump();
            Check("table gap " + view + " redo keeps mark on pasted line",
                document.GetText(document.GetLineByNumber(2)) == "hello" && Marks(document) == "2",
                "marks=" + Marks(document) + " text=" + Show(document.Text));

            document = Open(window, table, view, 2);
            Pump();
            ok = window.ProbeApplyTableGapPlacement(document.GetLineByNumber(2).Offset, "**hi**");
            Pump();
            Check("table gap " + view + " bold keeps mark on typed line",
                ok && document.GetText(document.GetLineByNumber(2)) == "**hi**" && Marks(document) == "2",
                "ok=" + ok + " marks=" + Marks(document) + " text=" + Show(document.Text));

            document = Open(window, table, view, 2);
            Pump();
            window.ProbeSource.Select(document.GetLineByNumber(2).Offset, 0);
            window.ProbeSource.TextArea.PerformTextInput("a");
            Pump();
            Check("table gap " + view + " typing keeps mark on typed line",
                document.GetText(document.GetLineByNumber(2)) == "a" && Marks(document) == "2",
                "marks=" + Marks(document) + " text=" + Show(document.Text));

            document = Open(window, table, view, 2);
            Pump();
            window.ProbeSource.Select(document.GetLineByNumber(2).Offset, 0);
            window.ProbeSource.TextArea.PerformTextInput("\n");
            Pump();
            Check("table gap " + view + " Enter at col 0 moves mark down",
                Marks(document) == "3",
                "marks=" + Marks(document) + " text=" + Show(document.Text));
        }
    }
    static void AdvisorRegressions(MainWindow window) {
        var longFence = new StringBuilder();
        for (int i = 1; i <= 80; i++) longFence.Append("intro ").Append(i).Append('\n');
        longFence.Append("```js\ncode\n```");
        TextDocument document = Open(window, longFence.ToString(), "basic", 81, 83);
        Settle();
        Caret(window, 1);
        window.GoToLineMark(true);
        Pump();
        Check("N7 scroll to hidden fence opener", window.ProbeLastMarkLine == 81 && window.ProbeSource.VerticalOffset > 0,
            "last=" + window.ProbeLastMarkLine + " scroll=" + window.ProbeSource.VerticalOffset);
        window.GoToLineMark(true);
        Pump();
        Check("N7 scroll to hidden fence closer on last line", window.ProbeLastMarkLine == 83,
            "last=" + window.ProbeLastMarkLine + " caret=" + window.CaretLineNumber());

        document = Open(window, "a\r\n\rb", "txt", 2);
        window.ToggleDocumentNewline();
        Pump();
        Check("N8 mixed CRLF+CR empty line mark survives CRLF conversion", document.Text == "a\r\n\r\nb" && Marks(document) == "2",
            "marks=" + Marks(document) + " text=" + Show(document.Text));
        window.ToggleDocumentNewline();
        Pump();
        Check("N8 mixed CRLF+CR empty line mark survives LF conversion", document.Text == "a\n\nb" && Marks(document) == "2",
            "marks=" + Marks(document) + " text=" + Show(document.Text));
        window.ProbeUndo();
        Pump();
        window.ProbeUndo();
        Pump();
        Check("N8 mixed CRLF+CR empty line mark survives undo", document.Text == "a\r\n\rb" && Marks(document) == "2",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "ab", "txt", 1);
        int depth = window.ProbeUndoDepth;
        window.ProbeSource.Select(0, 2);
        window.ProbeSource.TextArea.PerformTextInput("a");
        window.ProbeSource.TextArea.PerformTextInput("b");
        Pump();
        Check("N10 collapsed typed run keeps line 1 mark and undo depth",
            document.Text == "ab" && Marks(document) == "1" && window.ProbeUndoDepth == depth,
            "marks=" + Marks(document) + " depth=" + window.ProbeUndoDepth + "/" + depth + " text=" + Show(document.Text));

        document = Open(window, "aa\nabc\ndd", "txt", 2);
        window.ProbeSource.RunBulkUpdate(delegate {
            document.Insert(3, "X\n");
            document.Replace(5, 1, "Y");
        });
        Pump();
        Check("N11 non-disjoint group tracks mark", document.Text == "aa\nX\nYbc\ndd" && Marks(document) == "3" && Marked(document) == "Ybc",
            "marks=" + Marks(document) + " text=" + Show(document.Text));
        window.ProbeUndo();
        Pump();
        Check("N11 non-disjoint group undo restores mark", document.Text == "aa\nabc\ndd" && Marks(document) == "2" && Marked(document) == "abc",
            "marks=" + Marks(document) + " text=" + Show(document.Text));
        window.ProbeRedo();
        Pump();
        Check("N11 non-disjoint group redo restores mark", document.Text == "aa\nX\nYbc\ndd" && Marks(document) == "3" && Marked(document) == "Ybc",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "aa\nmid\ncc\ndd", "txt");
        window.ProbeSource.RunBulkUpdate(delegate {
            document.Insert(10, "EE\n");
            document.Insert(0, "Z\n");
            document.Insert(15, "FF\n");
        });
        LineMarks.Toggle(document, document.GetLineByNumber(3));
        window.ProbeUndo();
        Pump();
        Check("N11 out-of-order 3-step undo keeps middle mark",
            document.Text == "aa\nmid\ncc\ndd" && Marks(document) == "2" && Marked(document) == "mid",
            "marks=" + Marks(document) + " text=" + Show(document.Text));
        window.ProbeRedo();
        Pump();
        Check("N11 out-of-order 3-step redo keeps middle mark",
            document.Text == "Z\naa\nmid\ncc\nEE\nFF\ndd" && Marks(document) == "3" && Marked(document) == "mid",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "todo\ntodo\nother", "txt", 1);
        window.UpdateLayout();
        long version = LineMarks.Version(document);
        int passes = window.ProbeGutter.PaintPasses;
        Caret(window, 1);
        window.ProbeRunLineMove(false, false);
        Pump();
        window.UpdateLayout();
        Check("N26 identical Alt+Down updates version and invalidates gutter",
            Marks(document) == "2" && LineMarks.Version(document) > version && window.ProbeGutter.PaintPasses > passes,
            "marks=" + Marks(document) + " ver=" + LineMarks.Version(document) + "/" + version + " passes=" + window.ProbeGutter.PaintPasses + "/" + passes);

        document = Open(window, "intro\n```js\ncode\n```\noutro", "basic", 2, 5);
        Settle();
        Caret(window, 1);
        window.GoToLineMark(true);
        Pump();
        Check("N68 setup reached hidden fence opener", window.ProbeLastMarkLine == 2, "last=" + window.ProbeLastMarkLine);
        window.ProbeLineMarkChange("source");
        Pump();
        int caretAfterSwitch = window.CaretLineNumber();
        bool goForward = caretAfterSwitch < 2;
        window.GoToLineMark(goForward);
        Pump();
        Check("N68 view switch clears stale lastMarkLine", caretAfterSwitch != 2 && window.CaretLineNumber() == 2,
            "before=" + caretAfterSwitch + " after=" + window.CaretLineNumber() + " last=" + window.ProbeLastMarkLine);

        document = Open(window, "foo bar foo", "txt", 1);
        window.HtmlProbeReplaceAll("foo", "baz", false);
        Settle();
        Check("N74 1-line replace all keeps line 1 mark", document.Text == "baz bar baz" && Marks(document) == "1",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "aa\nbb\n", "txt", 3);
        window.HtmlProbeReplaceAll("^.*\\n", "> $0", true);
        Settle();
        Check("N74 trailing empty line regex keeps trailing mark", document.Text == "> aa\n> bb\n" && Marks(document) == "3",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "**a** **b**", "live", 1);
        window.HtmlProbeReplaceAll("**", "__", false);
        Settle();
        Check("N74 live replace all replaces all matches", document.Text == "__a__ __b__",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        var liveInline = typeof(MainWindow).GetMethod("LiveInline", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        document = Open(window, "==hello world==", "live", 1);
        window.ProbeSource.Select(2, 5);
        liveInline.Invoke(window, new object[] { "code" });
        Pump();
        Check("N91 1-line partial highlight to code keeps mark", document.Text.IndexOf("`hello`", StringComparison.Ordinal) >= 0 && Marks(document) == "1",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "==hello==", "live", 1);
        window.ProbeSource.Select(2, 5);
        liveInline.Invoke(window, new object[] { "code" });
        Pump();
        Check("N91 1-line full highlight to code keeps mark", document.Text == "`hello`" && Marks(document) == "1",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "foo foo", "txt");
        window.HtmlProbeReplaceAll("foo", "bar", false);
        Settle();
        window.ProbeUndo();
        Pump();
        LineMarks.Toggle(document, document.GetLineByNumber(1));
        window.ProbeRedo();
        Pump();
        Check("R1-N74 1-line coalesced ReplaceAll undo+mark+redo keeps mark", document.Text == "bar bar" && Marks(document) == "1",
            "marks=" + Marks(document) + " text=" + Show(document.Text));

        document = Open(window, "foo foo\nbar", "txt");
        window.HtmlProbeReplaceAll("foo|\\nbar", "", true);
        Settle();
        LineMarks.Toggle(document, document.GetLineByNumber(1));
        window.ProbeUndo();
        Pump();
        string stepsUndoMarks = Marks(document);
        window.ProbeRedo();
        Pump();
        Check("R2-N74 Steps LogicalRewrite undo+redo keeps mark", document.Text == " " && stepsUndoMarks == "1" && Marks(document) == "1",
            "undoMarks=" + stepsUndoMarks + " redoMarks=" + Marks(document) + " text=" + Show(document.Text));
    }
}
}
#endif
