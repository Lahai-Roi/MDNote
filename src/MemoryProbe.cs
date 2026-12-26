using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime;
using System.Text;
using System.Windows;
using System.Windows.Threading;
namespace MDNote {public partial class MainWindow {
internal static int VerifyMemory(string outDir){return MemoryProbe.Run(outDir);}
// --memory-probe <dir>: memory of one window holding a small document (11-09 appinn review: "90+ MB"),
// in the live and the basic view, measured after the window settled for a few seconds. Informational:
// always PASS, the numbers are the result. Generated text only.
// The same run also measures a second window, ten tabs, the loaded native modules and a compacting-GC
// pass, and MDNOTE_MEM_SOFTWARE=1 renders in software for comparison. Still informational: always PASS.
internal static class MemoryProbe {
    static StringBuilder report;static string progressFile;
    const string SmallFixture="# 제목\n\n본문 **굵게** 한 줄과 `코드`.\n\n- 목록\n- 항목\n\n> 인용\n\n| a | b |\n| --- | --- |\n| 1 | 2 |\n";
    internal static int Run(string outputDirectory){
        string outRoot=Path.GetFullPath(outputDirectory);Directory.CreateDirectory(outRoot);
        bool software=Environment.GetEnvironmentVariable("MDNOTE_MEM_SOFTWARE")=="1";
        report=new StringBuilder("# memory-probe (MB)\n");report.Append("render mode: ").Append(software?"software":"default").Append('\n');
        progressFile=Path.Combine(outRoot,"memory-progress.txt");
        bool oldLive=ProbeDefaults.Live,oldSelf=Program.IsSelfTest;
        try{
            Program.IsSelfTest=true;
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            if(software)System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            Sample("process start (before any window)");
            MeasureMode(true,"live");
            Step("native modules");SampleModules();
            MeasureMode(false,"basic");
            MeasureTwoWindows();
            MeasureWindowsCollected();
            MeasureFrontMatterReleased();
            MeasureTenTabs();
            MeasureLargeDocument(outRoot);
            VerifyLargeHeapTrimAndModeHistory(outRoot);
            report.Append("\n## loaded assemblies\n");
            foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies())report.Append("- ").Append(assembly.GetName().Name).Append('\n');
            AppendGcSummary();
        }catch(Exception ex){report.Append("EXCEPTION ").Append(ex.ToString().Replace("\r\n","\\n")).Append('\n');}
        finally{ProbeDefaults.Live=oldLive;Program.IsSelfTest=oldSelf;}
        try{
            File.WriteAllText(Path.Combine(outRoot,"memory-probe.txt"),report.ToString(),new UTF8Encoding(false));
            if(leakFailures>0){File.WriteAllText(Path.Combine(outRoot,"memory-FAIL.txt"),report.ToString(),new UTF8Encoding(false));return 1;}
            File.WriteAllText(Path.Combine(outRoot,"memory-PASS.txt"),report.ToString(),new UTF8Encoding(false));
        }catch(Exception){return 2;}
        return 0;
    }
    static void MeasureMode(bool live,string name){
        MainWindow window=null;
        bool old=ProbeDefaults.Live;ProbeDefaults.Live=live;
        try{
            Step(name+" create");window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();window.Left=-20000;window.SetMode(true);LongLineBench.Idle();window.UpdateLayout();
        }finally{ProbeDefaults.Live=old;}
        string fixture=SmallFixture;
        window.SetText(fixture);window.saved=fixture;window.recoveredDocument=false;
        LongLineBench.Idle();window.SetMode(true);window.SetLiveMode(live);LongLineBench.Idle();
        Step(name+" text set");Wait(8000);Step(name+" waited");
        Sample(name+" window, small document, 8 s idle");
        FullGcSample(name+" after full GC");
        LohCompactSample(name+" after LOH compact");
        Step(name+" closing");CloseWindow(window);
    }
    // One live window with the same fixture as MeasureMode, for the two-window and ten-tab parts.
    static MainWindow CreateLiveWindow(){
        MainWindow window=null;bool old=ProbeDefaults.Live;ProbeDefaults.Live=true;
        try{
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();window.Left=-20000;window.SetMode(true);LongLineBench.Idle();window.UpdateLayout();
        }finally{ProbeDefaults.Live=old;}
        window.SetText(SmallFixture);window.saved=SmallFixture;window.recoveredDocument=false;
        LongLineBench.Idle();window.SetMode(true);window.SetLiveMode(true);LongLineBench.Idle();
        return window;
    }
    static void CloseWindow(MainWindow window){
        if(window==null)return;
        try{
            window.FlushDocumentChanges();
            if(window.HasUnsavedChanges){
                if(window.savedBaseline!=null&&window.source!=null&&window.source.Document!=null){
                    window.savedBaseline=SavedBaseline.Capture(window.source.Document);
                    window.sourceSnapshotDirty=false;
                }else{
                    window.saved=window.text;
                }
            }
            window.savedTextMode=window.PlainText;
            window.recoveredDocument=false;
            window.CaptureTab();
            foreach(var document in window.documents){
                if(document.SavedBaseline==null&&!document.TextElided)document.Saved=document.Text;
                document.Dirty=false;document.Recovered=false;
            }
            window.Close();
        }catch(Exception){}
        LongLineBench.Idle();
    }
    // A second window in the same process: the first one is already warm, so the delta covers the
    // marginal cost of another window (and another live session), not the one-time WPF start-up.
    static void MeasureTwoWindows(){
        MainWindow first=null,second=null;
        try{
            Step("two windows create first");first=CreateLiveWindow();Wait(8000);Step("two windows first waited");
            Sample("two windows: first window, 8 s idle");
            long workingBefore,privateBefore,managedBefore;
            Usage(out workingBefore,out privateBefore,out managedBefore);
            Step("two windows create second");second=CreateLiveWindow();Wait(8000);Step("two windows second waited");
            Sample("two windows: second window added, 8 s idle");
            long workingAfter,privateAfter,managedAfter;
            Usage(out workingAfter,out privateAfter,out managedAfter);
            report.Append("- two windows: second window delta: working set=").Append(Mb(workingAfter-workingBefore))
                .Append(", private=").Append(Mb(privateAfter-privateBefore))
                .Append(", managed heap=").Append(Mb(managedAfter-managedBefore)).Append('\n');
            Step("two windows closing");CloseWindow(second);second=null;CloseWindow(first);first=null;
            FullGcSample("two windows: both closed, after full GC");
        }finally{CloseWindow(second);CloseWindow(first);}
    }
    // 2.6.0 leak checks. A closed window must be collectable (heading-button descriptor handlers used to root it)
    // and the front-matter memo must not pin the last document string. Unlike the numbers above these are
    // verdicts: a survivor is written as LEAK and the probe returns 1 instead of writing memory-PASS.txt.
    static int leakFailures;
    // NoInlining: the window locals must be dead when the caller collects, or a debug JIT keeps them alive.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void OpenAndCloseTwoWindows(out WeakReference first,out WeakReference second){
        MainWindow a=CreateLiveWindow();MainWindow b=CreateLiveWindow();
        first=new WeakReference(a);second=new WeakReference(b);
        Wait(1500);CloseWindow(b);CloseWindow(a);
    }
    static bool CollectUntilDead(WeakReference[] targets){
        for(int round=0;round<6;round++){
            Wait(500);GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            bool alive=false;for(int i=0;i<targets.Length;i++)if(targets[i].IsAlive)alive=true;
            if(!alive)return true;
        }
        return false;
    }
    static void MeasureWindowsCollected(){
        try{
            WeakReference first,second;Step("collect check open and close");
            OpenAndCloseTwoWindows(out first,out second);
            bool dead=CollectUntilDead(new WeakReference[]{first,second});
            if(!dead)leakFailures++;
            report.Append("- ").Append(dead?"two windows opened and closed: both collected after full GC":"LEAK two windows opened and closed: a closed window is still alive after full GC (first alive="+first.IsAlive+", second alive="+second.IsAlive+")").Append('\n');
        }catch(Exception ex){leakFailures++;report.Append("LEAK check EXCEPTION ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');}
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void OpenAndCloseFrontMatterDocument(out WeakReference document,out WeakReference window){
        var builder=new StringBuilder("---\ntitle: leak check\ntags: [a, b]\n---\n\n");
        for(int i=0;i<60000;i++)builder.Append("Line ").Append(i.ToString(CultureInfo.InvariantCulture)).Append(" of the large front-matter document.\n");
        string text=builder.ToString();builder=null;
        document=new WeakReference(text);
        MainWindow w=CreateLiveWindow();window=new WeakReference(w);
        w.SetText(text);LongLineBench.Idle();
        MarkdownLivePreview.FrontMatterEnd(text);MarkdownLivePreview.FrontMatterOffset(text);/* the status line asks the same way on every caret move */
        Wait(1500);
        text=null;CloseWindow(w);
    }
    static void MeasureFrontMatterReleased(){
        try{
            WeakReference document,window;Step("front matter release open and close");
            OpenAndCloseFrontMatterDocument(out document,out window);
            bool dead=CollectUntilDead(new WeakReference[]{document,window});
            if(!dead)leakFailures++;
            report.Append("- ").Append(dead?"large front-matter document opened and closed: text and window released after full GC":"LEAK large front-matter document opened and closed: still alive after full GC (text alive="+document.IsAlive+", window alive="+window.IsAlive+")").Append('\n');
        }catch(Exception ex){leakFailures++;report.Append("LEAK check EXCEPTION ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');}
    }
    // Ten tabs in one window, each holding the same small document: the delta over the first tab is
    // what an extra tab (its own editor, preview and history) costs while the window itself stays put.
    static void MeasureTenTabs(){
        MainWindow window=null;
        try{
            Step("ten tabs create");window=CreateLiveWindow();Wait(8000);Step("ten tabs first waited");
            Sample("ten tabs: 1 tab, 8 s idle");
            long workingBefore,privateBefore,managedBefore;
            Usage(out workingBefore,out privateBefore,out managedBefore);
            for(int i=2;i<=10;i++){window.CreateTab();window.SetText(SmallFixture);window.saved=window.text;window.recoveredDocument=false;LongLineBench.Idle();}
            Step("ten tabs added");Wait(8000);Step("ten tabs waited");
            Sample("ten tabs: 10 tabs, 8 s idle");
            long workingAfter,privateAfter,managedAfter;
            Usage(out workingAfter,out privateAfter,out managedAfter);
            report.Append("- ten tabs: nine extra tabs delta: working set=").Append(Mb(workingAfter-workingBefore))
                .Append(", private=").Append(Mb(privateAfter-privateBefore))
                .Append(", managed heap=").Append(Mb(managedAfter-managedBefore)).Append('\n');
            FullGcSample("ten tabs: after full GC");
            LohCompactSample("ten tabs: after LOH compact");
        }finally{Step("ten tabs closing");CloseWindow(window);}
    }
    static string BuildLargeDocumentFixture(string markerImageName){
        const string Block="## Section heading\r\nParagraph with **bold** and `code` and a link [item](https://example.com) in plain text.\r\n\r\n";
        var builder=new StringBuilder();
        for(int i=0;i<70000;i++)builder.Append(Block);
        builder.Append("\r\n![probe](").Append(markerImageName).Append(")\r\n");
        return builder.ToString();
    }
    static void MeasureLargeDocument(string outRoot){
        MainWindow window=null;
        string fixtureRoot=Path.Combine(outRoot,"large-8mb-fixture");
        try{
            string imgFolder=Path.Combine(fixtureRoot,"images");
            Directory.CreateDirectory(imgFolder);
            const string MarkerImage="large-probe-keep.png";
            string markerPath=Path.Combine(imgFolder,MarkerImage);
            File.WriteAllBytes(markerPath,new byte[]{0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A});
            DateTime stale=DateTime.UtcNow.AddDays(-10);
            File.SetCreationTimeUtc(markerPath,stale);
            File.SetLastWriteTimeUtc(markerPath,stale);
            string largePath=Path.Combine(fixtureRoot,"large-8mb.md");
            string generated=BuildLargeDocumentFixture(MarkerImage);
            long fileBytes=new UTF8Encoding(false).GetByteCount(generated);
            File.WriteAllText(largePath,generated,new UTF8Encoding(false));
            generated=null;
            Step("large 8MB create window");window=CreateLiveWindow();window.SetText("");window.saved="";window.recoveredDocument=false;LongLineBench.Idle();
            long w0,p0,m0;Usage(out w0,out p0,out m0);
            Sample("large 8MB ("+Mb(fileBytes)+" MB file): before open");
            window.LoadFile(largePath);LongLineBench.Idle();
            long wOpen,pOpen,mOpen;Usage(out wOpen,out pOpen,out mOpen);
            Sample("large 8MB: after open");
            report.Append("- large 8MB: open delta: working set=").Append(Mb(wOpen-w0))
                .Append(", private=").Append(Mb(pOpen-p0))
                .Append(", managed heap=").Append(Mb(mOpen-m0)).Append('\n');
            window.CreateTab();window.SetText(SmallFixture);window.saved=SmallFixture;window.recoveredDocument=false;LongLineBench.Idle();
            window.CycleTab(1);LongLineBench.Idle();
            window.CycleTab(1);LongLineBench.Idle();
            long wSwitch,pSwitch,mSwitch;Usage(out wSwitch,out pSwitch,out mSwitch);
            Sample("large 8MB: after tab switch");
            report.Append("- large 8MB: tab switch delta (vs before open): working set=").Append(Mb(wSwitch-w0))
                .Append(", private=").Append(Mb(pSwitch-p0))
                .Append(", managed heap=").Append(Mb(mSwitch-m0)).Append('\n');
            ImageTempCleanup.RunProbeCleanup(window,imgFolder);
            long wCleanup,pCleanup,mCleanup;Usage(out wCleanup,out pCleanup,out mCleanup);
            Sample("large 8MB: after ImageTempCleanup");
            report.Append("- large 8MB: cleanup delta: working set=").Append(Mb(wCleanup-wSwitch))
                .Append(", private=").Append(Mb(pCleanup-pSwitch))
                .Append(", managed heap=").Append(Mb(mCleanup-mSwitch))
                .Append(" (marker kept=").Append(File.Exists(markerPath)?"yes":"no").Append(")\n");
            long savedCopyBytes=(window.saved==null?0:(long)window.saved.Length*2L)+(window.documentText==null?0:(long)window.documentText.Length*2L);
            foreach(var document in window.documents)savedCopyBytes+=(document.Saved==null?0:(long)document.Saved.Length*2L)+(document.Text==null?0:(long)document.Text.Length*2L);
            long baselineChars=window.documents.Count>0&&window.documents[0].Source!=null&&window.documents[0].Source.Document!=null?(long)window.documents[0].Source.Document.TextLength*2L:fileBytes;
            report.Append("- large 8MB: saved-copy bytes held=").Append(savedCopyBytes)
                .Append(" (compactBaseline=").Append(window.savedBaseline!=null||(window.documents.Count>0&&window.documents[0].SavedBaseline!=null)?"yes":"no")
                .Append(", uncompacted saved copy would be ").Append(Mb(baselineChars)).Append(" MB)\n");
            FullGcSample("large 8MB: after full GC");
            LohCompactSample("large 8MB: after LOH compact");
        }finally{Step("large 8MB closing");CloseWindow(window);}
    }
    static void CheckInvariant(bool ok,string name,string detail){
        if(!ok)leakFailures++;
        report.Append("- ").Append(ok?"PASS ":"LEAK ").Append(name).Append(": ").Append(detail).Append('\n');
    }
    static void VerifyLargeHeapTrimAndModeHistory(string outRoot){
        MainWindow first=null,second=null;
        string dir=Path.Combine(outRoot,"large-trim-check");
        try{
            Directory.CreateDirectory(dir);
            Step("large-trim-check start");
            first=CreateLiveWindow();
            LargeHeapTrim.ResetProbeCounters();
            // 1. Small tab close must not arm LargeHeapTrim.
            for(int i=0;i<3;i++){
                first.CreateTab();first.SetText(SmallFixture);first.saved=SmallFixture;first.recoveredDocument=false;LongLineBench.Idle();
                var smallTab=first.activeDocument;first.CloseTab(smallTab);LongLineBench.Idle();
            }
            CheckInvariant(!LargeHeapTrim.HasPending&&LargeHeapTrim.TrimCount==0,"small-tabs-no-trim",
                "pending="+LargeHeapTrim.HasPending+" trims="+LargeHeapTrim.TrimCount);

            // 2. Small-diff mode switch on a >2.2M-char doc (whole-string alias would exceed 8 MB) must preserve prior undo history.
            string smallDiffFile=Path.Combine(dir,"small-diff-large.md");
            var smallDiffBuilder=new StringBuilder("# **Title**\n\n");
            string plainLine="Plain body line with no markdown syntax whatsoever 0123456789.\n";
            while(smallDiffBuilder.Length<2300000)smallDiffBuilder.Append(plainLine);
            File.WriteAllText(smallDiffFile,smallDiffBuilder.ToString(),new UTF8Encoding(false));
            smallDiffBuilder=null;
            first.CreateTab();first.LoadFileCore(smallDiffFile);LongLineBench.Idle();
            first.source.Document.Insert(0,"A");first.FlushDocumentChanges();first.History.SealTypingRun();
            first.ToggleTextMode();
            var waitSmall=Stopwatch.StartNew();
            while(!first.PlainText&&waitSmall.Elapsed.TotalSeconds<30){System.Threading.Thread.Sleep(20);LongLineBench.Idle();}
            LongLineBench.Idle();
            CheckInvariant(first.PlainText&&first.History.UndoDepth>=2,"large-small-diff-keeps-undo",
                "plain="+first.PlainText+" undoDepth="+first.History.UndoDepth);

            // 3. Large >8MB mode switch with shared prefix/suffix aliases whole strings (reference identity) and round-trips Undo/Redo, LineMarks, and SavedBaseline.
            string bigModeFile=Path.Combine(dir,"big-mode-5m.md");
            var bigBuilder=new StringBuilder("PREFIX LINE\n\n");
            string mdBlock="## Heading\nText with **bold** and `code` and *italic* markers here.\n\n";
            while(bigBuilder.Length<4600000)bigBuilder.Append(mdBlock);
            bigBuilder.Append("SUFFIX LINE\n");
            string bigOriginal=bigBuilder.ToString();bigBuilder=null;
            File.WriteAllText(bigModeFile,bigOriginal,new UTF8Encoding(false));
            first.CreateTab();first.LoadFileCore(bigModeFile);LongLineBench.Idle();
            LineMarks.Toggle(first.source.Document,first.source.Document.GetLineByNumber(1));
            bool markBefore=LineMarks.HasAny(first.source.Document);
            first.ToggleTextMode();
            var waitBig=Stopwatch.StartNew();
            while(!first.PlainText&&waitBig.Elapsed.TotalSeconds<60){System.Threading.Thread.Sleep(20);LongLineBench.Idle();}
            LongLineBench.Idle();
            string afterTxt=first.source.Text;
            var aliasHistory=new DocumentHistory();
            var aliasEdit=aliasHistory.Record(bigOriginal,afterTxt,false,true);
            string aliasUndone=aliasHistory.Undo(afterTxt);
            string aliasRedone=aliasHistory.Redo(bigOriginal);
            bool aliasRefOk=aliasEdit!=null&&aliasEdit.At==0&&Object.ReferenceEquals(aliasEdit.Removed,bigOriginal)&&
                Object.ReferenceEquals(aliasEdit.Inserted,afterTxt)&&Object.ReferenceEquals(aliasUndone,bigOriginal)&&
                Object.ReferenceEquals(aliasRedone,afterTxt);
            aliasHistory=null;aliasEdit=null;aliasUndone=null;aliasRedone=null;
            bool txtOk=first.PlainText&&afterTxt.Length<bigOriginal.Length&&first.bufferTextElided;
            first.Undo();LongLineBench.Idle();
            bool undoOk=!first.PlainText&&first.source.Document.TextLength==bigOriginal.Length&&first.source.Text==bigOriginal&&
                LineMarks.HasAny(first.source.Document)==markBefore&&first.SourceMatchesSaved()&&first.bufferTextElided;
            first.Redo();LongLineBench.Idle();
            bool redoOk=first.PlainText&&first.source.Document.TextLength==afterTxt.Length&&first.source.Text==afterTxt&&first.bufferTextElided;
            CheckInvariant(aliasRefOk&&txtOk&&undoOk&&redoOk,"large-mode-alias-undo-redo",
                "ref="+aliasRefOk+" txt="+txtOk+" undo="+undoOk+" redo="+redoOk);
            bigOriginal=null;afterTxt=null;

            // 4. Tab transfer of a large tab must not count toward LargeHeapTrim (check PendingBytes directly).
            var waitSettle=Stopwatch.StartNew();
            while(LargeHeapTrim.HasPending&&waitSettle.Elapsed.TotalSeconds<6){System.Threading.Thread.Sleep(50);LongLineBench.Idle();}
            LongLineBench.Idle();
            LargeHeapTrim.ResetProbeCounters();
            long pendingBeforeTransfer=LargeHeapTrim.PendingBytes;
            second=CreateLiveWindow();
            var bigTab=first.activeDocument;
            bool moved=TabTransfer.Move(first,bigTab.Item,second,second.OpenDocumentCount);
            LongLineBench.Idle();
            CheckInvariant(moved&&pendingBeforeTransfer==0&&LargeHeapTrim.PendingBytes==0&&!LargeHeapTrim.HasPending&&LargeHeapTrim.TrimCount==0,"large-transfer-no-trim",
                "moved="+moved+" before="+pendingBeforeTransfer+" after="+LargeHeapTrim.PendingBytes+" trims="+LargeHeapTrim.TrimCount);

            // 5. Closing >=16MB of large tabs triggers one idle product trim with no manual GC.
            for(int i=0;i<2;i++){
                second.CreateTab();second.LoadFileCore(bigModeFile);LongLineBench.Idle();
                var tab=second.activeDocument;second.saved=second.text;second.CloseTab(tab);LongLineBench.Idle();
            }
            var waitTrim=Stopwatch.StartNew();
            while(LargeHeapTrim.HasPending&&waitTrim.Elapsed.TotalSeconds<6){System.Threading.Thread.Sleep(50);LongLineBench.Idle();}
            CheckInvariant(LargeHeapTrim.TrimCount==1&&!LargeHeapTrim.HasPending,"large-close-idle-trim",
                "trims="+LargeHeapTrim.TrimCount+" pauseMs="+LargeHeapTrim.LastTrimMilliseconds.ToString("0.0",CultureInfo.InvariantCulture));
            CloseWindow(second);second=null;
            CloseWindow(first);first=null;
        }catch(Exception ex){
            leakFailures++;
            report.Append("LEAK large-trim-check EXCEPTION ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
        }finally{
            CloseWindow(second);CloseWindow(first);
            try{if(Directory.Exists(dir))Directory.Delete(dir,true);}catch(Exception){}
        }
    }
    // The render stack is process-wide and stays loaded after the window closes, so listing here still
    // shows what the first live window pulled in: GDI+, the JIT, the WPF/Direct3D stack and drivers.
    static void SampleModules(){
        try{
            var modules=new List<KeyValuePair<string,long>>();
            using(var process=Process.GetCurrentProcess()){
                foreach(ProcessModule module in process.Modules)modules.Add(new KeyValuePair<string,long>(module.ModuleName,module.ModuleMemorySize));
            }
            modules.Sort(delegate(KeyValuePair<string,long> a,KeyValuePair<string,long> b){return b.Value.CompareTo(a.Value);});
            report.Append("\n## native modules (top ").Append(Math.Min(40,modules.Count)).Append(" of ").Append(modules.Count).Append(", after the first window settled)\n");
            for(int i=0;i<modules.Count&&i<40;i++)report.Append("- ").Append(Path.GetFileName(modules[i].Key)).Append(": ").Append(Mb(modules[i].Value)).Append('\n');
            report.Append("\n## native module flags\n");
            ModuleFlag(modules,"gdiplus.dll","gdiplus.dll",true);
            ModuleFlag(modules,"clrjit.dll","clrjit.dll",true);
            ModuleFlag(modules,"d3d9.dll","d3d9.dll",true);
            ModuleFlag(modules,"driver *d3d*","d3d",false);
            ModuleFlag(modules,"driver *nvd*","nvd",false);
            ModuleFlag(modules,"driver *igd*","igd",false);
            ModuleFlag(modules,"driver *amd*","amd",false);
            ModuleFlag(modules,"driver *atio*","atio",false);
            ModuleFlag(modules,"wpfgfx_v0400.dll","wpfgfx_v0400.dll",true);
            ModuleFlag(modules,"System.Windows.Forms*.dll","System.Windows.Forms",false);
        }catch(Exception ex){report.Append("module list EXCEPTION ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');}
    }
    static void ModuleFlag(List<KeyValuePair<string,long>> modules,string label,string pattern,bool exact){
        var matches=new List<string>();
        foreach(var module in modules){string file=Path.GetFileName(module.Key);bool hit=exact?String.Equals(file,pattern,StringComparison.OrdinalIgnoreCase):file.IndexOf(pattern,StringComparison.OrdinalIgnoreCase)>=0;if(hit&&!matches.Contains(file))matches.Add(file);}
        report.Append("- ").Append(label).Append(": ");
        if(matches.Count==0)report.Append("not loaded");else for(int i=0;i<matches.Count;i++){if(i>0)report.Append(", ");report.Append(matches[i]);}
        report.Append('\n');
    }
    static void Usage(out long workingSet,out long privateBytes,out long managedHeap){
        using(var process=Process.GetCurrentProcess()){process.Refresh();workingSet=process.WorkingSet64;privateBytes=process.PrivateMemorySize64;}
        managedHeap=GC.GetTotalMemory(false);
    }
    static void FullGcSample(string label){GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();Wait(1000);Sample(label);}
    // Server GC does not support LOH compaction and the setter throws there: sample anyway, marked, so
    // the rest of the report still runs on a machine configured that way.
    static void LohCompactSample(string label){
        bool supported=true;try{GCSettings.LargeObjectHeapCompactionMode=GCLargeObjectHeapCompactionMode.CompactOnce;}catch(Exception){supported=false;}
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();Wait(1000);Sample(supported?label:label+" (not supported under server GC)");
    }
    static void AppendGcSummary(){
        report.Append("\n## gc\n");
        report.Append("- collections: gen0=").Append(GC.CollectionCount(0)).Append(", gen1=").Append(GC.CollectionCount(1)).Append(", gen2=").Append(GC.CollectionCount(2)).Append('\n');
        report.Append("- server GC: ").Append(GCSettings.IsServerGC?"yes":"no").Append(", latency mode: ").Append(GCSettings.LatencyMode).Append('\n');
    }
    static void Step(string what){try{File.AppendAllText(progressFile,DateTime.Now.ToString("HH:mm:ss.fff")+" "+what+"\n");}catch(Exception){}}
    static void Wait(int milliseconds){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);
    }
    static void Sample(string label){
        using(var process=Process.GetCurrentProcess()){
            process.Refresh();
            report.Append("- ").Append(label).Append(": working set=").Append(Mb(process.WorkingSet64))
                .Append(", private=").Append(Mb(process.PrivateMemorySize64))
                .Append(", managed heap=").Append(Mb(GC.GetTotalMemory(false))).Append('\n');
        }
    }
    static string Mb(long bytes){return (bytes/1048576.0).ToString("0.0",CultureInfo.InvariantCulture);}
}
}}
