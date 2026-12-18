using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
namespace MDNote {
// JsRT script execution is bound to the thread that made the context current.
internal sealed class MermaidResult {
    internal string Svg;
    internal double Width;
    internal double Height;
    internal string Error;
    internal bool TimedOut;
}
static class MermaidEngine {
#if PROBES
    internal static volatile Func<string, bool> DiagForceTimeLimit;
#endif
    internal static volatile bool Unavailable;
    internal static string StartupError;
    internal static int IdleMilliseconds = 60000;
    internal static int TimeLimitMilliseconds = 2000;
    internal const int MaxSourceChars = 20000;
#if PROBES
    internal static int DiagEngineStarts, DiagRenders, DiagDisposes, DiagInterrupts;
#endif

    static readonly object gate = new object();
    static readonly LinkedList<Job> waiting = new LinkedList<Job>();
    static Job running;
    static readonly Dictionary<object, Job> latest = new Dictionary<object, Job>();
    static volatile bool fatal;
    static Thread thread;
    static string hostFamily = "Segoe UI";
    static double hostPixelsPerDip = 1.0;
    static IntPtr hostRuntime;

    internal static bool EngineThreadAlive { get { lock (gate) { return thread != null && thread.IsAlive; } } }

    sealed class Job {
        internal object Key;
        internal string Source, Family;
        internal double Size, PixelsPerDip;
        internal Dispatcher Reply;
        internal Action<MermaidResult> Done;
        internal bool Sync;
        internal bool Completed;
        internal MermaidResult Result;
        internal bool Abandoned;
        internal bool Superseded;
    }


    internal static void Request(object key, string source, string fontFamily, double fontSize, double pixelsPerDip, Dispatcher reply, Action<MermaidResult> done) {
        Job job = new Job();
        job.Key = key;
        job.Source = source;
        job.Family = fontFamily;
        job.Size = fontSize;
        job.PixelsPerDip = pixelsPerDip;
        job.Reply = reply;
        job.Done = done;
        string refused = source != null && source.Length > MaxSourceChars ? "too large" : null;
        lock (gate) {
            if (key != null) { ReplaceLocked(key); latest[key] = job; }
            if (refused == null && Unavailable) refused = "unavailable";
            if (refused == null) {
                waiting.AddLast(job);
                EnsureEngineLocked();
                Monitor.PulseAll(gate);
            }
        }
        if (refused != null) Finish(job, Fail(refused));
    }

    static void ReplaceLocked(object key) {
        LinkedListNode<Job> node = waiting.First;
        while (node != null) {
            LinkedListNode<Job> next = node.Next;
            if (!node.Value.Sync && object.Equals(node.Value.Key, key)) { node.Value.Superseded = true; waiting.Remove(node); }
            node = next;
        }
        if (running != null && !running.Sync && object.Equals(running.Key, key)) running.Superseded = true;
        Job previous;
        if (latest.TryGetValue(key, out previous)) previous.Superseded = true;
    }
    static void ForgetLocked(Job job) {
        Job current;
        if (job.Key != null && latest.TryGetValue(job.Key, out current) && current == job) latest.Remove(job.Key);
    }

#if PROBES
    internal static long DiagPromotes;
#endif
    internal static void Promote(object key) {
        if (key == null) return;
        lock (gate) {
            LinkedListNode<Job> target = null;
            for (LinkedListNode<Job> node = waiting.First; node != null; node = node.Next) {
                if (!node.Value.Sync && object.Equals(node.Value.Key, key)) { target = node; break; }
            }
            if (target == null) return;
            LinkedListNode<Job> afterSync = null;
            for (LinkedListNode<Job> node = waiting.First; node != null && node.Value.Sync; node = node.Next) afterSync = node;
            if (afterSync == null) {
                if (target == waiting.First) return;
                waiting.Remove(target);
                waiting.AddFirst(target);
            } else {
                if (afterSync.Next == target) return;
                waiting.Remove(target);
                waiting.AddAfter(afterSync, target);
            }
#if PROBES
            DiagPromotes++;
#endif
        }
    }

    internal static MermaidResult RenderSync(string source, string fontFamily, double fontSize, double pixelsPerDip, int waitMilliseconds) {
        if (IsEngineThread()) return Fail("reentrant");
        if (Unavailable) return Fail("unavailable");
        if (source != null && source.Length > MaxSourceChars) return Fail("too large");
        Job job = new Job();
        job.Key = null;
        job.Source = source;
        job.Family = fontFamily;
        job.Size = fontSize;
        job.PixelsPerDip = pixelsPerDip;
        job.Sync = true;
        int wait = waitMilliseconds < 1 ? 1 : waitMilliseconds;
        lock (gate) {
            if (Unavailable) return Fail("unavailable");
            waiting.AddFirst(job);
            EnsureEngineLocked();
            Monitor.PulseAll(gate);
            int start = Environment.TickCount;
            while (!job.Completed) {
                int remaining = wait - unchecked(Environment.TickCount - start);
                if (remaining <= 0) break;
                Monitor.Wait(gate, remaining);
            }
            if (job.Completed && job.Result != null) return job.Result;
            job.Abandoned = true;
            return Fail("timeout", true);
        }
    }

    static bool IsEngineThread() {
        lock (gate) return thread != null && Thread.CurrentThread == thread;
    }

    static MermaidResult Fail(string message, bool timedOut = false) {
        return new MermaidResult { Error = message, TimedOut = timedOut };
    }
    static MermaidResult ScriptTimeLimit() { return Fail("time limit", true); }

    static void Deliver(Job job, MermaidResult result) {
        bool deliver;
        lock (gate) { deliver = !job.Superseded; ForgetLocked(job); }
        if (deliver) SafeDone(job.Done, result);
    }

    static void SafeDone(Action<MermaidResult> done, MermaidResult result) {
        try { done(result); } catch (Exception) { }
    }

    static void Finish(Job job, MermaidResult result) {
        lock (gate) {
            job.Result = result;
            job.Completed = true;
            Monitor.PulseAll(gate);
            if (job.Sync || job.Done == null) { ForgetLocked(job); return; }
        }
        Dispatcher reply = job.Reply;
        if (reply == null) { Deliver(job, result); return; }
        bool posted = false;
        try {
            if (!reply.HasShutdownStarted) {
                reply.BeginInvoke(DispatcherPriority.Background, new Action(delegate { Deliver(job, result); }));
                posted = true;
            }
        } catch (Exception) { }
        if (!posted) { lock (gate) ForgetLocked(job); }
    }

    static void NoteFault(Exception ex) {
        if (!(ex is AccessViolationException)) return;
        if (!fatal) StartupError = ex.GetType().Name + ": " + ex.Message;
        Unavailable = true;
        fatal = true;
    }


    static void EnsureEngineLocked() {
        if (Unavailable) return;
        if (thread != null && thread.IsAlive) return;
        Thread created = new Thread(Run);
        created.SetApartmentState(ApartmentState.STA);
        created.IsBackground = true;
        created.Name = "MDNote Mermaid";
        thread = created;
        created.Start();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
    [System.Security.SecurityCritical]
    static Engine StartEngine() {
        if (fatal) return null;
        Engine engine = new Engine();
        string error;
        bool ok;
        try { ok = engine.Start(out error); }
        catch (Exception ex) {
            NoteFault(ex);
            ok = false;
            error = ex.GetType().Name + ": " + ex.Message;
        }
        if (ok && !fatal) {
#if PROBES
            lock (gate) DiagEngineStarts++;
#endif
            return engine;
        }
        lock (gate) { Unavailable = true; if (error != null) StartupError = error; }
        try { engine.Dispose(); } catch (Exception ex) { NoteFault(ex); }
        return null;
    }

    // .NET Framework 4.8 does not deliver native access violations to ordinary catch blocks by default.
    [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
    [System.Security.SecurityCritical]
    static void Run() {
        Engine engine = null;
        try {
            engine = StartEngine();
            if (engine == null) { FailWaiting("unavailable"); return; }
            Loop(ref engine);
        } catch (Exception ex) {
            NoteFault(ex);
            lock (gate) { Unavailable = true; StartupError = ex.GetType().Name + ": " + ex.Message; }
            try { if (engine != null) engine.Dispose(); } catch (Exception inner) { NoteFault(inner); }
            Job current;
            lock (gate) { current = running; running = null; }
            if (current != null) Finish(current, Fail("unavailable"));
            FailWaiting("unavailable");
        } finally {
            try {
                Dispatcher dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
                if (dispatcher != null) dispatcher.InvokeShutdown();
            } catch (Exception) { }
        }
    }
    static void Loop(ref Engine engine) {
        int renders = 0;
        int lastWork = Environment.TickCount;
        while (true) {
            Job job = null;
            bool exit = false;
            lock (gate) {
                while (true) {
                    if (waiting.Count > 0) {
                        job = waiting.First.Value;
                        waiting.RemoveFirst();
                        running = job;
                        break;
                    }
                    int idle = IdleMilliseconds;
                    if (idle < 1) idle = 1;
                    int elapsed = unchecked(Environment.TickCount - lastWork);
                    int remaining = idle - elapsed;
                    if (remaining <= 0) { exit = true; break; }
                    Monitor.Wait(gate, remaining > 500 ? 500 : remaining);
                }
            }
            if (exit) {
                engine.Dispose();
                widths.Clear();
                faces.Clear();
                lock (gate) {
                    thread = null;
                    if (waiting.Count > 0) EnsureEngineLocked();
                }
                return;
            }
            bool abandoned, superseded;
            lock (gate) { abandoned = job.Abandoned; superseded = job.Superseded; }
            if (abandoned || superseded) {
                lock (gate) { running = null; ForgetLocked(job); }
                lastWork = Environment.TickCount;
                continue;
            }
            MermaidResult result = null;
#if PROBES
            Func<string, bool> forceTimeLimit = DiagForceTimeLimit;
            if (forceTimeLimit != null && forceTimeLimit(job.Source)) result = ScriptTimeLimit();
#endif
            if (result == null) result = engine.Render(job.Source, job.Family, job.Size, job.PixelsPerDip);
            renders++;
            bool deliver;
            lock (gate) { deliver = !job.Superseded; running = null; if (!deliver) ForgetLocked(job); }
            if (deliver) Finish(job, result);
            if (fatal) {
                engine.Dispose();
                FailWaiting("unavailable");
                return;
            }
            if (engine.Broken) {
                engine.Dispose();
                engine = StartEngine();
                if (engine == null) { FailWaiting("unavailable"); return; }
                renders = 0;
            }
            bool empty;
            lock (gate) empty = waiting.Count == 0;
            if (empty || renders % 10 == 0) engine.Garbage();
            lastWork = Environment.TickCount;
        }
    }

    static void FailWaiting(string message) {
        var failed = new List<Job>();
        lock (gate) {
            while (waiting.Count > 0) {
                failed.Add(waiting.First.Value);
                waiting.RemoveFirst();
            }
            thread = null;
        }
        foreach (Job job in failed) Finish(job, Fail(message));
    }


    internal static double MeasureText(string text, double size, int flags) {
        try {
            if (text == null) text = "";
            if (double.IsNaN(size) || size < 1) size = 1;
            if (size > 400) size = 400;
            if ((flags & 24) != 0) size = size / 1.2;
            double pixelsPerDip = hostPixelsPerDip;
            string family = (flags & 4) != 0 ? "Consolas" : hostFamily;
            string key = family + "|" + (flags & 7).ToString(CultureInfo.InvariantCulture) + "|" + size.ToString("0.###", CultureInfo.InvariantCulture)
                + "|" + pixelsPerDip.ToString("0.###", CultureInfo.InvariantCulture) + "|" + text;
            double width;
            if (widths.TryGetValue(key, out width)) return width;
            string faceKey = family + "|" + (flags & 3).ToString(CultureInfo.InvariantCulture);
            Typeface face;
            if (!faces.TryGetValue(faceKey, out face)) {
                face = new Typeface(new FontFamily(family), (flags & 2) != 0 ? FontStyles.Italic : FontStyles.Normal, (flags & 1) != 0 ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                if (faces.Count >= 64) faces.Clear();
                faces[faceKey] = face;
            }
            FormattedText formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.Black, pixelsPerDip);
            width = formatted.WidthIncludingTrailingWhitespace;
            if (widths.Count >= 20000) widths.Clear();
            widths[key] = width;
            return width;
        } catch (Exception) {
            return 0;
        }
    }
    static readonly Dictionary<string, Typeface> faces = new Dictionary<string, Typeface>(StringComparer.Ordinal);
    static readonly Dictionary<string, double> widths = new Dictionary<string, double>(StringComparer.Ordinal);


    static string BuildCall(string source, string family, double size) {
        return "(function(){try{var r=pele.render(" + JsString(source) + ",{fontFamily:" + JsString(string.IsNullOrEmpty(family) ? "Segoe UI" : family)
            + ",fontSize:" + size.ToString("0.###", CultureInfo.InvariantCulture)
            + ",links:false,measurer:{width:function(t,s,f){return hostMeasure(t,s,f);}}});"
            + "return 'OK|'+r.width+'|'+r.height+'|'+r.svg;}catch(e){return 'ERR|'+(e&&e.message?e.message:String(e));}})()";
    }
    static string JsString(string s) {
        if (s == null) s = "";
        StringBuilder b = new StringBuilder("\"");
        foreach (char c in s) {
            if (c == '"' || c == '\\') { b.Append('\\').Append(c); }
            else if (c < 32 || c > 126) { b.Append("\\u").Append(((int)c).ToString("x4")); }
            else b.Append(c);
        }
        return b.Append('"').ToString();
    }

    sealed class Engine {
        IntPtr runtime, context;
        static Native.NativeFn keep;
        int cookie;
        readonly object timerLock = new object();
        Timer timer;
        int generation;
        bool disposed;
        internal bool Broken;

        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        internal bool Start(out string error) {
            error = null;
            IntPtr rt = IntPtr.Zero, ctx = IntPtr.Zero;
            try {
                int code = Native.JsCreateRuntime(Native.AllowScriptInterrupt | Native.DisableEval, IntPtr.Zero, out rt);
                if (code != 0) { error = "runtime 0x" + code.ToString("x"); return false; }
                runtime = rt;
                code = Native.JsCreateContext(rt, out ctx);
                if (code != 0) { error = "context 0x" + code.ToString("x"); return false; }
                code = Native.JsSetCurrentContext(ctx);
                if (code != 0) { error = "current context 0x" + code.ToString("x"); return false; }
                context = ctx;
                IntPtr glob = IntPtr.Zero, id = IntPtr.Zero, function;
                if (keep == null) keep = Native.MeasureFn;
                code = Native.JsCreateFunction(keep, IntPtr.Zero, out function);
                if (code == 0) code = Native.JsGetGlobalObject(out glob);
                if (code == 0) code = Native.JsGetPropertyIdFromName("hostMeasure", out id);
                if (code == 0) code = Native.JsSetProperty(glob, id, function, true);
                if (code != 0) { error = "measurer 0x" + code.ToString("x") + ExceptionText(); return false; }
                string bundle = Bundle();
                if (bundle == null) { error = "resource pele.js.deflate is missing"; return false; }
                IntPtr result;
                code = Native.JsRunScript(bundle, new IntPtr(++cookie), "pele.js", out result);
                if (code != 0) { error = "bundle 0x" + code.ToString("x") + ExceptionText(); return false; }
                return true;
            } catch (DllNotFoundException ex) { error = "chakra.dll: " + ex.Message; }
            catch (EntryPointNotFoundException ex) { error = "chakra.dll entry point: " + ex.Message; }
            catch (BadImageFormatException ex) { error = "chakra.dll image: " + ex.Message; }
            catch (SEHException ex) { error = "chakra.dll fault: " + ex.Message; }
            catch (Exception ex) { NoteFault(ex); error = ex.GetType().Name + ": " + ex.Message; }
            return false;
        }
        static string Bundle() {
            using (Stream raw = Assembly.GetExecutingAssembly().GetManifestResourceStream("pele.js.deflate")) {
                if (raw == null) return null;
                using (DeflateStream deflate = new DeflateStream(raw, CompressionMode.Decompress))
                using (StreamReader reader = new StreamReader(deflate, new UTF8Encoding(false)))
                    return reader.ReadToEnd();
            }
        }
        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        static string ExceptionText() {
            if (fatal) return "";
            try {
                IntPtr exception;
                if (Native.JsGetAndClearException(out exception) != 0 || exception == IntPtr.Zero) return "";
                return ": " + Native.Str(exception);
            } catch (Exception ex) { NoteFault(ex); return ""; }
        }

        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        internal MermaidResult Render(string source, string family, double size, double pixelsPerDip) {
            MermaidResult result = new MermaidResult();
            if (fatal || runtime == IntPtr.Zero || context == IntPtr.Zero) { result.Error = "unavailable"; return result; }
            hostRuntime = runtime;
            hostFamily = string.IsNullOrEmpty(family) ? "Segoe UI" : family;
            hostPixelsPerDip = double.IsNaN(pixelsPerDip) || pixelsPerDip < 0.25 || pixelsPerDip > 16 ? 1.0 : pixelsPerDip;
            if (double.IsNaN(size) || size < 4) size = 4;
            if (size > 128) size = 128;
#if PROBES
            DiagRenders++;
#endif
            string call = BuildCall(source, hostFamily, size);
            Arm();
            IntPtr value = IntPtr.Zero;
            int code;
            try { code = Native.JsRunScript(call, new IntPtr(++cookie), "", out value); }
            catch (Exception ex) {
                NoteFault(ex);
                Disarm();
                Broken = true;
                result.Error = fatal ? "unavailable" : ex.GetType().Name + ": " + ex.Message;
                return result;
            }
            Disarm();
            if (fatal) { Broken = true; result.Error = "unavailable"; return result; }
            if (code == 0) {
                if (ExecutionDisabled()) Recover();
                string payload = "";
                try { if (!fatal) payload = Native.Str(value); } catch (Exception ex) { NoteFault(ex); }
                if (fatal) { Broken = true; result.Error = "unavailable"; return result; }
                if (payload.StartsWith("OK|", StringComparison.Ordinal)) {
                    string[] parts = payload.Split(new char[] { '|' }, 4);
                    double number;
                    if (parts.Length == 4 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out number)) result.Width = number;
                    if (parts.Length == 4 && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out number)) result.Height = number;
                    if (parts.Length == 4) result.Svg = parts[3];
                    if (result.Svg == null || result.Svg.Length == 0) result.Error = "empty svg";
                } else if (payload.StartsWith("ERR|", StringComparison.Ordinal)) {
                    result.Error = payload.Substring(4);
                } else {
                    result.Error = payload.Length == 0 ? "no result" : payload;
                }
                return result;
            }
            if (ExecutionDisabled() || code == Native.ErrorScriptTerminated || code == Native.ErrorInDisabledState) {
                Recover();
                return ScriptTimeLimit();
            }
            string text = ExceptionText();
            result.Error = text.Length > 2 ? text.Substring(2) : "script 0x" + code.ToString("x");
            return result;
        }

        void Arm() {
            lock (timerLock) {
                generation++;
                if (disposed) return;
                int token = generation;
                int limit = TimeLimitMilliseconds < 1 ? 1 : TimeLimitMilliseconds;
                if (timer != null) timer.Dispose();
                timer = new Timer(delegate(object state) { OnTimeLimit(token); }, null, limit, Timeout.Infinite);
            }
        }
        void Disarm() {
            lock (timerLock) {
                generation++;
                if (timer != null) { timer.Dispose(); timer = null; }
            }
        }
        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        void OnTimeLimit(int token) {
            lock (timerLock) {
                if (fatal || disposed || token != generation || runtime == IntPtr.Zero) return;
                try {
#if PROBES
                    DiagInterrupts++;
#endif
                    Native.JsDisableRuntimeExecution(runtime);
                } catch (Exception ex) { NoteFault(ex); }
            }
        }
        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        bool ExecutionDisabled() {
            if (fatal) return false;
            try {
                bool disabled;
                if (Native.JsIsRuntimeExecutionDisabled(runtime, out disabled) != 0) return true;
                return disabled;
            } catch (Exception ex) { NoteFault(ex); return false; }
        }
        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        void Recover() {
            if (fatal) { Broken = true; return; }
            try {
                if (Native.JsEnableRuntimeExecution(runtime) != 0) { Broken = true; return; }
                bool disabled;
                if (Native.JsIsRuntimeExecutionDisabled(runtime, out disabled) != 0 || disabled) { Broken = true; return; }
                IntPtr exception;
                Native.JsGetAndClearException(out exception);
            } catch (Exception ex) { NoteFault(ex); Broken = true; }
        }
        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        internal void Garbage() {
            if (fatal) return;
            try { Native.JsCollectGarbage(runtime); } catch (Exception ex) { NoteFault(ex); }
        }

        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        internal void Dispose() {
            IntPtr rt, ctx;
            lock (timerLock) {
                disposed = true;
                generation++;
                if (timer != null) { timer.Dispose(); timer = null; }
                rt = runtime;
                ctx = context;
                runtime = IntPtr.Zero;
                context = IntPtr.Zero;
            }
            if (rt != IntPtr.Zero && hostRuntime == rt) hostRuntime = IntPtr.Zero;
            if (fatal) return;
            if (ctx != IntPtr.Zero) {
                try { Native.JsSetCurrentContext(IntPtr.Zero); } catch (Exception ex) { NoteFault(ex); }
            }
            if (rt != IntPtr.Zero && !fatal) {
                try { Native.JsDisposeRuntime(rt); } catch (Exception ex) { NoteFault(ex); }
#if PROBES
                lock (gate) DiagDisposes++;
#endif
            }
        }
    }

    static class Native {
        internal const int AllowScriptInterrupt = 0x2;
        internal const int DisableEval = 0x10;
        internal const int ErrorInDisabledState = 0x10009;
        internal const int ErrorScriptException = 0x30001;
        internal const int ErrorScriptTerminated = 0x30003;

        [DllImport("chakra.dll")] internal static extern int JsCreateRuntime(int attributes, IntPtr threadService, out IntPtr runtime);
        [DllImport("chakra.dll")] internal static extern int JsCreateContext(IntPtr runtime, out IntPtr context);
        [DllImport("chakra.dll")] internal static extern int JsSetCurrentContext(IntPtr context);
        [DllImport("chakra.dll")] internal static extern int JsDisposeRuntime(IntPtr runtime);
        [DllImport("chakra.dll", CharSet = CharSet.Unicode)] internal static extern int JsRunScript(string script, IntPtr sourceContext, string sourceUrl, out IntPtr result);
        [DllImport("chakra.dll")] internal static extern int JsConvertValueToString(IntPtr value, out IntPtr str);
        [DllImport("chakra.dll")] internal static extern int JsStringToPointer(IntPtr value, out IntPtr chars, out UIntPtr length);
        [DllImport("chakra.dll")] internal static extern int JsGetAndClearException(out IntPtr exception);
        [DllImport("chakra.dll")] internal static extern int JsGetGlobalObject(out IntPtr global);
        [DllImport("chakra.dll", CharSet = CharSet.Unicode)] internal static extern int JsGetPropertyIdFromName(string name, out IntPtr id);
        [DllImport("chakra.dll")] internal static extern int JsSetProperty(IntPtr obj, IntPtr id, IntPtr value, bool strict);
        [DllImport("chakra.dll")] internal static extern int JsCreateFunction(NativeFn fn, IntPtr state, out IntPtr func);
        [DllImport("chakra.dll")] internal static extern int JsNumberToDouble(IntPtr value, out double d);
        [DllImport("chakra.dll")] internal static extern int JsDoubleToNumber(double d, out IntPtr value);
        [DllImport("chakra.dll")] internal static extern int JsGetUndefinedValue(out IntPtr undefinedValue);
        [DllImport("chakra.dll")] internal static extern int JsDisableRuntimeExecution(IntPtr runtime);
        [DllImport("chakra.dll")] internal static extern int JsEnableRuntimeExecution(IntPtr runtime);
        [DllImport("chakra.dll")] internal static extern int JsCollectGarbage(IntPtr runtime);
        // Chakra writes a C++ bool (one byte) here, so it must not be marshalled as a Win32 BOOL.
        [DllImport("chakra.dll")] internal static extern int JsIsRuntimeExecutionDisabled(IntPtr runtime, [MarshalAs(UnmanagedType.I1)] out bool disabled);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        internal delegate IntPtr NativeFn(IntPtr callee, bool isConstruct, IntPtr args, ushort argCount, IntPtr state);

        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        [System.Security.SecurityCritical]
        internal static IntPtr MeasureFn(IntPtr callee, bool isConstruct, IntPtr args, ushort argCount, IntPtr state) {
            IntPtr answer = IntPtr.Zero, fallback = callee;
            try {
                if (argCount >= 1 && args != IntPtr.Zero) {
                    IntPtr self = Marshal.ReadIntPtr(args, 0);
                    if (self != IntPtr.Zero) fallback = self;
                }
                if (!fatal && argCount >= 4 && !Disabled()) {
                    IntPtr text = Marshal.ReadIntPtr(args, IntPtr.Size);
                    IntPtr sizeValue = Marshal.ReadIntPtr(args, IntPtr.Size * 2);
                    IntPtr styleValue = Marshal.ReadIntPtr(args, IntPtr.Size * 3);
                    double size, style;
                    if (JsNumberToDouble(sizeValue, out size) == 0 && JsNumberToDouble(styleValue, out style) == 0) {
                        double width = MermaidEngine.MeasureText(Str(text), size, (int)style);
                        if (JsDoubleToNumber(width, out answer) != 0) answer = IntPtr.Zero;
                    }
                }
            } catch (Exception ex) { MermaidEngine.NoteFault(ex); answer = IntPtr.Zero; }
            if (answer == IntPtr.Zero && !fatal) {
                try { if (JsDoubleToNumber(0, out answer) != 0) answer = IntPtr.Zero; } catch (Exception ex) { MermaidEngine.NoteFault(ex); answer = IntPtr.Zero; }
            }
            if (answer == IntPtr.Zero && !fatal) {
                try { if (JsGetUndefinedValue(out answer) != 0) answer = IntPtr.Zero; } catch (Exception ex) { MermaidEngine.NoteFault(ex); answer = IntPtr.Zero; }
            }
            return answer != IntPtr.Zero ? answer : fallback;
        }
        static bool Disabled() {
            IntPtr rt = hostRuntime;
            bool disabled;
            if (rt == IntPtr.Zero) return false;
            return JsIsRuntimeExecutionDisabled(rt, out disabled) == 0 && disabled;
        }
        internal static string Str(IntPtr value) {
            IntPtr str, chars;
            UIntPtr length;
            if (JsConvertValueToString(value, out str) != 0) return "";
            if (JsStringToPointer(str, out chars, out length) != 0) return "";
            return Marshal.PtrToStringUni(chars, (int)length.ToUInt32());
        }
    }
}
}
