#if PROBES
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
public partial class MainWindow {
    internal Task<bool> FeatureBenchSave() { return SaveTaskOnDispatcher(false); }
    internal Task<bool> FeatureBenchWrite(string target) { return SaveToPathAsync(target, documentEncoding, false); }

    internal Task<bool> FeatureBenchPrint(Size page, Func<FlowDocument, bool> preview, Action<DocumentPaginator> print) {
        FinishComposition();
        FlushDocumentChanges();
        string snapshot = text;
        return RunModalDialogAsync(delegate {
            return PrintSnapshot(snapshot, PlainText, DocumentAssetBasePath(), family, page, preview, delegate { return (Size?)page; }, print);
        });
    }

    internal void FeatureBenchPrepareReplace(string find, string replace) {
        ShowReplace();
        replacePreviewBox.IsChecked = true;
        matchCase.IsChecked = false;
        matchRegex.IsChecked = false;
        query.Text = find;
        replacement.Text = replace;
    }
    internal bool FeatureBenchReplaceReady(int count) {
        return !HtmlProbeSearchPending && replaceAllButton.IsEnabled &&
            HtmlProbeMatchCountText.EndsWith(" / " + count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
    internal void FeatureBenchReplaceAll() { ReplaceAll(); }

    static string FeatureBenchRowTitle(object entry) {
        var item = entry as TreeViewItem;
        if (item == null) return entry.GetType().GetProperty("Title").GetValue(entry, null) as string;
        var header = item.Header as Panel;
        if (header == null) return item.Header as string;
        foreach (UIElement child in header.Children) {
            var label = child as TextBlock;
            if (label != null) return label.Text;
        }
        return null;
    }
    static void FeatureBenchCollect(IEnumerable rows, List<string> titles) {
        foreach (object entry in rows) {
            titles.Add(FeatureBenchRowTitle(entry));
            var item = entry as TreeViewItem;
            FeatureBenchCollect(item != null ? (IEnumerable)item.Items : (IEnumerable)entry.GetType().GetProperty("Children").GetValue(entry, null), titles);
        }
    }
    static bool FeatureBenchShown(DependencyObject parent, string title) {
        var label = parent as TextBlock;
        if (label != null && label.IsVisible && label.Text == title) return true;
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++) if (FeatureBenchShown(VisualTreeHelper.GetChild(parent, i), title)) return true;
        return false;
    }
    internal string FeatureBenchOutlineRoot(int index) { return index < outline.Items.Count ? FeatureBenchRowTitle(outline.Items[index]) : null; }
    internal string FeatureBenchOutlineText() {
        var titles = new List<string>();
        FeatureBenchCollect(outline.Items, titles);
        return String.Join("\n", titles.ToArray());
    }
    internal bool FeatureBenchOutlineShows(string title) { return FeatureBenchShown(outline, title); }
}

internal static class FeatureBench {
    static readonly string[] Operations = {
        "save-prep", "chapter-hover-first", "chapter-hover-next", "chapter-drop", "outline-refresh",
        "line-sort", "replace-preview", "rich-copy", "print-prep", "scroll"
    };
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    static readonly List<Row> rows = new List<Row>();
    static readonly List<string> failures = new List<string>();
    static readonly List<string> notes = new List<string>();
    static readonly HashSet<string> failed = new HashSet<string>();
    static string outDir, only, current, fault;
    static bool quick;
    static int warm;
    static DispatcherFrame waiting;

    sealed class Row {
        internal string Operation, Case, Hash;
        internal bool Cold;
        internal int Sample;
        internal double Ms, BlockMs;
        internal long Allocated;
        internal long? Retained;
    }

    sealed class Meter {
        const int TimeoutSeconds = 180;
        const int OpenOperations = 64;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly Stopwatch watch = new Stopwatch();
        readonly AutoResetEvent ran = new AutoResetEvent(false);
        Func<bool> done;
        UIElement root;
        Action finished;
        long mark, block, late, posted, allocated;
        int depth;
        bool started, armed, closing;
        volatile bool beating;
        internal double Ms, BlockMs;
        internal long Allocated;
        internal bool Finished;

        // nested: the clock starts inside a dispatcher operation that also runs the measured work.
        internal void Start(bool nested, bool beat) {
            started = true;
            depth = nested ? OpenOperations : 1;
            dispatcher.Hooks.OperationStarted += OperationStarted;
            dispatcher.Hooks.OperationCompleted += OperationCompleted;
            if (beat) {
                beating = true;
                new Thread(Beat) { IsBackground = true }.Start();
            }
            allocated = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
            mark = Stopwatch.GetTimestamp();
            watch.Start();
        }
        internal void Returned() {
            Cut();
            depth = 0;
        }
        internal void Arm(Func<bool> condition, UIElement layoutRoot) {
            done = condition;
            root = layoutRoot;
            armed = true;
            Check();
        }
        internal void Stop() {
            if (!started || Finished) return;
            watch.Stop();
            Cut();
            Finished = true;
            Allocated = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - allocated;
            beating = false;
            ran.Set();
            dispatcher.Hooks.OperationStarted -= OperationStarted;
            dispatcher.Hooks.OperationCompleted -= OperationCompleted;
            Ms = watch.Elapsed.TotalMilliseconds;
            BlockMs = Math.Min(Ms, Math.Max(block, late) * 1000.0 / Stopwatch.Frequency);
            if (finished != null) finished();
        }
        internal void Run(Action action, Func<bool> condition, UIElement layoutRoot) {
            Start(false, condition != null);
            try {
                action();
                if (condition == null && layoutRoot == null) { Stop(); return; }
                Returned();
                Arm(condition, layoutRoot);
                if (!Finished) {
                    var frame = new DispatcherFrame();
                    finished = delegate { frame.Continue = false; };
                    PushFrame(frame, TimeoutSeconds);
                }
                ThrowFault();
                if (!Finished) throw new TimeoutException("no result after " + TimeoutSeconds + " s");
            } finally { Stop(); }
        }

        void Cut() {
            long now = Stopwatch.GetTimestamp();
            if (depth > 0 && now - mark > block) block = now - mark;
            mark = now;
        }
        void OperationStarted(object sender, DispatcherHookEventArgs args) {
            if (Finished) return;
            Cut();
            depth++;
        }
        void OperationCompleted(object sender, DispatcherHookEventArgs args) {
            if (Finished) return;
            Cut();
            if (depth > 0) depth--;
            Check();
        }
        void Check() {
            if (!armed || closing || Finished || done != null && !done()) return;
            closing = true;
            if (root == null) { Stop(); return; }
            dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                if (Finished) return;
                root.UpdateLayout();
                Stop();
            }));
        }
        // An awaited dispatcher operation can continue inline after its completion hook; only the delay of a
        // message posted from another thread shows that block.
        void Beat() {
            var tick = new Action(delegate {
                long waited = Stopwatch.GetTimestamp() - posted;
                if (beating && waited > late) late = waited;
                ran.Set();
            });
            while (beating) {
                posted = Stopwatch.GetTimestamp();
                dispatcher.BeginInvoke(DispatcherPriority.Send, tick);
                while (beating && !ran.WaitOne(200)) { }
                Thread.Sleep(1);
            }
        }
    }

    internal static int Run(string outputDirectory) {
        if (!Program.IsSelfTest || RecoveryStore.Enabled) throw new InvalidOperationException("Feature bench requires recovery disabled");
        outDir = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(outDir);
        string name = outDir.TrimEnd('\\', '/');
        quick = name.EndsWith("-quick", StringComparison.OrdinalIgnoreCase);
        warm = quick ? 2 : 5;
        int at = name.LastIndexOf("-only-", StringComparison.OrdinalIgnoreCase);
        only = null;
        if (at >= 0) {
            only = name.Substring(at + 6).ToLowerInvariant();
            if (only.EndsWith("-quick", StringComparison.Ordinal)) only = only.Substring(0, only.Length - 6);
        }
        rows.Clear();
        failures.Clear();
        notes.Clear();
        failed.Clear();
        fault = null;
        current = "startup";
        foreach (string stale in new[] { "feature-bench.csv", "feature-bench.md", "feature-bench-PASS.txt", "feature-bench-FAIL.txt" }) File.Delete(Path.Combine(outDir, stale));
        File.WriteAllText(Path.Combine(outDir, "feature-bench.csv"), "operation,case,phase,sample,ms,ui_block_ms,alloc_bytes,retained_bytes,hash\n", Utf8);

        CultureInfo culture = Thread.CurrentThread.CurrentCulture;
        SynchronizationContext context = SynchronizationContext.Current;
        bool hide = MainWindow.HtmlProbeGetHideMarkers(), live = ProbeDefaults.Live;
        Func<DataObject, bool> writer = MainWindow.CutClipboardWriterHook;
        Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        DispatcherUnhandledExceptionEventHandler unhandled = delegate(object sender, DispatcherUnhandledExceptionEventArgs args) {
            args.Handled = true;
            if (fault == null) fault = Describe(args.Exception);
            if (waiting != null) waiting.Continue = false;
        };
        dispatcher.UnhandledException += unhandled;
        try {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("ko-KR");
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            MainWindow.CutClipboardWriterHook = delegate { return true; };
            ProbeDefaults.Live = true;
            AppDomain.MonitoringIsEnabled = true;
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (only != null && Array.IndexOf(Operations, only) < 0) Fail("unknown operation " + only);
            Section(SavePrep, "save-prep");
            Section(Chapters, "chapter-hover-first", "chapter-hover-next", "chapter-drop");
            Section(OutlineRefresh, "outline-refresh");
            Section(LineSort, "line-sort");
            Section(ReplacePreview, "replace-preview");
            Section(RichCopy, "rich-copy");
            Section(PrintPrep, "print-prep");
            Section(Scroll, "scroll");
            foreach (string operation in Operations) {
                current = operation;
                if (Wanted(operation) && !rows.Exists(delegate(Row row) { return row.Operation == operation; })) Fail("no samples");
            }
        } catch (Exception error) {
            Fail(Describe(error));
        } finally {
            dispatcher.UnhandledException -= unhandled;
            MainWindow.CutClipboardWriterHook = writer;
            MainWindow.HtmlProbeSetHideMarkers(hide);
            ProbeDefaults.Live = live;
            SynchronizationContext.SetSynchronizationContext(context);
            Thread.CurrentThread.CurrentCulture = culture;
        }
        WriteSummary();
        if (failures.Count == 0) File.WriteAllText(Path.Combine(outDir, "feature-bench-PASS.txt"), "PASS", Utf8);
        else File.WriteAllText(Path.Combine(outDir, "feature-bench-FAIL.txt"), "FAIL (" + failures.Count + ")\n" + String.Join("\n", failures.ToArray()) + "\n", Utf8);
        return failures.Count == 0 ? 0 : 1;
    }

    static bool Wanted(string operation) { return only == null || only == operation; }
    static void Section(Action run, params string[] operations) {
        if (!Array.Exists(operations, Wanted)) return;
        current = operations[0];
        fault = null;
        try {
            run();
            ThrowFault();
        } catch (Exception error) { Fail(Describe(error)); }
        fault = null;
        WriteSummary();
    }
    static void Fail(string detail) {
        failed.Add(current);
        failures.Add(current + ": " + detail);
    }
    static string Describe(Exception error) {
        string stack = error.StackTrace ?? "";
        return (error.GetType().Name + ": " + error.Message + " @ " + (stack.Length > 600 ? stack.Substring(0, 600) : stack)).Replace("\r", " ").Replace("\n", " ");
    }
    static void ThrowFault() {
        if (fault == null) return;
        string detail = fault;
        fault = null;
        throw new InvalidOperationException("dispatcher exception " + detail);
    }
    static void Require(bool condition, string detail) { if (!condition) throw new InvalidOperationException(detail); }

    static void PushFrame(DispatcherFrame frame, int seconds) {
        DispatcherFrame outer = waiting;
        var timeout = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(seconds) };
        timeout.Tick += delegate { timeout.Stop(); frame.Continue = false; };
        timeout.Start();
        waiting = frame;
        try { Dispatcher.PushFrame(frame); }
        finally { waiting = outer; timeout.Stop(); }
    }
    static void Pump() {
        LongLineBench.Idle();
        ThrowFault();
    }
    static void WaitFor(Func<bool> condition, string what) {
        if (condition()) return;
        var frame = new DispatcherFrame();
        var poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
        poll.Tick += delegate { if (condition()) frame.Continue = false; };
        poll.Start();
        try { PushFrame(frame, 120); }
        finally { poll.Stop(); }
        ThrowFault();
        Require(condition(), "timed out waiting for " + what);
    }
    /* Opening a popup right after an edit also waits for the frames still queued in the render thread. */
    static void Quiet() {
        DateTime until = DateTime.UtcNow.AddMilliseconds(500);
        WaitFor(delegate { return DateTime.UtcNow >= until; }, "a quiet render thread");
    }
    static long Settle() {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(false);
    }

    // Sample 0 is the cold one. before, verify and after are outside the clock.
    static void Samples(string operation, string name, Action before, Action action, Func<bool> done, UIElement root, Func<string> verify, Action after) {
        current = operation;
        for (int i = 0; i <= warm; i++) {
            if (before != null) before();
            Quiet();
            long held = Settle();
            var meter = new Meter();
            meter.Run(action, done, root);
            string hash = verify();
            Add(operation, name, i == 0, Math.Max(1, i), meter, Settle() - held, hash);
            if (after != null) after();
        }
    }
    static void Add(string operation, string name, bool cold, int sample, Meter meter, long? retained, string hash) {
        if (!Wanted(operation)) return;
        var row = new Row { Operation = operation, Case = name, Cold = cold, Sample = sample, Ms = meter.Ms, BlockMs = meter.BlockMs, Allocated = meter.Allocated, Retained = retained, Hash = hash };
        rows.Add(row);
        File.AppendAllText(Path.Combine(outDir, "feature-bench.csv"), string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:0.0000},{5:0.0000},{6},{7},{8}\n",
            operation, name, cold ? "cold" : "warm", sample, row.Ms, row.BlockMs, row.Allocated, retained, hash), Utf8);
    }

    static string Hex(byte[] digest) {
        var text = new StringBuilder(16);
        for (int i = 0; i < 8; i++) text.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
        return text.ToString();
    }
    static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes)); }
    static string Hash(string text) { return Hash(Encoding.UTF8.GetBytes(text)); }

    static void WriteSummary() {
        var report = new StringBuilder("# FeatureBench\n\n");
        report.Append("- Timestamp: ").Append(DateTime.Now.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
        report.Append("- Mode: ").Append(quick ? "quick" : "full").Append(only == null ? "" : ", only " + only).Append("; 1 cold + ").Append(warm).Append(" warm samples (scroll: passes)\n");
        report.Append("- Alloc, UI block and retained belong to the warm sample that is the p50. Retained is measured after a forced collection, before undo.\n");
        report.Append("- Hash combines every sample hash of the case; equal hashes mean identical output.\n");
        foreach (string note in notes) report.Append("- ").Append(note).Append('\n');
        report.Append("\n| Operation | Case | Status | Cold ms | Warm p50 | Min | p95 | Max | UI block p50 | Alloc bytes | Retained bytes | Hash |\n|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|\n");
        var seen = new HashSet<string>();
        foreach (Row first in rows) {
            if (!seen.Add(first.Operation + "|" + first.Case)) continue;
            var cold = new List<double>();
            var samples = new List<Row>();
            var hashes = new StringBuilder();
            long? retained = null;
            foreach (Row row in rows) {
                if (row.Operation != first.Operation || row.Case != first.Case) continue;
                hashes.Append(row.Hash);
                if (row.Cold) cold.Add(row.Ms);
                else {
                    samples.Add(row);
                    if (row.Retained.HasValue) retained = row.Retained;
                }
            }
            cold.Sort();
            samples.Sort(delegate(Row a, Row b) { return a.Ms.CompareTo(b.Ms); });
            var times = samples.ConvertAll(delegate(Row row) { return row.Ms; });
            report.Append("| ").Append(first.Operation).Append(" | ").Append(first.Case).Append(" | ").Append(failed.Contains(first.Operation) ? "FAIL" : "PASS").Append(" | ");
            report.Append(cold.Count == 0 ? "-" : Number(LongLineBench.Percentile(cold, .5)));
            if (samples.Count == 0) { report.Append(" | - | - | - | - | - | - | - | ").Append(Hash(hashes.ToString())).Append(" |\n"); continue; }
            Row middle = samples[Math.Max(0, (int)Math.Ceiling(.5 * samples.Count) - 1)];
            if (middle.Retained.HasValue) retained = middle.Retained;
            report.Append(" | ").Append(Number(middle.Ms)).Append(" | ").Append(Number(times[0])).Append(" | ").Append(Number(LongLineBench.Percentile(times, .95)));
            report.Append(" | ").Append(Number(times[times.Count - 1])).Append(" | ").Append(Number(middle.BlockMs)).Append(" | ").Append(middle.Allocated).Append(" | ");
            report.Append(retained.HasValue ? retained.Value.ToString(CultureInfo.InvariantCulture) : "-").Append(" | ").Append(Hash(hashes.ToString())).Append(" |\n");
        }
        if (failures.Count > 0) {
            report.Append("\n## Failures\n\n");
            foreach (string failure in failures) report.Append("- ").Append(failure).Append('\n');
        }
        report.Append("\nResult so far: ").Append(failures.Count == 0 ? "PASS" : "FAIL").Append('\n');
        File.WriteAllText(Path.Combine(outDir, "feature-bench.md"), report.ToString(), Utf8);
    }
    static string Number(double value) { return value.ToString("0.000", CultureInfo.InvariantCulture); }

    static int Scaled(int full) { return quick ? full / 50 : full; }
    static string GeneratedMarkdown(int bytes, int seed) {
        string sample = LivePreviewBench.GenerateMarkdown(60000, seed);
        double density = (double)Encoding.UTF8.GetByteCount(sample) / sample.Length;
        return LivePreviewBench.GenerateMarkdown((int)(bytes / density), seed);
    }
    static void Describe(string name, string text) {
        int lines = 1;
        foreach (char c in text) if (c == '\n') lines++;
        notes.Add(name + ": " + Encoding.UTF8.GetByteCount(text).ToString(CultureInfo.InvariantCulture) + " UTF-8 bytes, " +
            text.Length.ToString(CultureInfo.InvariantCulture) + " chars, " + lines.ToString(CultureInfo.InvariantCulture) + " lines");
    }
    static string Crlf(string text) { return text.Replace("\r\n", "\n").Replace("\n", "\r\n"); }
    static string TextOf(MainWindow window) { return window.ProbeSource.Document.Text; }

    static MainWindow Open(string text, bool plain) {
        var window = new MainWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 1000, Height = 800 };
        try {
            window.Show();
            Pump();
            window.HtmlProbeSetLiveMode(false);
            window.ProbeShowOutline(false);
            window.ProbeLineSortView(text, plain, false);
            Pump();
            window.ProbeSource.Focus();
            Pump();
            Require(window.ProbeLiveAttached == !plain, "the basic view did not open");
            Require(TextOf(window) == text, "the document does not hold the generated text");
            return window;
        } catch {
            Close(window);
            throw;
        }
    }
    static void Close(MainWindow window) {
        if (window == null) return;
        window.ProbeSaveQueue.Clear();
        for (int i = 0; i < 8; i++) window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
        window.ProbeMarkClean();
        window.Close();
        LongLineBench.Idle();
    }
    static void TypeAt(MainWindow window, int offset, string value) {
        var source = window.ProbeSource;
        int length = source.Document.TextLength;
        source.Select(offset, 0);
        source.TextArea.PerformTextInput(value);
        Require(source.Document.TextLength == length + value.Length, "typing did not reach the document");
    }
    static void Undo(MainWindow window, string original) {
        window.ProbeUndo();
        Pump();
        Require(TextOf(window) == original, "undo did not restore the document");
    }
    static DocumentLine HeadingNear(TextDocument document, int number) {
        for (DocumentLine line = document.GetLineByNumber(Math.Max(2, number)); line != null; line = line.NextLine)
            if (line.Length > 0 && document.GetCharAt(line.Offset) == '#' && line.PreviousLine.Length == 0) return line;
        throw new InvalidOperationException("the generated document has no heading after line " + number);
    }

    static void SavePrep() {
        string path = Path.Combine(outDir, "feature-bench-input.md");
        string text = Crlf(GeneratedMarkdown(Scaled(5000000), 9001));
        Describe("save-prep document", text);
        MainWindow window = null;
        try {
            File.WriteAllText(path, text, Utf8);
            window = Open("", false);
            window.LoadFile(path);
            window.ProbeSetMode(true);
            Pump();
            Require(Crlf(TextOf(window)) == text && window.ProbeLiveAttached, "the save document did not open in the basic view");
            Task<bool> task = null;
            int line = HeadingNear(window.ProbeSource.Document, window.ProbeSource.Document.LineCount / 2).LineNumber;
            foreach (string name in new[] { "command", "write" }) {
                bool command = name == "command";
                Samples("save-prep", name,
                    delegate {
                        TypeAt(window, window.ProbeSource.Document.GetLineByNumber(line).EndOffset, "x");
                        Pump();
                        Require(window.ChapterProbeState.Contains("dirty"), "the edit did not make the document dirty");
                    },
                    delegate { task = command ? window.FeatureBenchSave() : window.FeatureBenchWrite(path); },
                    delegate { return task.IsCompleted; }, null,
                    delegate {
                        Require(task.GetAwaiter().GetResult(), "the save reported failure " + window.LastSaveFailure);
                        task = null;
                        byte[] written = File.ReadAllBytes(path), expected = Utf8.GetBytes(Crlf(TextOf(window)));
                        bool same = written.Length == expected.Length;
                        for (int i = 0; same && i < written.Length; i++) same = written[i] == expected[i];
                        Require(same, "the saved file differs from the document");
                        Require(window.ChapterProbeState.Contains("clean"), "the document stayed dirty after the save");
                        return Hash(written);
                    }, Pump);
            }
        } finally {
            try { Close(window); }
            finally { File.Delete(path); }
        }
    }

    static bool Settled(MainWindow window) {
        window.ChapterProbeSettle();
        WaitFor(delegate { return window.ChapterProbeReady; }, "the source outline");
        return true;
    }
    static Point PlaceHeading(MainWindow target, int line, double part) {
        for (int i = 0; i < 3; i++) {
            target.ProbeSource.ScrollToLine(line - 1);
            Pump();
        }
        return target.ChapterProbeLine(line, part);
    }
    static void Chapters() {
        string into = GeneratedMarkdown(Scaled(5000000), 9002);
        var chapter = new StringBuilder("# 옮길 챕터\n\n");
        for (int i = 0; Encoding.UTF8.GetByteCount(chapter.ToString()) < 20 * 1024; i++)
            chapter.Append("본문 ").Append(i).Append("번은 **굵게** 쓴 말과 [링크](https://example.invalid/").Append(i).Append(")가 있는 문단입니다. 나머지는 길이를 채우는 글입니다.\n\n");
        string body = chapter.ToString().TrimEnd();
        Describe("chapter target", into);
        Describe("chapter", body);
        MainWindow origin = null, target = null;
        try {
            origin = Open(body + "\n\n# 뒤\n\n끝\n", false);
            origin.ProbeShowOutline(true);
            Settled(origin);
            target = Open(into, false);
            DocumentLine heading = HeadingNear(target.ProbeSource.Document, target.ProbeSource.Document.LineCount / 2);
            int line = heading.LineNumber, offset = heading.Offset;
            Point first = new Point(), second = new Point();
            int slot = 0;
            string size = quick ? "100KB" : "5MB";
            Action grab = delegate {
                Settled(origin);
                Require(origin.ChapterProbeGrab(0), "the chapter could not be picked up");
            };
            if (Wanted("chapter-hover-first")) Samples("chapter-hover-first", size,
                delegate {
                    PlaceHeading(target, line, .2);
                    TypeAt(target, target.ProbeSource.Document.GetLineByNumber(line).EndOffset, "x");
                    Pump();
                    grab();
                    first = PlaceHeading(target, line, .2);
                    slot = 0;
                },
                delegate { slot = origin.ChapterProbeHover(first, target); }, null, null,
                delegate {
                    Require(slot == line && target.ChapterProbeMarks == "body ", "slot " + slot + " instead of " + line + ", marks " + target.ChapterProbeMarks);
                    return Hash("slot " + slot);
                },
                delegate { origin.ChapterProbeCancel(); Undo(target, into); });

            const int moves = 20;
            var slots = new int[moves];
            if (Wanted("chapter-hover-next")) Samples("chapter-hover-next", size + " x" + moves,
                delegate {
                    grab();
                    second = PlaceHeading(target, line, .8);
                    first = target.ChapterProbeLine(line, .2);
                    Require(origin.ChapterProbeHover(first, target) == line, "the first hover found no slot");
                    Array.Clear(slots, 0, moves);
                },
                delegate { for (int i = 0; i < moves; i++) slots[i] = origin.ChapterProbeHover(i % 2 == 0 ? second : first, target); }, null, null,
                delegate {
                    for (int i = 0; i < moves; i++) Require(i % 2 == 1 ? slots[i] == line : slots[i] > 0, "move " + i + " found slot " + slots[i]);
                    return Hash(String.Join(",", Array.ConvertAll(slots, delegate(int value) { return value.ToString(CultureInfo.InvariantCulture); })));
                },
                delegate { origin.ChapterProbeCancel(); Pump(); });

            if (Wanted("chapter-drop")) Samples("chapter-drop", size,
                delegate {
                    grab();
                    first = PlaceHeading(target, line, .2);
                    Require(origin.ChapterProbeHover(first, target) == line, "the hover before the drop found no slot");
                },
                delegate { origin.ChapterProbeDrop(); },
                delegate { return target.ProbeSource.Document.TextLength > into.Length; }, target,
                delegate {
                    string text = TextOf(target);
                    int added = text.Length - into.Length;
                    Require(added >= body.Length && String.CompareOrdinal(text, 0, into, 0, offset) == 0 &&
                        String.CompareOrdinal(text, offset, body, 0, body.Length) == 0 && text.Substring(offset + body.Length, added - body.Length).Trim().Length == 0 &&
                        String.CompareOrdinal(text, offset + added, into, offset, into.Length - offset) == 0, "the chapter was not placed as written: " + target.ChapterProbeNotice);
                    return Hash(text);
                },
                delegate { Undo(target, into); });
        } finally {
            if (origin != null) origin.ChapterProbeCancel();
            try { Close(target); }
            finally { Close(origin); }
        }
    }

    static string OutlineDocument(int sections, int lines, List<string> titles) {
        var text = new StringBuilder();
        for (int i = 0, row = 0; i < sections; i++) {
            string title = i % 10 == 0 ? "제" + (i / 10 + 1) + "부 제목" : (i % 2 == 1 ? "장 " : "절 ") + i;
            titles.Add(title);
            text.Append(i % 10 == 0 ? "# " : i % 2 == 1 ? "## " : "### ").Append(title).Append("\n\n");
            for (int k = 0; k < lines; k++) text.Append("본문 ").Append(row++).Append("번 줄은 길이를 채우는 글입니다.\n");
            text.Append('\n');
        }
        return text.ToString();
    }
    static void OutlineRefresh() {
        OutlineCase("large", quick ? 120 : 5000, 17);
        OutlineCase("200-headings", 200, 3);
    }
    static void OutlineCase(string name, int sections, int lines) {
        const string before = "제2부 제목", after = before + "a";
        var titles = new List<string>();
        string text = OutlineDocument(sections, lines, titles);
        Describe("outline-refresh " + name + " (" + sections + " headings)", text);
        MainWindow window = Open(text, false);
        try {
            string original = String.Join("\n", titles.ToArray());
            titles[10] = after;
            string expected = String.Join("\n", titles.ToArray());
            int offset = text.IndexOf("\n# " + before, StringComparison.Ordinal) + 3 + before.Length;
            window.ProbeShowOutline(true);
            WaitFor(delegate { return window.FeatureBenchOutlineRoot(1) == before; }, "the first outline");
            Require(window.FeatureBenchOutlineText() == original, "the first outline differs from the generated headings");
            Samples("outline-refresh", name, Pump,
                delegate { TypeAt(window, offset, "a"); },
                delegate { return window.FeatureBenchOutlineRoot(1) == after; }, window,
                delegate {
                    Require(window.FeatureBenchOutlineShows(after), "the edited heading is not visible in the outline");
                    string shown = window.FeatureBenchOutlineText();
                    Require(shown == expected, "the outline differs from the document");
                    return Hash(shown);
                },
                delegate {
                    Undo(window, text);
                    WaitFor(delegate { return window.FeatureBenchOutlineRoot(1) == before; }, "the outline after undo");
                });
        } finally { Close(window); }
    }

    static void LineSort() {
        int count = Scaled(100000);
        var given = new string[count];
        var sorted = new string[count];
        for (int i = 0; i < count; i++) {
            given[i] = "- 줄 **" + ((i * 7919L + 1) % count) + "** 끝";
            sorted[i] = "- 줄 **" + i + "** 끝";
        }
        string text = String.Join("\r\n", given);
        MainWindow window = Open(text, false);
        try { SortCase(window, "md-list-ascending", text, String.Join("\r\n", sorted), false); }
        finally { Close(window); }

        count = Scaled(200000);
        var random = new Random(9004);
        var values = new int[count];
        for (int i = 0; i < count; i++) values[i] = random.Next(count);
        Converter<int, string> line = delegate(int value) { return "줄 " + value; };
        given = Array.ConvertAll(values, line);
        var seen = new HashSet<string>();
        string unique = String.Join("\r\n", Array.FindAll(given, seen.Add));
        text = String.Join("\r\n", given);
        Array.Sort(values);
        string ascending = String.Join("\r\n", Array.ConvertAll(values, line));
        window = Open(text, true);
        try {
            SortCase(window, "txt-ascending", text, ascending, false);
            SortCase(window, "txt-remove-duplicates", text, unique, true);
        } finally { Close(window); }
    }
    static void SortCase(MainWindow window, string name, string text, string expected, bool unique) {
        Describe("line-sort " + name, text);
        Samples("line-sort", name,
            delegate {
                window.ProbeSource.Select(0, window.ProbeSource.Document.TextLength);
                Pump();
                Require(window.CanEditSelectedLines(), "the line command is not available");
            },
            delegate {
                if (unique) window.RemoveDuplicateLines();
                else window.SortSelectedLines(false);
            }, null, window,
            delegate {
                string shown = TextOf(window);
                Require(shown == expected, "wrong line order: " + window.ProbeStatusNotice);
                return Hash(shown);
            },
            delegate { Undo(window, text); });
    }

    const string FindWord = "대상어", ReplaceWord = "새로운낱말";
    static string ReplaceDocument(int count, bool applied) {
        var text = new StringBuilder();
        for (int i = 0; i < count; i++)
            text.Append("문단 ").Append(i).Append("번 ").Append(applied && i % 2 == 0 ? ReplaceWord : FindWord).Append(" 뒤에 **굵은** 글이 이어집니다.\n\n");
        return text.ToString();
    }
    static string VerifyPreview(ReplacePreviewWindow dialog, int count) {
        Require(dialog.ProbeList.Items.Count == count && dialog.SelectedCount == count, "the preview lists " + dialog.ProbeList.Items.Count + " items, " + dialog.SelectedCount + " selected");
        var shown = new StringBuilder(dialog.ProbeCountText);
        for (int i = 0; i < 5; i++) {
            string old = dialog.ProbeShownText(i, false), fresh = dialog.ProbeShownText(i, true);
            Require(old != null && fresh != null && old.Contains(FindWord) && fresh.Contains(ReplaceWord), "preview row " + i + " is not drawn");
            shown.Append('\n').Append(old).Append('\n').Append(fresh);
        }
        return Hash(shown.ToString());
    }
    static void ReplacePreview() {
        int count = Scaled(20000);
        string text = ReplaceDocument(count, false), expected = ReplaceDocument(count, true);
        Describe("replace-preview (" + count + " matches)", text);
        MainWindow window = Open(text, false);
        try {
            window.ProbeSource.Select(0, 0);
            window.FeatureBenchPrepareReplace(FindWord, ReplaceWord);
            for (int i = 0; i <= warm; i++) {
                WaitFor(delegate { return window.FeatureBenchReplaceReady(count); }, count + " matches");
                Pump();
                Meter open = new Meter(), apply = new Meter();
                bool returned = false;
                string problem = null, previewHash = null;
                long held = Settle(), previewRetained = 0, applyHeld = 0;
                window.ReplacePreviewDialog = delegate(ReplacePreviewWindow dialog) {
                    dialog.Left = -20000;
                    dialog.Top = -20000;
                    var timeout = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(60) };
                    timeout.Tick += delegate { timeout.Stop(); problem = "the preview drew no frame"; dialog.Close(); };
                    dialog.ContentRendered += delegate {
                        open.Stop();
                        timeout.Stop();
                        try {
                            previewHash = VerifyPreview(dialog, count);
                            for (int k = 1; k < count; k += 2) dialog.ProbeToggle(k);
                            Require(dialog.SelectedCount == (count + 1) / 2, "half selection left " + dialog.SelectedCount + " items");
                            dialog.UpdateLayout();
                            applyHeld = Settle();
                            previewRetained = applyHeld - held;
                            apply.Start(true, true);
                            dialog.ProbeConfirm();
                            apply.Arm(delegate { return window.ProbeSource.Document.TextLength == expected.Length; }, window);
                        } catch (Exception error) {
                            problem = Describe(error);
                            dialog.Close();
                        }
                    };
                    timeout.Start();
                    try { return dialog.ShowDialog() == true; }
                    finally { timeout.Stop(); returned = true; }
                };
                try {
                    open.Start(false, true);
                    window.FeatureBenchReplaceAll();
                    open.Returned();
                    WaitFor(delegate { return apply.Finished || returned && problem != null; }, "the preview and the replacement");
                    Require(problem == null, problem);
                    string shown = TextOf(window);
                    Require(shown == expected, "the replacement differs from the selected half");
                    string hash = Hash(shown);
                    shown = null;
                    window.ReplacePreviewDialog = null;
                    Add("replace-preview", "open", i == 0, Math.Max(1, i), open, previewRetained, previewHash);
                    Add("replace-preview", "apply-half", i == 0, Math.Max(1, i), apply, Settle() - applyHeld, hash);
                } finally {
                    open.Stop();
                    apply.Stop();
                    window.ReplacePreviewDialog = null;
                }
                Undo(window, text);
            }
        } finally { Close(window); }
    }

    static string VerifyCopy(DataObject data, string selected, bool formatted) {
        Require(data != null, "no data object was built");
        string plain = data.GetData(DataFormats.UnicodeText, false) as string;
        if (formatted) {
            Require(plain != null && plain.Length >= selected.Length * 9L / 10, "the copied text is too short");
            Require(data.GetDataPresent(MarkdownClipboard.Format, false), "the Markdown format is missing");
            string rtf = data.GetData(DataFormats.Rtf, false) as string;
            Require(rtf != null && rtf.StartsWith("{\\rtf", StringComparison.Ordinal) && rtf.Length > selected.Length, "the RTF format is missing");
        } else Require(plain == Crlf(selected), "the plain text differs from the selection");
        string[] formats = data.GetFormats(false);
        Array.Sort(formats, StringComparer.Ordinal);
        var content = new StringBuilder();
        foreach (string format in formats) {
            object value = data.GetData(format, false);
            content.Append(format).Append('=').Append(value as string ?? (value == null ? "null" : value.GetType().Name)).Append('\n');
        }
        return Hash(content.ToString());
    }
    static void RichCopy() {
        string text = GeneratedMarkdown(Scaled(1000000), 9005);
        Describe("rich-copy document", text);
        notes.Add("rich-copy: the app builds Markdown and RTF only up to " + MarkdownClipboard.MaxCopyChars.ToString(CultureInfo.InvariantCulture) + " selected chars; above that the data object holds plain text only");
        MainWindow window = Open(text, false);
        DataObject copied = null;
        MainWindow.CutClipboardWriterHook = delegate(DataObject data) { copied = data; return true; };
        try {
            int limit = Math.Min(text.Length, MarkdownClipboard.MaxCopyChars - 4096);
            int end = text.Length <= limit ? text.Length : text.LastIndexOf("\n\n#", limit, StringComparison.Ordinal) + 1;
            Require(end > 0, "no heading before the copy limit");
            foreach (int length in new[] { end, text.Length }) {
                string selected = text.Substring(0, length);
                bool formatted = length <= MarkdownClipboard.MaxCopyChars, accepted = false;
                Samples("rich-copy", length == end ? "largest-formatted" : "whole-document",
                    delegate {
                        window.ProbeSource.Select(0, length);
                        Pump();
                        copied = null;
                        accepted = false;
                    },
                    delegate { accepted = window.TryCopySelectionForCut(); }, null, null,
                    delegate {
                        Require(accepted && TextOf(window) == text, "the copy was refused or changed the document");
                        string hash = VerifyCopy(copied, selected, formatted);
                        copied = null;
                        return hash;
                    }, null);
                if (length == text.Length) break;
            }
        } finally {
            MainWindow.CutClipboardWriterHook = delegate { return true; };
            Close(window);
        }
    }

    static void PrintPrep() {
        string text = GeneratedMarkdown(Scaled(1000000), 9006);
        Describe("print-prep document", text);
        MainWindow window = Open(text, false);
        try {
            Task<bool> task = null;
            FlowDocument printed = null;
            int pages = 0;
            Samples("print-prep", "a4-markdown",
                delegate { printed = null; pages = 0; Pump(); },
                delegate {
                    task = window.FeatureBenchPrint(new Size(793.7, 1122.5),
                        delegate(FlowDocument document) { printed = document; return true; },
                        delegate(DocumentPaginator paginator) {
                            if (!paginator.IsPageCountValid) paginator.ComputePageCount();
                            pages = paginator.PageCount;
                        });
                },
                delegate { return task.IsCompleted; }, null,
                delegate {
                    Require(task.GetAwaiter().GetResult() && printed != null, "the print preparation was interrupted");
                    string content = new TextRange(printed.ContentStart, printed.ContentEnd).Text;
                    Require(pages > 1 && content.Length > text.Length / 2, "the print document is incomplete: " + pages + " pages, " + content.Length + " chars");
                    printed = null;
                    task = null;
                    return Hash(pages.ToString(CultureInfo.InvariantCulture) + "\n" + content);
                }, Pump);
        } finally { Close(window); }
    }

    static void Scroll() {
        string text = GeneratedMarkdown(Scaled(5000000), 9007);
        Describe("scroll document", text);
        MainWindow window = Open(text, false);
        try {
            int steps = quick ? 10 : 60;
            var source = window.ProbeSource;
            var view = source.TextArea.TextView;
            for (int pass = 0; pass <= warm; pass++) {
                source.ScrollToHome();
                Pump();
                long held = Settle();
                for (int step = 1; step <= steps; step++) {
                    double from = source.VerticalOffset;
                    var meter = new Meter();
                    meter.Run(delegate { source.PageDown(); }, null, window);
                    Require(source.VerticalOffset > from + 1 && view.VisualLinesValid, "page step " + step + " did not move from " + from);
                    VisualLine top = view.VisualLines[0], bottom = view.VisualLines[view.VisualLines.Count - 1];
                    string hash = Hash(top.FirstDocumentLine.LineNumber + "-" + bottom.LastDocumentLine.LineNumber + "@" + source.VerticalOffset.ToString("0.0", CultureInfo.InvariantCulture));
                    long? retained = null;
                    if (step == steps) retained = Settle() - held;
                    Add("scroll", "basic-page-step", pass == 0, pass == 0 ? step : (pass - 1) * steps + step, meter, retained, hash);
                    Pump();
                }
            }
        } finally { Close(window); }
    }
}
}
#endif
