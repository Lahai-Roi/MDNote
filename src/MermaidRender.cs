using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
namespace MDNote {
internal sealed class MermaidPicture {
    internal Drawing Drawing;
    internal double Width, Height;
    internal string Key;
    internal bool Dark;
}
static class MermaidRender {
    internal const int BlockLines = 400;
    internal const int SourceLimit = 20000;
    internal const int DebounceMilliseconds = 300;
    const int PictureCapacity = 160;
    const int SvgCapacity = 512;
    const int SvgBytes = 32 * 1024 * 1024;
    internal const int Unknown = 0, Pending = 1, Ready = 2, Failed = 3;
    internal const string LightSurfaceAlt = "#cfd6e0";
    internal const int PreRenderBlocks = 8;
    internal const int PreRenderBelow = 2;
#if PROBES
    internal static long DiagRequests, DiagConverts, DiagPictureHits;
    internal static long DiagScans, DiagLayoutScans;
    internal static long DiagPrePasses, DiagPreLines, DiagPreBlocks;
    internal static long DiagEditBlockVisits, DiagCaretBlockVisits;
#endif
    internal static string LastError;
#if PROBES
    internal static bool PreRenderOff;
    internal static bool CaretAnchorOff;
#endif
    internal static event Action<string> Completed;

    internal static bool IsMermaidFence(string text) {
        char marker;
        int runLength;
        bool tailBlank;
        if (!MarkdownLivePreview.TryReadFence(text, out marker, out runLength, out tailBlank) || tailBlank) return false;
        int p = text.IndexOf(marker) + runLength, length = text.Length;
        while (p < length && (text[p] == ' ' || text[p] == '\t')) p++;
        if (p + 7 > length) return false;
        if (string.Compare(text, p, "mermaid", 0, 7, StringComparison.OrdinalIgnoreCase) != 0) return false;
        p += 7;
        return p >= length || text[p] == ' ' || text[p] == '\t';
    }
    [ThreadStatic] static string lastFamily, lastSuffix;
    [ThreadStatic] static double lastSize, lastDip;
    internal static string Suffix(string family, double size, double pixelsPerDip) {
        if (lastSuffix != null && lastSize == size && lastDip == pixelsPerDip && lastFamily == family) return lastSuffix;
        lastFamily = family;
        lastSize = size;
        lastDip = pixelsPerDip;
        return lastSuffix = "\u0001" + family + "\u0001" + size.ToString("0.###", CultureInfo.InvariantCulture) + "\u0001" + pixelsPerDip.ToString("0.###", CultureInfo.InvariantCulture);
    }
    internal static bool WithinSourceLimits(int length, int bodyLines) {
        return length <= SourceLimit && bodyLines < BlockLines;
    }
    internal static bool WithinSourceLimits(string rawSource) {
        if (rawSource == null || rawSource.Length > SourceLimit) return false;
        int bodyLines = 1;
        for (int i = 0; i < rawSource.Length; i++) {
            char c = rawSource[i];
            if (c == '\r' || (c == '\n' && (i == 0 || rawSource[i - 1] != '\r'))) bodyLines++;
        }
        return WithinSourceLimits(rawSource.Length, bodyLines);
    }
    static readonly char[] FenceTail = new char[] { '\n', ' ', '\t' };
    internal static string FenceSource(string text) {
        if (text.IndexOf('\r') >= 0) text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return text.TrimEnd(FenceTail);
    }
    static string OutputKey(string key, string source, string family, double size, double pixelsPerDip) {
        string text = FenceSource(source);
        string suffix = Suffix(string.IsNullOrEmpty(family) ? "Segoe UI" : family, size, pixelsPerDip);
        if (key.Length == text.Length + suffix.Length && string.CompareOrdinal(key, 0, text, 0, text.Length) == 0 &&
            string.CompareOrdinal(key, text.Length, suffix, 0, suffix.Length) == 0) return key;
        return text + suffix;
    }

    sealed class Svg {
        internal string Key, OutputKey, Text;
        internal long? TimedOutAt;
        internal double Width, Height;
        internal bool OutputOnly;
        internal long Bytes { get { return 2L * Key.Length + (Text == null ? 0 : 2L * Text.Length) + (OutputKey == null ? 0 : 2L * OutputKey.Length); } }
    }
    internal sealed class Flight {
        internal string Key;
        internal string EngineKey;
        internal bool Urgent;
        internal Ticket Live;
        internal bool Finished, Waiting;
        internal MermaidResult Result;
        internal void Finish(MermaidResult result) { Complete(this, result, true); }
    }
    internal sealed class Ticket {
        internal string Key;
        internal bool Retry;
        internal Dispatcher Reply;
        internal Ticket Next;
        bool Release() {
            lock (Sync) {
                Ticket current;
                if (!pending.TryGetValue(Key, out current) || current != this) return false;
                pending.Remove(Key);
                return true;
            }
        }
        void Deliver() { if (Release()) Done(Key); }
        void Aborted(object sender, EventArgs e) { Release(); }
        internal void Post() {
            if (Reply == null) { Deliver(); return; }
            try {
                if (!Reply.HasShutdownStarted) {
                    DispatcherOperation op = Reply.BeginInvoke(DispatcherPriority.Background, new Action(Deliver));
                    op.Aborted += Aborted;
                    if (op.Status != DispatcherOperationStatus.Aborted) return;
                }
            } catch (InvalidOperationException) { }
            Release();
        }
    }
    static readonly long RetryDelayTicks = 3L * System.Diagnostics.Stopwatch.Frequency;
#if PROBES
    internal static long? DiagRetryTimestamp;
#endif
    static long RetryTimestamp() {
#if PROBES
        if (DiagRetryTimestamp.HasValue) return DiagRetryTimestamp.Value;
#endif
        return System.Diagnostics.Stopwatch.GetTimestamp();
    }
    internal static readonly object Sync = new object();
    static readonly Dictionary<string, Flight> running = new Dictionary<string, Flight>(StringComparer.Ordinal);
    static readonly Dictionary<string, LinkedListNode<Svg>> svgs = new Dictionary<string, LinkedListNode<Svg>>(StringComparer.Ordinal);
    static readonly Dictionary<string, LinkedListNode<Svg>> outputKeys = new Dictionary<string, LinkedListNode<Svg>>(StringComparer.Ordinal);
    static readonly LinkedList<Svg> svgOrder = new LinkedList<Svg>();
    static long svgBytes;
    static readonly Dictionary<string, LinkedListNode<MermaidPicture>> lightPictures = new Dictionary<string, LinkedListNode<MermaidPicture>>(StringComparer.Ordinal);
    static readonly Dictionary<string, LinkedListNode<MermaidPicture>> darkPictures = new Dictionary<string, LinkedListNode<MermaidPicture>>(StringComparer.Ordinal);
    static readonly LinkedList<MermaidPicture> pictureOrder = new LinkedList<MermaidPicture>();
    static readonly Dictionary<string, Ticket> pending = new Dictionary<string, Ticket>(StringComparer.Ordinal);
    internal static int PendingCount { get { lock (Sync) return pending.Count; } }
    internal static int CachedSvgs { get { lock (Sync) return svgs.Count; } }
    internal static int CachedPictures { get { return pictureOrder.Count; } }
    internal static void ClearCaches() {
        lock (Sync) { svgs.Clear(); outputKeys.Clear(); svgOrder.Clear(); svgBytes = 0; }
        TrimIdle();
        SvgToWpf.ClearTemplates();
    }
    internal static readonly IdleEviction Idle = new IdleEviction(TrimIdle, 600);
    internal static void TrimIdle() { lightPictures.Clear(); darkPictures.Clear(); pictureOrder.Clear(); }

    static void RemoveSvg(LinkedListNode<Svg> node) {
        svgBytes -= node.Value.Bytes;
        svgs.Remove(node.Value.Key);
        LinkedListNode<Svg> indexed;
        string key = node.Value.OutputKey;
        if (key != null && outputKeys.TryGetValue(key, out indexed) && indexed == node) outputKeys.Remove(key);
        svgOrder.Remove(node);
    }
    internal static void ClearOutput() {
        lock (Sync) {
            for (LinkedListNode<Svg> node = svgOrder.Last; node != null; ) {
                LinkedListNode<Svg> previous = node.Previous;
                if (node.Value.OutputOnly) RemoveSvg(node);
                node = previous;
            }
        }
    }
    static Svg LookupLocked(string key, bool output) {
        LinkedListNode<Svg> node;
        if (!output || outputKeys.Count == 0 || !outputKeys.TryGetValue(key, out node)) {
            node = svgOrder.First;
            if ((node == null || !object.ReferenceEquals(node.Value.Key, key)) && !svgs.TryGetValue(key, out node)) return null;
            if (output && node.Value.OutputKey != null) return null;
        }
        Svg entry = node.Value;
        if (entry.Text == null && output != entry.OutputOnly) return null;
        if (!output) entry.OutputOnly = false;
        if (svgOrder.First != node) { svgOrder.Remove(node); svgOrder.AddFirst(node); }
        return entry;
    }
    internal static bool TryOutputLocked(string key, out string svg, out double width, out double height) {
        Svg entry = LookupLocked(key, true);
        svg = entry == null ? null : entry.Text;
        width = entry == null ? 0 : entry.Width;
        height = entry == null ? 0 : entry.Height;
        return entry != null;
    }
    static void RememberLocked(Svg entry) {
        long bytes = entry.Bytes;
        if (bytes > SvgBytes) {
            if (entry.OutputOnly) return;
            entry.Text = null;
            entry.OutputKey = null;
            LastError = "too large";
            bytes = entry.Bytes;
            if (bytes > SvgBytes) return;
        }
        LinkedListNode<Svg> node;
        if (svgs.TryGetValue(entry.Key, out node)) {
            if (node.Value.Text != null) {
                if (!entry.OutputOnly) node.Value.OutputOnly = false;
                return;
            }
            if (entry.OutputOnly && entry.Text == null && !node.Value.OutputOnly) return;
            RemoveSvg(node);
        }
        while (svgs.Count >= SvgCapacity || svgBytes + bytes > SvgBytes) RemoveSvg(svgOrder.Last);
        node = svgOrder.AddFirst(entry);
        svgs.Add(entry.Key, node);
        if (entry.OutputKey != null) outputKeys[entry.OutputKey] = node;
        svgBytes += bytes;
    }

    internal static Flight ClaimLocked(string key, out bool owner) {
        Flight flight;
        owner = !running.TryGetValue(key, out flight);
        if (owner) running.Add(key, flight = new Flight { Key = key });
        return flight;
    }
    internal static void Promote(Flight flight) {
        if (flight == null) return;
        string engineKey = null;
        lock (Sync) {
            if (flight.Finished) return;
            flight.Urgent = true;
            engineKey = flight.EngineKey;
        }
        if (engineKey != null) {
            try { MermaidGate.Promote(engineKey); } catch (Exception) { }
        }
    }
    internal static MermaidResult WaitFor(Flight flight, int wait) {
        int started = Environment.TickCount;
        lock (Sync) {
            while (!flight.Finished) {
                int left = wait - unchecked(Environment.TickCount - started);
                if (left <= 0) return null;
                flight.Waiting = true;
                System.Threading.Monitor.Wait(Sync, left);
            }
            return flight.Result;
        }
    }

    internal static int State(string key) {
        TimeSpan ignored;
        return State(key, out ignored);
    }
    internal static int State(string key, out TimeSpan retryIn) {
        if (key == null) { retryIn = TimeSpan.Zero; return Failed; }
        Idle.Touch();
        Svg entry;
        lock (Sync) return StateLocked(key, out retryIn, out entry);
    }
    static int StateLocked(string key, out TimeSpan retryIn, out Svg entry) {
        retryIn = TimeSpan.Zero;
        entry = null;
        if (pending.Count != 0 && pending.ContainsKey(key)) return Pending;
        entry = LookupLocked(key, false);
        if (entry == null) return Unknown;
        long? timedOutAt = entry.TimedOutAt;
        if (timedOutAt.HasValue) {
            long remaining = RetryDelayTicks - (RetryTimestamp() - timedOutAt.Value);
            if (remaining <= 0) return Unknown;
            retryIn = TimeSpan.FromMilliseconds(Math.Ceiling(1000.0 * remaining / System.Diagnostics.Stopwatch.Frequency));
        }
        return entry.Text != null ? Ready : Failed;
    }
    static void StoreLocked(string key, string svg, string error, bool timedOut = false, double width = 0, double height = 0, string outputKey = null) {
        if (svg == null && error == null) error = "no result";
        if (error != null) LastError = error;
        RememberLocked(new Svg { Key = key, OutputKey = outputKey == key ? null : outputKey, Text = error == null ? svg : null, Width = width, Height = height,
            TimedOutAt = timedOut ? (long?)RetryTimestamp() : null });
    }
    internal static MermaidPicture Picture(string key, bool dark, string family, double pixelsPerDip) {
        if (key == null) return null;
        Idle.Touch();
        var pictures = dark ? darkPictures : lightPictures;
        LinkedListNode<MermaidPicture> node;
        if (pictures.TryGetValue(key, out node)) {
            if (pictureOrder.First != node) { pictureOrder.Remove(node); pictureOrder.AddFirst(node); }
#if PROBES
            DiagPictureHits++;
#endif
            return node.Value.Drawing == null ? null : node.Value;
        }
        Svg svg;
        lock (Sync) svg = LookupLocked(key, false);
        if (svg == null || svg.Text == null) return null;
        var picture = new MermaidPicture { Key = key, Dark = dark };
        try {
#if PROBES
            DiagConverts++;
#endif
            double width, height;
            string error;
            picture.Drawing = MermaidGate.Convert(svg.Text, dark, family, pixelsPerDip, out width, out height, out error);
            picture.Width = width; picture.Height = height;
            if (picture.Drawing == null) LastError = error;
            else if (!SvgToWpf.IsFinitePositive(width) || !SvgToWpf.IsFinitePositive(height)) { picture.Drawing = null; LastError = "no size"; }
        } catch (Exception ex) {
            picture.Drawing = null;
            LastError = ex.GetType().Name + ": " + ex.Message;
        }
        while (pictureOrder.Count >= PictureCapacity) {
            MermaidPicture last = pictureOrder.Last.Value;
            (last.Dark ? darkPictures : lightPictures).Remove(last.Key);
            pictureOrder.RemoveLast();
        }
        pictures[key] = pictureOrder.AddFirst(picture);
        return picture.Drawing == null ? null : picture;
    }
    internal static void Request(string key, string source, string family, double size, double pixelsPerDip, Dispatcher reply) {
        if (source == null || key == null) return;
        Idle.Touch();
        Flight flight;
        lock (Sync) {
            Svg cached;
            TimeSpan retryIn;
            if (StateLocked(key, out retryIn, out cached) != Unknown) return;
            if (source.Length > SourceLimit) { StoreLocked(key, null, "too large"); return; }
            string outputKey = OutputKey(key, source, family, size, pixelsPerDip);
            bool owner;
            flight = ClaimLocked(outputKey, out owner);
            flight.Live = new Ticket { Key = key, Reply = reply, Retry = cached != null, Next = flight.Live };
            pending.Add(key, flight.Live);
            if (!owner) return;
            flight.EngineKey = key;
        }
#if PROBES
        System.Threading.Interlocked.Increment(ref DiagRequests);
#endif
        try {
            MermaidGate.Request(key, source, family, size, pixelsPerDip, flight.Finish);
        } catch (Exception ex) {
            flight.Finish(new MermaidResult { Error = ex.GetType().Name + ": " + ex.Message });
            return;
        }
        bool promote;
        lock (Sync) promote = !flight.Finished && flight.Urgent;
        if (promote) {
            try { MermaidGate.Promote(key); } catch (Exception) { }
        }
    }
    internal static bool Cacheable(MermaidResult result) {
        return result != null && !result.TimedOut && result.Error != "unavailable" && result.Error != "reentrant" &&
            (result.Error != null || !string.IsNullOrEmpty(result.Svg));
    }
    internal static void Complete(Flight flight, MermaidResult result, bool screenRequest) {
        string error = result == null ? "no result" : result.Error;
        if (error == null && string.IsNullOrEmpty(result.Svg)) error = "no result";
        string svg = error == null ? result.Svg : null;
        double width = error == null ? result.Width : 0, height = error == null ? result.Height : 0;
        bool timedOut = result != null && result.TimedOut;
        lock (Sync) {
            if (screenRequest || Cacheable(result)) {
                if (flight.Live == null) {
                    RememberLocked(new Svg { Key = flight.Key, Text = svg, Width = width, Height = height, OutputOnly = true });
                } else {
                    for (Ticket live = flight.Live; live != null; live = live.Next)
                        StoreLocked(live.Key, svg, error, timedOut && !live.Retry, width, height, svg == null ? null : flight.Key);
                }
            }
            running.Remove(flight.Key);
            flight.Result = result;
            flight.Finished = true;
            if (flight.Waiting) System.Threading.Monitor.PulseAll(Sync);
        }
        for (Ticket live = flight.Live; live != null; live = live.Next) live.Post();
    }
    static void Done(string key) {
        Action<string> completed = Completed;
        if (completed == null) return;
        foreach (Delegate handler in completed.GetInvocationList()) {
            try { ((Action<string>)handler)(key); } catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; }
        }
    }
}

static class MermaidGate {
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void Request(string key, string source, string family, double size, double pixelsPerDip, Action<MermaidResult> done) {
        MermaidEngine.Request(key, source, family, size, pixelsPerDip, null, done);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static void Promote(string key) {
        MermaidEngine.Promote(key);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static Drawing Convert(string svg, bool dark, string family, double pixelsPerDip, out double width, out double height, out string error) {
        var theme = new SvgTheme();
        theme.FontFamily = family;
        theme.PixelsPerDip = pixelsPerDip;
        if (dark) {
            theme.Vars["--pele-bg"] = "#202124";
            theme.Vars["--pele-fg"] = "#e0e0e0";
            theme.Vars["--pele-muted"] = "#a0a0a0";
            theme.Vars["--pele-line"] = "#c8c8c8";
            theme.Vars["--pele-surface"] = "#3c3f44";
            theme.Vars["--pele-surface-alt"] = "#565a62";
            theme.Vars["--pele-border"] = "#7d7d7d";
            theme.Vars["--pele-accent"] = "#7aa2f7";
        } else theme.Vars["--pele-surface-alt"] = MermaidRender.LightSurfaceAlt;
        return SvgToWpf.Convert(svg, theme, out width, out height, out error);
    }
}

internal sealed class MermaidElement : VisualLineElement {
    readonly MermaidPicture picture;
    readonly Func<double> available;
    internal double Slot, Scale = 1;
    internal MermaidElement(int documentLength, MermaidPicture picture, Func<double> available) : base(1, documentLength) {
        this.picture = picture; this.available = available;
    }
    internal MermaidPicture Picture { get { return picture; } }
    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
        return new MermaidRun(this, TextRunProperties, picture, available);
    }
}
internal sealed class MermaidRun : TextEmbeddedObject {
    readonly MermaidElement owner;
    readonly TextRunProperties properties;
    readonly MermaidPicture picture;
    readonly Func<double> available;
    double slot, scale = 1;
    internal MermaidRun(MermaidElement owner, TextRunProperties properties, MermaidPicture picture, Func<double> available) {
        this.owner = owner; this.properties = properties; this.picture = picture; this.available = available;
    }
    public override int Length { get { return 1; } }
    public override TextRunProperties Properties { get { return properties; } }
    public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
    public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakDesired; } }
    public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakDesired; } }
    public override bool HasFixedSize { get { return false; } }
    public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
        double view = MathRun.FiniteNonNegative(available == null ? 0 : available());
        double room = MathRun.AvailableRoom(remainingParagraphWidth, view);
        double pw = MathRun.FiniteNonNegative(picture.Width);
        double s = pw > room && room > 8 ? room / pw : 1;
        scale = SvgToWpf.IsFinitePositive(s) ? s : 1;
        slot = MathRun.FiniteNonNegative(Math.Max(pw * scale, room));
        owner.Slot = slot; owner.Scale = scale;
        double height = MathRun.FiniteNonNegative(picture.Height * scale);
        return new TextEmbeddedObjectMetrics(slot, height, height);
    }
    public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
        return new Rect(0, 0, MathRun.FiniteNonNegative(slot), MathRun.FiniteNonNegative(picture.Height * scale));
    }
    public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) {
        if (picture.Drawing == null) return;
        double x = origin.X + Math.Max(0, (slot - picture.Width * scale) / 2);
        drawingContext.PushTransform(new TranslateTransform(x, origin.Y - picture.Height * scale));
        if (scale != 1) drawingContext.PushTransform(new ScaleTransform(scale, scale));
        drawingContext.DrawDrawing(picture.Drawing);
        if (scale != 1) drawingContext.Pop();
        drawingContext.Pop();
    }
}

internal static partial class MarkdownLivePreview {
    internal sealed partial class Session {
        sealed class MermaidBlock {
            internal DocumentLine Opener, Closer;
            internal long CheckedRevision;
            internal string Source, Key, Suffix, FailedKey;
            internal bool Dirty, Folded, Wait;
            internal MermaidPicture Shown;
            internal CollapsedLineSection Section;
        }
        Dictionary<DocumentLine, MermaidBlock> mermaid;
        readonly RenderSuffix mermaidSuffix = new RenderSuffix();
        List<MermaidBlock> mermaidOrder;
        bool mermaidOrderDirty;
        HashSet<MermaidBlock> mermaidWatch;
        DispatcherTimer mermaidTimer, mermaidRetryTimer;
        long mermaidRetryDue;
        Action<string> mermaidCompleted;
        List<MermaidBlock> mermaidReleased;
        List<int> mermaidFlips;
        DispatcherOperation mermaidTopWork;
        DocumentLine mermaidTopSeen;
        double mermaidTopSeenOffset = double.NaN;
        DispatcherOperation mermaidPreWork;
        DocumentLine mermaidPreSeen;
        double mermaidPreSeenOffset = double.NaN;
        int mermaidAnchorLine;
        double mermaidAnchorY;
        int mermaidAnchorCaretLine;
        DispatcherOperation mermaidAnchorWork;
        bool mermaidEdited;
        bool mermaidFenceEdit, mermaidPreStateKnown, mermaidLongPlain;
        BlockState mermaidPreState;
        bool mermaidEditSeen;
        long mermaidEditTick;
        internal int MermaidBlockCount { get { return mermaid == null ? 0 : mermaid.Count; } }
        internal int MermaidFoldCount {
            get {
                int count = 0;
                if (mermaid != null) foreach (MermaidBlock block in mermaid.Values) if (MermaidFoldInstalled(block)) count++;
                return count;
            }
        }
        void MermaidForgetTop() {
            mermaidTopSeen = null;
            mermaidTopSeenOffset = double.NaN;
            if (mermaid != null && mermaid.Count > 0) {
                foreach (MermaidBlock block in mermaid.Values) block.Folded = false;
                MermaidKick(true);
            }
        }
        void MermaidEditing() { mermaidEditSeen = true; mermaidEditTick = System.Diagnostics.Stopwatch.GetTimestamp(); }
        bool MermaidEditRecent() {
            return EditRecentSince(mermaidEditSeen, mermaidEditTick, MermaidRender.DebounceMilliseconds);
        }
        bool MermaidFenceStart(DocumentLine line) {
            int length = line.Length, offset = line.Offset, p = 0;
            while (p < length && p < 3 && Document.GetCharAt(offset + p) == ' ') p++;
            if (p + 3 > length) return false;
            char marker = Document.GetCharAt(offset + p);
            if (marker != '`' && marker != '~') return false;
            return Document.GetCharAt(offset + p + 1) == marker && Document.GetCharAt(offset + p + 2) == marker;
        }

        void MermaidStart() {
            mermaid = new Dictionary<DocumentLine, MermaidBlock>();
            mermaidOrder = new List<MermaidBlock>();
            mermaidOrderDirty = false;
            mermaidWatch = new HashSet<MermaidBlock>();
            mermaidTimer = new DispatcherTimer(DispatcherPriority.Background, View.Dispatcher);
            mermaidTimer.Interval = TimeSpan.FromMilliseconds(MermaidRender.DebounceMilliseconds);
            mermaidTimer.Tick += MermaidTick;
            mermaidCompleted = MermaidCompleted;
            MermaidRender.Completed += mermaidCompleted;
        }
        void MermaidDispose() {
            MermaidStopRetry();
            mermaidSuffix.From = null;
            if (mermaidTimer != null) { mermaidTimer.Stop(); mermaidTimer.Tick -= MermaidTick; mermaidTimer = null; }
            if (mermaidCompleted != null) { MermaidRender.Completed -= mermaidCompleted; mermaidCompleted = null; }
            if (mermaidTopWork != null) { mermaidTopWork.Abort(); mermaidTopWork = null; }
            if (mermaidPreWork != null) { mermaidPreWork.Abort(); mermaidPreWork = null; }
            MermaidAnchorCancel();
            mermaid = null;
            mermaidOrder = null;
            mermaidOrderDirty = false;
            mermaidWatch = null;
            mermaidReleased = null;
        }
        internal void MermaidRebuilt() {
            MermaidStopRetry();
            mermaidSuffix.From = null;
            if (mermaid != null) {
                foreach (MermaidBlock block in mermaid.Values) MermaidUnfold(block);
                mermaid.Clear();
            }
            if (mermaidOrder != null) mermaidOrder.Clear();
            mermaidOrderDirty = false;
            if (mermaidWatch != null) mermaidWatch.Clear();
            if (mermaidReleased != null) mermaidReleased.Clear();
            if (mermaidFlips != null) mermaidFlips.Clear();
            mermaidTopSeen = null;
            mermaidTopSeenOffset = double.NaN;
            mermaidPreSeen = null;
            mermaidPreSeenOffset = double.NaN;
        }
        void MermaidTrack(MermaidBlock block) {
            block.CheckedRevision = mermaidSuffix.Revision;
            if (mermaidOrder == null) mermaidOrder = new List<MermaidBlock>();
            mermaidOrder.Add(block);
            mermaidOrderDirty = true;
        }
        bool ShouldWatchMermaid(MermaidBlock block) {
            if (block == null) return false;
            if (block.Dirty) return true;
            return block.Closer != null && block.Shown != null && !MermaidFoldInstalled(block);
        }
        void MermaidWatchAdd(MermaidBlock block) {
            if (block == null) return;
            if (mermaidWatch == null) mermaidWatch = new HashSet<MermaidBlock>();
            mermaidWatch.Add(block);
        }
        void MermaidWatchUpdate(MermaidBlock block) {
            if (block == null) return;
            if (ShouldWatchMermaid(block)) MermaidWatchAdd(block);
            else if (mermaidWatch != null) mermaidWatch.Remove(block);
        }
        static int CompareMermaidOrder(MermaidBlock a, MermaidBlock b) {
            bool aliveA = a.Opener != null && !a.Opener.IsDeleted;
            bool aliveB = b.Opener != null && !b.Opener.IsDeleted;
            if (aliveA != aliveB) return aliveA ? -1 : 1;
            if (!aliveA) return 0;
            return a.Opener.LineNumber.CompareTo(b.Opener.LineNumber);
        }
        void EnsureMermaidOrder() {
            if (!mermaidOrderDirty || mermaidOrder == null) return;
            mermaidOrderDirty = false;
            for (int i = mermaidOrder.Count - 1; i >= 0; i--)
                if (!MermaidAlive(mermaidOrder[i].Opener)) mermaidOrder.RemoveAt(i);
            mermaidOrder.Sort(CompareMermaidOrder);
        }
        int MermaidLastOpenerAtOrBefore(int targetLine) {
            if (mermaidOrder == null || mermaidOrder.Count == 0) return -1;
            EnsureMermaidOrder();
            int lo = 0, hi = mermaidOrder.Count - 1, ans = -1;
            while (lo <= hi) {
                int mid = lo + ((hi - lo) >> 1);
                MermaidBlock block = mermaidOrder[mid];
                if (!MermaidAlive(block.Opener)) {
                    mermaidOrder.RemoveAt(mid);
                    hi--;
                    continue;
                }
                if (block.Opener.LineNumber <= targetLine) {
                    ans = mid;
                    lo = mid + 1;
                } else {
                    hi = mid - 1;
                }
            }
            return ans;
        }
        void MermaidKick(bool restart) {
            if (disposed || mermaidTimer == null) return;
            if (restart) mermaidTimer.Stop();
            if (!mermaidTimer.IsEnabled) mermaidTimer.Start();
        }
        bool MermaidAlive(DocumentLine line) {
            return line != null && Object.ReferenceEquals(CurrentDocumentLine(line), line);
        }
        bool MermaidRange(MermaidBlock block, out int first, out int last) {
            first = last = 0;
            if (!MermaidAlive(block.Opener) || !MermaidAlive(block.Closer)) return false;
            first = block.Opener.LineNumber;
            last = block.Closer.LineNumber;
            return last > first;
        }
        bool MermaidPending(MermaidBlock block) {
            return mermaidSuffix.Pending(block.Opener, block.CheckedRevision);
        }
        bool MermaidFoldInstalled(MermaidBlock block) {
            return block != null && block.Folded && !MermaidPending(block) && OwnsFoldSection(block.Opener, block.Section);
        }
        bool MermaidActive(int first, int last) {
            if (Options.ReadOnly || Editor.IsReadOnly) return false;
            if (!BlockActive(first, last, caretLine, selectionStart, selectionEnd)) return false;
            if (caretLine != last || last != Document.LineCount) return true;
            if (!Editor.TextArea.Selection.IsEmpty) return true;
            return Editor.TextArea.Caret.Offset != Document.TextLength;
        }
        void MermaidScan(MermaidBlock block) {
#if PROBES
            MermaidRender.DiagScans++;
#endif
            block.Dirty = false;
            block.Wait = false;
            block.Closer = null;
            block.Source = null;
            block.Key = null;
            block.Suffix = null;
            DocumentLine opener = block.Opener;
            if (!MermaidAlive(opener) || !Info(opener).Mermaid) return;
            char marker; int markerLength; bool blank;
            ReadFence(Document, opener, out marker, out markerLength, out blank);
            if (marker == '\0' || markerLength < 3) return;
            int count = 0;
            DocumentLine closer = null;
            for (DocumentLine next = opener.NextLine; next != null && count < MermaidRender.BlockLines; next = next.NextLine) {
                count++;
                char other; int otherLength; bool otherBlank;
                ReadFence(Document, next, out other, out otherLength, out otherBlank);
                if (other == marker && otherLength >= markerLength && otherBlank) { closer = next; break; }
            }
            if (closer == null) return;
            block.Closer = closer;
            int start = opener.Offset + opener.TotalLength, length = closer.Offset - start;
            if (count < 2 || length <= 0 || !MermaidRender.WithinSourceLimits(length, count - 1)) return;
            string text = MermaidRender.FenceSource(Document.GetText(start, length));
            if (text.Trim().Length == 0) return;
            block.Source = text;
            MermaidWatchUpdate(block);
        }
        void MermaidKeyOf(MermaidBlock block) {
            string suffix = MermaidRender.Suffix(Options.Family, Options.FontSize, PixelsPerDip());
            if (block.Key != null && string.Equals(block.Suffix, suffix, StringComparison.Ordinal)) return;
            block.Suffix = suffix;
            block.Key = block.Source + suffix;
        }
        void MermaidRefreshPicture(MermaidBlock block) {
            MermaidKeyOf(block);
            bool dark = Options.Dark;
            MermaidPicture shown = block.Shown;
            if (shown != null && shown.Dark == dark && string.Equals(shown.Key, block.Key, StringComparison.Ordinal)) return;
            TimeSpan retryIn;
            int state = MermaidBlockState(block, out retryIn);
            if (retryIn > TimeSpan.Zero) MermaidScheduleRetry(retryIn);
            if (state == MermaidRender.Ready) { block.Shown = MermaidRender.Picture(block.Key, dark, Options.Family, PixelsPerDip()); return; }
            if (state == MermaidRender.Failed) { block.Shown = null; return; }
            if (shown != null && shown.Dark != dark) {
                MermaidPicture themed = MermaidRender.Picture(shown.Key, dark, Options.Family, PixelsPerDip());
                if (themed != null) block.Shown = themed;
            }
            if (state == MermaidRender.Unknown) MermaidKick(false);
        }
        int MermaidBlockState(MermaidBlock block, out TimeSpan retryIn) {
            retryIn = TimeSpan.Zero;
            if (block.FailedKey != null && !string.Equals(block.FailedKey, block.Key, StringComparison.Ordinal)) block.FailedKey = null;
            if (block.FailedKey != null) return MermaidRender.Failed;
            int state = MermaidRender.State(block.Key, out retryIn);
            if (state == MermaidRender.Failed && retryIn <= TimeSpan.Zero) block.FailedKey = block.Key;
            return state;
        }
        void MermaidRequestIfNeeded(MermaidBlock block) {
            MermaidPicture shown = block.Shown;
            if (shown != null && shown.Dark == Options.Dark && string.Equals(shown.Key, block.Key, StringComparison.Ordinal)) return;
            TimeSpan retryIn;
            if (MermaidBlockState(block, out retryIn) == MermaidRender.Unknown)
                MermaidRender.Request(block.Key, block.Source, Options.Family, Options.FontSize, PixelsPerDip(), View.Dispatcher);
        }
        bool MermaidDecide(MermaidBlock block, LineInfo openerInfo = null) {
            if (block.Dirty || MermaidPending(block)) return false;
            int first, last;
            if (!MermaidRange(block, out first, out last)) return false;
            if (!(openerInfo ?? Info(block.Opener)).Mermaid) return false;
            if (block.Source == null) { block.Shown = null; return false; }
            MermaidRefreshPicture(block);
            if (block.Shown == null) return false;
            return !MermaidActive(first, last);
        }
        bool OwnsFoldSection(DocumentLine opener, CollapsedLineSection own) {
            CollapsedLineSection section;
            return own != null && own.IsCollapsed && mathSections.TryGetValue(opener, out section) && Object.ReferenceEquals(section, own);
        }
        void ReleaseOwnedFoldSection(DocumentLine opener, CollapsedLineSection own) {
            if (own == null) return;
            CollapsedLineSection section;
            if (mathSections.TryGetValue(opener, out section) && Object.ReferenceEquals(section, own)) mathSections.Remove(opener);
            if (own.IsCollapsed) own.Uncollapse();
        }
        void MermaidFold(MermaidBlock block, bool show) {
            DocumentLine opener = block.Opener;
            if (show && (MermaidPending(block) || IsUserCollapsedLine(opener))) show = false;
            if (show && OwnsFoldSection(opener, block.Section) && block.Section.Start == opener.NextLine && block.Section.End == block.Closer) { block.Folded = true; return; }
            ReleaseOwnedFoldSection(opener, block.Section);
            block.Section = null;
            block.Folded = false;
            if (!show || opener.NextLine == null || block.Closer == null) {
                MermaidWatchUpdate(block);
                return;
            }
            ReleaseRenderedFoldBelow(opener);
            FoldRenderedBlock(opener, block.Closer);
            CollapsedLineSection installed;
            mathSections.TryGetValue(opener, out installed);
            block.Section = installed;
            block.Folded = true;
            MermaidWatchUpdate(block);
        }
        void MermaidUnfold(MermaidBlock block) {
            ReleaseOwnedFoldSection(block.Opener, block.Section);
            block.Section = null;
            block.Folded = false;
            MermaidWatchUpdate(block);
        }
        void MermaidOnFoldReleased(DocumentLine opener) {
            MermaidBlock block;
            if (mermaid == null || opener == null || !mermaid.TryGetValue(opener, out block) || !block.Folded) return;
            block.Section = null;
            block.Folded = false;
            MermaidWatchAdd(block);
            if (mermaidReleased == null) mermaidReleased = new List<MermaidBlock>();
            mermaidReleased.Add(block);
            mermaidEdited = true;
        }
        void MermaidDiscard(MermaidBlock block) {
            MermaidUnfold(block);
            if (mermaidWatch != null) mermaidWatch.Remove(block);
            if (mermaid != null) mermaid.Remove(block.Opener);
        }
        void MermaidDrop(MermaidBlock block) {
            MermaidDiscard(block);
            if (mermaidOrder != null) {
                int at = mermaidOrder.IndexOf(block);
                if (at >= 0) mermaidOrder.RemoveAt(at);
            }
        }
        internal void PrepareMermaid(DocumentLine line, LineInfo info) {
            MermaidBlock block = null;
            if (mermaid != null) mermaid.TryGetValue(line, out block);
            if ((!info.Mermaid && block == null) || IsUserCollapsedLine(line)) return;
            if (block != null && MermaidPending(block)) { MermaidDefer(block); return; }
            if (!info.Mermaid) {
                MermaidUnfold(block);
                bool fresh = !block.Dirty;
                block.Dirty = true;
                block.Wait = true;
                MermaidWatchAdd(block);
                MermaidKick(fresh);
                return;
            }
            if (disposed) return;
            if (block == null) {
                if (mermaid == null) MermaidStart();
                block = new MermaidBlock { Opener = line };
                mermaid[line] = block;
                MermaidTrack(block);
                if (MermaidEditRecent()) { block.Dirty = true; block.Wait = true; MermaidWatchAdd(block); MermaidKick(true); }
                else {
#if PROBES
                    MermaidRender.DiagLayoutScans++;
#endif
                    MermaidScan(block);
                }
            } else if (block.Dirty) {
                MermaidKick(false);
            } else if (block.Closer != null && !MermaidAlive(block.Closer)) {
                block.Dirty = true;
                block.Wait = true;
                MermaidWatchAdd(block);
                MermaidKick(true);
            }
            MermaidFold(block, MermaidDecide(block, info));
        }
        internal void MermaidSeeTop() {
            if (disposed || mermaidTopWork != null) return;
            if (Document == null || Editor.Document != Document) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) return;
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) return;
            VisualLine first = View.VisualLines[0];
            if (first == null || first.IsDisposed) return;
            DocumentLine top = first.FirstDocumentLine;
            if (Object.ReferenceEquals(top, mermaidTopSeen) && View.VerticalOffset == mermaidTopSeenOffset) return;
            mermaidTopSeen = top;
            mermaidTopSeenOffset = View.VerticalOffset;
            if (!Info(top).Code) return;
            mermaidTopWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(MermaidSeeTopNow));
        }
        void MermaidSeeTopNow() {
            mermaidTopWork = null;
            if (disposed || Editor.Document != Document) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) return;
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) return;
            VisualLine first = View.VisualLines[0];
            if (first == null || first.IsDisposed) return;
            DocumentLine top = CurrentDocumentLine(first.FirstDocumentLine);
            if (top == null) return;
            if (!Info(top).Code) return;
            DocumentLine opener = top;
            int walked = 0;
            if (!blocks.TryEnsure(top.LineNumber, MermaidRender.BlockLines)) return;
            BlockState before = blocks.Before(opener.LineNumber);
            while (before.Fence != '\0') {
                if (walked >= MermaidRender.BlockLines) return;
                opener = opener.PreviousLine;
                if (opener == null) return;
                walked++;
                before = blocks.Before(opener.LineNumber);
            }
            LineInfo info = Info(opener);
            if (!info.FenceLine || !info.Mermaid || IsUserCollapsedLine(opener)) return;
            MermaidBlock block;
            if (mermaid != null && mermaid.TryGetValue(opener, out block)) {
                if (MermaidPending(block)) { MermaidDefer(block); return; }
                if (!block.Dirty && block.Closer != null && !MermaidAlive(block.Closer)) {
                    block.Dirty = true;
                    block.Wait = true;
                    MermaidWatchAdd(block);
                    MermaidKick(true);
                    return;
                }
                if (block.Dirty || MermaidFoldInstalled(block) || !MermaidDecide(block)) {
                    MermaidWatchUpdate(block);
                    return;
                }
            } else {
                if (mermaid == null) MermaidStart();
                block = new MermaidBlock { Opener = opener };
                mermaid[opener] = block;
                MermaidTrack(block);
                if (MermaidEditRecent()) {
                    block.Dirty = true;
                    block.Wait = true;
                    MermaidWatchAdd(block);
                    MermaidKick(true);
                    return;
                }
#if PROBES
                MermaidRender.DiagLayoutScans++;
#endif
                MermaidScan(block);
                if (!MermaidDecide(block)) {
                    MermaidWatchUpdate(block);
                    return;
                }
            }
            var changed = new List<MermaidBlock>(1);
            changed.Add(block);
            var shows = new List<bool>(1);
            shows.Add(true);
            MermaidApply(changed, shows);
        }
        internal void MermaidPreRender() {
            if (disposed) return;
#if PROBES
            if (MermaidRender.PreRenderOff) return;
#endif
            if (Document == null || Editor.Document != Document) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) return;
            if (MermaidEditRecent()) return;
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) return;
            VisualLine first = View.VisualLines[0];
            if (first == null || first.IsDisposed) return;
            DocumentLine top = first.FirstDocumentLine;
            if (Object.ReferenceEquals(top, mermaidPreSeen) && View.VerticalOffset == mermaidPreSeenOffset) return;
            mermaidPreSeen = top;
            mermaidPreSeenOffset = View.VerticalOffset;
            if (mermaidPreWork != null) return;
            mermaidPreWork = View.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(MermaidPreRenderNow));
        }
        void MermaidPreForget() { mermaidPreSeen = null; mermaidPreSeenOffset = double.NaN; }
        void MermaidPreRenderNow() {
            mermaidPreWork = null;
            if (disposed) return;
#if PROBES
            if (MermaidRender.PreRenderOff) return;
#endif
            if (Document == null || !Object.ReferenceEquals(Editor.Document, Document)) { MermaidPreForget(); return; }
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy) { MermaidPreForget(); return; }
            if (MermaidEditRecent()) { MermaidPreForget(); return; }
            if (!View.VisualLinesValid || View.VisualLines.Count == 0) { MermaidPreForget(); return; }
            VisualLine first = View.VisualLines[0];
            if (first == null || first.IsDisposed) { MermaidPreForget(); return; }
            DocumentLine top = CurrentDocumentLine(first.FirstDocumentLine);
            if (top == null) { MermaidPreForget(); return; }
            double viewport = Editor.ViewportHeight;
            if (viewport <= 0) viewport = View.ActualHeight;
            if (viewport <= 0) { MermaidPreForget(); return; }
            int firstNumber = top.LineNumber;
            int lastNumber = View.GetDocumentLineByVisualTop(View.VerticalOffset + viewport * (1 + MermaidRender.PreRenderBelow)).LineNumber;
            int lineCount = Document.LineCount;
            if (lastNumber > lineCount) lastNumber = lineCount;
            if (lastNumber < firstNumber) lastNumber = firstNumber;
            int prepared = 0;
#if PROBES
            int walked = 0;
#endif
            if (!blocks.TryEnsure(lastNumber, KeystrokeBlockScanLimit)) { MermaidPreForget(); return; }
            BlockState state = blocks.Before(firstNumber);
            for (int number = firstNumber; number <= lastNumber; number++) {
#if PROBES
                walked++;
#endif
                BlockState after = blocks.After(number);
                bool opens = state.Fence == '\0' && after.Fence != '\0';
                state = after;
                if (!opens) continue;
                DocumentLine line = Document.GetLineByNumber(number);
                if (IsUserCollapsedLine(line)) continue;
                LineInfo info = Info(line);
                if (!info.Mermaid) continue;
                if (mermaid != null && mermaid.ContainsKey(line)) continue;
                PrepareMermaid(line, info);
                prepared++;
                if (prepared >= MermaidRender.PreRenderBlocks) break;
            }
#if PROBES
            MermaidRender.DiagPrePasses++;
            MermaidRender.DiagPreLines += walked;
            MermaidRender.DiagPreBlocks += prepared;
#endif
        }
        internal MermaidPicture MermaidFoldedPicture(DocumentLine line) {
            if (mermaid == null) return null;
            MermaidBlock block;
            if (!mermaid.TryGetValue(line, out block)) return null;
            if (block.Dirty || block.Shown == null || !MermaidFoldInstalled(block)) return null;
            return block.Shown;
        }
        void MermaidDefer(MermaidBlock block) {
            block.CheckedRevision = mermaidSuffix.Revision;
            if (!block.Dirty) block.Wait = true;
            block.Dirty = true;
            MermaidFold(block, false);
            MermaidKick(false);
        }
        void MermaidInvalidateSuffix(int first) {
            if (mermaidOrder == null || mermaidOrder.Count == 0) return;
            mermaidSuffix.Invalidate(this, first);
            mermaidEdited = true;
            mermaidTopSeen = null;
            MermaidPreForget();
            foreach (VisualLine row in visible) {
                MermaidBlock block;
                if (row.IsDisposed || !mermaid.TryGetValue(row.FirstDocumentLine, out block) || !MermaidPending(block)) continue;
                bool wasFolded = block.Folded;
                MermaidDefer(block);
                if (!wasFolded) continue;
                if (mermaidReleased == null) mermaidReleased = new List<MermaidBlock>();
                mermaidReleased.Add(block);
            }
        }
        void MermaidChangingBlock(MermaidBlock block, int from, int to) {
#if PROBES
            MermaidRender.DiagEditBlockVisits++;
#endif
            if (!MermaidAlive(block.Opener)) { MermaidUnfold(block); mermaidEdited = true; return; }
            int first = block.Opener.LineNumber;
            int last = MermaidAlive(block.Closer) ? block.Closer.LineNumber : first + MermaidRender.BlockLines;
            if (last < first) last = first + MermaidRender.BlockLines;
            bool wasFolded = block.Folded;
            if (to >= first && from <= last) {
                block.Dirty = true;
                MermaidWatchAdd(block);
                mermaidEdited = true;
                if (wasFolded) MermaidFold(block, false);
            }
            if (wasFolded && !OwnsFoldSection(block.Opener, block.Section)) {
                block.Folded = false;
                mermaidEdited = true;
                if (mermaidReleased == null) mermaidReleased = new List<MermaidBlock>();
                mermaidReleased.Add(block);
            }
        }
        void MermaidChanging(DocumentLine firstLine, DocumentLine lastLine) {
            int from = firstLine.LineNumber, to = lastLine.LineNumber;
            mermaidFenceEdit = to - from > MermaidFenceLines;
            mermaidLongPlain = firstLine == lastLine && firstLine.Length > ParseLimit && HtmlTableBoundaryMask(firstLine) == 0;
            mermaidPreStateKnown = !mermaidFenceEdit && TryRenderState(to, out mermaidPreState);
            if (!mermaidFenceEdit && firstLine != lastLine) {
                for (DocumentLine line = firstLine; line != null; line = line.NextLine) {
                    if (MermaidFenceStart(line)) { mermaidFenceEdit = true; break; }
                    if (Object.ReferenceEquals(line, lastLine)) break;
                }
            }
            if (mermaid.Count == 0) return;
            HashSet<MermaidBlock> visited = mermaidWatch != null && mermaidWatch.Count > 0 ? new HashSet<MermaidBlock>() : null;
            List<MermaidBlock> watch = visited != null ? new List<MermaidBlock>(mermaidWatch) : null;
            int idx = MermaidLastOpenerAtOrBefore(to);
            for (int i = idx; i >= 0; i--) {
                MermaidBlock block = mermaidOrder[i];
                if (!MermaidAlive(block.Opener)) {
                    mermaidOrder.RemoveAt(i);
                    if (visited == null || visited.Add(block)) MermaidChangingBlock(block, from, to);
                    continue;
                }
                int first = block.Opener.LineNumber;
                bool hasCloser = MermaidAlive(block.Closer);
                int closerLine = hasCloser ? block.Closer.LineNumber : first + MermaidRender.BlockLines;
                if (visited == null || visited.Add(block)) MermaidChangingBlock(block, from, to);
                if (first < from - MermaidRender.BlockLines || !block.Dirty && hasCloser && closerLine < from) break;
            }
            if (watch != null) {
                for (int i = 0; i < watch.Count; i++) {
                    MermaidBlock block = watch[i];
                    if (visited.Add(block)) MermaidChangingBlock(block, from, to);
                }
            }
            if (mermaidFenceEdit) MermaidInvalidateSuffix(from);
        }
        const int MermaidFenceLines = 16;
        void MermaidChanged(int number, int lastNumber) {
            if (!mermaidFenceEdit) {
                if (lastNumber - number > MermaidFenceLines ||
                    RenderStructureChanged(number, lastNumber, mermaidPreStateKnown, mermaidPreState, mermaidLongPlain))
                    MermaidInvalidateSuffix(number);
            }
            mermaidFenceEdit = false;
            mermaidPreStateKnown = false;
            if (mermaidReleased != null && mermaidReleased.Count > 0) {
                foreach (MermaidBlock block in mermaidReleased)
                    if (MermaidAlive(block.Opener)) View.Redraw(block.Opener.Offset, block.Opener.Length);
                mermaidReleased.Clear();
            }
            if (mermaidEdited) { mermaidEdited = false; MermaidKick(true); }
        }
        bool MermaidInViewport(MermaidBlock block) {
            int first, last;
            if (!View.IsVisible || !View.VisualLinesValid || View.VisualLines.Count == 0 || !MermaidRange(block, out first, out last)) return false;
            var lines = View.VisualLines;
            return first <= lines[lines.Count - 1].LastDocumentLine.LineNumber && last >= lines[0].FirstDocumentLine.LineNumber;
        }
        void MermaidScheduleRetry(TimeSpan delay) {
            long due = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(delay.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
            if (mermaidRetryTimer != null && mermaidRetryTimer.IsEnabled && mermaidRetryDue <= due) return;
            if (mermaidRetryTimer == null) {
                mermaidRetryTimer = new DispatcherTimer(DispatcherPriority.Background, View.Dispatcher);
                mermaidRetryTimer.Tick += MermaidRetryTick;
            }
            mermaidRetryTimer.Stop();
            mermaidRetryDue = due;
            mermaidRetryTimer.Interval = delay;
            mermaidRetryTimer.Start();
        }
        void MermaidStopRetry() {
            if (mermaidRetryTimer == null) return;
            mermaidRetryTimer.Stop();
            mermaidRetryTimer.Tick -= MermaidRetryTick;
            mermaidRetryTimer = null;
        }
        void MermaidRetryTick(object sender, EventArgs e) {
            MermaidStopRetry();
            MermaidSync(true);
        }
        void MermaidTick(object sender, EventArgs e) {
            if (mermaidTimer != null) mermaidTimer.Stop();
            MermaidSync();
        }
        void MermaidCompleted(string key) {
            if (disposed || mermaid == null) return;
            foreach (MermaidBlock block in mermaid.Values) {
                if (block.Dirty || MermaidPending(block) || block.Key == null || !string.Equals(block.Key, key, StringComparison.Ordinal)) continue;
                MermaidSync();
                return;
            }
        }
        void MermaidSync(bool retryOnly = false) {
            if (disposed || mermaid == null || mermaid.Count == 0) return;
            if (frozen || Options.Busy || compositionLive || Editor.ImeBusy || Editor.Document != Document || (retryOnly && MermaidEditRecent())) {
                if (retryOnly) {
                    if (Editor.Document == Document && View.IsVisible) MermaidScheduleRetry(TimeSpan.FromMilliseconds(MermaidRender.DebounceMilliseconds));
                } else MermaidKick(true);
                return;
            }
            if (mermaidSuffix.From != null && !retryOnly) {
                if (!MermaidEditRecent()) {
                    int start = MermaidLastOpenerAtOrBefore(mermaidSuffix.From.Line - 1) + 1;
                    ValidateRenderSuffix(mermaidSuffix, mermaidOrder, start, b => b.Opener, MermaidPending, info => info.Mermaid, MermaidDiscard);
                }
                if (mermaidSuffix.From != null) MermaidKick(false);
            }
            List<MermaidBlock> dead = null, changed = null;
            List<bool> shows = null;
            foreach (MermaidBlock block in mermaid.Values) {
                if (IsUserCollapsedLine(block.Opener)) continue;
                if (MermaidPending(block)) continue;
                if (retryOnly && (block.Dirty || !MermaidInViewport(block))) continue;
                if (MermaidAlive(block.Opener) && !blocks.TryEnsure(block.Opener.LineNumber, MermaidRender.BlockLines)) {
                    MermaidKick(false);
                    continue;
                }
                if (!MermaidAlive(block.Opener) || !Info(block.Opener).Mermaid) {
                    if (dead == null) dead = new List<MermaidBlock>();
                    dead.Add(block);
                    continue;
                }
                int first, last;
                if (block.Dirty || (block.Closer != null && !MermaidRange(block, out first, out last))) MermaidScan(block);
                if (block.Source != null && block.Closer != null) {
                    MermaidKeyOf(block);
                    MermaidRequestIfNeeded(block);
                }
                bool was = MermaidFoldInstalled(block);
                MermaidPicture before = block.Shown;
                bool show = MermaidDecide(block);
                if (show == was && (!show || Object.ReferenceEquals(before, block.Shown))) { MermaidWatchUpdate(block); continue; }
                if (changed == null) { changed = new List<MermaidBlock>(); shows = new List<bool>(); }
                changed.Add(block);
                shows.Add(show);
            }
            bool all = false;
            if (dead != null) foreach (MermaidBlock block in dead) {
                if (MermaidFoldInstalled(block)) all = true;
                MermaidDrop(block);
            }
            if (changed != null) MermaidApply(changed, shows);
            if (all) View.Redraw();
        }
        bool MermaidLineVisible(int number) {
            if (visible == null) return false;
            for (int i = 0; i < visible.Length; i++) {
                VisualLine row = visible[i];
                if (row == null || row.IsDisposed || row.FirstDocumentLine.IsDeleted) continue;
                if (row.FirstDocumentLine.LineNumber == number) return true;
            }
            return false;
        }
        void MermaidApply(List<MermaidBlock> changed, List<bool> shows) {
            DocumentLine anchor = AnchorLine(caretLine);
            int anchorNumber = anchor == null || anchor.IsDeleted ? 0 : anchor.LineNumber;
            int postAnchor = anchorNumber;
            bool snapOpenerTop = false;
            for (int i = 0; i < changed.Count; i++) {
                if (!shows[i] || anchorNumber <= 0) continue;
                int first, last;
                if (!MermaidRange(changed[i], out first, out last) || anchorNumber <= first || anchorNumber > last) continue;
                int below = last < Document.LineCount ? last + 1 : 0;
                if (below > 0 && MermaidLineVisible(below)) {
                    anchorNumber = below;
                    postAnchor = below;
                } else {
                    postAnchor = first;
                    snapOpenerTop = true;
                }
                break;
            }
            bool above = snapOpenerTop;
            if (!above && anchorNumber > 0) {
                foreach (MermaidBlock block in changed)
                    if (block.Opener.LineNumber < anchorNumber) { above = true; break; }
            }
            double before = snapOpenerTop ? 0 : (above ? View.GetVisualTopByDocumentLine(anchorNumber) - View.VerticalOffset : 0);
            for (int i = 0; i < changed.Count; i++) {
                MermaidBlock block = changed[i];
                if (IsUserCollapsedLine(block.Opener)) continue;
                MermaidFold(block, shows[i]);
                int start = block.Opener.Offset;
                int end = MermaidAlive(block.Closer) ? block.Closer.EndOffset : block.Opener.EndOffset;
                View.Redraw(start, Math.Max(0, end - start));
                if (above && (!snapOpenerTop || block.Opener.LineNumber < postAnchor) &&
                    !disposed && MermaidAlive(block.Opener) && View.GetVisualLine(block.Opener.LineNumber) == null)
                    View.GetOrConstructVisualLine(block.Opener);
            }
            if (!above || mermaidAnchorWork != null || htmlTableAnchorWork != null) return;
            View.EnsureVisualLines();
            double after = View.GetVisualTopByDocumentLine(postAnchor) - View.VerticalOffset;
            if (Math.Abs(after - before) <= 0.5) return;
            scrolling = true;
            try { Editor.ScrollToVerticalOffset(View.VerticalOffset + (after - before)); }
            finally { scrolling = false; }
        }
        void MermaidRowNow(DocumentLine opener) {
#if PROBES
            if (MermaidRender.CaretAnchorOff) return;
#endif
            if (disposed || !MermaidAlive(opener)) return;
            if (View.GetVisualLine(opener.LineNumber) != null) return;
            View.GetOrConstructVisualLine(opener);
        }
        void MermaidCollectCaretRange(int from, int to, ref List<MermaidBlock> candidates, ref HashSet<MermaidBlock> seen) {
            int idx = MermaidLastOpenerAtOrBefore(to);
            for (int i = idx; i >= 0; i--) {
                MermaidBlock block = mermaidOrder[i];
                if (!MermaidAlive(block.Opener)) {
                    mermaidOrder.RemoveAt(i);
                    if (seen == null) seen = new HashSet<MermaidBlock>();
                    if (seen.Add(block)) {
                        if (candidates == null) candidates = new List<MermaidBlock>(2);
                        candidates.Add(block);
                    }
                    continue;
                }
                int first = block.Opener.LineNumber;
                bool hasCloser = MermaidAlive(block.Closer);
                int last = hasCloser ? block.Closer.LineNumber : first + MermaidRender.BlockLines;
                if (last < first) last = first + MermaidRender.BlockLines;
                if (to >= first && from <= last) {
                    if (seen == null) seen = new HashSet<MermaidBlock>();
                    if (seen.Add(block)) {
                        if (candidates == null) candidates = new List<MermaidBlock>(2);
                        candidates.Add(block);
                    }
                }
#if PROBES
                else if (seen == null || !seen.Contains(block)) {
    #if PROBES
                MermaidRender.DiagCaretBlockVisits++;
#endif
                }
#endif
                if (!block.Dirty && ((hasCloser && block.Closer.LineNumber < from) || first < from - MermaidRender.BlockLines)) break;
            }
        }
        void MermaidCaretMoved() {
            if (mermaidFlips != null) mermaidFlips.Clear();
            if (mermaid == null || mermaid.Count == 0) return;
            List<MermaidBlock> candidates = null;
            HashSet<MermaidBlock> seen = null;
            if (mermaidWatch != null && mermaidWatch.Count > 0) {
                candidates = new List<MermaidBlock>(mermaidWatch.Count + 2);
                seen = new HashSet<MermaidBlock>();
                foreach (MermaidBlock block in mermaidWatch)
                    if (seen.Add(block)) candidates.Add(block);
            }
            MermaidCollectCaretRange(caretLine, caretLine, ref candidates, ref seen);
            if (HasSelectionLines(selectionStart, selectionEnd))
                MermaidCollectCaretRange(selectionStart, selectionEnd, ref candidates, ref seen);
            if (candidates == null || candidates.Count == 0) return;
            int anchorLine = 0;
            double anchorY = 0;
            for (int c = 0; c < candidates.Count; c++) {
                MermaidBlock block = candidates[c];
                if (IsUserCollapsedLine(block.Opener)) continue;
#if PROBES
                MermaidRender.DiagCaretBlockVisits++;
#endif
                if (MermaidPending(block)) {
                    if (block.Folded && anchorLine == 0) MermaidAnchorTake(out anchorLine, out anchorY);
                    MermaidDefer(block);
                    MermaidRowNow(block.Opener);
                    continue;
                }
                if (MermaidAlive(block.Opener) && !Info(block.Opener).Mermaid) {
                    if (MermaidFoldInstalled(block)) {
                        if (anchorLine == 0) MermaidAnchorTake(out anchorLine, out anchorY);
                        MermaidFold(block, false);
                        MermaidRowNow(block.Opener);
                    }
                    block.Dirty = true;
                    MermaidWatchAdd(block);
                    MermaidKick(true);
                    continue;
                }
                if (block.Closer == null && !block.Dirty) { MermaidWatchUpdate(block); continue; }
                int first, last;
                if (!MermaidRange(block, out first, out last)) {
                    if (MermaidFoldInstalled(block)) {
                        if (anchorLine == 0) MermaidAnchorTake(out anchorLine, out anchorY);
                        MermaidFold(block, false);
                        MermaidRowNow(block.Opener);
                    }
                    if (!block.Dirty) { block.Dirty = true; MermaidWatchAdd(block); MermaidKick(true); }
                    else MermaidWatchUpdate(block);
                    continue;
                }
                if (block.Dirty) {
                    if (block.Wait || MermaidActive(first, last) || !Info(block.Opener).Mermaid) { MermaidWatchUpdate(block); continue; }
                    MermaidScan(block);
                    if (!MermaidRange(block, out first, out last)) { MermaidWatchUpdate(block); continue; }
                    if (block.Source != null) {
                        MermaidKeyOf(block);
                        MermaidRequestIfNeeded(block);
                    }
                    MermaidKick(false);
                }
                bool was = MermaidFoldInstalled(block);
                bool show = MermaidDecide(block);
                if (show == was) { MermaidWatchUpdate(block); continue; }
                if (anchorLine == 0) MermaidAnchorTake(out anchorLine, out anchorY);
                MermaidFold(block, show);
                MermaidRowNow(block.Opener);
                if (mermaidFlips == null) mermaidFlips = new List<int>();
                mermaidFlips.Add(first);
                mermaidFlips.Add(last);
            }
#if PROBES
            if (MermaidRender.CaretAnchorOff) return;
#endif
            if (anchorLine > 0) MermaidAnchorSchedule(anchorLine, anchorY);
        }
        bool MermaidFlipped(int number) {
            if (mermaidFlips == null) return false;
            for (int i = 0; i + 1 < mermaidFlips.Count; i += 2)
                if (number >= mermaidFlips[i] && number <= mermaidFlips[i + 1]) return true;
            return false;
        }
        int MermaidCaretTargetFor(MermaidBlock block, bool opener, bool closer, bool forward, int caretOffset, int target) {
            if (block.Dirty || MermaidPending(block) || block.Shown == null) return target;
            int first, last;
            if (!MermaidRange(block, out first, out last)) return target;
            if (!Info(block.Opener).Mermaid) return target;
            if (closer && last == Document.LineCount && caretOffset == Document.TextLength) return caretOffset;
            if (opener && !forward && last - first >= 2 && MermaidFoldInstalled(block)) return block.Closer.PreviousLine.EndOffset;
            return target;
        }
        int MermaidCaretTarget(DocumentLine line, bool forward, int caretOffset, int target) {
            if (mermaid == null || mermaid.Count == 0 || line == null) return target;
            MermaidBlock block;
            if (mermaid.TryGetValue(line, out block)) {
#if PROBES
                MermaidRender.DiagCaretBlockVisits++;
#endif
                return MermaidCaretTargetFor(block, true, false, forward, caretOffset, target);
            }
            int num = line.LineNumber;
            int idx = MermaidLastOpenerAtOrBefore(num);
            for (int i = idx; i >= 0; i--) {
                MermaidBlock candidate = mermaidOrder[i];
                if (!MermaidAlive(candidate.Opener)) { mermaidOrder.RemoveAt(i); continue; }
#if PROBES
                MermaidRender.DiagCaretBlockVisits++;
#endif
                if (Object.ReferenceEquals(candidate.Closer, line))
                    return MermaidCaretTargetFor(candidate, false, true, forward, caretOffset, target);
                if (!candidate.Dirty && MermaidAlive(candidate.Closer) && candidate.Closer.LineNumber < num) break;
                if (candidate.Opener.LineNumber < num - MermaidRender.BlockLines && !candidate.Dirty) break;
            }
            return target;
        }
        void MermaidMouseDown(object sender, MouseButtonEventArgs e) {
            if (mermaid == null || mermaid.Count == 0) return;
            if (disposed || e.Handled || Options.Busy || e.ChangedButton != MouseButton.Left || e.ClickCount != 1) return;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
            if (Options.ReadOnly || Editor.IsReadOnly) return;
            if (!MermaidPress(e.GetPosition(View))) return;
            e.Handled = true;
        }
        internal bool MermaidPress(Point point) {
            if (mermaid == null || mermaid.Count == 0) return false;
            int openerNumber;
            int target = MermaidPressTarget(new Point(point.X + View.HorizontalOffset, point.Y + View.VerticalOffset), out openerNumber);
            if (target < 0) return false;
            if (openerNumber > 0 && openerNumber <= Document.LineCount) {
                Editor.Focus();
                Editor.TextArea.ClearSelection();
                Editor.TextArea.Caret.Offset = target;
                return true;
            }
            Editor.Focus();
            Editor.TextArea.ClearSelection();
            Editor.TextArea.Caret.Offset = target;
            Editor.TextArea.Caret.BringCaretToView();
            return true;
        }
        internal int MermaidPressTarget(Point point) {
            int openerNumber;
            return MermaidPressTarget(point, out openerNumber);
        }
        internal int MermaidPressTarget(Point point, out int openerNumber) {
            openerNumber = 0;
            if (mermaid == null || mermaid.Count == 0) return -1;
            if (Document == null || Document.LineCount < 1 || !View.VisualLinesValid) return -1;
            double height = View.DocumentHeight;
            if (height <= 0) return -1;
            DocumentLine lastLine = Document.GetLineByNumber(Document.LineCount);
            MermaidBlock block = null;
            if (point.Y >= height) {
                foreach (MermaidBlock candidate in mermaid.Values)
                    if (Object.ReferenceEquals(candidate.Closer, lastLine) && MermaidFoldInstalled(candidate)) { block = candidate; break; }
                return block == null ? -1 : Document.TextLength;
            }
            VisualLine row = View.GetVisualLineFromVisualTop(point.Y);
            if (row == null || row.IsDisposed) return -1;
            if (!mermaid.TryGetValue(row.FirstDocumentLine, out block) || !MermaidFoldInstalled(block)) return -1;
            MermaidElement picture = null;
            foreach (VisualLineElement element in row.Elements) {
                picture = element as MermaidElement;
                if (picture != null) break;
            }
            if (picture == null || picture.Picture == null) return -1;
            DocumentLine inner = block.Opener.NextLine;
            if (Object.ReferenceEquals(block.Closer, lastLine)) {
                TextLine text = row.GetTextLine(picture.VisualColumn);
                double slotLeft = row.GetTextLineVisualXPosition(text, picture.VisualColumn);
                double width = picture.Picture.Width * picture.Scale;
                double left = slotLeft + Math.Max(0, (picture.Slot - width) / 2);
                if (point.X < left - 2 || point.X > left + width + 2) return Document.TextLength;
            }
            if (inner == null) return -1;
            openerNumber = block.Opener.LineNumber;
            return inner.Offset;
        }
        void MermaidAnchorTake(out int line, out double y) {
            line = 0;
            y = 0;
            if (Document == null || caretLine < 1 || caretLine > Document.LineCount) return;
            int number = caretLine;
            foreach (VisualLine row in visible) {
                if (row.IsDisposed || row.FirstDocumentLine.IsDeleted) continue;
                if (number < row.FirstDocumentLine.LineNumber || number > row.LastDocumentLine.LineNumber) continue;
                line = row.FirstDocumentLine.LineNumber;
                y = row.VisualTop - View.VerticalOffset;
                return;
            }
        }
        void MermaidAnchorSchedule(int line, double y) {
            MermaidAnchorCancel();
            double viewport = Editor.ViewportHeight;
            if (viewport <= 0) viewport = View.ActualHeight;
            double limit = viewport - View.DefaultLineHeight;
            if (limit < 0) limit = 0;
            if (y > limit) y = limit;
            if (y < 0) y = 0;
            mermaidAnchorLine = line;
            mermaidAnchorY = y;
            mermaidAnchorCaretLine = Editor.TextArea.Caret.Line;
            mermaidAnchorWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(MermaidAnchorSettle));
        }
        void MermaidAnchorCancel() {
            if (mermaidAnchorWork != null) { mermaidAnchorWork.Abort(); mermaidAnchorWork = null; }
            mermaidAnchorLine = 0;
            mermaidAnchorY = double.NaN;
            mermaidAnchorCaretLine = 0;
        }
        void MermaidAnchorSettle() {
            mermaidAnchorWork = null;
            int line = mermaidAnchorLine;
            double anchorY = mermaidAnchorY;
            int caretLine = mermaidAnchorCaretLine;
            mermaidAnchorLine = 0;
            mermaidAnchorY = double.NaN;
            mermaidAnchorCaretLine = 0;
            if (disposed || Document == null || !Object.ReferenceEquals(Editor.Document, Document)) return;
            if (line <= 0 || double.IsNaN(anchorY)) return;
            if (caretLine > 0 && Editor.TextArea.Caret.Line != caretLine) return;
            if (line > Document.LineCount) line = Document.LineCount;
            View.EnsureVisualLines();
            double target = View.GetVisualTopByDocumentLine(line) - anchorY;
            double maximum = Editor.ExtentHeight - Editor.ViewportHeight;
            if (maximum < 0) maximum = 0;
            if (target < 0) target = 0;
            if (target > maximum) target = maximum;
            scrolling = true;
            try { Editor.ScrollToVerticalOffset(target); }
            finally { scrolling = false; }
            int caretNumber = Editor.TextArea.Caret.Line;
            if (caretNumber < 1 || caretNumber > Document.LineCount || View.ActualHeight <= 0) return;
            double caretTop = View.GetVisualTopByDocumentLine(caretNumber);
            if (caretTop < target - 0.5 || caretTop > target + View.ActualHeight - 4) Editor.TextArea.Caret.BringCaretToView();
        }
    }
}
}
