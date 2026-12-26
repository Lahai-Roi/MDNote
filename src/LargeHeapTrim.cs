using System;
using System.Runtime;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace MDNote {
internal static class LargeHeapTrim {
    const long TrimThresholdBytes = 16L * 1024 * 1024;
    const uint IdleMilliseconds = 2000;

    static long pendingBytes;
    static DispatcherTimer timer;
    static int lastActivityTick;
    static bool hasActivity;
    static bool inputHooked;

#if PROBES
    internal static int TrimCount;
    internal static double LastTrimMilliseconds;
    internal static long PendingBytes { get { return pendingBytes; } }
    internal static bool HasPending { get { return pendingBytes >= TrimThresholdBytes || (timer != null && timer.IsEnabled); } }
    internal static void ResetProbeCounters() { TrimCount = 0; LastTrimMilliseconds = 0; }
#endif

    internal static void NoteActivity() {
        if (pendingBytes != 0) {
            lastActivityTick = Environment.TickCount;
            hasActivity = true;
        }
    }

    internal static void Released(long chars) {
        if (chars < SavedBaseline.LargeThresholdChars || GCSettings.IsServerGC) return;
        int openWindows;
        bool anyBusy;
        InspectWindows(out openWindows, out anyBusy);
        if (openWindows == 0) { Stop(); return; }
        long added = chars > (long.MaxValue - pendingBytes) / 2L ? long.MaxValue - pendingBytes : 2L * chars;
        pendingBytes += added;
        if (pendingBytes < TrimThresholdBytes) return;
        ArmTimer();
    }

    internal static void WindowClosed() {
        if (pendingBytes == 0 && (timer == null || !timer.IsEnabled)) return;
        int openWindows;
        bool anyBusy;
        InspectWindows(out openWindows, out anyBusy);
        if (openWindows == 0) Stop();
    }

    static void ArmTimer() {
        if (timer == null) {
            timer = new DispatcherTimer(DispatcherPriority.Background);
            timer.Interval = TimeSpan.FromMilliseconds(IdleMilliseconds);
            timer.Tick += OnTick;
        }
        AttachInput();
        timer.Stop();
        timer.Start();
    }

    static void Stop() {
        pendingBytes = 0;
        if (timer != null) timer.Stop();
        DetachInput();
    }

    static void AttachInput() {
        if (inputHooked) return;
        var manager = InputManager.Current;
        if (manager == null) return;
        manager.PreProcessInput += OnPreProcessInput;
        inputHooked = true;
    }

    static void DetachInput() {
        if (!inputHooked) return;
        inputHooked = false;
        var manager = InputManager.Current;
        if (manager != null) manager.PreProcessInput -= OnPreProcessInput;
    }

    static void OnPreProcessInput(object sender, PreProcessInputEventArgs e) {
        var input = e.StagingItem == null ? null : e.StagingItem.Input;
        if (input is KeyEventArgs || input is TextCompositionEventArgs || input is MouseButtonEventArgs || input is MouseWheelEventArgs) {
            lastActivityTick = Environment.TickCount;
            hasActivity = true;
        }
    }

    static void InspectWindows(out int openWindows, out bool anyBusy) {
        openWindows = 0;
        anyBusy = false;
        var app = Application.Current;
        if (app == null) return;
        foreach (Window candidate in app.Windows) {
            var window = candidate as MainWindow;
            if (window == null || !window.IsLargeHeapTrimOpen()) continue;
            openWindows++;
            if (window.IsLargeHeapTrimBusy()) anyBusy = true;
        }
    }

    static bool IsRecentActivity() {
        if (!hasActivity) return false;
        return unchecked((uint)Environment.TickCount - (uint)lastActivityTick) < IdleMilliseconds;
    }

    static void OnTick(object sender, EventArgs e) {
        if (timer != null) timer.Stop();
        if (pendingBytes < TrimThresholdBytes || GCSettings.IsServerGC) { Stop(); return; }
        int openWindows;
        bool anyBusy;
        InspectWindows(out openWindows, out anyBusy);
        if (openWindows == 0) { Stop(); return; }
        if (anyBusy || Mouse.Captured != null || IsRecentActivity()) { ArmTimer(); return; }
        Stop();
#if PROBES
        var watch = System.Diagnostics.Stopwatch.StartNew();
#endif
        // CompactOnce must sit directly before Collect so no compaction is left armed for an unrelated GC.
        try { GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce; }
        catch (Exception) { }
        GC.Collect();
#if PROBES
        LastTrimMilliseconds = watch.Elapsed.TotalMilliseconds;
        TrimCount++;
#endif
    }
}

public partial class MainWindow {
    internal bool IsLargeHeapTrimOpen() { return !fileOpenClosed; }
    internal bool IsLargeHeapTrimBusy() { return documentOperationBusy || saveInProgress || imeComposing || (source != null && source.OwnsActiveComposition); }
}
}
