#if PROBES
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using RuleProbePayload = MDNote.MarkdownClipboard;

namespace MDNote {
internal static class InputRuleProbe {
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const string Head = "| h | i |\n| --- | --- |\n";
    const string Grid = Head + "| 1 | 2 |";
    static readonly List<string> report = new List<string>();
    static readonly List<string> failures = new List<string>();
    static readonly List<string> timings = new List<string>();
    static readonly HashSet<string> ids = new HashSet<string>();
    static MainWindow window;
    static string view, current, outcome, expected, attach = "";
    static int expectedCaret = -1;
    static bool searchOpen, singleUndo, expectedNotice;
    static int[] expectedSelection;
    static Func<string, string> judge;

    internal static int Run(string dir) {
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(dir);
        report.Clear();
        failures.Clear();
        timings.Clear();
        ids.Clear();
        current = "startup";
        searchOpen = false;
        attach = "";
        foreach (string stale in new[] { "input-rule-probe-PASS.txt", "input-rule-probe-FAIL.txt" }) File.Delete(Path.Combine(dir, stale));
        CultureInfo culture = Thread.CurrentThread.CurrentCulture;
        SynchronizationContext context = SynchronizationContext.Current;
        bool hide = MainWindow.HtmlProbeGetHideMarkers();
        Func<DataObject, bool> writer = MainWindow.CutClipboardWriterHook;
        DispatcherUnhandledExceptionEventHandler unhandled = delegate(object sender, DispatcherUnhandledExceptionEventArgs args) {
            args.Handled = true;
            Fail(current, "dispatcher exception " + Describe(args.Exception));
        };
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.UnhandledException += unhandled;
        try {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("ko-KR");
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            MainWindow.CutClipboardWriterHook = delegate(DataObject data) { return true; };
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Windowed();
        } catch (Exception error) {
            Fail(current, "unhandled exception " + Describe(error));
        } finally {
            dispatcher.UnhandledException -= unhandled;
            MainWindow.CutClipboardWriterHook = writer;
            MainWindow.HtmlProbeSetHideMarkers(hide);
            SynchronizationContext.SetSynchronizationContext(context);
            Thread.CurrentThread.CurrentCulture = culture;
        }
        var utf8 = new UTF8Encoding(false);
        File.WriteAllLines(Path.Combine(dir, "input-rule-probe.txt"), report.ToArray(), utf8);
        File.WriteAllLines(Path.Combine(dir, "input-rule-probe-time.txt"), timings.ToArray(), utf8);
        if (failures.Count == 0) File.WriteAllText(Path.Combine(dir, "input-rule-probe-PASS.txt"), "PASS", utf8);
        else {
            failures.Insert(0, "FAIL (" + failures.Count + ")");
            File.WriteAllLines(Path.Combine(dir, "input-rule-probe-FAIL.txt"), failures.ToArray(), utf8);
        }
        return failures.Count == 0 ? 0 : 1;
    }

    static void Fail(string id, string detail) { failures.Add("FAIL " + id + ": " + detail); }
    static string Describe(Exception error) {
        while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
        string stack = error.StackTrace ?? "";
        return error.GetType().Name + ": " + Show(error.Message) + " @ " + Show(stack.Length > 600 ? stack.Substring(0, 600) : stack);
    }
    static string Show(string text) {
        return text == null ? "(null)" : text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
    static void Pump() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
    }
    static FieldInfo Field(string name) {
        FieldInfo field = typeof(MainWindow).GetField(name, Members);
        if (field == null) throw new MissingFieldException("MainWindow", name);
        return field;
    }
    static bool Hybrid { get { return view == "basic" || view == "live"; } }

    static void Windowed() {
        window = new MainWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Width = 640, Height = 480 };
        FieldInfo newline = Field("documentNewline");
        object savedNewline = newline.GetValue(window);
        try {
            window.Show();
            window.Left = -20000;
            window.Top = -20000;
            Pump();
            FieldInfo previewOption = typeof(MainWindow).GetField("replacePreview", Members);
            if (previewOption != null) previewOption.SetValue(window, false);
            foreach (string next in new[] { "basic", "live", "source", "txt" }) {
                view = next;
                OpenView();
                Section("deletion", Deletions);
                Section("cells", Cells);
                Section("joins", Joins);
                Section("typing", Typing);
                Section("paste", Pastes);
                Section("replace", Replaces);
                CloseSearch();
                Section("paste-place", PastePlaces);
                Section("armed-block", ArmedBlocks);
                if (!Hybrid) continue;
                Section("escaped-pipe", EscapedPipes);
                Section("cell-edit", CellEdits);
                Section("frame-edit", FrameEditRows);
                if (view == "basic") Section("frame-sweep", FrameSweep);
                else Section("frame-live", FrameLive);
                Section("marker-row", MarkerRows);
                Section("commit-in-span", CommitsInSpan);
                Section("armed-above-rule", ArmedAboveRule);
                Section("below-drawn-block", BelowDrawnBlocks);
                Section("armed-at-block-edge", ArmedAtBlockEdges);
                Section("armed-marker", ArmedMarkers);
            }
            // The first tab attaches the view before the window's own input handler; coming back from the source view reverses the order.
            attach = ".reattached";
            foreach (string next in new[] { "basic", "live" }) {
                view = next;
                OpenView();
                Section("armed-above-rule" + attach, ArmedAboveRule);
                Section("armed-at-block-edge" + attach, ArmedAtBlockEdges);
                Section("armed-marker" + attach, ArmedMarkers);
            }
        } finally {
            newline.SetValue(window, savedNewline);
            window.ProbeMarkClean();
            window.ProbeSaveQueue.Clear();
            for (int i = 0; i < 4; i++) window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
            window.Close();
            Pump();
            window = null;
        }
    }
    static void OpenView() {
        current = "view." + view;
        window.HtmlProbeSetLiveMode(view != "basic");
        window.ProbeLineSortView("", view == "txt", view == "source");
        Pump();
        window.ProbeSource.Focus();
        Pump();
        if (window.ProbeLiveAttached != Hybrid || MainWindow.HtmlProbeGetHideMarkers() != (view == "basic"))
            throw new InvalidOperationException("surface " + view + " did not open");
    }
    static void Section(string name, Action run) {
        int before = report.Count;
        var watch = Stopwatch.StartNew();
        run();
        watch.Stop();
        timings.Add(name + " " + view + " cases=" + (report.Count - before) + " ms=" + watch.ElapsedMilliseconds);
    }
    static void CloseSearch() {
        if (!searchOpen) return;
        searchOpen = false;
        window.HtmlProbeCloseSearch();
        Pump();
    }

    static string Break(string newline) { return newline == "CRLF" ? "\r\n" : newline == "CR" ? "\r" : "\n"; }
    static int CellCount(TextDocument document, int row) {
        if (row > document.LineCount) return -1;
        string text = document.GetText(document.GetLineByNumber(row)).Trim();
        int pipes = 0;
        bool last = false;
        for (int i = 0; i < text.Length; i++) {
            last = false;
            if (text[i] == '\\') i++;
            else if (text[i] == '|') { pipes++; last = true; }
        }
        if (pipes == 0) return 0;
        return pipes + 1 - (text[0] == '|' ? 1 : 0) - (last && text.Length > 1 ? 1 : 0);
    }

    // '^' marks the caret, or both ends of the selection.
    static void Marked(string name, string newline, string method, string marked, int row, Action<SourceEditor> act) {
        if (newline != "mixed") marked = marked.Replace("\n", Break(newline));
        int start = marked.IndexOf('^'), end = marked.IndexOf('^', start + 1);
        Case(name, newline, method, marked.Replace("^", ""), start, end < 0 ? 0 : end - start - 1, row, act);
    }
    static void Case(string name, string newline, string method, string text, int start, int length, int row, Action<SourceEditor> act) {
        string id = name + attach + "." + method + "." + newline.ToLowerInvariant() + "." + view;
        current = id;
        if (!ids.Add(id)) { Fail(id, "duplicate id"); return; }
        outcome = null;
        string head = id + " | " + view + " | " + newline + " | " + method;
        try {
            CloseSearch();
            Field("documentNewline").SetValue(window, Break(newline));
            window.SetText(text);
            Pump();
            SourceEditor source = window.ProbeSource;
            if (source.Document.Text != text) throw new InvalidOperationException("fixture changed on load: " + source.Document.Text);
            source.Select(start, length);
            Pump();
            window.ChapterProbeQuiet();
            int before = row > 0 ? CellCount(source.Document, row) : 0;
            act(source);
            Pump();
            source = window.ProbeSource;
            string result = source.Document.Text, notice = window.ProbeStatusNotice;
            int selected = source.SelectionStart, selectedLength = source.SelectionLength, caret = source.CaretOffset;
            int after = row > 0 ? CellCount(source.Document, row) : 0;
            string once = null;
            for (int step = 0; step < 32 && window.ProbeUndoDepth > 0; step++) {
                window.ProbeUndo();
                if (step == 0) once = window.ProbeSource.Document.Text;
            }
            Pump();
            report.Add(head + (outcome == null ? "" : ":" + outcome) + " | " + Show(result) + " | sel=" + selected + "+" + selectedLength + " | caret=" + caret +
                " | undo1=" + (once == null ? "-" : Show(once)) + " | notice=" + (String.IsNullOrEmpty(notice) ? "-" : Show(notice)));
            if (expected != null && result != expected) Fail(id, "result " + Show(result) + " expected " + Show(expected));
            string verdict = judge == null ? null : judge(result);
            if (verdict != null) Fail(id, verdict + " in " + Show(result) + " from " + Show(text) + " at " + start + "+" + length);
            if (expectedCaret >= 0 && caret != expectedCaret) Fail(id, "caret " + caret + " expected " + expectedCaret);
            if (expectedSelection != null && (selected != expectedSelection[0] || selectedLength != expectedSelection[1]))
                Fail(id, "selection " + selected + "+" + selectedLength + " expected " + expectedSelection[0] + "+" + expectedSelection[1]);
            if (expectedNotice && String.IsNullOrEmpty(notice)) Fail(id, "no notice for the refusal");
            if (singleUndo && once != text) Fail(id, "first undo left " + Show(once) + " expected " + Show(text));
            string restored = window.ProbeSource.Document.Text;
            if (restored != text) Fail(id, "undo left " + Show(restored) + " expected " + Show(text));
            if (row > 0 && Hybrid && before != after) Fail(id, "cells " + before + " -> " + after + " in " + Show(result));
        } catch (Exception error) {
            string detail = Describe(error);
            report.Add(head + " | exception " + detail.Substring(0, detail.IndexOf(" @ ", StringComparison.Ordinal)));
            Fail(id, detail);
        } finally { expected = null; judge = null; expectedCaret = -1; expectedSelection = null; singleUndo = expectedNotice = false; }
    }

    static void Press(SourceEditor source, string key) {
        RoutedCommand command = key == "bs" ? EditingCommands.Backspace : key == "del" ? EditingCommands.Delete :
            key == "wordbs" ? EditingCommands.DeletePreviousWord : EditingCommands.DeleteNextWord;
        if (view == "source" && (key == "bs" || key == "del")) {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), 0, key == "bs" ? Key.Back : Key.Delete) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            source.TextArea.RaiseEvent(args);
            if (args.Handled) return;
        }
        command.Execute(null, source.TextArea);
    }
    static void PressCut(SourceEditor source) {
        outcome = window.HtmlProbeSession.TryGuardedReplace(source.SelectionStart, source.SelectionLength, "", MarkdownLivePreview.EditOrigin.Cut).ToString();
    }

    static readonly string[][] Pairs = {
        new[] { "bold", "**", "**", "**" }, new[] { "italic", "*", "*", "*" }, new[] { "strike", "~~", "~~", "~~" }, new[] { "mark", "==", "==", "==" },
        new[] { "code", "`", "`", "`" }, new[] { "triple", "***", "***", "***" }, new[] { "nested", "**a ~~", "~~**", "~~" },
        new[] { "link", "[", "](url)", "](url)" }, new[] { "underline", "<u>", "</u>", "</u>" }, new[] { "math", "$", "$", "$" }
    };
    static readonly string[][] Places = {
        new[] { "mid", "aa ", " bb" }, new[] { "alone", "aa\n\n", "\n\nbb" }, new[] { "start", "", " bb" }, new[] { "list", "- ", " bb" },
        new[] { "quote", "> ", " bb" }, new[] { "cell", Head + "| aa ", " bb | z |" }, new[] { "cellonly", Head + "| ", " | z |" }
    };
    static readonly string[] AllDeletes = { "bs-end", "bs-after", "del-first", "wordbs-after", "worddel-before", "bs-body", "del-bodymark", "cut-body" };
    static readonly string[] ShortDeletes = { "bs-end", "bs-after", "del-first", "del-bodymark" };

    static void PairCases(string[] pair, string body, string[] place, string newline, string[] methods) {
        string br = Break(newline), front = place[1].Replace("\n", br);
        string text = front + pair[1] + body + pair[2] + place[2].Replace("\n", br);
        int open = front.Length, first = open + pair[1].Length, end = first + body.Length, after = end + pair[2].Length;
        int row = place[0].StartsWith("cell", StringComparison.Ordinal) ? 3 : 0;
        string name = "delete." + pair[0] + body.Length + "." + place[0];
        foreach (string method in methods) {
            string key = method.Substring(0, method.IndexOf('-'));
            int start = method == "bs-after" || method == "wordbs-after" ? after : method == "worddel-before" ? open : method == "bs-end" ? end : first;
            int length = method == "bs-body" || method == "cut-body" ? body.Length : method == "del-bodymark" ? body.Length + pair[3].Length : 0;
            if (view == "live" && body == "x" && (method == "bs-end" || method == "del-first") && pair[1] == pair[2] && pair[0] != "math")
                expected = front + place[2].Replace("\n", br);
            if (key == "cut") { if (Hybrid) Case(name, newline, method, text, start, length, row, PressCut); }
            else Case(name, newline, method, text, start, length, row, delegate(SourceEditor source) { Press(source, key); });
        }
    }
    static readonly string[][] MathRows = {
        new[] { "row", "$$\n", "\n$$\nbb" }, new[] { "rows", "$$\na\n", "\nb\n$$\nbb" }, new[] { "fence", "```math\n", "\n```\nbb" },
        new[] { "long-fence", "~~~~math\na\n", "\n~~~~\nbb" }, new[] { "one-line", "$$", "$$\nbb" }
    };
    // name, marked row, key, row afterwards
    static readonly string[][] MathDeletes = {
        new[] { "mid", "c xy^ d", "bs", "c x d" }, new[] { "mid", "c ^xy d", "del", "c y d" }, new[] { "end", "c xy d^", "bs", "c xy " }, new[] { "start", "^c xy d", "del", " xy d" },
        new[] { "part", "c ^xy^ d", "bs", "c  d" }, new[] { "part", "c ^xy^ d", "del", "c  d" }, new[] { "part", "c ^xy^ d", "cut", "c  d" }, new[] { "word", "c xy^ d", "wordbs", "c  d" },
        new[] { "norm-after", "\\|^x\\|", "bs", "\\x\\|" }, new[] { "norm-before", "^\\|x\\|", "del", "|x\\|" }, new[] { "norm-inside", "\\^|x\\|", "bs", "|x\\|" }
    };
    // name, marked row, row afterwards
    static readonly string[][] SourceRows = {
        new[] { "div", "<div align=\"^center^\">\naa\n</div>", "<div align=\"center\">\naa\n</div>" }, new[] { "hr", "aa\n\n<hr class=\"^thin^\">\n\nbb", "aa\n\n<hr class=\"\">\n\nbb" },
        new[] { "rule", "aa\n\n--^--^-\n\nbb", "aa\n\n---\n\nbb" }, new[] { "stars", "aa\n\n**^**^*\n\nbb", "aa\n\n***\n\nbb" }
    };
    static void MathDeletions() {
        foreach (string[] row in MathRows) foreach (string[] item in MathDeletes) foreach (string newline in new[] { "LF", "CRLF" }) {
            string key = item[2];
            expected = (row[1] + item[3] + row[2]).Replace("\n", Break(newline));
            Marked("delete.math-" + row[0] + "." + item[0], newline, key, row[1] + item[1] + row[2], 0, delegate(SourceEditor source) { if (key == "cut") PressCut(source); else Press(source, key); });
        }
        foreach (string[] row in SourceRows) foreach (string key in new[] { "bs", "del", "cut" }) {
            string press = key;
            if (view == "live" || row[0] == "div") expected = row[2];
            Marked("delete.source-" + row[0], "LF", key, row[1], 0, delegate(SourceEditor source) { if (press == "cut") PressCut(source); else Press(source, press); });
        }
    }
    static void MathOpeners() {
        MethodInfo classify = typeof(MainWindow).GetMethod("ClassifyPasteTarget", Members, null,
            new[] { typeof(TextDocument), typeof(int), typeof(int), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() }, null);
        foreach (string[] opener in new[] { new[] { "$$", "$$" }, new[] { "```math", "```" }, new[] { "~~~~~math", "~~~~~" }, new[] { "  ````math", "  ````" } }) {
            var document = new TextDocument(opener[0] + "\nxy\n" + opener[1].Trim() + "\nbb");
            for (int at = 0; at < opener[0].Length; at++) {
                bool raw = (bool)classify.Invoke(null, new object[] { document, at, 0, false, false });
                if (raw != (at >= opener[1].Length)) Fail("math-opener", opener[0] + " at " + at + " raw=" + raw);
            }
        }
    }
    static void Deletions() {
        if (view == "txt") return;
        if (Hybrid) MathDeletions();
        if (view == "basic") MathOpeners();
        foreach (string[] pair in Pairs) {
            foreach (string[] place in Places) {
                if (!Hybrid && place[0] != "mid" && place[0] != "cellonly") continue;
                PairCases(pair, "x", place, "LF", AllDeletes);
            }
            if (!Hybrid) continue;
            PairCases(pair, "xy", Places[0], "LF", ShortDeletes);
            PairCases(pair, "xy", Places[6], "LF", ShortDeletes);
            if (pair[0] == "bold" || pair[0] == "code") foreach (string newline in new[] { "CRLF", "CR" }) {
                PairCases(pair, "x", Places[1], newline, AllDeletes);
                PairCases(pair, "x", Places[6], newline, AllDeletes);
            }
        }
    }

    static void Keys(string section, string[] item, string newline, int row) {
        foreach (string key in item[2].Split(','))
            Marked(section + "." + item[0], newline, key, item[1], row, delegate(SourceEditor source) { Press(source, key); });
    }
    static readonly string[][] CellRows = {
        new[] { "gap-end", "| a |  b^ |", "bs,wordbs" }, new[] { "gap-first", "| a |  ^b |", "bs,del,wordbs,worddel" },
        new[] { "gap-pad", "| a | ^ b |", "bs,del" }, new[] { "gap-sel", "| a |  ^b^ |", "bs,del" },
        new[] { "escape-end", "| a\\|b^ | z |", "bs,wordbs" }, new[] { "escape-after", "| a\\|^b | z |", "bs,del,wordbs" },
        new[] { "escape-before", "| a^\\|b | z |", "bs,del,worddel" }, new[] { "escape-inside", "| a\\^|b | z |", "bs,del" },
        new[] { "escape-pipe-sel", "| a\\^|^b | z |", "bs,del" }, new[] { "escape-slash-sel", "| a^\\^|b | z |", "bs,del" },
        new[] { "escape-only", "| \\|^ | z |", "bs" }, new[] { "escape-code", "| `a\\|^b` | z |", "bs,del" },
        new[] { "break-after", "| a<br>^b | z |", "bs,wordbs" }, new[] { "break-before", "| a^<br>b | z |", "del,worddel" },
        new[] { "break-last", "| a<br>b^ | z |", "bs" }, new[] { "break-sel", "| a^<br>^b | z |", "bs,del" },
        new[] { "break-part", "| a<b^r>b | z |", "bs,del" },
        new[] { "tight-end", "|a^|b|", "bs,del" }, new[] { "tight-first", "|^a|b|", "bs,del" },
        new[] { "slashes-end", "| a\\\\^ | z |", "bs" }, new[] { "slashes-tight", "|a\\\\^|b|", "bs" }, new[] { "slash-then-pipe", "|a\\x^|b|", "bs" }
    };
    static void Cells() {
        if (view == "txt") return;
        foreach (string[] item in CellRows) {
            var placed = new[] { item[0], Head + item[1], item[2] };
            Keys("cell", placed, "LF", 3);
            if (Hybrid && item[0].StartsWith("escape", StringComparison.Ordinal)) Keys("cell", placed, "CRLF", 3);
        }
    }

    static readonly string[][] LineJoins = {
        new[] { "table-after", Grid + "\n^after", "bs,wordbs" }, new[] { "table-gap-after", Grid + "\n\n^after", "bs,wordbs" },
        new[] { "table-gap", Grid + "\n^\nafter", "bs,del,wordbs,worddel" }, new[] { "table-before", "before\n^\n" + Grid, "bs,del,wordbs,worddel" },
        new[] { "table-before-end", "before^\n\n" + Grid, "del,worddel" }, new[] { "table-touching", "before^\n" + Grid, "del,worddel" },
        new[] { "table-first", "before\n\n^" + Grid, "bs,wordbs" },
        new[] { "table-row-start", Head + "^| 1 | 2 |", "bs,wordbs" }, new[] { "table-row-end", Head + "| 1 | 2 |^\n| 3 | 4 |", "del,worddel" },
        new[] { "fence-open-start", "aa\n^```\ncode\n```\nbb", "bs,wordbs" }, new[] { "fence-open-above", "aa^\n```\ncode\n```\nbb", "del,worddel" },
        new[] { "fence-body-start", "```\n^code\n```\nbb", "bs,wordbs" }, new[] { "fence-body-end", "```\ncode^\n```\nbb", "del,worddel" },
        new[] { "fence-below", "```\ncode\n```\n^bb", "bs,wordbs" }, new[] { "fence-close-end", "```\ncode\n```^\nbb", "del,worddel" },
        new[] { "setext-gap", "aa\n^\n---\nbb", "bs,del,wordbs,worddel" }, new[] { "setext-gap-above", "aa^\n\n---\nbb", "del,worddel" },
        new[] { "setext-equals-gap", "aa\n^\n===\nbb", "bs,del" }, new[] { "setext-line-end", "aa\nbb^\n---", "del,worddel" },
        new[] { "setext-line-start", "aa\nbb\n^===", "bs,wordbs" }, new[] { "setext-last-character", "aa\nx^\n---", "bs" }
    };
    static readonly string[][] MixedJoins = {
        new[] { "last-character", "a\rx^\nb", "bs,wordbs" }, new[] { "first-character", "a\r^x\nb", "del,worddel" },
        new[] { "selection", "a\r^x^\nb", "bs,del" }, new[] { "bold", "a\r**x^**\nb", "bs" },
        new[] { "crlf-between", "a\r^\r\n\nb", "bs,del" }, new[] { "lines", "a\r^x\ny^\nb", "bs,del" },
        new[] { "cr-lines", "a\r^x\r^\nb", "bs,del" }
    };
    static void Joins() {
        if (view != "txt") foreach (string newline in Hybrid ? new[] { "LF", "CRLF", "CR" } : new[] { "LF" })
            foreach (string[] item in LineJoins) Keys("join", item, newline, 0);
        foreach (string[] item in MixedJoins) {
            if (view == "live" && item[0] == "bold") expected = "a\r****\nb";
            Keys("join-mixed", item, "mixed", 0);
        }
    }

    static readonly string[][] TypedTexts = {
        new[] { "hangul", "\uac00" }, new[] { "letter", "a" }, new[] { "space", " " }, new[] { "pipe", "|" },
        new[] { "backslash", "\\" }, new[] { "dash", "-" }, new[] { "backtick", "`" }, new[] { "star", "*" }
    };
    // name, marked text, row whose cell count must hold, "raw" when the source view runs it, "breaks" when CRLF and CR run it
    static readonly string[][] TypedPlaces = {
        new[] { "after-bold", "aa **xy**^ bb", "0", "raw" }, new[] { "bold-end", "aa **xy^** bb", "0", "" }, new[] { "code-end", "aa `xy^` bb", "0", "" },
        new[] { "cell-start", Head + "| ^ab | z |", "3", "" }, new[] { "cell-middle", Head + "| a^b | z |", "3", "raw" }, new[] { "cell-end", Head + "| ab^ | z |", "3", "" },
        new[] { "cell-pad-left", Head + "|^ ab | z |", "3", "" }, new[] { "cell-pad-right", Head + "| ab ^ | z |", "3", "" },
        new[] { "cell-tight-end", Head + "|ab^|z|", "3", "" }, new[] { "cell-empty", Head + "| ^ | z |", "3", "" }, new[] { "cell-code", Head + "| `a^b` | z |", "3", "" },
        new[] { "delimiter", "| h | i |\n| --^- | --- |\n| 1 | 2 |", "0", "breaks" }, new[] { "fence-line", "aa\n\n```^\ncode\n```\n\nbb", "0", "breaks" },
        new[] { "fence-close", "aa\n\n```\ncode\n```^\n\nbb", "0", "" }, new[] { "above-rule", "aa\n^\n---\nbb", "0", "breaks" },
        new[] { "plus-start", "aa\n\n+^", "0", "raw" }, new[] { "third-dash", "para\n--^", "0", "raw breaks" }, new[] { "table-gap", Grid + "\n^\n" + Grid, "0", "breaks" }
    };
    static void Typed(string[] place, string[] text, string newline) {
        int row = place[2] == "3" ? 3 : 0;
        string name = "type." + place[0] + "." + text[0], value = text[1];
        Marked(name, newline, "input", place[1], row, delegate(SourceEditor source) { source.TextArea.PerformTextInput(value); });
        Marked(name, newline, "commit", place[1], row, delegate(SourceEditor source) {
            int landed;
            if (!source.TryInsertCommittedText(source.CaretOffset, value, out landed)) outcome = "refused";
        });
    }
    static void Typing() {
        if (view == "txt") return;
        foreach (string[] place in TypedPlaces) foreach (string[] text in TypedTexts) {
            if (!Hybrid && !place[3].Contains("raw")) continue;
            Typed(place, text, "LF");
            if (Hybrid && place[3].Contains("breaks") && (text[0] == "hangul" || text[0] == "dash" || text[0] == "pipe"))
                foreach (string newline in new[] { "CRLF", "CR" }) Typed(place, text, newline);
        }
        if (!Hybrid) return;
        if (view == "basic") {
            expected = "a*foo*";
            expectedCaret = 1;
            singleUndo = true;
            Marked("typing-run.repair", "LF", "redo", "^_foo_", 0, delegate(SourceEditor source) {
                source.TextArea.PerformTextInput("a");
                if (source.CaretOffset != 1) throw new InvalidOperationException("typed caret " + source.CaretOffset);
                window.ProbeUndo();
                if (source.Document.Text != "_foo_" || source.CaretOffset != 0) throw new InvalidOperationException("undo caret " + source.CaretOffset);
                window.ProbeRedo();
            });
        }
        foreach (string[] place in new[] { TypedPlaces[0], TypedPlaces[1] })
            foreach (string[] text in new[] { new[] { "wide-space", "\u3000" }, new[] { "line-separator", "\u2028" }, new[] { "cjk", "漢字" } })
                Typed(place, text, "LF");
        foreach (string method in new[] { "type", "commit" }) {
            EditRow("typing-run", new[] { "literal", "==a =^===", method+":가", view=="basic" ? "==a ==가^==" : "==a =가^===" }, "LF", "", "", 0);
            EditRow("typing-run", new[] { "escaped", "a \\=^===", method+":가", "a \\=가^===" }, "LF", "", "", 0);
            EditRow("typing-run", new[] { "spaced-tag", "<ins>**a**</ins >^", method+":가", "<ins>**a가^**</ins >" }, "LF", "", "", 0);
            EditRow("typing-run", new[] { "quoted-tag", "<ins title=\">**\">**a**</ins >^", method+":가", "<ins title=\">**\">**a가^**</ins >" }, "LF", "", "", 0);
        }
        if (view == "live") {
            EditRow("typing-run", new[] { "inner-space", "aa **xy^** bb", "type: ", "aa **xy** ^ bb" }, "LF", "", "", 0);
            EditRow("typing-run", new[] { "inner-space", "aa **xy^** bb", "commit: ", "aa **xy ^** bb" }, "LF", "", "", 0);
        }
    }

    static readonly string[] Payloads = { "html", "own", "plain", "url", "lines" };
    static readonly string[][] PasteTargets = {
        new[] { "paragraph", "aa x", "y bb" }, new[] { "bold", "aa **x", "y** bb" }, new[] { "list", "- aa x", "y bb" }, new[] { "quote", "> aa x", "y bb" },
        new[] { "cell", Head + "| x", "y | z |" }, new[] { "cell-code", Head + "| `x", "y` | z |" }, new[] { "fence", "```\nx", "y\n```\nbb" },
        new[] { "math-block", "$$\nx", "y\n$$\nbb" }, new[] { "math-line", "$$^\nxy\n$$\nbb", "" },
        new[] { "math-one-line", "$$x", "y$$\nbb" }, new[] { "math-one-line-end", "$$xy$$^\nbb", "" },
        new[] { "math-close-end", "$$\nxy\n$$^\nbb", "" }, new[] { "math-fence", "```math\nx", "y\n```\nbb" },
        new[] { "math-part", "$$\nc x", "y d\n$$\nbb" }, new[] { "math-part-one-line", "$$c x", "y d$$\nbb" }, new[] { "math-part-fence", "~~~~math\nc x", "y d\n~~~~\nbb" },
        new[] { "html-table", "<table>\n<tr><td>x", "y</td></tr>\n</table>\n\nbb" }, new[] { "front-matter", "---\ntitle: x", "y\n---\n\nbb" }
    };
    static DataObject PasteData(string payload, bool wholeLine) {
        var data = new DataObject();
        string text = payload == "html" || payload == "own" ? "bold x" : payload == "plain" ? "p | *q* `r`" : payload == "url" ? "https://example.com/a_b" : "one\r\ntwo";
        if (wholeLine) {
            text += "\r\n";
            data.SetData("MSDEVLineSelect", new MemoryStream(new byte[] { 1 }), false);
        }
        data.SetData(DataFormats.UnicodeText, text);
        if (payload == "html") data.SetData(DataFormats.Html, "<html><body><!--StartFragment--><p><b>bold</b> x</p><!--EndFragment--></body></html>");
        if (payload == "own") RuleProbePayload.Set(data, "**bold** x" + (wholeLine ? "\n" : ""),
            (wholeLine ? RuleProbePayload.PayloadKind.BlockMarkdown : RuleProbePayload.PayloadKind.InlineMarkdown).WithPlainText(text.Replace("\r\n", "\n")));
        return data;
    }
    static void PasteCase(string[] target, string payload, string mode, bool plain, string newline) {
        string marked = target[2].Length == 0 ? (mode == "selection" ? "^" : "") + target[1] : mode == "selection" ?
            target[1].Substring(0, target[1].Length - 1) + "^xy^" + target[2].Substring(1) : target[1] + "^" + target[2];
        if (Hybrid && !plain && mode != "line" && target[0].StartsWith("math-part", StringComparison.Ordinal)) {
            string raw = payload == "own" ? "**bold** x" : (string)PasteData(payload, false).GetData(DataFormats.UnicodeText);
            expected = marked.Substring(0, marked.IndexOf('^')) + raw.Replace("\r\n", "\n") + marked.Substring(marked.LastIndexOf('^') + 1);
            expected = expected.Replace("\n", Break(newline));
        }
        Marked("paste." + target[0] + "." + payload, newline, mode + (plain ? "-plain" : ""), marked, 0, delegate(SourceEditor source) {
            MethodInfo paste = typeof(MainWindow).GetMethod("PasteData", Members, null, new[] { typeof(IDataObject), typeof(bool) }, null);
            if (paste == null) throw new MissingMethodException("MainWindow", "PasteData");
            paste.Invoke(window, new object[] { PasteData(payload, mode == "line"), plain });
        });
    }
    static void Pastes() {
        foreach (string[] target in PasteTargets) {
            if (view == "txt" && target[0] != "paragraph") continue;
            foreach (string payload in Payloads) foreach (string mode in new[] { "caret", "selection", "line" }) PasteCase(target, payload, mode, false, "LF");
            if (!Hybrid) continue;
            foreach (string newline in new[] { "CRLF", "CR" }) PasteCase(target, "lines", "caret", false, newline);
            foreach (string payload in new[] { "own", "plain", "lines" }) PasteCase(target, payload, "caret", true, "LF");
        }
    }

    static readonly string[][] ReplaceTargets = {
        new[] { "cell", Head + "| foo | a foo b |" }, new[] { "cell-escape", Head + "| foo\\|x | \\|foo |" },
        new[] { "cell-code", Head + "| `foo` | `a foo\\|b` |" }, new[] { "cell-tight", Head + "|foo|foo|" },
        new[] { "cell-slash", Head + "| \\\\foo | foo\\\\ |" }, new[] { "paragraph", "a foo b\nfoo" }
    };
    static readonly string[][] ReplaceValues = {
        new[] { "pipe", "foo", "p|q", "" }, new[] { "slash", "foo", "p\\", "" }, new[] { "slashes", "foo", "p\\\\", "" }, new[] { "newline", "foo", "p\nq", "" },
        new[] { "regex-group", "(foo)", "$1|$1\\", "regex" }, new[] { "regex-after", "foo", "[$']", "regex" }, new[] { "regex-input", "foo", "[$_]", "regex" }
    };
    static void ReplaceCase(string[] target, string[] value, string newline) {
        foreach (bool all in new[] { false, true }) {
            Marked("replace." + target[0] + "." + value[0], newline, all ? "all" : "one", "^" + target[1], 0, delegate(SourceEditor source) {
                searchOpen = true;
                if (all) window.HtmlProbeReplaceAll(value[1], value[2], value[3] == "regex");
                else window.HtmlProbeReplaceOne(value[1], value[2], value[3] == "regex");
            });
        }
    }
    static void Replaces() {
        if (view == "txt") return;
        foreach (string[] target in ReplaceTargets) foreach (string[] value in ReplaceValues) {
            ReplaceCase(target, value, "LF");
            if (value[0] == "newline" || value[0] == "regex-after") foreach (string newline in new[] { "CRLF", "CR" }) ReplaceCase(target, value, newline);
        }
        if (view == "source") foreach (bool all in new[] { false, true }) {
            bool every = all;
            expected = Head + "| a\\<br>b | x |";
            Marked("replace.cell-break.slash", "LF", all ? "all" : "one", "^" + Head + "| a<br>b | x |", 3, delegate(SourceEditor source) {
                searchOpen = true;
                if (every) window.HtmlProbeReplaceAll("<br>", "\\<br>", false);
                else window.HtmlProbeReplaceOne("<br>", "\\<br>", false);
            });
        }
        expected = Head + "| xx<br>b | x |";
        expectedCaret = Head.Length + 3;
        Marked("replace.cell-break.caret-between", "LF", "all", Head + "| foo^foo<br>b | x |", 3, delegate(SourceEditor source) {
            searchOpen = true;
            window.HtmlProbeReplaceAll("foo", "x", false);
        });
    }

    static object Call(string name, Type[] types, params object[] args) {
        MethodInfo method = typeof(MainWindow).GetMethod(name, Members, null, types, null);
        if (method == null) throw new MissingMethodException("MainWindow", name);
        return method.Invoke(window, args);
    }
    static void Commit(SourceEditor source, string value) {
        int landed;
        if (!source.TryInsertCommittedText(source.CaretOffset, value, out landed)) outcome = "refused";
    }
    static void Paste(IDataObject data, bool plain) { Call("PasteData", new[] { typeof(IDataObject), typeof(bool) }, data, plain); }
    static void Arm(SourceEditor source, string[] style) {
        Call("ArmTypingStyle", new[] { typeof(CommandResult) }, new CommandResult { TypingOpen = style[1], TypingClose = style[2], TypingMarker = style[3], SelectionStart = source.CaretOffset });
        PropertyInfo armed = typeof(MainWindow).GetProperty("TypingStyleArmed", Members);
        if (!(bool)armed.GetValue(window, null)) throw new InvalidOperationException("style did not arm");
    }

    static DataObject TextData(string text, string html) {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);
        if (html != null) data.SetData(DataFormats.Html, "<html><body><!--StartFragment-->" + html + "<!--EndFragment--></body></html>");
        return data;
    }
    const string BoldHtml = "<p><b>bold</b> x</p>", RawText = "p*q*\\r_s_";
    // name, marked text, text afterwards for a formatted paste, text afterwards for a paste without formatting
    static readonly string[][] LiteralPlaces = {
        new[] { "html-cell", "<table>\n<tr><td>a^b</td></tr>\n</table>\n\nbb", "<table>\n<tr><td>abold xb</td></tr>\n</table>\n\nbb", "<table>\n<tr><td>a" + RawText + "b</td></tr>\n</table>\n\nbb" },
        new[] { "html-one-line", "<table><tr><td>a^b</td></tr></table>\n\nbb", "<table><tr><td>abold xb</td></tr></table>\n\nbb", "<table><tr><td>a" + RawText + "b</td></tr></table>\n\nbb" },
        new[] { "formula", "aa $a^b$ cc", "aa $abold xb$ cc", "aa $a" + RawText + "b$ cc" },
        new[] { "formula-in-list", "- aa $a^b$ cc", "- aa $abold xb$ cc", "- aa $a" + RawText + "b$ cc" },
        new[] { "formula-part", "aa $a^b^c$ cc", "aa $abold xc$ cc", "aa $a" + RawText + "c$ cc" }
    };
    static readonly string[][] BlockOpeners = {
        new[] { "math", "$$\nxy\n$$" }, new[] { "fence", "```\nxy\n```" }, new[] { "pre", "<pre>\nxy\n</pre>" }, new[] { "table", "<table>\n<tr><td>x</td></tr>\n</table>" }
    };
    // text that must survive a copy and a paste without formatting over the same selection
    static readonly string[][] LiteralCopies = {
        new[] { "html-cell", "<table>\n<tr><td>^a\\_b &amp; c^</td></tr>\n</table>\n\nbb" }, new[] { "html-one-line", "<table><tr><td>^a\\_b &amp; c^</td></tr></table>\n\nbb" },
        new[] { "html-rows", "<table>\n<tr><td>^a\\_b</td></tr>\n<tr><td>&amp; c^</td></tr>\n</table>\n\nbb" },
        new[] { "formula", "aa $^a\\_b\\|c^$ cc" }, new[] { "one-line-math", "$$^a\\_b^$$\n\nbb" }, new[] { "math", "$$\n^a\\_b^\n$$\n\nbb" }
    };
    static void PastePlaces() {
        if (view == "txt") return;
        if (view == "basic") { RectangleRowTexts(); return; }
        foreach (string[] place in LiteralPlaces) {
            expected = place[2];
            Marked("place." + place[0], "LF", "rich", place[1], 0, delegate(SourceEditor source) { Paste(TextData("bold x", BoldHtml), false); });
            expected = place[3];
            Marked("place." + place[0], "LF", "plain", place[1], 0, delegate(SourceEditor source) { Paste(TextData(RawText, null), true); });
        }
        if (view == "live") {
            expected = Head + "| $ap\\|qb$ | z |";
            Marked("place.cell-formula", "LF", "plain", Head + "| $a^b$ | z |", 3, delegate(SourceEditor source) { Paste(TextData("p|q", null), true); });
        }
        foreach (string[] block in BlockOpeners) foreach (string newline in new[] { "LF", "CRLF" }) {
            string marked = "aa\n\n^" + block[1] + "\n\nbb", br = Break(newline);
            Func<string, string> above = delegate(string line) { return ("aa\n\n" + line + "\n" + block[1] + "\n\nbb").Replace("\n", br); };
            int start = 2 + 2 * br.Length;
            expected = above("**bold** x"); expectedCaret = start + 10;
            Marked("above." + block[0], newline, "rich", marked, 0, delegate(SourceEditor source) { Paste(TextData("bold x", BoldHtml), false); });
            expected = above("**bold** x"); expectedCaret = start + 10 + br.Length;
            Marked("above." + block[0], newline, "own-line", marked, 0, delegate(SourceEditor source) {
                var data = TextData("**bold** x\r\n", null);
                RuleProbePayload.Set(data, "**bold** x\n", RuleProbePayload.PayloadKind.BlockMarkdown.WithPlainText("bold x\n"));
                Paste(data, false);
            });
            expected = above("\\*q\\*"); expectedCaret = start + 5;
            Marked("above." + block[0], newline, "plain", marked, 0, delegate(SourceEditor source) { Paste(TextData("*q*", null), true); });
            expected = above("\\*q\\*"); expectedCaret = start + 5 + br.Length;
            Marked("above." + block[0], newline, "plain-line", marked, 0, delegate(SourceEditor source) { Paste(TextData("*q*\r\n", null), true); });
            if (block[0] == "table") continue;
            int closer = block[1].LastIndexOf('\n') + 1;
            string body = block[1].Substring(0, closer), end = block[1].Substring(closer);
            expected = (body + "bold x\n" + end + "\n\nbb").Replace("\n", br);
            Marked("closer." + block[0], newline, "rich-line", body + "^" + end + "\n\nbb", 0, delegate(SourceEditor source) { Paste(TextData("bold x\r\n", BoldHtml), false); });
        }
        if (view == "live") foreach (string[] copy in LiteralCopies) {
            expected = copy[1].Replace("^", "");
            Marked("copy-back." + copy[0], "LF", "plain", copy[1], 0, delegate(SourceEditor source) {
                var data = new DataObject();
                Call("SourceCopying", new[] { typeof(object), typeof(DataObjectCopyingEventArgs) }, source.TextArea, new DataObjectCopyingEventArgs(data, false));
                Paste(data, true);
            });
        }
    }
    // line, column, removed length, pasted row; a null result means the row is refused, "\\" means it is escaped
    static void RectangleRowTexts() {
        var document = new TextDocument("$$\nab\n$$\n\n$cd$ e\n\n" + Head + "| $x$ | z |\n\n<table>\n<tr><td>q</td></tr>\n</table>\n\n```\ncode\n```");
        MethodInfo method = typeof(MainWindow).GetMethod("PlainPasteRectangleRow", Members);
        Action<int, int, int, string, string> check = delegate(int number, int column, int length, string text, string result) {
            DocumentLine line = document.GetLineByNumber(number);
            string actual = (string)method.Invoke(null, new object[] { document, line, line.Offset + column, text, length, 0 });
            if (result == "\\" ? actual == null || actual.IndexOf('\\') < 0 : actual != result)
                Fail("rectangle-row." + number + "." + column + "." + length, "got " + Show(actual) + " expected " + Show(result));
        };
        check(2, 1, 0, "*x*", "*x*");
        check(1, 0, 0, "*x*", null);
        check(5, 2, 0, "*x*", "*x*");
        check(5, 1, 2, "*x*", "*x*");
        check(5, 1, 3, "*x*", null);
        check(5, 0, 0, "*x*", "\\");
        check(5, 6, 0, "*x*", "\\");
        check(9, 3, 0, "p|q", "p\\|q");
        check(12, 8, 0, "*x*", "*x*");
        check(15, 0, 0, "*x*", null);
        check(16, 0, 0, "*x*", "*x*");
    }

    // name, marked text, key, text afterwards; a row name starting with "cell" keeps the cell count
    static readonly string[][] PipeRows = {
        new[] { "math-after", "aa $\\|^x\\|$ bb", "bs", "aa $\\x\\|$ bb" }, new[] { "math-before", "aa $^\\|x\\|$ bb", "del", "aa $|x\\|$ bb" },
        new[] { "math-inside", "aa $\\^|x\\|$ bb", "bs", "aa $|x\\|$ bb" }, new[] { "math-inside", "aa $\\^|x\\|$ bb", "del", "aa $\\x\\|$ bb" },
        new[] { "text-after", "aa \\|^x bb", "bs", "aa x bb" }, new[] { "text-before", "aa ^\\|x bb", "del", "aa x bb" },
        new[] { "money", "$5 a\\|^b and $10", "bs", "$5 ab and $10" }, new[] { "unclosed", "$a\\|^b", "bs", "$ab" },
        new[] { "cell-math-after", Head + "| $\\|^x\\|$ | z |", "bs", Head + "| $x\\|$ | z |" },
        new[] { "cell-math-before", Head + "| $^\\|x\\|$ | z |", "del", Head + "| $x\\|$ | z |" }
    };
    // The basic view keeps the caret at a formula's two edges, so only the live view reaches the \| inside one.
    static readonly string[][] FormulaEdges = {
        new[] { "after", "aa $\\|x\\|$^ bb", "bs", "aa  bb" }, new[] { "before", "aa ^$\\|x\\|$ bb", "del", "aa  bb" }
    };
    // name, marked text, arrow, caret afterwards in the basic view, in the live view
    static readonly string[][] FormulaSteps = {
        new[] { "end", "aa $x+y$^ bb", "left", "3", "7" }, new[] { "start", "aa ^$x+y$ bb", "right", "8", "4" },
        new[] { "end", "aa $x+y$^ bb", "word-left", "3", null }, new[] { "start", "aa ^$x+y$ bb", "word-right", "8", null },
        new[] { "after-word", "aa $x+y$ bb^", "word-left", "9", null }, new[] { "leave", "aa ^$x+y$ bb", "left", "2", "2" },
        new[] { "leave", "aa $x+y$^ bb", "right", "9", "9" }, new[] { "bold", "aa **$x+y$^** bb", "left", "5", "9" },
        new[] { "cell-end", Head + "| $x+y$^ | z |", "left", "2", null }, new[] { "cell-start", Head + "| ^$x+y$ | z |", "right", "7", null },
        new[] { "cell-end", Head + "| $x+y$^ | z |", "word-left", "2", null },
        new[] { "after-bold", "aa **$x+y$**^ bb", "left", "5", null }, new[] { "bold-start", "aa **^$x+y$** bb", "right", "10", null },
        new[] { "sign", "a ^$+$, b", "word-right", "5", null }, new[] { "sign", "a($+$^ b", "word-left", "2", null },
        new[] { "sign-line-end", "a ^$+$\nb", "word-right", "5", null }, new[] { "sign-line-start", "a\n$+$^ b", "word-left", "2", null },
        new[] { "broken", "aa **$\\badx$**^ bb", "left", "11", null }, new[] { "broken", "aa ^$\\badx$ bb", "right", "4", null },
        new[] { "cell-bold", Head + "| **^$x+y$** bb | z |", "right", "11", null }, new[] { "cell-bold-end", Head + "| **^$x+y$** | z |", "right", "11", null },
        new[] { "cell-sign", Head + "| ^$+$, b | z |", "word-right", "5", null },
        new[] { "after-broken", "aa $\\badx$,$+$^ bb", "word-left", "11", null }, new[] { "cell-after-broken", Head + "| $\\badx$,$+$^ | z |", "word-left", "10", null },
        new[] { "bold-sign", "a(**$x$**^ b", "word-left", "4", null }, new[] { "cell-bold-sign", Head + "| a(**$x$**^ b | z |", "word-left", "6", null }
    };
    static void FormulaArrows() {
        foreach (string[] item in FormulaSteps) {
            string caret = view == "basic" ? item[3] : item[4];
            if (caret == null) continue;
            RoutedCommand command = item[2] == "left" ? EditingCommands.MoveLeftByCharacter : item[2] == "right" ? EditingCommands.MoveRightByCharacter :
                item[2] == "word-left" ? EditingCommands.MoveLeftByWord : EditingCommands.MoveRightByWord;
            expectedCaret = int.Parse(caret, CultureInfo.InvariantCulture) + (item[0].StartsWith("cell", StringComparison.Ordinal) ? Head.Length : 0);
            Marked("formula-step." + item[0], "LF", item[2], item[1], 0, delegate(SourceEditor source) { command.Execute(null, source.TextArea); });
        }
    }
    // name, marked text, "left" or "right", caret afterwards
    static readonly string[][] PipeSteps = {
        new[] { "math", "aa $\\|^x\\|$ bb", "left", "5" }, new[] { "math", "aa $^\\|x\\|$ bb", "right", "5" },
        new[] { "text", "aa \\|^x bb", "left", "3" }, new[] { "text", "aa ^\\|x bb", "right", "5" }
    };
    static void EscapedPipes() {
        FormulaArrows();
        bool basic = view == "basic";
        if (basic) foreach (string[] item in FormulaEdges) {
            string press = item[2];
            expected = item[3];
            Marked("pipe.formula-" + item[0], "LF", press, item[1], 0, delegate(SourceEditor source) { Press(source, press); });
        }
        foreach (string[] item in PipeRows) {
            if (basic && item[0].Contains("math")) continue;
            string key = item[2];
            expected = item[3];
            Marked("pipe." + item[0], "LF", key, item[1], item[0].StartsWith("cell", StringComparison.Ordinal) ? 3 : 0, delegate(SourceEditor source) { Press(source, key); });
        }
        foreach (string[] item in PipeSteps) {
            if (basic && item[0] == "math") continue;
            RoutedCommand command = item[2] == "left" ? EditingCommands.MoveLeftByCharacter : EditingCommands.MoveRightByCharacter;
            expectedCaret = int.Parse(item[3], CultureInfo.InvariantCulture);
            Marked("pipe-step." + item[0], "LF", item[2], item[1], 0, delegate(SourceEditor source) { command.Execute(null, source.TextArea); });
        }
    }

    // name, marked row, action, row afterwards; one '^' in the result pins the caret, two pin the selection
    static readonly string[][] BreakEdits = {
        new[] { "slash", "| C:\\Users\\^ | x |", "enter", "| C:\\Users\\\\<br>^ | x |" }, new[] { "slashes", "| a\\\\^ | x |", "enter", "| a\\\\<br>^ | x |" },
        new[] { "slash-sel", "| a\\^b^c | x |", "enter", "| a\\\\<br>^c | x |" }, new[] { "slash-lines", "| a^ | x |", "commit:p\\\nq", "| ap\\\\<br>q^ | x |" },
        new[] { "slash-code-sel", "| `a\\^b` c^ | x |", "enter", "| `a\\^b` c^ | x |" }, new[] { "slash-code-sel", "| `a\\^b` c^ | x |", "paste:\nq", "| `a\\^b` c^ | x |" },
        new[] { "code-slash-lines", "| `a^b` | x |", "paste:C:\\\nfoo", "| `aC:\\`<br>`foo^b` | x |" },
        new[] { "code-space", "| `a`<br>`^ ` | x |", "bs", "| `a^ ` | x |" }, new[] { "code-space", "| ` ^`<br>`b` | x |", "del", "| ` ^b` | x |" },
        new[] { "code-slash-sel", "| `a^b^`<br>c | x |", "type:\\", "| `a\\^`<br>c | x |" }, new[] { "code-slash-sel", "| `a^b^`<br>c | x |", "paste-raw:C:\\", "| `aC:\\^`<br>c | x |" },
        new[] { "code", "| `a^b` | x |", "enter-bs", "| `a^b` | x |" }, new[] { "code", "| `a`<br>`^b` | x |", "bs", "| `a^b` | x |" },
        new[] { "code", "| `a^`<br>`b` | x |", "del", "| `a^b` | x |" }, new[] { "code-outside", "| `a`<br>^`b` | x |", "bs", "| `a^b` | x |" },
        new[] { "bold-code", "| **`a`**<br>**`^b`** | x |", "bs", "| **`a^b`** | x |" }, new[] { "bold-code", "| **`a^`**<br>**`b`** | x |", "del", "| **`a^b`** | x |" },
        new[] { "bold", "| x<br>**^b** | x |", "bs", "| x^**b** | x |" }, new[] { "bold-both", "| **a**<br>^**b** | x |", "bs", "| **a^b** | x |" }
    };
    static readonly string[][] BasicFormulaEdits = {
        new[] { "end", "| $p+q$^ | r |", "bs", "| ^ | r |" }, new[] { "start", "| ^$p+q$ | r |", "del", "| ^ | r |" },
        new[] { "end", "| $p+q$^ | r |", "wordbs", "| ^ | r |" }, new[] { "start", "| ^$p+q$ | r |", "worddel", "| ^ | r |" },
        new[] { "spaced-end", "| $p + q$^ | r |", "wordbs", "| ^ | r |" }, new[] { "spaced-start", "| ^$p + q$ | r |", "worddel", "| ^ | r |" },
        new[] { "mid-end", "| a $p+q$^ b | r |", "bs", "| a ^ b | r |" }, new[] { "mid-start", "| a ^$p+q$ b | r |", "del", "| a ^ b | r |" },
        new[] { "mid-end", "| a $p+q$^ b | r |", "wordbs", "| a ^ b | r |" }, new[] { "mid-start", "| a ^$p+q$ b | r |", "worddel", "| a ^ b | r |" },
        new[] { "escape", "| $\\|x\\|$^ | r |", "bs", "| ^ | r |" }, new[] { "open-row", "$p+q$^ | r", "bs", "| | r" }, new[] { "open-row", "$p+q$^ | r", "wordbs", "| | r" },
        new[] { "after-bold", "| **$x$**^ | r |", "bs", "| ^ | r |" }, new[] { "bold-end", "| **$x$^** | r |", "bs", "| ^ | r |" },
        new[] { "before-bold", "| ^**$x$** | r |", "del", "| ^ | r |" },
        new[] { "bold-end", "| **$p + q$^** | r |", "wordbs", "| ^ | r |" },
        new[] { "sel-start", "| ^$^p+q$ | r |", "bs", "| ^ | r |" }, new[] { "sel-start", "| ^$^p+q$ | r |", "del", "| ^ | r |" }, new[] { "sel-start", "| ^$^p+q$ | r |", "cut", "| ^ | r |" },
        new[] { "sel-inside", "| $p^+^q$ | r |", "bs", "| ^ | r |" }, new[] { "sel-escape", "| $x\\^|^$ | r |", "bs", "| ^ | r |" },
        new[] { "sel-end", "| a $p+^q$ b^ | r |", "bs", "| a  | r |" }, new[] { "sel-cells", "| a $p^+q$ | r^ |", "bs", "| a  |  |" },
        new[] { "sel-start", "| ^$^p+q$ | r |", "type:x", "| x^ | r |" }, new[] { "sel-start", "| ^$^p+q$ | r |", "paste:x", "| x^ | r |" },
        new[] { "sel-half", "| ^$p+^q$ | r |", "paste-raw:**b**", "| **b**^ | r |" }, new[] { "sel-half", "| ^$p+^q$ | r |", "paste-rich:bold x", "| **bold** x^ | r |" },
        new[] { "sel-tail", "| $p+^q$^ | r |", "paste-raw:**b**", "| **b**^ | r |" }, new[] { "sel-tail", "| $p+^q$^ | r |", "paste-rich:bold x", "| **bold** x^ | r |" },
        new[] { "sel-half", "| ^$p+^q$ | r |", "paste:*x*", "| \\*x\\*^ | r |" },
        new[] { "sel-start", "| ^$^p+q$ | r |", "enter", "| <br>^ | r |" }, new[] { "sel-start", "| ^$^p+q$ | r |", "enter-text", "| <br>^ | r |" },
        new[] { "sel-end", "| a $p+^q$ b^ | r |", "enter", "| a <br>^ | r |" }, new[] { "sel-cells", "| a $p^+q$ | r^ |", "enter", "| a <br>^ |  |" },
        new[] { "sel-refused", "| `a\\^b` $p^+q$ | r |", "enter", "| `a\\^b` $p^+q$ | r |" }, new[] { "sel-refused", "| `a\\^b` $p^+q$ | r |", "paste:\nq", "| `a\\^b` $p^+q$ | r |" },
        new[] { "sel-inside", "| $p+^q^$ | r |", "ime:가", "| 가^ | r |" }, new[] { "sel-inside", "| $p+^q^$ | r |", "hangul:가", "| 가^ | r |" }
    };
    // name, marked text, action, text afterwards; each runs inside a cell and in body text
    static readonly string[][] FormulaNeighbors = {
        new[] { "bold-tail", "**합계 $x$^**", "bs", "**합계** " }, new[] { "bold-tail-sel", "**합계 ^$x$^**", "del", "**합계** " },
        new[] { "bold-head", "**^$x$ 합계**", "del", " **합계**" }, new[] { "bold-head-sel", "**^$x$^ 합계**", "del", " **합계**" },
        new[] { "bold-both", "**a**$x$^**b**", "bs", "**a^b**" }, new[] { "bold-both-sel", "**a**^$x$^**b**", "del", "**a^b**" },
        new[] { "underscore", "_a_$x$^b", "bs", "*a*b" }, new[] { "underscore-sel", "_a_^$x$^b", "del", "*a*b" }
    };
    static readonly string[][] LiveFormulaEdits = {
        new[] { "end", "| $p+q$^ | r |", "bs", "| $p+q^ | r |" }, new[] { "start", "| ^$p+q$ | r |", "del", "| ^p+q$ | r |" },
        new[] { "sel-start", "| ^$^p+q$ | r |", "bs", "| ^p+q$ | r |" }
    };
    static void CellAct(SourceEditor source, string action) {
        int split = action.IndexOf(':');
        string kind = split < 0 ? action : action.Substring(0, split), value = split < 0 ? "" : action.Substring(split + 1);
        if (kind == "enter" || kind == "enter-bs") {
            PressEnter(source);
            if (kind == "enter") return;
            Pump();
            Press(source, "bs");
        } else if (kind == "enter-text") EditingCommands.EnterLineBreak.Execute(null, source.TextArea);
        else if (kind == "commit") Commit(source, value);
        else if (kind == "ime") CommitOverSelection(source, value);
        else if (kind == "hangul") {
            if (source.ClearSelectionForImeComposition() == MarkdownLivePreview.GuardOutcome.Refused) { outcome = "refused"; return; }
            Pump();
            if (source.SelectionLength > 0) CommitOverSelection(source, value);
            else Commit(source, value);
        } else if (kind == "keys" || kind == "del-keys") {
            if (kind == "del-keys") { Press(source, "del"); Pump(); }
            foreach (char key in value) { source.TextArea.PerformTextInput(key.ToString()); Pump(); }
        } else if (kind == "bold-key" || kind == "code-key") {
            Call("LiveInline", new[] { typeof(string) }, kind.Substring(0, 4));
            Pump();
            source.TextArea.PerformTextInput(value);
        } else if (kind.StartsWith("again-", StringComparison.Ordinal)) {
            for (int press = 0; press < 2; press++) { ToggleStyle(kind.Substring(6)); Pump(); }
            source.TextArea.PerformTextInput(value);
        } else if (kind.StartsWith("off-", StringComparison.Ordinal)) {
            ToggleStyle(kind.Substring(4));
            Pump();
            source.TextArea.PerformTextInput(value);
        } else if (kind == "commits") {
            foreach (string part in value.Split('|')) { Commit(source, part); Pump(); }
        } else if (kind == "type") source.TextArea.PerformTextInput(value);
        else if (kind.StartsWith("paste", StringComparison.Ordinal)) Paste(TextData(value, kind == "paste-rich" ? BoldHtml : null), kind == "paste");
        else if (kind == "cut") PressCut(source);
        else Press(source, kind);
    }
    static void ToggleStyle(string style) {
        if (style == "underline") Call("LiveUnderline", Type.EmptyTypes);
        else if (style == "sup") Call("LiveScript", new[] { typeof(bool) }, true);
        else Call("LiveInline", new[] { typeof(string) }, style);
    }
    static void CommitOverSelection(SourceEditor source, string value) {
        var selection = source.TextArea.Selection;
        int landed;
        if (!source.TryInsertCommittedText(source.CaretOffset, value, out landed, selection.SurroundingSegment, selection, source.Document.Version)) outcome = "refused";
    }
    static void PressEnter(SourceEditor source) {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        source.TextArea.RaiseEvent(args);
        if (!args.Handled) EditingCommands.EnterParagraphBreak.Execute(null, source.TextArea);
    }
    static void EditRow(string section, string[] item, string newline, string front, string back, int row) {
        string action = item[2], result = (front + item[3] + back).Replace("\n", Break(newline));
        int split = action.IndexOf(':');
        expected = result.Replace("^", "");
        int first = result.IndexOf('^'), second = first < 0 ? -1 : result.IndexOf('^', first + 1);
        if (second < 0) expectedCaret = first;
        else expectedSelection = new[] { first, second - first - 1 };
        bool changed = item[1].Replace("^", "") != item[3].Replace("^", "");
        singleUndo = changed && !action.StartsWith("hangul", StringComparison.Ordinal) && !action.StartsWith("keys", StringComparison.Ordinal) && !action.StartsWith("commits", StringComparison.Ordinal) && !action.StartsWith("del-keys", StringComparison.Ordinal);
        expectedNotice = !changed && action.StartsWith("paste", StringComparison.Ordinal);
        Marked(section + "." + item[0], newline, split < 0 ? action : action.Substring(0, split), front + item[1] + back, row,
            delegate(SourceEditor source) { CellAct(source, action); });
    }
    static void CellEdits() {
        foreach (string newline in new[] { "LF", "CRLF" }) {
            foreach (string[] item in BreakEdits) EditRow("cell-break", item, newline, Head, "\n| 1 | 2 |", 3);
            foreach (string[] item in view == "basic" ? BasicFormulaEdits : LiveFormulaEdits) EditRow("cell-formula", item, newline, Head, "\n| 1 | 2 |", 3);
            if (view == "basic") {
                foreach (string[] item in FormulaNeighbors) {
                    EditRow("cell-formula-near", item, newline, Head + "| ", " | r |\n| 1 | 2 |", 3);
                    EditRow("body-formula-near", item, newline, "aa ", " bb\ncc", 0);
                }
                EditRow("cell-formula", new[] { "sel-below", "| a $p^+q$ | r |\n| 1 | 2 |\n\nbb^cc", "enter", "| a <br>^ |  |\n|  |  |\ncc" }, newline, Head, "", 3);
            }
        }
        if (view == "basic") {
            EditRow("body-formula", new[] { "after-bold", "**$x$**^", "bs", "^" }, "LF", "aa ", " bb", 0);
            EditRow("body-formula", new[] { "bold-end", "**$x$^**", "bs", "^" }, "LF", "aa ", " bb", 0);
            EditRow("body-formula", new[] { "before-bold", "^**$x$**", "del", "^" }, "LF", "", "", 0);
            EditRow("body-formula", new[] { "nested", "^<ins>**$x$**</ins >", "del", "^" }, "LF", "aa ", " bb", 0);
            EditRow("body-formula", new[] { "bold-more", "^**$x$ab**", "del", "**ab**" }, "LF", "aa ", " bb", 0);
        } else {
            EditRow("body-formula", new[] { "before-bold", "^**$x$**", "del", "^*$x$**" }, "LF", "", "", 0);
        }
        foreach (string[] item in new[] {
            new[] { "slash-break", "| foo | x |", "p\\\nq", "| p\\\\<br>q | x |" }, new[] { "slash-break-code", "| `a\\foo` | x |", "\nq", "| `a\\foo` | x |" }
        }) foreach (bool all in new[] { false, true }) {
            string value = item[2];
            bool every = all;
            expected = Head + item[3];
            expectedNotice = !all && item[1] == item[3];
            Marked("cell-replace." + item[0], "LF", all ? "all" : "one", "^" + Head + item[1], 3, delegate(SourceEditor source) {
                searchOpen = true;
                int found = window.HtmlProbeSearchMatchCount("foo", false);
                if (found != 1) Fail(current, "search found " + found + " matches");
                if (every) window.HtmlProbeReplaceAll("foo", value, false);
                else window.HtmlProbeReplaceOne("foo", value, false);
            });
        }
    }
    const string FrameOpen = "<p align=\"center\">", FrameLeft = FrameOpen + "^</p>";
    const string SummaryOpen = "<details><summary>", SummaryRest = "</summary>\nxx\n</details>";
    static readonly string[][] FrameEdits = {
        new[] { "p-formula", FrameOpen + "$x$^</p>", "bs", FrameLeft }, new[] { "p-formula", FrameOpen + "^$x$</p>", "del", FrameLeft },
        new[] { "p-text", FrameOpen + "^abc^</p>", "del", FrameLeft }, new[] { "p-text", FrameOpen + "^abc^</p>", "bs", FrameLeft },
        new[] { "p-text", FrameOpen + "^abc^</p>", "cut", FrameLeft }, new[] { "p-text", FrameOpen + "abc^</p>", "wordbs", FrameLeft },
        new[] { "p-bold", FrameOpen + "**a**^</p>", "bs", FrameLeft }, new[] { "p-underline", FrameOpen + "<u>^abc^</u></p>", "del", FrameLeft },
        new[] { "p-text", FrameOpen + "^abc^</p>", "hangul:가", FrameOpen + "가^</p>" }, new[] { "p-text", FrameOpen + "^abc^</p>", "ime:가", FrameOpen + "가^</p>" },
        new[] { "center", "<center>^abc^</center>", "del", "<center>^</center>" }, new[] { "h2", "<h2>^abc^</h2>", "del", "<h2>^</h2>" },
        new[] { "blockquote", "<blockquote>^abc^</blockquote>", "del", "<blockquote>^</blockquote>" },
        new[] { "li", "<ul>\n<li>^abc^</li>\n</ul>", "del", "<ul>\n<li>^</li>\n</ul>" }, new[] { "dd", "<dl>\n<dd>^abc^</dd>\n</dl>", "del", "<dl>\n<dd>^</dd>\n</dl>" },
        new[] { "dt", "<dl>\n<dt>^abc^</dt>\n</dl>", "del", "<dl>\n<dt>^</dt>\n</dl>" }, new[] { "figcaption", "<figcaption>^abc^</figcaption>", "del", "<figcaption>^</figcaption>" },
        new[] { "summary", SummaryOpen + "^abc^" + SummaryRest, "del", SummaryOpen + "^" + SummaryRest }, new[] { "summary", SummaryOpen + "^abc^" + SummaryRest, "cut", SummaryOpen + "^" + SummaryRest },
        new[] { "summary-one", SummaryOpen + "a^" + SummaryRest, "bs", SummaryOpen + "^" + SummaryRest }, new[] { "summary", SummaryOpen + "abc^" + SummaryRest, "wordbs", SummaryOpen + "^" + SummaryRest },
        new[] { "summary-bold", SummaryOpen + "**a**^" + SummaryRest, "bs", SummaryOpen + "^" + SummaryRest }, new[] { "summary", SummaryOpen + "^abc^" + SummaryRest, "hangul:가", SummaryOpen + "가^" + SummaryRest },
        new[] { "summary-empty", SummaryOpen + "^" + SummaryRest, "type:b", SummaryOpen + "b^" + SummaryRest },
        new[] { "summary-line", "<details>\n<summary>^abc^" + SummaryRest, "del", "<details>\n<summary>^" + SummaryRest },
        new[] { "p-empty", FrameLeft, "bs", "^" }, new[] { "p-empty", FrameLeft, "del", "^" }, new[] { "p-empty", FrameLeft, "wordbs", "^" }, new[] { "p-empty", FrameLeft, "worddel", "^" },
        new[] { "h2-empty", "<h2>^</h2>", "bs", "^" }, new[] { "h2-start", "<h2>^abc</h2>", "bs", "^abc" }, new[] { "h2-start", "<h2>^abc</h2>", "wordbs", "^abc" }, new[] { "h2-word", "<h2>^abc</h2>", "worddel", "<h2>^</h2>" }, new[] { "figcaption-empty", "<figcaption>^</figcaption>", "bs", "^" },
        new[] { "li-empty", "<ul>\n<li>^</li>\n</ul>", "bs", "<ul>\n^\n</ul>" }, new[] { "p-word", FrameOpen + "^abc</p>", "worddel", FrameLeft },
        new[] { "p-tail", FrameOpen + "^abc</p>^", "del", FrameLeft }, new[] { "p-tail", FrameOpen + "^abc</p>^", "bs", FrameLeft }, new[] { "p-tail", FrameOpen + "^abc</p>^", "cut", FrameLeft },
        new[] { "p-tail", FrameOpen + "^abc</p>^", "type:x", FrameOpen + "x^</p>" }, new[] { "p-tail", FrameOpen + "^abc</p>^", "paste:x", FrameOpen + "x^</p>" }, new[] { "p-tail", FrameOpen + "^abc</p>^", "paste-raw:**b**", FrameOpen + "**b**^</p>" },
        new[] { "p-tail", FrameOpen + "^abc</p>^", "hangul:가", FrameOpen + "가^</p>" }, new[] { "p-tail", FrameOpen + "^abc</p>^", "ime:가", FrameOpen + "가^</p>" },
        new[] { "p-tail-part", FrameOpen + "a^bc</p>^", "del", FrameOpen + "a^</p>" }, new[] { "p-tail-bold", FrameOpen + "^**abc**</p>^", "del", FrameLeft },
        new[] { "p-head-part", "^" + FrameOpen + "ab^c</p>", "del", FrameOpen + "^c</p>" }, new[] { "p-whole", "^" + FrameOpen + "abc</p>^", "del", "^" },
        new[] { "h2-tail", "<h2>^abc</h2>^", "del", "<h2>^</h2>" }, new[] { "li-tail", "<ul>\n<li>^abc</li>^\n</ul>", "del", "<ul>\n<li>^</li>\n</ul>" },
        new[] { "summary-tail", SummaryOpen + "^abc</summary>^\nxx\n</details>", "del", SummaryOpen + "^" + SummaryRest },
        new[] { "summary-tail", SummaryOpen + "^abc</summary>^\nxx\n</details>", "hangul:가", SummaryOpen + "가^" + SummaryRest },
        new[] { "summary-word", SummaryOpen + "^abc" + SummaryRest, "worddel", SummaryOpen + "^" + SummaryRest },
        new[] { "pre-empty", "<pre>^</pre>", "bs", "^" }, new[] { "pre-tail", "<pre>^abc</pre>^", "del", "<pre>^</pre>" },
        new[] { "li-end", "<ul>\n<li>abc</li>^\n</ul>", "type:x", "<ul>\n<li>abcx^</li>\n</ul>" }, new[] { "li-end", "<ul>\n<li>abc</li>^\n</ul>", "commit:가", "<ul>\n<li>abc가^</li>\n</ul>" },
        new[] { "li-end", "<ul>\n<li>abc</li>^\n</ul>", "paste:x", "<ul>\n<li>abcx^</li>\n</ul>" }, new[] { "li-empty-end", "<ul>\n<li></li>^\n</ul>", "type:x", "<ul>\n<li>x^</li>\n</ul>" },
        new[] { "ol-end", "<ol>\n<li>abc</li>^\n</ol>", "type:x", "<ol>\n<li>abcx^</li>\n</ol>" }, new[] { "dd-end", "<dl>\n<dd>abc</dd>^\n</dl>", "type:x", "<dl>\n<dd>abcx^</dd>\n</dl>" },
        new[] { "p-end", FrameOpen + "abc</p>^", "type:x", FrameOpen + "abcx^</p>" },
        new[] { "p-end", FrameOpen + "abc</p>^", "bs", FrameOpen + "ab^</p>" }, new[] { "h2-end", "<h2>abc</h2>^", "bs", "<h2>ab^</h2>" }, new[] { "pre-end", "<pre>abc</pre>^", "bs", "<pre>ab^</pre>" },
        new[] { "p-end-bold", FrameOpen + "**abc**</p>^", "bs", FrameOpen + "**ab^**</p>" }, new[] { "p-end-one", FrameOpen + "a</p>^", "bs", FrameLeft },
        new[] { "li-end", "<ul>\n<li>abc</li>^\n</ul>", "bs", "<ul>\n<li>ab^</li>\n</ul>" }, new[] { "li-end-words", "<ul>\n<li>abc def</li>^\n</ul>", "wordbs", "<ul>\n<li>abc ^</li>\n</ul>" },
        new[] { "dd-end", "<dl>\n<dd>abc</dd>^\n</dl>", "bs", "<dl>\n<dd>ab^</dd>\n</dl>" }, new[] { "li-inner-end", "<ul>\n<li>abc^</li>\n</ul>", "del", "<ul>\n<li>abc</li>^\n</ul>" },
        new[] { "summary-end", SummaryOpen + "abc</summary>^\nxx\n</details>", "bs", SummaryOpen + "ab^" + SummaryRest },
        new[] { "li-indent", "<ul>\n  <li>^abc</li>\n</ul>", "bs", "<ul>\n  ^abc\n</ul>" }, new[] { "li-indent-empty", "<ul>\n  <li>^</li>\n</ul>", "bs", "<ul>\n  ^\n</ul>" },
        new[] { "li-indent-empty", "<ul>\n  <li>^</li>\n</ul>", "wordbs", "<ul>\n  ^\n</ul>" }, new[] { "dd-indent-empty", "<dl>\n  <dd>^</dd>\n</dl>", "bs", "<dl>\n  ^\n</dl>" },
        new[] { "li-indent-tail", "<ul>\n  <li>^abc</li>^\n</ul>", "del", "<ul>\n  <li>^</li>\n</ul>" }, new[] { "h2-indent", "  <h2>^abc</h2>", "bs", "  ^abc" },
        new[] { "h2-indent-space", "^  ^<h2>abc</h2>", "del", "<h2>^abc</h2>" }, new[] { "pre-start", "<pre>^abc</pre>", "wordbs", "^abc" }, new[] { "pre-empty", "<pre>^</pre>", "wordbs", "^" },
        new[] { "pre-word", "<pre>abc ^def</pre>", "worddel", "<pre>abc ^</pre>" }, new[] { "pre-words", "<pre>abc def^</pre>", "wordbs", "<pre>abc ^</pre>" },
        new[] { "li-lines", "<ul>\n<li>Keep ^red</li>\n<li>\n<pre>blue</pre>^\n</li>\n</ul>", "del", "<ul>\n<li>Keep ^\n</li>\n</ul>" },
        new[] { "h2-lines", "<h2>Keep ^red</h2>\n\n<pre>blue</pre>^", "del", "<h2>Keep ^" },
        new[] { "h2-join", "<h2>abc^</h2>\ndef", "del", "<h2>abc</h2>^\ndef" }, new[] { "h2-join", "<h2>abc^</h2>\ndef", "worddel", "<h2>abc</h2>^\ndef" },
        new[] { "h2-join", "<h2>abc</h2>\n^def", "bs", "<h2>abc</h2>\n^def" }, new[] { "h2-join-above", "abc^\n<h2>def</h2>", "del", "abc^\n<h2>def</h2>" },
        new[] { "p-join", FrameOpen + "abc^</p>\ndef", "del", FrameOpen + "abc</p>^\ndef" }, new[] { "li-join", "<ul>\n<li>abc^</li>\n<li>def</li>\n</ul>", "del", "<ul>\n<li>abc</li>^\n<li>def</li>\n</ul>" },
        new[] { "h2-join-blank", "<h2>abc^</h2>\n\ndef", "del", "<h2>abc</h2>^\ndef" }, new[] { "h2-join-blank", "<h2>abc</h2>\n^\ndef", "bs", "<h2>abc</h2>^\ndef" },
        new[] { "h2-above-fence", "<h2>abc</h2>^\n```\ndef\n```", "del", "<h2>abc</h2>^\ndef" }, new[] { "h2-above-table", "<h2>abc</h2>^\n| A | B |\n|---|---|\n| x | y |", "del", "<h2>abc</h2>\n| ^A | B |\n|---|---|\n| x | y |" },
        new[] { "li-join-then", "<ul>\n<li>abc^</li>\n<li>def</li>\n</ul>", "del-keys: d", "<ul>\n<li>abc d^</li>\n<li>def</li>\n</ul>" },
        new[] { "summary-end-space", SummaryOpen + "abc</summary>^\nxx\n</details>", "keys: d", SummaryOpen + "abc d^" + SummaryRest },
        new[] { "atx-closed", "# ^abc^ #", "del", "# " }
    };
    // name, line opening, line closing
    static readonly string[][] FrameHosts = {
        new[] { "li", "<ul>\n<li>", "</li>\n</ul>" }, new[] { "dd", "<dl>\n<dd>", "</dd>\n</dl>" }, new[] { "p", FrameOpen, "</p>" }, new[] { "h2", "<h2>", "</h2>" }
    };
    // name, action, text afterwards
    static readonly string[][] FrameTyping = {
        new[] { "bold", "keys:**abc**d", "**abc**d" }, new[] { "bold-space", "keys:**abc** d", "**abc** d" }, new[] { "italic", "keys:*abc*d", "*abc*d" },
        new[] { "strike", "keys:~~abc~~d", "~~abc~~d" }, new[] { "highlight", "keys:==abc==d", "==abc==d" }, new[] { "code", "keys:`abc`d", "`abc`d" }, new[] { "code-space", "keys:`abc` d", "`abc` d" },
        new[] { "bold", "commits:**abc**|가", "**abc**가" }, new[] { "code", "commits:`abc`|가", "`abc`가" }
    };
    // name, action behind the closing tag, text before, text afterwards
    static readonly string[][] FrameTails = {
        new[] { "space", "keys: d", "abc", "abc d^" }, new[] { "space-bold", "keys: d", "**abc**", "**abc** d^" }, new[] { "space-code", "keys: d", "`abc`", "`abc` d^" },
        new[] { "space", "commits: |가", "abc", "abc 가^" }, new[] { "bold", "bold-key:x", "abc", "abc**x^**" },
        new[] { "bold-off", "bold-key:d", "**abc**", "**abc**d^" }
    };
    // style, opening, closing
    static readonly string[][] FrameStyles = {
        new[] { "bold", "**", "**" }, new[] { "italic", "*", "*" }, new[] { "strike", "~~", "~~" }, new[] { "highlight", "==", "==" }, new[] { "underline", "<ins>", "</ins>" }, new[] { "sup", "<sup>", "</sup>" }
    };
    static void FrameToggleRows() {
        var hosts = new List<string[]>(FrameHosts) { new[] { "plain", "", "" }, new[] { "center", "<center>", "</center>" }, new[] { "dt", "<dl>\n<dt>", "</dt>\n</dl>" }, new[] { "figcaption", "<figcaption>", "</figcaption>" } };
        foreach (string[] host in hosts) foreach (string[] style in FrameStyles) {
            string open = host[1] + style[1] + "abc", close = style[2] + host[2];
            string[][] rows = {
                new[] { "in", open + "^" + close, "off-", open + style[2] + "x^" + host[2] }, new[] { "in", open + "^" + close, "again-", open + "x^" + close },
                new[] { "after", open + style[2] + "^" + host[2], "off-", open + style[2] + "x^" + host[2] }, new[] { "after", open + style[2] + "^" + host[2], "again-", open + "x^" + close }
            };
            if (host[0] == "plain") foreach (string list in new[] { "", "<ul><li>a</li>\n" }) {
                string item = list + "<li>" + style[1] + "abc" + style[2];
                EditRow("plain-item", new[] { style[0] + "-" + list.Length, item + "</li>^", "off-" + style[0] + ":x", item + "x^</li>" }, "LF", "aa\n\n", "\n\nbb", 0);
            }
            foreach (string[] row in rows)
                EditRow("frame-toggle", new[] { host[0] + "-" + style[0] + "-" + row[0], row[1], row[2] + style[0] + ":x", row[3] }, "LF", "aa\n\n", "\n\nbb", 0);
        }
    }
    const string FrameGrid = "| A | B |\n| --- | --- |\n| 1 | 2 |\n";
    // Marked text and action; the result is what 2.9.0 does
    static readonly string[][] PlainBlocks = {
        new[] { "split", "<p>ab^cd</p>", "enter", "<p>ab</p>\n<p>^cd</p>" }, new[] { "split", "<div>ab^cd</div>", "enter", "<div>ab</div>\n<div>^cd</div>" },
        new[] { "split-text", "<p>ab^cd</p>", "enter-text", "<p>ab</p>\n<p>^cd</p>" }, new[] { "split-bold", "<p>a **b^c** d</p>", "enter", "<p>a **b**</p>\n<p>**^c** d</p>" },
        new[] { "split-class", "<p class=\"x\">ab^cd</p>", "enter", "<p class=\"x\">ab</p>\n<p class=\"x\">^cd</p>" },
        new[] { "split-paste", "<p>ab^cd</p>", "paste:x\ny", "<p>abx</p>\n<p>y^cd</p>" },
        new[] { "table-row", FrameGrid + "<p>a | b^</p>", "type:x", FrameGrid + "<p>a | bx^</p>" }, new[] { "table-row", FrameGrid + "<p>a^ | b</p>", "bs", FrameGrid + "<p>^ | b</p>" }
    };
    static readonly string[][] PlainJoins = {
        new[] { "rejoin", "<p>ab</p>\n<p>^cd</p>", "bs", "<p>ab</p>^<p>cd</p>" }, new[] { "rejoin", "<div>ab</div>\n<div>^cd</div>", "bs", "<div>ab</div>^<div>cd</div>" },
        new[] { "join", "<p>ab^</p>\n<p>cd</p>", "del", "<p>ab</p>^<p>cd</p>" }, new[] { "join-above", "above\n<p>^abc</p>", "bs", "above^<p>abc</p>" }
    };
    static void FrameEditRows() {
        FrameToggleRows();
        foreach (string[] item in PlainBlocks) EditRow("plain-block", new[] { item[0] + "-" + item[1].Length, item[1], item[2], item[3] }, "LF", "aa\n\n", "\n\nbb", 0);
        EditRow("plain-tail", new[] { "bold-off", "**abc**^", "bold-key:d", "**abc**d^" }, "LF", "aa\n\n", "\n\nbb", 0);
        EditRow("plain-tail", new[] { "code-off", "`abc`^", "code-key:d", view == "basic" ? "`abcd^`" : "`abc`d^" }, "LF", "aa\n\n", "\n\nbb", 0);
        foreach (string[] host in FrameHosts) foreach (string[] item in FrameTyping)
            EditRow("frame-typing", new[] { host[0] + "-" + item[0], host[1] + "^" + host[2], item[1], host[1] + item[2] + "^" + host[2] }, "LF", "aa\n\n", "\n\nbb", 0);
        if (view != "basic") return;
        foreach (string[] item in PlainJoins) EditRow("plain-block", new[] { item[0] + "-" + item[1].Length, item[1], item[2], item[3] }, "LF", "aa\n\n", "\n\nbb", 0);
        foreach (string[] host in FrameHosts) foreach (string[] item in FrameTails) {
            int tag = host[2].IndexOf('>') + 1;
            EditRow("frame-tail", new[] { host[0] + "-" + item[0], host[1] + item[2] + host[2].Insert(tag, "^"), item[1], host[1] + item[3] + host[2] }, "LF", "aa\n\n", "\n\nbb", 0);
        }
        foreach (string[] item in FrameEdits) EditRow("frame", item, "LF", "aa\n\n", "\n\nbb", 0);
        expected = "aa\n\n" + FrameOpen + "</p>\n\nbbabc";
        singleUndo = true;
        Action<SourceEditor> dropAtEnd = delegate(SourceEditor source) {
            source.NoteDragSource();
            if (!window.MoveSelectionTo(source.Document.TextLength)) outcome = "refused";
        };
        Marked("frame.p-text", "LF", "drop", "aa\n\n" + FrameOpen + "^abc^</p>\n\nbb", 0, dropAtEnd);
        foreach (string tag in new[] { "p", "div" }) {
            expected = "aa\n\n\n\nbb\n<" + tag + ">abc</" + tag + ">";
            singleUndo = true;
            Marked("plain-block." + tag, "LF", "drop", "aa\n\n<" + tag + ">^abc^</" + tag + ">\n\nbb", 0, dropAtEnd);
        }
    }
    // name, marked text, live result, basic result
    static readonly string[][] MarkerRowTexts = {
        new[] { "dashes", "Title\n--^--^-\n\nbb", "Title\n---\n\nbb", "Title\n\n\nbb" }, new[] { "equals", "Title\n==^==^=\n\nbb", "Title\n===\n\nbb", "Title\n\n\nbb" },
        new[] { "title-into-underline", "Ti^tle\n--^---\n\nbb", "Ti---\n\nbb", "Ti\n\nbb" }, new[] { "toc", "aa\n\n[T^O^C]\n\nbb", "aa\n\n[TC]\n\nbb", "aa\n\n[TC]\n\nbb" }
    };
    // name, text before the block, opening, closing, text below
    static readonly string[][] SweepHosts = {
        new[] { "p", "", FrameOpen, "</p>", "\ndef" }, new[] { "h2", "", "<h2>", "</h2>", "\ndef" }, new[] { "li", "<ul>\n", "<li>", "</li>", "\n<li>def</li>\n</ul>" },
        new[] { "li-indent", "<ul>\n", "  <li>", "</li>", "\n<li>def</li>\n</ul>" }, new[] { "dd", "<dl>\n", "<dd>", "</dd>", "\n<dd>def</dd>\n</dl>" },
        new[] { "center", "", "<center>", "</center>", "\ndef" }, new[] { "summary", "", SummaryOpen, "</summary>", "\ndef\n</details>" }, new[] { "pre", "", "<pre>", "</pre>", "\ndef" }
    };
    static readonly string[] SweepTexts = { "", "abc", "**abc**", "`abc`", "<u>abc</u>", "ab **c**", "ab cd" };
    static readonly string[] SweepCaretActs = { "bs", "del", "wordbs", "worddel", "keys:x", "keys: x", "commit:가", "commits: |가", "paste:x", "paste-raw:**x**", "bold-key:x" };
    static readonly string[] SweepRangeActs = { "del", "cut", "type:x", "hangul:가", "paste:x" };
    static string Letters(string text) {
        string plain = Regex.Replace(text, "</?[a-zA-Z][^>]*>", "");
        var kept = new StringBuilder();
        foreach (char c in plain) if (Char.IsLetterOrDigit(c)) kept.Append(c);
        return kept.ToString();
    }
    static string FrameVerdict(string result, string open, string close) {
        string tag = open.Trim();
        int opens = Regex.Matches(result, Regex.Escape(tag)).Count, closes = Regex.Matches(result, Regex.Escape(close)).Count;
        if (opens != closes) return "tags " + opens + "/" + closes;
        foreach (string line in result.Split('\n')) {
            string row = line.Trim();
            if (row.IndexOf(tag, StringComparison.Ordinal) >= 0 && (!row.StartsWith(tag, StringComparison.Ordinal) || !row.EndsWith(close, StringComparison.Ordinal))) return "text outside the tags";
        }
        return null;
    }
    static void SweepRow(string[] host, int content, int start, int length, string action) {
        string open = host[2], close = host[3], text = SweepTexts[content], front = "aa\n\n" + host[1] + open, back = close + host[4] + "\n\nbb";
        string full = front + text + back, typed = action.IndexOf('x') > 0 && action.IndexOf(':') > 0 ? "x" : action.IndexOf('가') > 0 ? "가" : "";
        string head = Letters(full.Substring(0, start)), tail = Letters(full.Substring(start + length)), all = Letters(full);
        bool range = length > 0, one = action == "bs" || action == "del";
        bool wholeSummary = host[0] == "summary" && start == 4 && length > 0;
        judge = delegate(string result) {
            if (wholeSummary && result == full) return null;
            string frame = FrameVerdict(result, open, close), left = Letters(result);
            if (frame != null) return frame;
            if (range) return left == head + typed + tail ? null : "letters " + left + " expected " + head + typed + tail;
            if (typed.Length > 0) return left.Replace(typed, "") == all && left.Length == all.Length + typed.Length ? null : "letters " + left;
            int lost = all.Length - left.Length;
            string edge = "def" + (host[4].EndsWith("bb", StringComparison.Ordinal) ? "" : "bb");
            return lost < 0 || (one && lost > 1) || !left.StartsWith("aa", StringComparison.Ordinal) || !left.EndsWith(edge, StringComparison.Ordinal) ? "letters " + left : null;
        };
        int split = action.IndexOf(':');
        Case("frame-sweep." + host[0] + "." + content + "." + start + "-" + length + "." + action.Substring(split + 1).Replace(' ', '_').Replace('\n', '/'), "LF", split < 0 ? action : action.Substring(0, split),
            full, start, length, 0, delegate(SourceEditor source) { CellAct(source, action); });
    }
    static void FrameLive() {
        foreach (string[] host in SweepHosts) for (int content = 0; content < SweepTexts.Length; content++) {
            string text = SweepTexts[content], front = "aa\n\n" + host[1] + host[2], full = front + text + host[3] + host[4] + "\n\nbb";
            int body = front.Length, end = body + text.Length, behind = end + host[3].Length;
            var stops = new List<int> { behind };
            if (text.IndexOfAny(new[] { '*', '`', '<' }) < 0) for (int at = body; at <= end; at++) stops.Add(at);
            foreach (int at in stops) foreach (string[] act in new[] { new[] { "type:x", "x" }, new[] { "keys: x", " x" }, new[] { "commit:가", "가" }, new[] { "keys:</x>", "</x>" } }) {
                string action = act[0];
                expected = full.Insert(at, act[1]);
                expectedCaret = at + act[1].Length;
                Case("frame-live." + host[0] + "." + content + "." + at + "." + act[1].Replace(' ', '_'), "LF", action.Substring(0, action.IndexOf(':')), full, at, 0, 0,
                    delegate(SourceEditor source) { CellAct(source, action); });
            }
        }
    }
    static void FrameSweep() {
        foreach (string[] host in SweepHosts) for (int content = 0; content < SweepTexts.Length; content++) {
            string text = SweepTexts[content];
            if (host[0] == "pre" && content == 4) continue;
            int line = 4 + host[1].Length, body = line + host[2].Length, end = body + text.Length;
            var stops = new List<int> { line };
            for (int at = body; at <= end; at++) {
                int tag = text.IndexOf("<u>", StringComparison.Ordinal), shut = text.IndexOf("</u>", StringComparison.Ordinal), rel = at - body;
                if (tag >= 0 && (rel > tag && rel < tag + 3 || rel > shut && rel < shut + 4)) continue;
                stops.Add(at);
            }
            stops.Add(end + host[3].Length);
            foreach (int at in stops) foreach (string action in SweepCaretActs) SweepRow(host, content, at, 0, action);
            var ends = new List<int> { end, end + host[3].Length };
            if (text.StartsWith("**", StringComparison.Ordinal) && host[0] != "pre") ends.Add(end - 2);
            if (text.StartsWith("`", StringComparison.Ordinal) && host[0] != "pre") ends.Add(end - 1);
            foreach (int at in ends) SweepRow(host, content, at, 0, "paste:\nx");
            if (content > 0) { ends.Add(line); ends.Add(body); }
            foreach (int at in ends) foreach (string action in new[] { "enter", "enter-text" }) SweepRow(host, content, at, 0, action);
            if (host[0] == "dd" || host[0] == "center" || content == 5) continue;
            for (int i = 0; i < stops.Count; i++) for (int j = i + 1; j < stops.Count; j++)
                foreach (string action in SweepRangeActs) SweepRow(host, content, stops[i], stops[j] - stops[i], action);
        }
    }
    static void MarkerRows() {
        foreach (string[] item in MarkerRowTexts) foreach (string key in new[] { "bs", "del", "cut" }) {
            string press = key;
            expected = view == "live" ? item[2] : item[3];
            Marked("marker-row." + item[0], "LF", key, item[1], 0, delegate(SourceEditor source) { if (press == "cut") PressCut(source); else Press(source, press); });
        }
    }

    // name, marked cell row, commit, marker ended at the caret, basic result, live result; a null result means the commit is refused
    static readonly string[][] SpanCommits = {
        new[] { "code-slash-pipe", "| `foo\\`^ | z |", "|", "", null, "| `foo\\`\\| | z |" },
        new[] { "bold-slash-pipe", "| **foo\\\\**^ | z |", "|", "", "| **foo\\\\\\|** | z |", "| **foo\\\\\\|** | z |" },
        new[] { "partial-pipe", "| **`foo\\`**^ | z |", "|", "`", "| **`foo\\`\\|** | z |", "| **`foo\\`\\|** | z |" },
        new[] { "code-slash-once", "|`a`^|z|", "\\", "", "|`a\\`|z|", "|`a`\\\\|z|" },
        new[] { "plain-slash-once", "|a^|z|", "\\", "", "|a\\\\|z|", "|a\\\\|z|" },
        new[] { "code-newline", "| `a`^ | z |", "p\nq", "", "| `ap<br>q` | z |", "| `a`p<br>q | z |" }
    };
    static void CommitsInSpan() {
        foreach (string[] item in SpanCommits) {
            string value = item[2], ended = item[3], result = view == "basic" ? item[4] : item[5];
            bool refused = result == null;
            expected = Head + (result ?? item[1].Replace("^", ""));
            expectedNotice = refused;
            singleUndo = !refused;
            Marked("span." + item[0], "LF", "commit", Head + item[1], 3, delegate(SourceEditor source) {
                if (ended.Length > 0) window.HtmlProbeSession.NoteStyleEnded(source.CaretOffset, ended);
                Commit(source, value);
                if (refused != (outcome == "refused")) throw new InvalidOperationException("outcome " + (outcome ?? "applied"));
            });
        }
        foreach (string method in new[] { "input", "commit" }) {
            ClosingInput("end-bold", method, "***a***^", "**", "가", "***a**가^*", false);
            ClosingInput("end-italic", method, "***a***^", "*", "가", "***a*가^**", false);
            ClosingInput("repair", method, "_a_^", "*", "x", "*a*x^", false);
            if (view == "live") ClosingInput("end-italic-pipe", method, Head + "| [_a_^] | z |\n\n[_a_]: /u", "*", "|",
                Head + "| [_a_\\|^][_a_] | z |\n\n[_a_]: /u", false);
            ClosingInput("end-underline", method, "<ins>**a**</ins >^", "</ins>", "가", "<ins>**a**</ins >**가^**", false);
            foreach (string value in new[] { "|", "\\" }) {
                string kind = value == "|" ? "pipe" : "slash", escaped = "\\" + value;
                ClosingInput("partial-" + kind, method, Head + "| **`a`**^ | z |", "`", value, Head + "| **`a`" + escaped + "^** | z |", false);
                ClosingInput("pending-" + kind, method, Head + "| **a^** b | z |", "", value,
                    Head + "| **a " + escaped + (view == "basic" ? "**^" : "^**") + " b | z |", true);
            }
        }
    }
    static void ClosingInput(string name, string method, string marked, string ended, string value, string result, bool pending) {
        expected = result.Replace("^", "");
        expectedCaret = result.IndexOf('^');
        singleUndo = !pending;
        Marked("closing." + name, "LF", method, marked, marked.StartsWith(Head, StringComparison.Ordinal) ? 3 : 0, delegate(SourceEditor source) {
            if (ended.Length > 0) window.HtmlProbeSession.NoteStyleEnded(source.CaretOffset, ended);
            if (pending) source.TextArea.PerformTextInput(" ");
            if (method == "commit") Commit(source, value);
            else source.TextArea.PerformTextInput(value);
        });
    }

    static readonly string[][] ArmedStyles = {
        new[] { "bold", "**", "**", "**" }, new[] { "italic", "*", "*", "*" }, new[] { "colour", "<span style=\"color:#ff0000\">", "</span>", "color" }
    };
    // name, marked text, text afterwards with @ for the typed text
    static readonly string[][] RuleRows = {
        new[] { "dashes", "aa\n^\n---\nbb", "aa\n@\n***\nbb" }, new[] { "long-dashes", "aa\n^\n ----- \nbb", "aa\n@\n ***** \nbb" },
        new[] { "two-dashes", "aa\n^\n--\nbb", "aa\n@\n\n--\nbb" }, new[] { "equals", "aa\n^\n===\nbb", "aa\n@\n===\nbb" },
        new[] { "indent", "aa\n ^\n---\nbb", "aa\n @\n***\nbb" }, new[] { "stars", "aa\n^\n***\nbb", "aa\n@\n***\nbb" },
        new[] { "below-table", Grid + "\n^\n---\nbb", Grid + "\n\n@\n***\nbb" }, new[] { "below-table-two-dashes", Grid + "\n^\n--\nbb", Grid + "\n\n@\n\n--\nbb" }
    };
    static readonly string[] Unarmed = { "plain", "", "", "" };
    static void RuleCase(string[] style, string[] rule, string newline, string method) {
        bool commit = method == "commit", armed = style != Unarmed;
        expected = rule[2].Replace("@", style[1] + "x" + style[2]).Replace("\n", Break(newline));
        singleUndo = true;
        Marked("armed-rule." + style[0] + "." + rule[0], newline, method, rule[1], 0, delegate(SourceEditor source) {
            if (armed) Arm(source, style);
            if (commit) Commit(source, "x"); else source.TextArea.PerformTextInput("x");
        });
    }
    static void ArmedAboveRule() {
        foreach (string newline in new[] { "LF", "CRLF", "CR" }) {
            EditRow("gap-shape", new[] { "rule", "aa\n^\n" + Grid, "commit:---", "aa\n\n---^\n\n" + Grid }, newline, "", "", 0);
            EditRow("gap-shape", new[] { "heading", "aa\n^\n" + Grid, "commit:# h", "aa\n# h^\n\n" + Grid }, newline, "", "", 0);
            EditRow("gap-shape", new[] { "list", "aa\n^\n" + Grid, "commit:- item", "aa\n- item^\n\n" + Grid }, newline, "", "", 0);
        }
        EditRow("gap-shape", new[] { "table", "aa\n\n^\n" + Grid, "commit:" + Grid, "aa\n\n" + Grid + "\n\n" + Grid }, "LF", "", "", 0);
        foreach (string method in new[] { "input", "commit" }) {
            expected = "aa\r\n가\n\n" + Grid;
            expectedCaret = "aa\r\n가".Length;
            singleUndo = true;
            Marked("gap-shape.mixed", "mixed", method, "aa\r\n^\n" + Grid, 0, delegate(SourceEditor source) {
                if (method == "commit") Commit(source, "가"); else source.TextArea.PerformTextInput("가");
            });
        }
        foreach (string[] rule in RuleRows) foreach (string method in new[] { "input", "commit" }) {
            foreach (string newline in new[] { "LF", "CRLF" }) { RuleCase(Unarmed, rule, newline, method); RuleCase(ArmedStyles[0], rule, newline, method); }
            for (int i = 1; i < ArmedStyles.Length; i++) RuleCase(ArmedStyles[i], rule, "LF", method);
        }
        foreach (string[] style in new[] { Unarmed, ArmedStyles[0] }) foreach (string method in new[] { "input", "commit" }) {
            string[] arm = style;
            bool commit = method == "commit";
            expected = "aa\n \n---\nbb";
            Marked("armed-rule." + style[0] + ".space", "LF", method, "aa\n^\n---\nbb", 0, delegate(SourceEditor source) {
                if (arm != Unarmed) Arm(source, arm);
                if (commit) Commit(source, " "); else source.TextArea.PerformTextInput(" ");
            });
        }
    }

    static readonly string[][] DrawnEnds = { new[] { "mermaid", "aa\n\n```mermaid\ngraph TD\nA-->B\n```" }, new[] { "math", "aa\n\n$$\nx+y\n$$" } };
    static bool drawingMissing;
    static void AwaitDrawing(SourceEditor source) {
        source.Select(0, 0);
        var watch = Stopwatch.StartNew();
        while (!window.HtmlProbeSession.BelowDrawnBlock(source.Document.TextLength)) {
            if (drawingMissing || watch.ElapsedMilliseconds > 10000) { drawingMissing = true; throw new InvalidOperationException("the drawing did not appear"); }
            Pump();
            Thread.Sleep(10);
        }
    }
    static void Below(string name, string newline, string method, string text, string result, bool once, Action<SourceEditor> act) {
        expected = result;
        singleUndo = once;
        Case("below." + name, newline, method, text, text.Length, 0, 0, delegate(SourceEditor source) {
            AwaitDrawing(source);
            source.Select(source.Document.TextLength, 0);
            Pump();
            if (source.CaretOffset != source.Document.TextLength) throw new InvalidOperationException("the caret left the end of the document");
            act(source);
        });
    }
    static void BelowDrawnBlocks() {
        foreach (string[] block in DrawnEnds) foreach (string newline in new[] { "LF", "CRLF" }) {
            string br = Break(newline), text = block[1].Replace("\n", br), name = block[0];
            Below(name + ".letter", newline, "input", text, text + br + "x", true, delegate(SourceEditor source) { source.TextArea.PerformTextInput("x"); });
            Below(name + ".letters", newline, "input", text, text + br + "xy", false, delegate(SourceEditor source) { source.TextArea.PerformTextInput("x"); source.TextArea.PerformTextInput("y"); });
            Below(name + ".hangul", newline, "commit", text, text + br + "\uac00", true, delegate(SourceEditor source) { Commit(source, "\uac00"); });
            Below(name + ".newline", newline, "commit", text, text + br, true, delegate(SourceEditor source) { Commit(source, "\n"); });
            Below(name + ".enter", newline, "input", text, text + br, true, delegate(SourceEditor source) { EditingCommands.EnterParagraphBreak.Execute(null, source.TextArea); });
            Below(name + ".word", newline, "paste-plain", text, text + br + "word", true, delegate(SourceEditor source) {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, "word");
                Paste(data, true);
            });
            Below(name + ".html", newline, "paste", text, text + br + "**bold** x", true, delegate(SourceEditor source) { Paste(PasteData("html", false), false); });
            Below(name + ".own", newline, "paste", text, text + br + "**bold** x", true, delegate(SourceEditor source) { Paste(PasteData("own", false), false); });
            Below(name + ".own", newline, "paste-line", text, text + br + "**bold** x" + br, true, delegate(SourceEditor source) { Paste(PasteData("own", true), false); });
            expected = text.Substring(2) + br + "aa";
            singleUndo = true;
            Case("below." + name + ".word", newline, "drop", text, 0, 2, 0, delegate(SourceEditor source) {
                AwaitDrawing(source);
                source.Select(0, 2);
                source.NoteDragSource();
                int at = view == "basic" ? window.HtmlProbeSession.SnapInsertOffset(source.Document.TextLength) : source.Document.TextLength;
                if (!window.MoveSelectionTo(at)) outcome = "refused";
            });
            expected = text + br + "bb";
            singleUndo = true;
            Case("below." + name + ".break-word", newline, "drop", "aa" + br + "bb" + text.Substring(2), 2, br.Length + 2, 0, delegate(SourceEditor source) {
                AwaitDrawing(source);
                source.Select(2, br.Length + 2);
                source.NoteDragSource();
                int at = view == "basic" ? window.HtmlProbeSession.SnapInsertOffset(source.Document.TextLength) : source.Document.TextLength;
                if (!window.MoveSelectionTo(at)) outcome = "refused";
            });
            expected = text + br + "x";
            Case("below." + name + ".own-newline", newline, "input", text + br, text.Length + br.Length, 0, 0, delegate(SourceEditor source) { source.TextArea.PerformTextInput("x"); });
        }
    }
    // name, marked text, breaks written before and after the typed text
    static readonly string[][] TableEdges = {
        new[] { "below", Grid + "\n^\nbb", "\n", "" }, new[] { "above", "aa\n\n^\n" + Grid, "", "\n" }, new[] { "between", Grid + "\n^\n" + Grid, "\n", "\n" }
    };
    static readonly string[][] UnreadAtEdges = {
        new[] { "strike", "~", "~" }, new[] { "strike", "~10", "~10" }, new[] { "code", "`", "`" }, new[] { "bold", "p\nq", "p\nq" }, new[] { "bold", "*", "<strong>*</strong>" }
    };
    static void ArmedAtBlockEdges() {
        foreach (string[] block in DrawnEnds) foreach (string newline in new[] { "LF", "CRLF" }) {
            string br = Break(newline), text = block[1].Replace("\n", br), name = block[0];
            Below(name + ".armed", newline, "input", text, text + br + "**x**", true, delegate(SourceEditor source) { Arm(source, ArmedStyles[0]); source.TextArea.PerformTextInput("x"); });
            Below(name + ".armed", newline, "commit", text, text + br + "**\uac00**", true, delegate(SourceEditor source) { Arm(source, ArmedStyles[0]); Commit(source, "\uac00"); });
            Below(name + ".armed-space", newline, "input", text, text + br + " ", false, delegate(SourceEditor source) { Arm(source, ArmedStyles[0]); source.TextArea.PerformTextInput(" "); });
        }
        foreach (string[] row in UnreadAtEdges) foreach (string method in new[] { "input", "commit" }) {
            string[] style = Array.Find(MarkerStyles, item => item[0] == row[0]);
            string typed = row[1], placed = row[2];
            bool commit = method == "commit";
            if (!commit && typed.Length > 1) continue;
            string id = ".unread-" + row[0] + "-" + ((int)typed[typed.Length - 1]).ToString("x");
            foreach (string[] block in DrawnEnds)
                Below(block[0] + id, "LF", method, block[1], block[1] + "\n" + placed, true, delegate(SourceEditor source) {
                    Arm(source, style);
                    if (commit) Commit(source, typed); else source.TextArea.PerformTextInput(typed);
                });
            foreach (string[] edge in TableEdges) {
                expected = edge[1].Replace("^", edge[2] + placed + edge[3]);
                singleUndo = true;
                Marked("armed-table" + id + "." + edge[0], "LF", method, edge[1], 0, delegate(SourceEditor source) {
                    Arm(source, style);
                    if (commit) Commit(source, typed); else source.TextArea.PerformTextInput(typed);
                });
            }
        }
        foreach (string[] row in new[] { new[] { "mark", "==", "==" }, new[] { "mark", "x", "==x==" }, new[] { "bold", "x", "**x**" }, new[] { "strike", "~10", "~10" } }) {
            string[] style = Array.Find(MarkerStyles, item => item[0] == row[0]);
            string typed = row[1];
            expected = "aa\n" + row[2] + "\n\n" + Grid;
            singleUndo = true;
            Marked("armed-table.under-text-" + row[0] + "-" + typed.Length, "LF", "commit", "aa\n^\n" + Grid, 0, delegate(SourceEditor source) { Arm(source, style); Commit(source, typed); });
        }
        foreach (string[] edge in TableEdges) foreach (string[] style in ArmedStyles) foreach (string newline in new[] { "LF", "CRLF" }) foreach (string method in new[] { "input", "commit" }) {
            string[] armed = style;
            bool commit = method == "commit";
            expected = edge[1].Replace("^", edge[2] + style[1] + "x" + style[2] + edge[3]).Replace("\n", Break(newline));
            singleUndo = true;
            Marked("armed-table." + style[0] + "." + edge[0], newline, method, edge[1], 0, delegate(SourceEditor source) {
                Arm(source, armed);
                if (commit) Commit(source, "x"); else source.TextArea.PerformTextInput("x");
            });
        }
    }

    static readonly string[][] MarkerStyles = {
        ArmedStyles[0], ArmedStyles[1], ArmedStyles[2], new[] { "size", "<span style=\"font-size:20px\">", "</span>", "size" },
        new[] { "underline", "<ins>", "</ins>", "<ins>" }, new[] { "strike", "~~", "~~", "~~" }, new[] { "mark", "==", "==", "==" }, new[] { "code", "`", "`", "`" }
    };
    // name, styles, marked text, typed text, text afterwards, the only view that runs it
    static readonly string[][] ArmedMarkerRows = {
        new[] { "math", "colour", "$x+^y$", "z", "$x+zy$", "live" }, new[] { "math-hangul", "colour", "$x+^y$", "\uac00", "$x+\uac00y$", "live" },
        new[] { "link", "colour", "[a](http://x^y)", "z", "[a](http://xzy)", "live" }, new[] { "open-code", "code", "^`rest ", "z", "z`rest ", "" },
        new[] { "em", "italic", "<em>a *^*b</em>", "x", "<em>a *x*b</em>", "" },
        new[] { "cell-math", "colour", Head + "| a $x+^y$ | b |", "z", Head + "| a $x+zy$ | b |", "live" },
        new[] { "cell-pipe", "bold", Head + "| (^ | b |", "|", Head + "| (**\\|** | b |", "" },
        new[] { "bracket", "bold", "^\uc5d0\uc11c", "[", "**[**\uc5d0\uc11c", "" }, new[] { "letters", "bold", "\uac00\ub098^", "\ub2e4", "\uac00\ub098**\ub2e4**", "" },
        new[] { "both", "colour,bold", "aa ^ bb", "x", "aa <span style=\"color:#ff0000\">**x**</span> bb", "" },
        new[] { "fence-tilde", "strike", "aa\n\n^\n\nbb", "~", "aa\n\n~\n\nbb", "" }, new[] { "fence-digits", "strike", "aa\n\n^\n\nbb", "~10", "aa\n\n~10\n\nbb", "" },
        new[] { "fence-letter", "strike", "aa\n\n~^\n\nbb", "a", "aa\n\n~a\n\nbb", "" }, new[] { "fence-tick", "code", "aa\n\n^\n\nbb", "`", "aa\n\n`\n\nbb", "" },
        new[] { "break", "bold", "aa ^ bb\ncc", "p\nq", "aa p\nq bb\ncc", "" },
        new[] { "cell-break", "bold", Head + "| a^ | b |", "p\nq", Head + "| a**p<br>q** | b |", "" }
    };
    static void ArmedMarkers() {
        var rows = new List<string[]>(ArmedMarkerRows);
        foreach (string[] style in MarkerStyles) rows.Add(new[] { "text-" + style[0], style[0], "aa ^ bb", "x", "aa " + style[1] + "x" + style[2] + " bb", "" });
        ArmedRows("armed-marker.", rows);
    }
    static readonly string[][] ArmedBlockRows = {
        new[] { "task", "strike", "- [ ] ^", "~\uae4c\uc9c0", "- [ ] ~~~\uae4c\uc9c0~~", "" }, new[] { "indent", "bold", "    ~~~ ^", "x", "    ~~~ **x**", "" },
        new[] { "mark", "mark", "aa\n\n^\n\nbb", "==", "aa\n\n======\n\nbb", "" }, new[] { "mark-below-text", "mark", "aa\n^\n\nbb", "==", "aa\n==\n\nbb", "" },
        new[] { "list", "strike", "- ^", "~10", "- ~10", "" }, new[] { "quote", "strike", "> ^", "~10", "> ~10", "" },
        new[] { "list-fence", "bold", "- ~~~ ^", "x", "- ~~~ x", "" }
    };
    static void ArmedBlocks() {
        if (view != "txt") ArmedRows("armed-block.", ArmedBlockRows);
    }
    static void ArmedRows(string prefix, IEnumerable<string[]> rows) {
        foreach (string[] item in rows) {
            if (item[5].Length > 0 && view != item[5]) continue;
            bool cell = item[2].StartsWith(Head, StringComparison.Ordinal);
            string[] styles = item[1].Split(',');
            string value = item[3];
            foreach (string newline in cell ? new[] { "LF", "CRLF" } : new[] { "LF" }) foreach (string method in new[] { "input", "commit" }) {
                bool commit = method == "commit";
                if (!commit && (item[0] == "cell-pipe" || value.Length > 1)) continue;
                string marked = item[2].Replace("\n", Break(newline));
                expected = item[4].Replace("\n", Break(newline));
                if (view != "basic" && expected == marked.Replace("^", value)) expectedCaret = marked.IndexOf('^') + value.Length;
                singleUndo = true;
                Marked(prefix + item[0], newline, method, item[2], cell ? 3 : 0, delegate(SourceEditor source) {
                    foreach (string name in styles) Arm(source, Array.Find(MarkerStyles, style => style[0] == name));
                    if (commit) Commit(source, value); else source.TextArea.PerformTextInput(value);
                });
            }
        }
    }
}
}
#endif
