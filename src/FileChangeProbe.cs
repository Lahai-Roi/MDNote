using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
namespace MDNote {
// --filechange-probe <outDir>: generated files only, in a temp folder under outDir. Drives the
// "another program changed / removed the open file" check (FileChangeWatch.cs) through the same
// seam the dialog uses (MainWindow.ExternalChangeDialog), so no real dialog opens.
static class FileChangeProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly List<string> asked=new List<string>();
    static bool nextAnswer;
    static int tick;
    static int cases,passed,failed;
    static StringBuilder report;
    internal static int Run(string outDir){
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        string passFile=Path.Combine(outDir,"filechange-probe-PASS.txt"),failFile=Path.Combine(outDir,"filechange-probe-FAIL.txt"),resultFile=Path.Combine(outDir,"filechange-probe.txt");
        if(File.Exists(passFile))File.Delete(passFile);if(File.Exists(failFile))File.Delete(failFile);
        report=new StringBuilder();cases=0;passed=0;failed=0;traceFile=Path.Combine(outDir,"filechange-probe.trace.txt");if(File.Exists(traceFile))File.Delete(traceFile);
        string root=Path.Combine(outDir,"filechange-"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(root);
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            RunCase("a-reload",delegate{CaseReload(root);});
            RunCase("b-keep",delegate{CaseKeep(root);});
            RunCase("b3-composition",delegate{CaseWaitsForComposition(root);});
            RunCase("b2-r36-decline-still-asks-overwrite",delegate{CaseDeclinedReloadStillAsksOverwrite(root);});
            RunCase("c-dirty-keep",delegate{CaseDirtyKeep(root);});
            RunCase("d-dirty-reload",delegate{CaseDirtyReload(root);});
            RunCase("e-removed",delegate{CaseRemoved(root);});
            RunCase("f-save-overwrite",delegate{CaseSaveOverwrite(root);});
            RunCase("g-own-save",delegate{CaseOwnSave(root);});
            RunCase("h-save-as",delegate{CaseSaveAs(root);});
            RunCase("i-untitled",delegate{CaseUntitled();});
            RunCase("j-touch-only",delegate{CaseTouchOnly(root);});
            RunCase("k-failed-reload",delegate{CaseFailedReload(root);});
            RunCase("l-linked-target",delegate{CaseLinkedTarget(root);});
            RunCase("m-alias-overwrite",delegate{CaseAliasOverwrite(root);});
            RunCase("n-final-path-prefixes",CaseFinalPathPrefixes);
            RunCase("o-reopen-with-encoding",delegate{CaseReopenWithEncoding(root);});
            RunCase("p-replace-error-classification",CaseReplaceErrorClassification);
            RunCase("q-reopen-auto-detect",delegate{CaseReopenAutoDetect(root);});
            RunCase("r-reload-preserves-always-editing",delegate{CaseReloadPreservesAlwaysEditing(root);});
            RunCase("n28-06-reload-keeps-source-view",delegate{CaseReloadKeepsSourceView(root);});
            RunCase("reload-txt-keeps-source-view",delegate{CaseReloadKeepsSourceView(root,true);});
            RunCase("r22-15-encoding-overlay",delegate{CaseEncodingOverlay(root);});
            RunCase("s23-05-same-path-folder",delegate{CaseSamePathFolder(root);});
            RunCase("r16-09-session-launch-focus",delegate{CaseSessionLaunchFocus(root);});
            RunCase("r48-removed-restored-same-content",delegate{CaseRemovedRestoredSameContent(root);});
            RunCase("r48-activation-and-save-lease",CaseActivationAndSaveLease);
        }catch(Exception ex){Check("probe setup",false,ex.ToString());}
        finally{
            MainWindow.ExternalChangeDialog=null;
            try{if(Directory.Exists(root)){foreach(string file in Directory.GetFiles(root))File.Delete(file);Directory.Delete(root);}}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        report.Append("Cases: ").Append(cases).Append(" PASS: ").Append(passed).Append(" FAIL: ").Append(failed).Append('\n');
        File.WriteAllText(resultFile,report.ToString(),new UTF8Encoding(false));
        File.WriteAllText(failed==0&&cases>0?passFile:failFile,report.ToString(),new UTF8Encoding(false));
        return failed==0&&cases>0?0:1;
    }
    static void RunCase(string name,Action body){
        Trace("CASE "+name);
        try{body();}catch(Exception ex){Exception inner=ex is TargetInvocationException&&ex.InnerException!=null?ex.InnerException:ex;Check(name+" no exception",false,inner.GetType().Name+": "+inner.Message+"\n"+inner.StackTrace);}
    }
    static void Check(string name,bool ok,string detail){
        cases++;if(ok)passed++;else failed++;
        report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail).Append('\n');
        Trace((ok?"PASS ":"FAIL ")+name+": "+detail);
    }
    // Written as it goes, so a run that stops partway still shows where.
    static string traceFile;
    static void Trace(string line){if(traceFile==null)return;try{File.AppendAllText(traceFile,line+"\n",new UTF8Encoding(false));}catch(IOException){}}
    // ---- helpers
    static void Pump(){LongLineBench.Idle();Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));LongLineBench.Idle();}
    static T Field<T>(MainWindow window,string name){
        FieldInfo field=typeof(MainWindow).GetField(name,Members);
        if(field==null)throw new MissingMemberException("probe: MainWindow has no field '"+name+"'");
        return (T)field.GetValue(window);
    }
    static object Call(MainWindow window,string name,params object[] args){
        MethodInfo method=typeof(MainWindow).GetMethod(name,Members);
        if(method==null)throw new MissingMemberException("probe: MainWindow has no method '"+name+"'");
        return method.Invoke(window,args);
    }
    static SourceEditor Editor(MainWindow window){return Field<SourceEditor>(window,"source");}
    static string Text(MainWindow window){return Editor(window).Document.Text;}
    static bool Dirty(MainWindow window){
        Call(window,"FlushDocumentChanges");
        return (bool)typeof(MainWindow).GetProperty("HasUnsavedChanges",Members).GetValue(window,null);
    }
    static MainWindow NewWindow(){
        var window=new MainWindow {ShowInTaskbar=false,Width=900,Height=700};
        window.Show();window.Left=-20000;Pump();
        DispatcherTimer timer=Field<DispatcherTimer>(window,"recoveryTimer");if(timer!=null)timer.Stop();
        return window;
    }
    static void CloseWindow(MainWindow window){
        if(window==null)return;
        try{
            Call(window,"FlushDocumentChanges");
            typeof(MainWindow).GetField("text",Members).SetValue(window,Text(window));
            typeof(MainWindow).GetField("saved",Members).SetValue(window,Text(window));
            typeof(MainWindow).GetField("recoveredDocument",Members).SetValue(window,false);
            typeof(MainWindow).GetField("sourceSnapshotDirty",Members).SetValue(window,false);
            var tabs=(System.Collections.IList)typeof(MainWindow).GetField("documents",Members).GetValue(window);
            foreach(object tab in tabs){tab.GetType().GetField("Saved",Members).SetValue(tab,tab.GetType().GetField("Text",Members).GetValue(tab));tab.GetType().GetField("Recovered",Members).SetValue(tab,false);}
            window.Close();
        }catch(Exception){}
    }
    static MainWindow OpenFile(string file){
        MainWindow window=NewWindow();
        Call(window,"LoadFileCore",file);Call(window,"CaptureTab");Pump();
        /* The test run starts files in the read view; an edit needs the edit view (the reload keeps whichever view the tab was in). */
        window.SetMode(true);Pump();
        return window;
    }
    // Another program writes: new text, and a last-write time that is surely different from every earlier one.
    static void ExternalWrite(string file,string text){
        File.WriteAllText(file,text,new UTF8Encoding(false));
        tick++;File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(3*tick));
    }
    static string FileText(string file){return File.ReadAllText(file,new UTF8Encoding(false));}
    static void TypeAtEnd(MainWindow window,string text){
        SourceEditor editor=Editor(window);editor.Select(editor.Document.TextLength,0);editor.TextArea.PerformTextInput(text);Pump();
    }
    static string Ask(Func<bool> action,bool answer,out bool result){
        asked.Clear();nextAnswer=answer;
        MainWindow.ExternalChangeDialog=delegate(string kind,string full){asked.Add(kind);return nextAnswer;};
        try{result=action();}finally{MainWindow.ExternalChangeDialog=null;}
        string joined=String.Join(",",asked.ToArray());
        Pump();
        return joined;
    }
    // One RunExternalCheck with the dialog answered; returns the kinds that were asked.
    static string RunCheck(MainWindow window,bool answer){
        bool ignored;
        return Ask(delegate{window.RunExternalCheck();return true;},answer,out ignored);
    }
    static int CaretLine(MainWindow window){SourceEditor editor=Editor(window);return editor.Document.GetLineByOffset(Math.Min(editor.CaretIndex,editor.Document.TextLength)).LineNumber;}
    const string Original="line1\nline2\nline3\nline4\n";
    const string Changed="alpha\nbeta\ngamma\ndelta\nepsilon\n";
    // ---- cases
    // (a) external write, not dirty, answer "다시 불러오기": new text, not dirty, caret line kept.
    static void CaseReload(string root){
        string file=Path.Combine(root,"a.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            SourceEditor editor=Editor(window);int offset=editor.Document.GetLineByNumber(3).Offset+2;editor.Select(offset,0);Pump();
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,true);
            Check("a asks once (changed)",kinds=="changed",kinds);
            Check("a text is the new file",Text(window)==Changed,"text="+Text(window).Replace("\n","\\n"));
            Check("a not dirty after reload",!Dirty(window),"dirty="+Dirty(window));
            Check("a caret line kept",CaretLine(window)==3,"line="+CaretLine(window));
            Check("a second check is silent",RunCheck(window,true)=="","second check asked nothing");
        }finally{CloseWindow(window);}
    }
    // (b) external write, answer "그대로 두기": not asked again on the next check.
    static void CaseKeep(string root){
        string file=Path.Combine(root,"b.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,false);
            Check("b asks once (changed)",kinds=="changed",kinds);
            Check("b text unchanged",Text(window)==Original,"text="+Text(window).Replace("\n","\\n"));
            string again=RunCheck(window,false);
            Check("b not asked again",again=="","second check asked: ["+again+"]");
            Check("b still clean",!Dirty(window),"dirty="+Dirty(window));
        }finally{CloseWindow(window);}
    }
    static void CaseWaitsForComposition(string root){
        string file=Path.Combine(root,"b3.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        SourceEditor editor=Editor(window);bool open=true;
        editor.NativeCompositionOverride=delegate{return open;};
        try{
            editor.SimulateImeComposition();
            int commits=editor.CompositionRequests;string during=null;
            ExternalWrite(file,Changed);
            bool ignored;
            string kinds=Ask(delegate{
                window.RunExternalCheck();window.RunExternalCheck();Pump();
                during=String.Join(",",asked.ToArray())+" commits="+(editor.CompositionRequests-commits)+" parked="+editor.HasParkedCommand;
                open=false;editor.SimulateImeTimeout();Pump();
                return true;
            },false,out ignored);
            Check("b3 the question waits without ending the composition",during==" commits=0 parked=False",during);
            Check("b3 asks once after the composition",kinds=="changed",kinds);
        }finally{editor.NativeCompositionOverride=null;editor.ResetCompositionSimulation();CloseWindow(window);}
    }
    static void CaseDeclinedReloadStillAsksOverwrite(string root){
        string file=Path.Combine(root,"b2.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,false);
            Check("b2 clean decline asks once",kinds=="changed",kinds);
            Check("b2 clean decline second check silent",RunCheck(window,false)=="","second check");
            bool proceed;
            kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(file);},false,out proceed);
            Check("b2 clean decline save still asks overwrite",kinds=="overwrite"&&!proceed&&FileText(file)==Changed,"kinds="+kinds+" proceed="+proceed);
            bool directThrew=false;
            try{Call(window,"SaveToPathCore",file,Field<Encoding>(window,"documentEncoding"),false,null,null,null,null);}
            catch(TargetInvocationException ex){if(ex.InnerException is SaveConflictException)directThrew=true;}
            Check("b2 clean decline direct save rejects conflict",directThrew&&FileText(file)==Changed,"threw="+directThrew);
            TypeAtEnd(window,"MINE");string mine=Text(window);
            ExternalWrite(file,Changed+"v2\n");
            kinds=RunCheck(window,false);
            Check("b2 dirty decline asks changed-dirty",kinds=="changed-dirty",kinds);
            Check("b2 dirty decline second check silent",RunCheck(window,false)=="","second check");
            string approvedPath=null,approvedVersion=null;
            kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(file,out approvedPath,out approvedVersion,null,null);},true,out proceed);
            Check("b2 dirty decline save asks overwrite and approves",kinds=="overwrite"&&proceed&&approvedPath!=null&&approvedVersion!=null,"kinds="+kinds+" proceed="+proceed);
            bool wrote=(bool)Call(window,"SaveToPathCore",file,Field<Encoding>(window,"documentEncoding"),false,approvedPath,approvedVersion,null,null);
            Check("b2 approved overwrite writes mine",wrote&&FileText(file)==mine,"wrote="+wrote);
        }finally{CloseWindow(window);}
    }
    // (c) dirty + external write + keep: text unchanged and still dirty.
    static void CaseDirtyKeep(string root){
        string file=Path.Combine(root,"c.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            TypeAtEnd(window,"MINE");string mine=Text(window);
            Check("c edit made the document dirty",Dirty(window)&&mine!=Original,"dirty="+Dirty(window));
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,false);
            Check("c asks the dirty question",kinds=="changed-dirty",kinds);
            Check("c text unchanged",Text(window)==mine,"text="+Text(window).Replace("\n","\\n"));
            Check("c still dirty",Dirty(window),"dirty="+Dirty(window));
            Check("c not asked again",RunCheck(window,false)=="","second check");
        }finally{CloseWindow(window);}
    }
    // (d) dirty + reload: new text, not dirty.
    static void CaseDirtyReload(string root){
        string file=Path.Combine(root,"d.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            TypeAtEnd(window,"MINE");
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,true);
            Check("d asks the dirty question",kinds=="changed-dirty",kinds);
            Check("d text is the new file",Text(window)==Changed,"text="+Text(window).Replace("\n","\\n"));
            Check("d not dirty after reload",!Dirty(window),"dirty="+Dirty(window));
        }finally{CloseWindow(window);}
    }
    // (e) removal: one notice, the document becomes dirty, a second check is silent; the file coming
    // back is a change; saving after the removal recreates the file without a conflict.
    static void CaseRemoved(string root){
        string file=Path.Combine(root,"e.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            Check("e clean before removal",!Dirty(window),"dirty="+Dirty(window));
            File.Delete(file);
            string kinds=RunCheck(window,true);
            Check("e one removal notice",kinds=="removed",kinds);
            Check("e dirty after removal",Dirty(window),"dirty="+Dirty(window));
            Check("e text kept",Text(window)==Original,"text="+Text(window).Replace("\n","\\n"));
            Check("e second check silent",RunCheck(window,true)=="","second check");
            ExternalWrite(file,Changed);
            kinds=RunCheck(window,false);
            Check("e file back is a change (unsaved question)",kinds=="changed-dirty",kinds);
            Check("e declining keeps the text unsaved",Dirty(window)&&Text(window)==Original,"dirty="+Dirty(window));
            // removed again, then save: the file is recreated, no conflict, no further notice
            File.Delete(file);
            kinds=RunCheck(window,true);
            Check("e removal notice again",kinds=="removed",kinds);
            bool wrote=(bool)Call(window,"SaveToPath",file,Field<Encoding>(window,"documentEncoding"),false);
            Check("e save recreates the file",wrote&&File.Exists(file)&&FileText(file)==Original,"wrote="+wrote+" exists="+File.Exists(file));
            Check("e clean after the save",!Dirty(window),"dirty="+Dirty(window));
            Check("e no question after own save",RunCheck(window,true)=="","after save");
        }finally{CloseWindow(window);}
    }
    static void CaseReloadKeepsSourceView(string root,bool txt=false){
        string file=Path.Combine(root,txt?"sv.txt":"sv.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            if(txt)Call(window,"ToggleTextModeNow");
            window.SetModeRestoring(true,true);Pump();
            var toggle=Field<System.Windows.Controls.Primitives.ToggleButton>(window,"preview");
            Check("n28-06 source view before reload",toggle.IsChecked==true,"preview="+toggle.IsChecked);
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,true);
            Check("n28-06 reload keeps source view "+file,(kinds=="changed"||txt&&kinds=="changed-dirty")&&Text(window)==Changed&&Field<bool>(window,"editing")&&toggle.IsChecked==true,kinds+" preview="+toggle.IsChecked);
        }finally{CloseWindow(window);}
    }
    static void CaseReloadPreservesAlwaysEditing(string root){
        string file=Path.Combine(root,"r.md"),settings=Path.Combine(root,"r-settings.xml");
        var utf8=new UTF8Encoding(false);
        File.WriteAllText(file,Original,utf8);
        ViewPreferences.Save(settings,new ViewPreferences {AlwaysEditing=true}.Serialize());
        string previousPath=MainWindow.TestPreferencesPath;
        var preference=typeof(MainWindow).GetField("alwaysEditing",Members);
        object previousValue=preference.GetValue(null);
        MainWindow window=null;
        try{
            MainWindow.TestPreferencesPath=settings;
            window=OpenFile(file);
            Check("r always-editing enabled before reload",Field<bool>(window,"alwaysEditing")&&ViewPreferences.Load(settings).AlwaysEditing,"isolated settings");
            window.SetMode(false);
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,true);
            Check("r reload keeps read mode",kinds=="changed"&&Text(window)==Changed&&!Field<bool>(window,"editing"),kinds);
            Check("r reload leaves always-editing enabled in memory and on disk",Field<bool>(window,"alwaysEditing")&&ViewPreferences.Load(settings).AlwaysEditing,"isolated settings");
        }finally{
            CloseWindow(window);
            MainWindow.TestPreferencesPath=previousPath;
            preference.SetValue(null,previousValue);
        }
    }
    static void CaseReopenWithEncoding(string root){
        string file=Path.Combine(root,"o.md");File.WriteAllText(file,"é",new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            var tab=Field<object>(window,"activeDocument");
            var reopen=(System.Threading.Tasks.Task)Call(window,"OpenPreparedFileAsync",file,1252,System.Threading.CancellationToken.None,null);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!reopen.IsCompleted&&timer.ElapsedMilliseconds<5000)Pump();
            if(!reopen.IsCompleted)throw new TimeoutException("encoding reopen");
            reopen.GetAwaiter().GetResult();
            Check("o same tab decoded with selected encoding",Object.ReferenceEquals(tab,Field<object>(window,"activeDocument"))&&Field<int?>(window,"explicitCodePage")==1252&&Text(window)=="Ã©","text="+Text(window));
        }finally{CloseWindow(window);}
    }
    static object EncodingOpenOperation(string file,int? codePage){
        Type type=typeof(MainWindow).GetNestedType("FileOperation",Members);
        if(type==null)throw new MissingMemberException("probe: MainWindow.FileOperation");
        object operation=Activator.CreateInstance(type,true);
        type.GetField("Name",Members).SetValue(operation,file);
        type.GetField("CodePage",Members).SetValue(operation,codePage);
        type.GetField("Reopen",Members).SetValue(operation,true);
        return operation;
    }
    static void WaitForEncodingOpen(MainWindow window){
        var timer=System.Diagnostics.Stopwatch.StartNew();
        while(Field<bool>(window,"fileOpenRunning")&&timer.ElapsedMilliseconds<5000)Pump();
        if(Field<bool>(window,"fileOpenRunning"))throw new TimeoutException("encoding open queue did not drain");
        if(window.LastFileOpenError!=null)throw window.LastFileOpenError;
    }
    static void CaseReopenAutoDetect(string root){
        const string original="한글 원본",updated="자동 감지 UTF-8 😀";
        string file=Path.Combine(root,"q.md");File.WriteAllText(file,original,Encoding.GetEncoding(949));
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000,Width=900,Height=700};
        try{
            window.Show();Pump();
            var recovery=Field<DispatcherTimer>(window,"recoveryTimer");if(recovery!=null)recovery.Stop();
            Call(window,"EnqueueFileOperation",EncodingOpenOperation(file,949));WaitForEncodingOpen(window);
            window.SetMode(true);Pump();
            var tab=Field<object>(window,"activeDocument");int tabs=window.OpenDocumentCount;
            Check("q explicitly opened CP949",Field<int?>(window,"explicitCodePage")==949&&Text(window)==original,"code page="+Field<int?>(window,"explicitCodePage")+", text="+Text(window));
            Check("q editor writable before reload",!Editor(window).IsReadOnly,"edit mode before reload");
            ExternalWrite(file,updated+new string('x',512*1024));
            using(var cancellation=new System.Threading.CancellationTokenSource()){
                var operation=EncodingOpenOperation(file,null);
                bool selfTest=Program.IsSelfTest;
                var context=System.Threading.SynchronizationContext.Current;
                System.Threading.Tasks.Task reload;
                try{
                    System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                    Program.IsSelfTest=false;
                    reload=(System.Threading.Tasks.Task)Call(window,"OpenPreparedFileAsync",file,null,cancellation.Token,operation);
                }finally{Program.IsSelfTest=selfTest;System.Threading.SynchronizationContext.SetSynchronizationContext(context);}
                try{
                    bool pending=!reload.IsCompleted&&Field<bool>(window,"documentOperationBusy");
                    Check("q async reload locks editor",pending&&Editor(window).IsReadOnly,"reload pending="+pending+", read-only="+Editor(window).IsReadOnly);
                    if(pending){
                        bool picked=false;var previousPicker=MainWindow.SaveTargetPicker;
                        MainWindow.SaveTargetPicker=delegate{picked=true;return null;};
                        try{
                            var save=(System.Threading.Tasks.Task<bool>)Call(window,"SaveAsync",true,null,null,null);
                            Check("q pending reload refuses save before target selection",save.IsCompleted&&!save.GetAwaiter().GetResult()&&!picked,"save status="+save.Status+", target picker called="+picked);
                        }finally{MainWindow.SaveTargetPicker=previousPicker;}
                    }
                }finally{
                    var activeCancellation=typeof(MainWindow).GetField("fileOpenCancellation",Members);
                    activeCancellation.SetValue(window,cancellation);
                    try{
                        Call(window,"CancelFileOpen");
                        Check("q cancel unlocks before the read continuation",cancellation.IsCancellationRequested&&!Editor(window).IsReadOnly&&!Field<bool>(window,"documentOperationBusy"),"read-only="+Editor(window).IsReadOnly);
                    }finally{activeCancellation.SetValue(window,null);}
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    while(!reload.IsCompleted&&timer.ElapsedMilliseconds<5000)Pump();
                    if(!reload.IsCompleted)throw new TimeoutException("cancelled encoding reload did not finish");
                    reload.GetAwaiter().GetResult();
                }
            }
            Check("q cancelled reload keeps tab, text and CP949",Object.ReferenceEquals(tab,Field<object>(window,"activeDocument"))&&Text(window)==original&&Field<int?>(window,"explicitCodePage")==949,"text length="+Text(window).Length+", code page="+Field<int?>(window,"explicitCodePage"));
            Check("q cancelled reload unlocks editor",!Editor(window).IsReadOnly,"read-only="+Editor(window).IsReadOnly);
            ExternalWrite(file,updated);
            Call(window,"EnqueueFileOperation",EncodingOpenOperation(file,null));WaitForEncodingOpen(window);
            Check("q auto-detect reuses tab",Object.ReferenceEquals(tab,Field<object>(window,"activeDocument"))&&window.OpenDocumentCount==tabs,"tabs="+window.OpenDocumentCount+", expected="+tabs);
            Check("q auto-detect rereads UTF-8 and clears explicit code page",Text(window)==updated&&Field<Encoding>(window,"documentEncoding").CodePage==65001&&Field<int?>(window,"explicitCodePage")==null,"text length="+Text(window).Length+", explicit code page="+Field<int?>(window,"explicitCodePage"));
        }finally{CloseWindow(window);}
    }
    static void CaseEncodingOverlay(string root){
        string file=Path.Combine(root,"encoding-overlay.md"),value="hello 😀";
        File.WriteAllText(file,value,new UTF8Encoding(true));
        MainWindow window=OpenFile(file);
        try{
            foreach(bool retry in new[]{false,true}){
                bool askedConflict=false,hidden=false,timerStopped=false;
                MainWindow.ExternalChangeDialog=delegate(string kind,string full){
                    if(kind!="encoding-conflict")return false;
                    askedConflict=true;
                    var frame=new DispatcherFrame();
                    var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(600)};
                    timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
                    timer.Start();try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
                    var overlay=Field<System.Windows.Controls.Border>(window,"fileOpenOverlay");
                    var delay=Field<DispatcherTimer>(window,"fileOpenOverlayDelay");
                    hidden=overlay==null||overlay.Visibility!=Visibility.Visible;
                    timerStopped=delay==null||!delay.IsEnabled;
                    return retry;
                };
                var task=(System.Threading.Tasks.Task)Call(window,"OpenPreparedFileAsync",file,1252,System.Threading.CancellationToken.None,null);
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(!task.IsCompleted&&watch.ElapsedMilliseconds<5000)Pump();
                if(!task.IsCompleted)throw new TimeoutException("encoding overlay");
                task.GetAwaiter().GetResult();
                Check("r22-15 "+(retry?"retry":"cancel")+" hides overlay during conflict",askedConflict&&hidden&&timerStopped,
                    "asked="+askedConflict+" hidden="+hidden+" timer stopped="+timerStopped);
                Check("r22-15 "+(retry?"retry":"cancel")+" keeps decoded content and unlocks",Text(window)==value&&!Field<bool>(window,"documentOperationBusy"),
                    "text="+Text(window)+" busy="+Field<bool>(window,"documentOperationBusy"));
            }
        }finally{MainWindow.ExternalChangeDialog=null;CloseWindow(window);}
    }
    static bool FolderHasFile(MainWindow window,string full){
        var tree=Field<System.Windows.Controls.TreeView>(window,"folderTree");
        if(tree==null)return false;
        foreach(object row in tree.Items){
            var item=row as System.Windows.Controls.TreeViewItem;
            var entry=item==null?null:item.Tag as FolderTreeEntry;
            if(entry!=null&&!entry.IsFolder&&String.Equals(entry.FullPath,full,StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    static void CaseSamePathFolder(string root){
        string file=Path.Combine(root,"s23-same.md"),moved=Path.Combine(root,"s23-moved.bak"),anchor=Path.Combine(root,"s23-anchor.md");
        File.WriteAllText(file,Original,new UTF8Encoding(false));File.WriteAllText(anchor,"anchor",new UTF8Encoding(false));
        var window=OpenFile(file);
        try{
            typeof(MainWindow).GetField("outlinePanelOpen",Members).SetValue(window,true);
            typeof(MainWindow).GetField("outlineFilesTab",Members).SetValue(window,true);
            typeof(MainWindow).GetField("folderManual",Members).SetValue(window,true);
            Call(window,"EnsureFolderTabContent");Call(window,"SetFolderRoot",root,false);Call(window,"FolderTabPathChanged");
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(watch.ElapsedMilliseconds<5000&&!FolderHasFile(window,file))Pump();
            bool initiallyVisible=FolderHasFile(window,file);
            File.Move(file,moved);
            string notice=RunCheck(window,true);
            Call(window,"RefreshFolderTab");watch.Restart();
            while(watch.ElapsedMilliseconds<5000&&(!FolderHasFile(window,anchor)||FolderHasFile(window,file)))Pump();
            bool absent=!FolderHasFile(window,file)&&FolderHasFile(window,anchor);
            bool saved=(bool)Call(window,"SaveToPath",file,Field<Encoding>(window,"documentEncoding"),false);
            watch.Restart();while(watch.ElapsedMilliseconds<5000&&!FolderHasFile(window,file))Pump();
            Check("s23-05 same-path save refreshes folder",initiallyVisible&&notice=="removed"&&absent&&saved&&FolderHasFile(window,file),
                "initial="+initiallyVisible+" notice="+notice+" absent="+absent+" saved="+saved);
        }finally{CloseWindow(window);}
    }
    static void CaseSessionLaunchFocus(string root){
        string file=Path.Combine(root,"r16-launch.md");File.WriteAllText(file,"launch",new UTF8Encoding(false));
        MainWindow host=NewWindow(),restored=null;
        var before=new List<Window>();foreach(Window item in Application.Current.Windows)before.Add(item);
        try{
            var groups=new List<List<RecoveryRecord>> {
                new List<RecoveryRecord> {new RecoveryRecord {Clean=true,Active=true}},
                new List<RecoveryRecord> {new RecoveryRecord {Clean=true,Active=true}}
            };
            MainWindow.PrepareLaunchFiles(new[]{file});host.RestoreSessionGroupsAndLaunch(groups);
            foreach(Window item in Application.Current.Windows)if(!before.Contains(item)&&item is MainWindow){restored=(MainWindow)item;break;}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(watch.ElapsedMilliseconds<5000&&(Field<bool>(host,"fileOpenRunning")||!String.Equals(Field<string>(host,"path"),file,StringComparison.OrdinalIgnoreCase)))Pump();
            Check("r16-09 restore keeps launch window foreground",restored!=null&&!restored.ShowActivated&&
                String.Equals(Field<string>(host,"path"),file,StringComparison.OrdinalIgnoreCase),
                "restored="+(restored!=null)+" activation="+(restored==null?"missing":restored.ShowActivated.ToString()));
        }finally{if(restored!=null)CloseWindow(restored);CloseWindow(host);}
    }
    static void CaseReplaceErrorClassification(){
        bool unsupported=DiskFile.IsReplaceUnsupported(new IOException("",unchecked((int)0x80070032)));
        bool sharingViolation=DiskFile.IsReplaceUnsupported(new IOException("",unchecked((int)0x80070020)));
        Check("p unsupported replace only",unsupported&&!sharingViolation,"unsupported="+unsupported+" sharing violation="+sharingViolation);
    }
    // (f) save after a write the window never saw: overwrite question; cancel keeps the disk file,
    // overwrite lets the save write. (The window's SaveAsync calls ConfirmOverwriteExternalChange just
    // before the write; the probe calls it at the same point, then the real SaveToPath.)
    static void CaseSaveOverwrite(string root){
        string file=Path.Combine(root,"f.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            TypeAtEnd(window,"MINE");string mine=Text(window);
            ExternalWrite(file,Changed);
            bool proceed;string kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(file);},false,out proceed);
            Check("f cancel: asked overwrite",kinds=="overwrite",kinds);
            Check("f cancel: save must not go on",!proceed,"proceed="+proceed);
            Check("f cancel: disk file kept",FileText(file)==Changed,"disk="+FileText(file).Replace("\n","\\n"));
            Check("f cancel: text kept and dirty",Text(window)==mine&&Dirty(window),"dirty="+Dirty(window));
            // VM check 2026-11-05: the activation right after that 취소 must not ask about the same change again.
            kinds=RunCheck(window,false);
            Check("f cancel: no second question on activation",kinds=="","asked="+kinds);
            string approvedPath=null,approvedVersion=null;
            kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(file,out approvedPath,out approvedVersion,null,null);},true,out proceed);
            Check("f overwrite: asked again, may go on",kinds=="overwrite"&&proceed&&approvedPath!=null&&approvedVersion!=null,kinds+" proceed="+proceed);
            bool wrote=(bool)Call(window,"SaveToPathCore",file,Field<Encoding>(window,"documentEncoding"),false,approvedPath,approvedVersion,null,null);
            Check("f overwrite: the save writes the window's text",wrote&&FileText(file)==mine,"disk="+FileText(file).Replace("\n","\\n"));
            Check("f overwrite: clean afterwards",!Dirty(window),"dirty="+Dirty(window));
            kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(file);},false,out proceed);
            Check("f no question after the save",kinds==""&&proceed,"asked="+kinds);
        }finally{CloseWindow(window);}
    }
    // (g) MDNote's own saves never trigger a question afterwards, neither on activation nor at the next save.
    static void CaseOwnSave(string root){
        string file=Path.Combine(root,"g.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            TypeAtEnd(window,"ONE");
            bool wrote=(bool)Call(window,"SaveToPath",file,Field<Encoding>(window,"documentEncoding"),false);
            Check("g own save wrote",wrote&&FileText(file)==Text(window),"wrote="+wrote);
            Check("g no question after own save",RunCheck(window,true)=="","check after save");
            TypeAtEnd(window,"TWO");
            bool proceed;string kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(file);},false,out proceed);
            Check("g next save point asks nothing",kinds==""&&proceed,"asked="+kinds);
            wrote=(bool)Call(window,"SaveToPath",file,Field<Encoding>(window,"documentEncoding"),false);
            Check("g second own save wrote",wrote&&FileText(file)==Text(window),"wrote="+wrote);
            Check("g no question after second save",RunCheck(window,true)=="","check after second save");
            // a save with the same bytes only touches the file time: still silent
            wrote=(bool)Call(window,"SaveToPath",file,Field<Encoding>(window,"documentEncoding"),false);
            Check("g identical save is silent",wrote&&RunCheck(window,true)=="","identical save");
        }finally{CloseWindow(window);}
    }
    // (h) Save As to another path never asks; the stamp follows the new path.
    static void CaseSaveAs(string root){
        string file=Path.Combine(root,"h.md"),other=Path.Combine(root,"h-other.md"),target=Path.Combine(root,"h-new.md");
        File.WriteAllText(file,Original,new UTF8Encoding(false));File.WriteAllText(other,"someone else's file\n",new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            TypeAtEnd(window,"ABC");
            ExternalWrite(other,"someone else's file, changed\n");
            bool proceed;string kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(other);},false,out proceed);
            Check("h Save As to another existing path asks nothing",kinds==""&&proceed,"asked="+kinds);
            bool wrote=(bool)Call(window,"SaveToPath",target,Field<Encoding>(window,"documentEncoding"),false);
            Check("h Save As wrote the new path",wrote&&FileText(target)==Text(window),"wrote="+wrote);
            Check("h no question after Save As",RunCheck(window,true)=="","check after Save As");
            ExternalWrite(file,"the old file changed\n");
            Check("h the old path is no longer watched",RunCheck(window,true)=="","old path changed");
            ExternalWrite(target,Changed);
            string changed=RunCheck(window,false);
            Check("h the new path is watched",changed=="changed"||changed=="changed-dirty",changed);
        }finally{CloseWindow(window);}
    }
    // (i) an untitled document has no file to check.
    static void CaseUntitled(){
        MainWindow window=NewWindow();
        try{
            TypeAtEnd(window,"draft text");
            Check("i untitled: no check",RunCheck(window,true)=="","asked nothing");
            Check("i untitled: text kept",Text(window)=="draft text","text="+Text(window));
        }finally{CloseWindow(window);}
    }
    // A malformed BOM file can be hashed by the watcher but cannot be loaded by the strict decoder.
    static void CaseFailedReload(string root){
        string file=Path.Combine(root,"k.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        var notices=new List<string>();
        try{
            TypeAtEnd(window,"MINE");string mine=Text(window);
            File.WriteAllBytes(file,new byte[]{0xEF,0xBB,0xBF,0xFF});
            tick++;File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(3*tick));
            MainWindow.FileOpenErrorNotice=delegate(string notice){notices.Add(notice);};
            string kinds=RunCheck(window,true);
            Check("k failed reload reports once and keeps edits",kinds=="changed-dirty"&&notices.Count==1&&Text(window)==mine&&Dirty(window),kinds+", notices="+notices.Count);
            kinds=RunCheck(window,true)+RunCheck(window,true);
            Check("k unchanged failed stamp is silent",kinds==""&&notices.Count==1,kinds+", notices="+notices.Count);
            bool proceeds;
            kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(file);},false,out proceeds);
            Check("k failure does not approve overwriting",kinds=="overwrite"&&!proceeds,kinds+", proceeds="+proceeds);
            ExternalWrite(file,Changed);
            kinds=RunCheck(window,true);
            Check("k a later disk version can reload",kinds=="changed-dirty"&&notices.Count==1&&Text(window)==Changed&&!Dirty(window),kinds+", notices="+notices.Count);
        }finally{MainWindow.FileOpenErrorNotice=null;CloseWindow(window);}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.U1)]
    static extern bool CreateSymbolicLinkW(string link,string target,uint flags);
    static void CaseLinkedTarget(string root){
        string target=Path.Combine(root,"l-target.md"),link=Path.Combine(root,"l-link.md");
        File.WriteAllText(target,Original,new UTF8Encoding(false));
        if(!CreateSymbolicLinkW(link,target,2)&&!CreateSymbolicLinkW(link,target,0)){
            int error=Marshal.GetLastWin32Error();
            if(error==1314||error==50||error==1){report.Append("SKIP l-linked-target: symlink creation unavailable (Win32 ").Append(error).Append(")\n");return;}
            throw new System.ComponentModel.Win32Exception(error);
        }
        MainWindow window=OpenFile(link);
        try{
            DiskStamp stamp=Field<DiskStamp>(window,"documentStamp");
            var resolved=stamp.Target;
            Check("l stamped asset base follows symlink",DiskFile.SamePath((string)Call(window,"DocumentAssetBasePath",(object)null),target),"uses opened stamp");
            stamp.Target=null;
            try{
                Check("l unstamped asset base uses path without filesystem lookup",DiskFile.SamePath((string)Call(window,"DocumentAssetBasePath",(object)null),link),"uses logical pathname");
                Check("l supplied save target still resolves the asset base",DiskFile.SamePath((string)Call(window,"DocumentAssetBasePath",resolved),target),"uses supplied target");
            }finally{stamp.Target=resolved;}
            TypeAtEnd(window,"MINE");
            ExternalWrite(target,Changed);
            bool proceeds;
            string kinds=Ask(delegate{return window.ConfirmOverwriteExternalChange(link);},false,out proceeds);
            Check("l editing the target asks before overwrite through the link",kinds=="overwrite"&&!proceeds&&FileText(target)==Changed,kinds);
            ExternalWrite(target,Changed+"one more line\n");
            kinds=RunCheck(window,true);
            Check("l activation reloads the changed target",kinds=="changed-dirty"&&Text(window)==FileText(target)&&!Dirty(window),kinds);
            TypeAtEnd(window,"KEEP LINK");
            bool wrote=(bool)Call(window,"SaveToPath",link,Field<Encoding>(window,"documentEncoding"),false);
            bool stillLink=(File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0;
            Check("l atomic save changes the target and preserves the link",wrote&&stillLink&&FileText(target)==Text(window)&&FileText(link)==Text(window),"saved="+wrote+", reparse point="+stillLink);
            Check("l own linked save produces no notification",RunCheck(window,false)=="","after save");
            string staging=Path.Combine(root,"l-staged"),assets=Path.Combine(root,"l-target"),aliasAssets=Path.Combine(root,"l-link");
            Directory.CreateDirectory(staging);
            string image=Path.Combine(staging,"picture.png");
            File.WriteAllBytes(image,new byte[]{1,2,3});
            string previousStaging=MainWindow.ImageTempFolderOverride;
            try{
                MainWindow.ImageTempFolderOverride=staging;
                TypeAtEnd(window,"\n![picture]("+MarkdownCommands.ImageReference("",image)+")\n");
                bool saved=(bool)Call(window,"Save",false);
                string copied=Path.Combine(assets,"picture.png");
                string expected=MarkdownCommands.ImageReference(target,copied);
                Check("l staged image follows the resolved save target",saved&&File.Exists(copied)&&!Directory.Exists(aliasAssets)
                    &&FileText(target).Contains("![picture]("+expected+")"),"saved="+saved+", reference="+expected);
            }finally{MainWindow.ImageTempFolderOverride=previousStaging;}

        }finally{
            typeof(MainWindow).GetField("closeApproved",Members).SetValue(window,true);window.Close();
        }
    }
    static void CaseAliasOverwrite(string root){
        string file=Path.Combine(root,"m-real.md"),alias=Path.Combine(root,"m-alias.md");
        File.WriteAllText(file,Original,new UTF8Encoding(false));
        if(!FileAbuseProbe.CreateHardLinkW(alias,file,IntPtr.Zero))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        MainWindow window=OpenFile(file);
        try{
            TypeAtEnd(window,"MY EDIT");string edited=Text(window);
            ExternalWrite(file,Changed);
            MainWindow.SaveTargetPicker=delegate{return alias;};
            bool saved;
            string kinds=Ask(delegate{return (bool)Call(window,"Save",true);},true,out saved);
            Check("m overwrite through a different hardlink name",saved&&kinds=="overwrite"&&FileText(file)==edited&&FileText(alias)==edited,kinds);
            var approved=DiskFile.Resolve(alias);
            string version=approved.ReadVersion();
            var alternate=DiskFile.Resolve(file);
            Check("m approval follows file identity and exact version",alternate.MatchesVersion(alias,approved,version,alternate.ReadVersion())&&!alternate.MatchesVersion(alias,approved,version,"different"),"alias approval, version bound");
        }finally{MainWindow.SaveTargetPicker=null;CloseWindow(window);}
    }
    static void CaseFinalPathPrefixes(){
        const string volume=@"\\?\Volume{11111111-1111-1111-1111-111111111111}\note.md";
        Check("n volume GUID namespace stays rooted",DiskFile.NormalizeFinalPath(volume)==volume,volume);
        Check("n DOS and UNC conversion",DiskFile.NormalizeFinalPath(@"\\?\C:\note.md")==@"C:\note.md"&&DiskFile.NormalizeFinalPath(@"\\?\UNC\host\share\note.md")==@"\\host\share\note.md","DOS and UNC");
    }
    static void CaseTouchOnly(string root){
        string file=Path.Combine(root,"j.md");File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            tick++;File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(3*tick));
            Check("j touch only is silent",RunCheck(window,true)=="","touched");
            ExternalWrite(file,Changed);
            string kinds=RunCheck(window,true);
            Check("j a later real change still asks",kinds=="changed",kinds);
        }finally{CloseWindow(window);}
    }
    static void CaseRemovedRestoredSameContent(string root){
        string file=Path.Combine(root,"r48-restore.md");
        File.WriteAllText(file,Original,new UTF8Encoding(false));
        MainWindow window=OpenFile(file);
        try{
            File.Delete(file);
            string removed=RunCheck(window,true);
            Check("r48 deleting file notifies removed",removed=="removed",removed);
            tick++;
            File.WriteAllText(file,Original,new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(3*tick));
            string restored=RunCheck(window,true);
            Check("r48 restoring identical content does not prompt",restored=="",restored);
            ExternalWrite(file,Changed);
            string later=RunCheck(window,true);
            Check("r48 later real edit still prompts changed",later=="changed",later);
        }finally{CloseWindow(window);}
    }
    static void CaseActivationAndSaveLease(){
        string busy=SaveLease.BusyMessage();
        bool actOk=false;
        using(var act=new DocumentActivation("r48-probe-"+Guid.NewGuid().ToString("N")))actOk=true;
        Check("r48 SaveLease busy message and DocumentActivation init",!String.IsNullOrEmpty(busy)&&actOk,busy);
    }
}
}
