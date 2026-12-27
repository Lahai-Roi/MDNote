using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
public partial class MainWindow {
    internal static int VerifyRecoveryCleanup(string outDir){return RecoveryProbe.Run(outDir);}
}
// --recovery-probe <outDir>: generated drafts only. Points the store at a temporary root, ages
// drafts past seven days, and checks PurgeOlderThan never removes a draft that holds unsaved text
// or that names an original file (a postponed draft is offered again at every start); only a
// provably empty new-document draft may expire, and a live-owned draft is kept. The window half
// checks that an open which fails (an explicit encoding that cannot decode the file, or a missing
// file) leaves the document, its tabs and its undo history exactly as they were.
internal static class RecoveryProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    internal static int Run(string outDir){
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        string passFile=Path.Combine(outDir,"recovery-probe-PASS.txt"),failFile=Path.Combine(outDir,"recovery-probe-FAIL.txt");
        if(File.Exists(passFile))File.Delete(passFile);if(File.Exists(failFile))File.Delete(failFile);
        var report=new StringBuilder();bool all=true;
        Action<string,bool,string> check=delegate(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail).Append('\n');};
        string root=Path.Combine(outDir,"recovery-"+Guid.NewGuid().ToString("N"));
        string oldRoot=RecoveryStore.TestRoot;
        try{
            Directory.CreateDirectory(root);
            RecoveryStore.TestRoot=root;
            var record=new RecoveryRecord {Name="generated.md",OriginalPath="",PlainText=false,CodePage=65001,Newline="\n"};
            string oldId=Guid.NewGuid().ToString("N"),recentId=Guid.NewGuid().ToString("N"),emptyId=Guid.NewGuid().ToString("N"),clearedId=Guid.NewGuid().ToString("N");
            WriteDraft(oldId,record,"generated old draft");
            WriteDraft(recentId,record,"generated recent draft");
            WriteDraft(emptyId,record,"");
            /* An empty draft that names an original file may be the user's unsaved "cleared the
               file" state, so age must not take it either. */
            var clearedRecord=new RecoveryRecord {Name="generated-original.md",OriginalPath=Path.Combine(outDir,"generated-cleared.md"),PlainText=false,CodePage=65001,Newline="\n"};
            WriteDraft(clearedId,clearedRecord,"");
            string recoveredEmptyId=Guid.NewGuid().ToString("N");
            WriteDraft(recoveredEmptyId,new RecoveryRecord {Name=clearedRecord.Name,OriginalPath="",RecoveryOriginalPath=clearedRecord.OriginalPath,CodePage=65001,Newline="\n"},"");
            string recoveredEmptyFile=DraftFile(recoveredEmptyId);
            RecoveryStore.ReleaseTestOwner();
            string oldFile=DraftFile(oldId),recentFile=DraftFile(recentId),emptyFile=DraftFile(emptyId),clearedFile=DraftFile(clearedId);
            check("generated drafts written",File.Exists(oldFile)&&File.Exists(recentFile)&&File.Exists(emptyFile)&&File.Exists(clearedFile),"old="+File.Exists(oldFile)+", recent="+File.Exists(recentFile)+", emptyNew="+File.Exists(emptyFile)+", emptyOriginal="+File.Exists(clearedFile));
            File.SetLastWriteTimeUtc(oldFile,DateTime.UtcNow.AddDays(-8));
            File.SetLastWriteTimeUtc(recentFile,DateTime.UtcNow.AddDays(-1));
            File.SetLastWriteTimeUtc(emptyFile,DateTime.UtcNow.AddDays(-8));
            File.SetLastWriteTimeUtc(clearedFile,DateTime.UtcNow.AddDays(-8));
            File.SetLastWriteTimeUtc(recoveredEmptyFile,DateTime.UtcNow.AddDays(-8));
            int removed=RecoveryStore.PurgeOlderThan(TimeSpan.FromDays(7));
            var recoveredEmpty=File.Exists(recoveredEmptyFile)?RecoveryStore.Read(recoveredEmptyFile):null;
            check("keeps an aged empty crash draft with a recovery origin",recoveredEmpty!=null&&recoveredEmpty.OriginalPath==""&&recoveredEmpty.RecoveryOriginalPath==clearedRecord.OriginalPath,
                "exists="+(recoveredEmpty!=null)+", origin="+(recoveredEmpty==null?"":recoveredEmpty.RecoveryOriginalPath));
            /* Unsaved text never expires: a draft deferred with "나중에" is offered at every start
               until the user restores it or deletes it in the recovery window. Only a provably empty
               new-document draft (no text, no original file) is removed by age. */
            check("expires only the aged draft that is provably empty",removed==1&&File.Exists(oldFile)&&File.Exists(recentFile)&&!File.Exists(emptyFile)&&File.Exists(clearedFile),
                "removed="+removed+", oldText="+File.Exists(oldFile)+", recentText="+File.Exists(recentFile)+", emptyNew="+File.Exists(emptyFile)+", emptyOriginal="+File.Exists(clearedFile));
            bool offered=false;
            foreach(var item in RecoveryStore.List())if(RecoveryStore.RecordId(item.File)==oldId)offered=true;
            check("a postponed draft with unsaved text is still offered",offered,"a draft for "+oldId+" is listed after the purge");

            // An old draft whose owner editor still holds its lock must survive, even when empty.
            string liveId=Guid.NewGuid().ToString("N");
            WriteDraft(liveId,record,"");
            string liveFile=DraftFile(liveId);
            File.SetLastWriteTimeUtc(liveFile,DateTime.UtcNow.AddDays(-8));
            int kept=RecoveryStore.PurgeOlderThan(TimeSpan.FromDays(7));
            check("keeps a live-owned draft",kept==0&&File.Exists(liveFile),"removed="+kept+", live="+File.Exists(liveFile));
            int ignored=RecoveryStore.PurgeOlderThan(TimeSpan.Zero);
            check("non-positive age is ignored",ignored==0&&File.Exists(liveFile),"removed="+ignored);
            RecoveryStore.ReleaseTestOwner();
            int aged=RecoveryStore.PurgeOlderThan(TimeSpan.FromDays(7));
            check("released draft is purged",aged==1&&!File.Exists(liveFile)&&File.Exists(oldFile)&&File.Exists(clearedFile),"removed="+aged+", live="+File.Exists(liveFile)+", oldText="+File.Exists(oldFile)+", emptyOriginal="+File.Exists(clearedFile));
            VerifyOrphanOwnerLocks(oldFile,check);
            VerifyLegacyV4(check);
            VerifyRecoveredSaveAsStart(outDir,check);
            VerifyRestoredDraftStaysUnsaved(outDir,check);
            VerifyRestoredDraftSourceView(check);
            VerifyRestoredDraftCaretRow(outDir,check);
            VerifyInactiveRestoredTabRevealsOnce(check);
            VerifyRestoreRecoveryAppliesCaret(outDir,check);
            VerifyEmptySessionDiscard(check);
            VerifySavedRestoredDraftIsGone(outDir,check);
            VerifyOneLineDraftNewline(check);
            VerifyCleanSessionNewline(check);
            VerifySessionPlacement(check);
            VerifyCleanSessionReadStamp(check);
            VerifyRevertedTextRecovery(check);
            VerifyDirtySessionDiskChanges(check);
            VerifyRecreatedFileSession(check);
            VerifyRecreatedFileSession(check,false);
            VerifyFailedOpenKeepsDocument(outDir,check);
            VerifyPublishStagedFile(outDir,check);
        }catch(Exception ex){all=false;report.Append("EXCEPTION ").Append(ex).Append('\n');}
        finally{
            try{RecoveryStore.ReleaseTestOwner();}catch(Exception){}
            RecoveryStore.TestRoot=oldRoot;
            try{if(Directory.Exists(root)){foreach(string file in Directory.GetFiles(root))File.Delete(file);Directory.Delete(root);}}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        File.WriteAllText(all?passFile:failFile,report.ToString(),new UTF8Encoding(false));
        return all?0:1;
    }
    static void VerifyPublishStagedFile(string outDir,Action<string,bool,string> check){
        string dir=Path.Combine(outDir,"publish-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        string target=Path.Combine(dir,"target.txt");
        Func<string,string> stage=delegate(string text){string temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");File.WriteAllText(temp,text);return temp;};
        Func<int> leftovers=delegate{return Directory.GetFiles(dir).Length;};
        try{
            DiskFile.PublishStagedFile(stage("one"),target,null);
            DiskFile.PublishStagedFile(stage("two"),target,null);
            check("publish creates then replaces",File.ReadAllText(target)=="two"&&leftovers()==1,"text="+File.ReadAllText(target)+", files="+leftovers());
            DiskFile.PublishReplaceOverride=delegate(string t,string d,string b){throw new IOException("unsupported",unchecked((int)0x80070001));};
            DiskFile.PublishStagedFile(stage("three"),target,null);
            check("unsupported replace falls back to replace-existing move",File.ReadAllText(target)=="three"&&leftovers()==1,"text="+File.ReadAllText(target)+", files="+leftovers());
            DiskFile.PublishMoveOverride=delegate(string t,string d){return 17;};
            DiskFile.PublishStagedFile(stage("four"),target,null);
            check("unsupported move falls back to displaced swap",File.ReadAllText(target)=="four"&&leftovers()==1,"text="+File.ReadAllText(target)+", files="+leftovers());
            DiskFile.PublishMoveOverride=null;
            DiskFile.PublishReplaceOverride=delegate(string t,string d,string b){throw new IOException("sharing",unchecked((int)0x80070020));};
            string blocked=stage("five");bool thrown=false;
            try{DiskFile.PublishStagedFile(blocked,target,null);}catch(IOException){thrown=true;}
            check("sharing violation does not fall back",thrown&&File.ReadAllText(target)=="four"&&File.Exists(blocked),"thrown="+thrown+", text="+File.ReadAllText(target));
        }finally{
            DiskFile.PublishReplaceOverride=null;DiskFile.PublishMoveOverride=null;
            try{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static void VerifyOrphanOwnerLocks(string referencedDraft,Action<string,bool,string> check){
        string root=RecoveryStore.Root;
        string referencedOwner=Guid.NewGuid().ToString("N");
        string referencedLock=Path.Combine(root,referencedOwner+".lock");
        File.Copy(referencedDraft,Path.Combine(root,referencedOwner+"-"+Guid.NewGuid().ToString("N")+".draft"));
        File.WriteAllBytes(referencedLock,new byte[0]);
        string dead=Path.Combine(root,Guid.NewGuid().ToString("N")+".lock");
        string live=Path.Combine(root,Guid.NewGuid().ToString("N")+".lock");
        string unrelated=Path.Combine(root,"unrelated.lock");
        File.WriteAllBytes(dead,new byte[0]);File.WriteAllBytes(unrelated,new byte[0]);
        using(var held=new FileStream(live,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
            int removed=RecoveryStore.PurgeOlderThan(TimeSpan.FromDays(7));
            check("purge removes only unreferenced dead owner locks",removed==0&&!File.Exists(dead)&&File.Exists(live)&&File.Exists(referencedLock)&&File.Exists(unrelated),
                "dead="+File.Exists(dead)+", live="+File.Exists(live)+", referenced="+File.Exists(referencedLock)+", unrelated="+File.Exists(unrelated));
        }
        RecoveryStore.PurgeOlderThan(TimeSpan.FromDays(7));
        check("a released orphan owner lock becomes eligible",!File.Exists(live),"lock remains="+File.Exists(live));
    }
    static void VerifyLegacyV4(Action<string,bool,string> check){
        string name="legacy.md",original=Path.Combine(RecoveryStore.Root,name),body="v4 draft\nsecond line",fingerprint="legacy fingerprint";
        DateTime updated=new DateTime(2026,11,1,0,0,0,DateTimeKind.Utc);
        string file=Path.Combine(RecoveryStore.Root,Guid.NewGuid().ToString("N")+"-"+RecoveryStore.SessionId(null,0,0)+".draft");
        // Write the old layout directly so the compatibility check does not depend on the v5 writer.
        using(var stream=new FileStream(file,FileMode.CreateNew))using(var output=new BinaryWriter(stream,Encoding.UTF8)){
            output.Write(0x39444D52);output.Write(4);PutV4String(output,name);PutV4String(output,original);
            output.Write(false);output.Write(65001);output.Write(false);PutV4String(output,"\n");
            output.Write(7);PutV4String(output,fingerprint);output.Write(2);output.Write(65001);
            output.Write(updated.Ticks);output.Write(body.Length);output.Write(Encoding.Unicode.GetBytes(body));
        }
        var record=RecoveryStore.Read(file);
        check("reads a legacy v4 draft with no recovery origin field",
            record.Name==name&&record.OriginalPath==original&&record.RecoveryOriginalPath==""&&record.Text==body&&record.ExplicitCodePage==65001&&record.CodePage==65001&&record.Newline=="\n"&&record.Caret==7&&record.Fingerprint==fingerprint&&record.Active&&!record.Clean&&record.Updated==updated,
            "origin=["+record.RecoveryOriginalPath+"], length="+record.Characters+", explicit encoding="+record.ExplicitCodePage);
    }
    static void PutV4String(BinaryWriter output,string value){byte[] bytes=Encoding.UTF8.GetBytes(value);output.Write(bytes.Length);output.Write(bytes);}
    // A restored draft keeps path="" (RC9Tests) and remembers its original file on the tab, so the
    // next Save As starts in that file's folder with its name instead of the last-used folder.
    static void VerifyRecoveredSaveAsStart(string outDir,Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string id=Guid.NewGuid().ToString("N"),original=Path.Combine(outDir,"generated-original-folder","generated-original.md");
        string relativeImage="image.png",body="recovered body\n\n![recovered image]("+relativeImage+")\n\n[Direct](neighbour.md) [Reference][near]\n\n[near]: neighbour.md\n";
        var record=new RecoveryRecord {Name="generated-recovered.md",OriginalPath=original,PlainText=false,CodePage=65001,Newline="\n"};
        MainWindow window=null;
        try{
            WriteDraft(id,record,body);
            string crashed=Path.Combine(RecoveryStore.Root,Guid.NewGuid().ToString("N")+"-"+id+".draft");
            File.Move(DraftFile(id),crashed);
            RecoveryStore.ReleaseTestOwner();
            RecoveryRecord listed=null;
            foreach(var item in RecoveryStore.List())if(RecoveryStore.RecordId(item.File)==id)listed=item;
            check("recovered draft is listed",listed!=null,listed!=null?"a draft for "+id:"no draft for "+id);
            if(listed==null)return;
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();Pump();
            Field<DispatcherTimer>(window,"recoveryTimer").Stop();
            /* The app restores a draft inside Application.Run (the startup prompt or the File >
               recover-documents menu item), which installs the dispatcher's SynchronizationContext,
               so RestoreRecovery's await resumes on the UI thread. The probe entry point runs before
               that context exists: without it the await resumed on the thread pool and
               CreateTab/CaptureTab read preview.IsChecked from the wrong thread (InvalidOperationException).
               ScenarioProbe and RC9Tests install the same context around this restart path. */
            var previousContext=System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try{
                var restore=(System.Threading.Tasks.Task)Call(window,"RestoreRecovery",listed,false);
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(!restore.IsCompleted&&watch.ElapsedMilliseconds<10000){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));System.Threading.Thread.Sleep(1);}
                if(!restore.IsCompleted)throw new TimeoutException("probe: RestoreRecovery did not finish");
                restore.GetAwaiter().GetResult();
                object active=typeof(MainWindow).GetField("activeDocument",Members).GetValue(window);
                string kept=active==null?"":(string)active.GetType().GetField("RecoveryOriginalPath",Members).GetValue(active);
                string path=Field<string>(window,"path");
                bool recovered=Field<bool>(window,"recoveredDocument");
                string start=(string)Call(window,"SaveAsDefaultPath",path,kept,false,false);
                check("restored tab keeps path empty and its original file",
                    recovered&&path==""&&String.Equals(kept,original,StringComparison.OrdinalIgnoreCase)&&String.Equals(start,original,StringComparison.OrdinalIgnoreCase),
                    "expected path=[] original="+original+"; got path=["+path+"] recovered="+recovered+" original=["+kept+"] saveAs=["+start+"]");
                VerifyRecoveredSessionRoundTrip(window,original,relativeImage,body,check);
            }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);}
        }finally{
            RecoveryStore.Remove(id);
            /* A restored tab counts as dirty by definition (recoveredDocument), so both that flag and
               saved are cleared before Close or the self-test close prompt would open a modal box. */
            if(window!=null){try{typeof(MainWindow).GetField("saved",Members).SetValue(window,SourceText(window));typeof(MainWindow).GetField("recoveredDocument",Members).SetValue(window,false);typeof(MainWindow).GetField("sourceSnapshotDirty",Members).SetValue(window,false);window.Close();}catch(Exception){}}
        }
    }
    static void VerifyRecoveredLinks(MainWindow window,string original,Action<string,bool,string> check){
        var previous=Markdown.LinkOpener;
        string target=null,basePath=null;
        try{
            // Capture the local link opener's inputs without launching or opening another file.
            Markdown.LinkOpener=delegate(string url,string file){target=url;basePath=file;};
            foreach(string link in new[]{"neighbour.md","ref:near"}){
                target=null;basePath=null;
                Call(window,"OpenLiveLink",link);
                check("recovered live link uses the original folder ("+link+")",
                    target=="neighbour.md"&&basePath==original&&Field<string>(window,"path")==""&&Field<bool>(window,"recoveredDocument"),
                    "target=["+target+"], base=["+basePath+"], path=["+Field<string>(window,"path")+"]");
            }
        }finally{Markdown.LinkOpener=previous;}
    }
    static void VerifyRecoveredSessionRoundTrip(MainWindow originalWindow,string original,string relativeImage,string body,Action<string,bool,string> check){
        string crashId=TabField<string>(Field<object>(originalWindow,"activeDocument"),"RecoveryId");
        bool offeredBefore=Listed(crashId);
        var ending=typeof(MainWindow).GetField("sessionEnding",Members);
        object priorEnding=ending.GetValue(null);
        try{
            ending.SetValue(null,true);
            typeof(MainWindow).GetField("continueSession",Members).SetValue(originalWindow,true);
            Call(originalWindow,"FlushForSessionEnd");
        }finally{ending.SetValue(null,priorEnding);}
        string groupId=Field<string>(originalWindow,"sessionEndGroup");
        check("session end captures the restored crash tab",groupId!=null,"captured="+(groupId!=null));
        if(groupId==null)return;
        RecoveryStore.ReleaseTestOwner();
        check("session end retires the previous owner's crash draft",offeredBefore&&!Listed(crashId),"offered before="+offeredBefore+", offered after="+Listed(crashId));
        List<RecoveryRecord> group=RecoveryStore.ReadSessions().FindAll(delegate(RecoveryRecord record){return record.SessionGroup==groupId;});
        RecoveryRecord recovered=group.Find(delegate(RecoveryRecord record){return record.Active&&!record.Clean;});
        check("v5 session keeps the recovery origin separate from the document path",
            recovered!=null&&recovered.OriginalPath==""&&recovered.RecoveryOriginalPath==original,
            recovered==null?"no active dirty record":"path=["+recovered.OriginalPath+"], origin=["+recovered.RecoveryOriginalPath+"]");
        if(recovered==null)return;
        foreach(var record in group)if(!record.Clean)record.LoadedText=RecoveryStore.Read(record.File).Text;
        MainWindow window=null;
        try{
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();Pump();
            Field<DispatcherTimer>(window,"recoveryTimer").Stop();
            Call(window,"RestoreSessionGroup",group);
            var active=Field<object>(window,"activeDocument");
            string kept=TabField<string>(active,"RecoveryOriginalPath"),path=Field<string>(window,"path");
            bool unsaved=Unsaved(window),restored=Field<bool>(window,"recoveredDocument");
            check("session restore keeps the recovered document untitled and unsaved",
                restored&&unsaved&&path==""&&TabField<string>(active,"Path")==""&&kept==original&&SourceText(window)==body,
                "path=["+path+"], origin=["+kept+"], recovered="+restored+", unsaved="+unsaved);
            string basePath=(string)Call(window,"DocumentBasePath");
            var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
            Uri resolved=null;
            if(session!=null&&!session.IsDisposed){
                using(var images=new MarkdownLivePreview.ImageCache(session)){
                    resolved=(Uri)typeof(MarkdownLivePreview.ImageCache).GetMethod("Resolve",Members).Invoke(images,new object[]{relativeImage});
                }
            }
            string expected=Path.Combine(Path.GetDirectoryName(original),relativeImage);
            check("session restore resolves a relative image in the recovered document's original folder",
                basePath==original&&resolved!=null&&resolved.IsFile&&String.Equals(resolved.LocalPath,expected,StringComparison.OrdinalIgnoreCase),
                "base=["+basePath+"], resolved="+resolved+", expected="+expected);
            VerifyRecoveredLinks(window,original,check);
        }finally{
            if(window!=null){typeof(MainWindow).GetField("closeApproved",Members).SetValue(window,true);window.Close();}
        }
    }
    /* A restored draft is unsaved until the user saves it or discards it at a prompt: the tab is
       dirty through its Recovered flag (an empty draft's text equals its empty save point, so the
       flag is the only thing that marks it), and that flag travels with the tab because CaptureTab
       copies it and SwitchTab reads it back. A review claimed an empty body, or a tab switch round
       trip, could make the tab clean and let ForgetRecovery delete the draft the user never saved.
       This pins every half of the answer: the state the restore leaves, the state after switching
       away and back, the draft still being on disk after a periodic capture, and the close prompt
       still being asked - with cancel keeping both the tab and its draft. */
    static void VerifyRestoredDraftStaysUnsaved(string outDir,Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string[] bodies={"","recovered body"};
        foreach(string body in bodies){
            string tag=body.Length==0?"empty":"non-empty";
            string id=Guid.NewGuid().ToString("N");
            var record=new RecoveryRecord {Name="generated-restored-"+tag+".md",OriginalPath="",PlainText=false,CodePage=65001,Newline="\n"};
            MainWindow window=null;
            try{
                window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
                window.Show();Pump();
                /* The 2 s timer would run underneath the checks; the probe calls the same capture itself. */
                Field<DispatcherTimer>(window,"recoveryTimer").Stop();
                WriteDraft(id,record,body);
                RecoveryStore.ReleaseTestOwner();
                string draft=DraftFile(id);
                RecoveryRecord listed=null;
                foreach(var item in RecoveryStore.List())if(RecoveryStore.RecordId(item.File)==id)listed=item;
                check("restored "+tag+" draft is listed",listed!=null,listed!=null?"a draft for "+id:"no draft for "+id);
                if(listed==null)continue;
                var previousContext=System.Threading.SynchronizationContext.Current;
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                try{
                    var restore=(System.Threading.Tasks.Task)Call(window,"RestoreRecovery",listed,false);
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    while(!restore.IsCompleted&&watch.ElapsedMilliseconds<10000){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));System.Threading.Thread.Sleep(1);}
                    restore.GetAwaiter().GetResult();
                }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);}
                object restored=Field<object>(window,"activeDocument");
                check("the restored "+tag+" tab is unsaved right after the restore",
                    Unsaved(window)&&Field<bool>(window,"recoveredDocument")&&TabField<bool>(restored,"Recovered")&&TabField<string>(restored,"Text")==body&&TabField<string>(restored,"Saved")==body&&TabField<string>(restored,"RecoveryId")==id,
                    "dirty="+Unsaved(window)+", recovered="+TabField<bool>(restored,"Recovered")+", length="+TabField<string>(restored,"Text").Length+", savedLength="+TabField<string>(restored,"Saved").Length+", id="+TabField<string>(restored,"RecoveryId"));
                /* Reading a draft must not consume it: until the tab is saved (or the user
                   discards it) the file is the only second copy, so a crash before the next
                   periodic write still has something to offer on the restart. */
                check("restoring the "+tag+" draft leaves its file on disk until the tab is saved",File.Exists(draft),
                    "draft="+draft+" exists="+File.Exists(draft));
                /* The startup offer restores into a window that already holds a tab; copy that shape
                   and make the round trip the review named. */
                var documents=(System.Collections.IList)typeof(MainWindow).GetField("documents",Members).GetValue(window);
                object other=null;
                foreach(object tab in documents)if(!Object.ReferenceEquals(tab,restored))other=tab;
                if(other!=null){Call(window,"SwitchTab",other);Pump();Call(window,"SwitchTab",restored);Pump();}
                check("switching tabs and back keeps the restored "+tag+" tab unsaved",
                    other!=null&&Unsaved(window)&&Field<bool>(window,"recoveredDocument")&&TabField<bool>(restored,"Recovered")&&TabField<string>(restored,"Text")==body&&SourceText(window)==body,
                    "other="+(other!=null)+", dirty="+Unsaved(window)+", recovered="+TabField<bool>(restored,"Recovered")+", length="+TabField<string>(restored,"Text").Length+", source="+SourceText(window).Length);
                Call(window,"CaptureRecoveryDrafts");
                LongLineWindowProbe.WaitUntil(delegate{return (bool)Call(window,"AllDirtyDraftsDurable");},5000);
                Pump();
                check("a periodic capture keeps the restored "+tag+" draft on disk",File.Exists(draft),
                    "draft="+draft+" exists="+File.Exists(draft)+", dirty="+Unsaved(window));
                if(body.Length>0){
                    var editor=Field<SourceEditor>(window,"source");
                    editor.Select(editor.Document.TextLength,0);editor.TextArea.PerformTextInput(" edit to discard");
                    bool edited=SourceText(window)!=body;
                    bool exited=window.ApplyEditExit(MainWindow.SaveChoice.Discard);
                    bool kept=File.Exists(draft)&&RecoveryStore.Read(draft).Text==body;
                    check("edit-exit Discard keeps the crash-restored baseline and draft",edited&&exited&&SourceText(window)==body&&HasDirtyMarks(window,restored)&&kept,
                        "edited="+edited+", exited="+exited+", dirty="+Unsaved(window)+", draft kept="+kept);
                }
                /* Two answers are queued so an unexpected second prompt cannot open a modal box; the
                   count left proves exactly one tab was asked about. */
                var choices=(System.Collections.Generic.Queue<MainWindow.SaveChoice>)typeof(MainWindow).GetField("queuedSaveChoices",Members).GetValue(window);
                choices.Enqueue(MainWindow.SaveChoice.Cancel);choices.Enqueue(MainWindow.SaveChoice.Cancel);
                bool confirmed=(bool)Call(window,"ConfirmTabs");
                check("closing asks about the restored "+tag+" tab and cancel keeps its draft",
                    !confirmed&&choices.Count==1&&window.OpenDocumentCount==2&&File.Exists(draft),
                    "confirmed="+confirmed+", answersLeft="+choices.Count+", tabs="+window.OpenDocumentCount+", draft="+File.Exists(draft));
                /* The real close batch awaits ConfirmTabsAsync; with a cancel answer it completes
                   without a save, so the same prompt has to be asked there. */
                choices.Enqueue(MainWindow.SaveChoice.Cancel);
                bool confirmedAsync=false;
                var asyncContext=System.Threading.SynchronizationContext.Current;
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                try{
                    var confirm=(System.Threading.Tasks.Task<bool>)Call(window,"ConfirmTabsAsync");
                    var confirmWatch=System.Diagnostics.Stopwatch.StartNew();
                    while(!confirm.IsCompleted&&confirmWatch.ElapsedMilliseconds<10000){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));System.Threading.Thread.Sleep(1);}
                    if(!confirm.IsCompleted)throw new TimeoutException("probe: ConfirmTabsAsync did not finish");
                    confirmedAsync=confirm.GetAwaiter().GetResult();
                }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(asyncContext);}
                check("the window close path asks about the restored "+tag+" tab and cancel keeps its draft",
                    !confirmedAsync&&choices.Count==1&&window.OpenDocumentCount==2&&File.Exists(draft),
                    "confirmed="+confirmedAsync+", answersLeft="+choices.Count+", tabs="+window.OpenDocumentCount+", draft="+File.Exists(draft));
            }finally{
                RecoveryStore.Remove(id);
                /* Clear the flag on the tab and in the window before Close or the self-test close
                   prompt would consume a queued answer and open a modal box. */
                if(window!=null){
                    try{
                        typeof(MainWindow).GetField("saved",Members).SetValue(window,SourceText(window));
                        typeof(MainWindow).GetField("recoveredDocument",Members).SetValue(window,false);
                        typeof(MainWindow).GetField("sourceSnapshotDirty",Members).SetValue(window,false);
                        var tabs=(System.Collections.IList)typeof(MainWindow).GetField("documents",Members).GetValue(window);
                        foreach(object tab in tabs){tab.GetType().GetField("Saved",Members).SetValue(tab,tab.GetType().GetField("Text",Members).GetValue(tab));tab.GetType().GetField("Recovered",Members).SetValue(tab,false);}
                        window.Close();
                    }catch(Exception){}
                }
            }
        }
    }
    static void VerifyRestoredDraftSourceView(Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        foreach(bool plain in new[]{false,true}){
            MainWindow window=NewSessionProbeWindow();
            try{
                window.SetMode(true);
                var preview=Field<System.Windows.Controls.CheckBox>(window,"preview");
                preview.IsChecked=true;
                bool sawUnchecked=false,guarded=false;
                RoutedEventHandler uncheckedHandler=delegate{ sawUnchecked=true;guarded=Field<bool>(window,"loading"); };
                preview.Unchecked+=uncheckedHandler;
                string full=plain?Path.Combine(RecoveryStore.Root,"restored.txt"):null;
                const string body="generated restored draft";
                var record=new RecoveryRecord {Name="restored",PlainText=plain,CodePage=65001,Newline="\n"};
                try{Call(window,"ApplyRestoredDraft",record,body,full,null,null);}
                finally{preview.Unchecked-=uncheckedHandler;}
                check("restoring "+(plain?"TXT":"Markdown")+" from source view suppresses the intermediate surface switch",
                    sawUnchecked&&guarded&&preview.IsChecked==false&&!Field<bool>(window,"loading")&&Field<bool>(window,"recoveredDocument")&&Field<string>(window,"path")== (full??"")&&Field<bool?>(window,"textMode")==plain&&SourceText(window)==body&&Unsaved(window),
                    "unchecked="+sawUnchecked+", guarded="+guarded+", loading="+Field<bool>(window,"loading")+", text="+SourceText(window));
            }finally{CloseSessionProbeWindow(window);}
        }
    }
    static bool CaretRowShown(SourceEditor editor,out string detail){
        var view=editor.TextArea.TextView;view.EnsureVisualLines();
        Rect row=editor.GetRectFromCharacterIndex(editor.CaretIndex);
        double top=view.TranslatePoint(new Point(0,0),editor).Y,bottom=top+editor.ViewportHeight;
        detail="caret line="+editor.TextArea.Caret.Line+", row="+(row.IsEmpty?"none":row.Top.ToString("0.0")+".."+row.Bottom.ToString("0.0"))+", view="+top.ToString("0.0")+".."+bottom.ToString("0.0")+", offset="+editor.VerticalOffset.ToString("0.0");
        return !row.IsEmpty&&row.Top>=top-1&&row.Bottom<=bottom+1;
    }
    static void VerifyRestoredDraftCaretRow(string outDir,Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string image=Path.Combine(outDir,"generated-late-picture.png"),origin=Path.Combine(outDir,"generated-caret-row.md");
        MainWindow window=null;
        try{
            LiveSyncProbe.WriteTallImage(image);
            var text=new StringBuilder("Start\n\n");
            for(int i=0;i<150;i++)text.Append("Before ").Append(i).Append("\n\n");
            text.Append("![late](").Append(Path.GetFileName(image)).Append(")\n\n");
            int caret=text.Length+3;
            text.Append("Caret row\n\n");
            for(int i=0;i<3;i++)text.Append("After ").Append(i).Append("\n\n");
            var group=new List<RecoveryRecord>{
                new RecoveryRecord {Name="first.md",OriginalPath="",RecoveryOriginalPath=origin,CodePage=65001,Newline="\n",LoadedText="first draft"},
                new RecoveryRecord {Name="second.md",OriginalPath="",RecoveryOriginalPath=origin,CodePage=65001,Newline="\n",LoadedText=text.ToString(),Caret=caret,Active=true}
            };
            window=NewSessionProbeWindow();
            MarkdownLivePreview.ProbeImageDecodeDelay=1500;
            Call(window,"RestoreSessionGroup",group);Pump();
            var editor=Field<SourceEditor>(window,"source");var view=editor.TextArea.TextView;
            string detail;bool shown=CaretRowShown(editor,out detail);
            check("a restored long draft shows its caret row",window.OpenDocumentCount==2&&editor.CaretIndex==caret&&shown,"tabs="+window.OpenDocumentCount+", caret="+editor.CaretIndex+"/"+caret+", "+detail);
            int picture=editor.Document.GetLineByOffset(caret).LineNumber-2;
            Func<double> height=delegate{return view.GetVisualTopByDocumentLine(picture+1)-view.GetVisualTopByDocumentLine(picture);};
            double early=height();
            bool grew=LongLineWindowProbe.WaitUntil(delegate{Pump();return height()>=300;},8000);
            for(int i=0;i<10;i++){Pump();System.Threading.Thread.Sleep(20);}
            shown=CaretRowShown(editor,out detail);
            check("a late picture above does not push the restored caret row away",early<300&&grew&&shown,"picture row="+early.ToString("0.0")+" -> "+height().ToString("0.0")+", "+detail);
        }finally{
            MarkdownLivePreview.ProbeImageDecodeDelay=0;
            CloseSessionProbeWindow(window);
            try{if(File.Exists(image))File.Delete(image);}catch(IOException){}
        }
    }
    static void VerifyInactiveRestoredTabRevealsOnce(Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        MainWindow window=null;
        try{
            var body=new StringBuilder();
            int caret=0;
            for(int i=0;i<180;i++){if(i==150)caret=body.Length+2;body.Append("Line ").Append(i).Append(" generated content\n\n");}
            var group=new List<RecoveryRecord>{
                new RecoveryRecord {Name="inactive.md",OriginalPath="",CodePage=65001,Newline="\n",LoadedText=body.ToString(),Caret=caret,Active=false},
                new RecoveryRecord {Name="active.md",OriginalPath="",CodePage=65001,Newline="\n",LoadedText="short active tab",Caret=0,Active=true}
            };
            window=NewSessionProbeWindow();
            Call(window,"RestoreSessionGroup",group);Pump();
            var documents=(System.Collections.IList)typeof(MainWindow).GetField("documents",Members).GetValue(window);
            object active=Field<object>(window,"activeDocument");
            object inactive=null;
            foreach(object tab in documents)if(!Object.ReferenceEquals(tab,active))inactive=tab;
            bool flaggedBefore=inactive!=null&&TabField<bool>(inactive,"NeedsCaretReveal");
            Call(window,"SwitchTab",inactive);Pump();
            var editor=Field<SourceEditor>(window,"source");
            string detail;bool revealed=CaretRowShown(editor,out detail);
            bool clearedAfter=inactive!=null&&!TabField<bool>(inactive,"NeedsCaretReveal");
            check("n15 inactive restored tab reveals caret on first switch",
                flaggedBefore&&revealed&&clearedAfter&&editor.CaretIndex==caret,
                "flagged="+flaggedBefore+", cleared="+clearedAfter+", caret="+editor.CaretIndex+"/"+caret+", "+detail);
            editor.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,0) {RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent});
            editor.ScrollToVerticalOffset(0);Pump();
            double scrolledTop=editor.VerticalOffset;
            Call(window,"SwitchTab",active);Pump();
            Call(window,"SwitchTab",inactive);Pump();
            double secondSwitchTop=editor.VerticalOffset;
            check("n15 restored tab does not snap back on second switch",
                scrolledTop<50&&secondSwitchTop<50,
                "offset="+scrolledTop.ToString("0.0")+" -> "+secondSwitchTop.ToString("0.0"));
        }finally{CloseSessionProbeWindow(window);}
    }
    static void VerifyRestoreRecoveryAppliesCaret(string outDir,Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string id=Guid.NewGuid().ToString("N");
        var body=new StringBuilder();
        int caret=0;
        for(int i=0;i<150;i++){if(i==120)caret=body.Length+3;body.Append("Recovered ").Append(i).Append(" line\n\n");}
        var record=new RecoveryRecord {Name="n64-caret.md",OriginalPath="",PlainText=false,CodePage=65001,Newline="\n",Caret=caret};
        MainWindow window=null;
        try{
            WriteDraft(id,record,body.ToString());
            string crashed=Path.Combine(RecoveryStore.Root,Guid.NewGuid().ToString("N")+"-"+id+".draft");
            File.Move(DraftFile(id),crashed);
            RecoveryStore.ReleaseTestOwner();
            RecoveryRecord listed=null;
            foreach(var item in RecoveryStore.List())if(RecoveryStore.RecordId(item.File)==id)listed=item;
            if(listed==null){check("n64 RestoreRecovery applies recovered.Caret",false,"draft not listed");return;}
            window=NewSessionProbeWindow();
            var previousContext=System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try{
                var restore=(System.Threading.Tasks.Task)Call(window,"RestoreRecovery",listed,false);
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(!restore.IsCompleted&&watch.ElapsedMilliseconds<10000){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));System.Threading.Thread.Sleep(1);}
                restore.GetAwaiter().GetResult();
            }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);}
            Pump();
            var editor=Field<SourceEditor>(window,"source");
            string detail;bool shown=CaretRowShown(editor,out detail);
            check("n64 RestoreRecovery applies recovered.Caret",
                editor.CaretIndex==caret&&shown,
                "caret="+editor.CaretIndex+"/"+caret+", "+detail);
        }finally{
            RecoveryStore.Remove(id);
            CloseSessionProbeWindow(window);
        }
    }
    static bool HasDirtyMarks(MainWindow window,object tab){
        string caption=TabField<string>(tab,"Caption");
        return Unsaved(window)&&window.Title.StartsWith("* ",StringComparison.Ordinal)&&caption!=null&&caption.StartsWith("• ",StringComparison.Ordinal);
    }
    static void VerifyEmptySessionDiscard(Action<string,bool,string> check){
        string file=Path.Combine(RecoveryStore.Root,"session-cleared.txt");const string original="saved text before clearing";
        File.WriteAllText(file,original,new UTF8Encoding(false));
        MainWindow window=NewSessionProbeWindow();List<RecoveryRecord> group;
        try{
            Call(window,"LoadFileCore",file);window.SetMode(true);
            var editor=Field<SourceEditor>(window,"source");
            editor.Document.Remove(0,editor.Document.TextLength);
            group=ReadCapturedGroup(window);
            check("a cleared file is captured as an empty dirty session record",group.Count==1&&!group[0].Clean&&group[0].Characters==0,"records="+group.Count);
        }finally{CloseSessionProbeWindow(window);}
        if(group.Count!=1||group[0].Clean)return;
        var record=group[0];Call(null,"ReadSessionRecord",record);
        window=NewSessionProbeWindow();
        try{
            Call(window,"RestoreSessionGroup",group);
            object tab=Field<object>(window,"activeDocument");
            var editor=Field<SourceEditor>(window,"source");
            bool startedDirty=HasDirtyMarks(window,tab)&&SourceText(window)==""&&Field<string>(window,"path")==file;
            editor.TextArea.PerformTextInput("X");
            bool edited=SourceText(window)=="X";
            bool exited=window.ApplyEditExit(MainWindow.SaveChoice.Discard);
            bool kept=File.Exists(record.File)&&RecoveryStore.Read(record.File).Text=="";
            check("edit-exit Discard keeps an empty dirty session baseline and draft",startedDirty&&edited&&exited&&SourceText(window)==""&&HasDirtyMarks(window,tab)&&kept&&File.ReadAllText(file)==original,
                "started dirty="+startedDirty+", edited="+edited+", exited="+exited+", dirty="+Unsaved(window)+", draft kept="+kept);
        }finally{CloseSessionProbeWindow(window);}
    }
    /* The restart shape (G14): the draft on disk was written by the process that was killed, so its
       file name carries that process's owner id and the dead owner's .lock file is left beside it.
       Restoring it and saving the tab must end that draft for good: Remove only knows this process's
       owner id, so the killed owner's file can only go through DiscardGroup, and the store must stop
       listing it. RC9Tests.VerifyRecovery saves within one owner and never reaches that half. */
    static void VerifySavedRestoredDraftIsGone(string outDir,Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string id=Guid.NewGuid().ToString("N");
        var record=new RecoveryRecord {Name="generated-crashed.md",OriginalPath="",PlainText=false,CodePage=65001,Newline="\n"};
        string body="unsaved line of a killed editor";
        string saved=Path.Combine(outDir,"generated-crashed-saved.md");
        MainWindow window=null;
        try{
            WriteDraft(id,record,body);
            /* Rename the generated draft under a foreign owner id and leave that owner's lock file,
               exactly as the killed process's Recovery folder looks on the next start. */
            string foreign=Guid.NewGuid().ToString("N");
            string crashed=Path.Combine(RecoveryStore.Root,foreign+"-"+id+".draft");
            string lockFile=Path.Combine(RecoveryStore.Root,foreign+".lock");
            File.Move(DraftFile(id),crashed);
            File.WriteAllBytes(lockFile,new byte[0]);
            RecoveryStore.ReleaseTestOwner();
            RecoveryRecord listed=null;
            foreach(var item in RecoveryStore.List())if(RecoveryStore.RecordId(item.File)==id)listed=item;
            check("a killed editor's draft is listed for recovery",listed!=null,listed!=null?"a draft for "+id:"no draft for "+id);
            if(listed==null)return;
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();Pump();
            Field<DispatcherTimer>(window,"recoveryTimer").Stop();
            var previousContext=System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try{
                var restore=(System.Threading.Tasks.Task)Call(window,"RestoreRecovery",listed,false);
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(!restore.IsCompleted&&watch.ElapsedMilliseconds<10000){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));System.Threading.Thread.Sleep(1);}
                restore.GetAwaiter().GetResult();
            }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);}
            object restored=Field<object>(window,"activeDocument");
            check("the restored tab carries the killed editor's draft id",TabField<string>(restored,"RecoveryId")==id,"id="+TabField<string>(restored,"RecoveryId")+" expected="+id);
            if(File.Exists(saved))File.Delete(saved);
            bool wrote=(bool)Call(window,"SaveToPath",saved,new UTF8Encoding(false),false);
            check("saving the restored draft writes the new file",wrote&&File.Exists(saved)&&File.ReadAllText(saved)==body,
                "wrote="+wrote+", exists="+File.Exists(saved)+", length="+(File.Exists(saved)?File.ReadAllText(saved).Length:-1));
            check("saving the restored draft deletes the killed editor's draft file",!File.Exists(crashed),
                "draft="+crashed+" exists="+File.Exists(crashed));
            bool offered=Listed(id);
            check("a saved restored draft is no longer returned by List()",!offered,"listed="+offered);
            /* The 2 s capture runs after the save too: a saved tab must not put its draft back. */
            Call(window,"CaptureRecoveryDrafts");Pump();
            offered=Listed(id);
            check("a periodic capture after the save does not bring the draft back",!offered&&!File.Exists(crashed),
                "listed="+offered+", draft="+File.Exists(crashed));
        }finally{
            RecoveryStore.Remove(id);
            /* Clear the flags the restored tab set or the self-test close prompt would open a box. */
            if(window!=null){try{
                typeof(MainWindow).GetField("closeApproved",Members).SetValue(window,true);
                window.Close();
            }catch(Exception){}}
            try{if(File.Exists(saved))File.Delete(saved);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static void VerifyOneLineDraftNewline(Action<string,bool,string> check){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
        try{
            window.Show();Pump();
            Field<DispatcherTimer>(window,"recoveryTimer").Stop();
            window.SetMode(true);Pump();
            var editor=Field<SourceEditor>(window,"source");
            const string body="generated one-line draft";
            editor.TextArea.PerformTextInput(body);
            Call(window,"FlushDocumentChanges");
            object tab=Field<object>(window,"activeDocument");
            string id=TabField<string>(tab,"RecoveryId");
            bool written=(bool)Call(window,"CaptureRecoveryDraft",tab,true);
            string draft=DraftFile(id);
            var before=RecoveryStore.Read(draft);
            var version=editor.Document.Version;
            window.ToggleDocumentNewline();Pump();
            string newline=Field<string>(window,"documentNewline");
            check("one-line newline toggle does not change the text version",
                written&&before!=null&&before.Text==body&&Unsaved(window)&&editor.Document.LineCount==1
                    &&Object.ReferenceEquals(version,editor.Document.Version)&&before.Newline!=newline,
                "old="+(before==null?"none":NewlineConverter.Caption(before.Newline))+", new="+NewlineConverter.Caption(newline));
            check("old recovery draft is not durable for the new newline",!(bool)Call(window,"AllDirtyDraftsDurable"),"after toggling, before the next capture");
            Call(window,"CaptureRecoveryDrafts");
            bool committed=LongLineWindowProbe.WaitUntil(delegate{return (bool)Call(window,"AllDirtyDraftsDurable");},5000);
            var after=RecoveryStore.Read(draft);
            check("periodic capture rewrites the one-line draft with the selected newline",
                committed&&after!=null&&after.Newline==newline&&after.Text==body,"committed="+committed);
        }finally{
            typeof(MainWindow).GetField("closeApproved",Members).SetValue(window,true);
            window.Close();
        }
    }
    static MainWindow NewSessionProbeWindow(){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
        window.Show();Pump();Field<DispatcherTimer>(window,"recoveryTimer").Stop();return window;
    }
    static void CloseSessionProbeWindow(MainWindow window){
        if(window==null)return;
        typeof(MainWindow).GetField("closeApproved",Members).SetValue(window,true);window.Close();
    }
    static List<RecoveryRecord> ReadCapturedGroup(MainWindow window){
        if(!(bool)Call(window,"CaptureSessionForClose"))throw new InvalidOperationException("Session capture failed",RecoveryStore.LastError);
        string id=Field<string>(window,"sessionGroup");RecoveryStore.ReleaseTestOwner();
        return RecoveryStore.ReadSessions().FindAll(delegate(RecoveryRecord record){return record.SessionGroup==id;});
    }
    static void VerifyCleanSessionNewline(Action<string,bool,string> check){
        string file=Path.Combine(RecoveryStore.Root,"session-newline.txt");const string original="one line";
        File.WriteAllText(file,original,new UTF8Encoding(false));
        MainWindow window=NewSessionProbeWindow();List<RecoveryRecord> group;
        try{
            Call(window,"LoadFileCore",file);window.SetMode(true);
            window.ToggleDocumentNewline();Pump();
            bool saved=(bool)Call(window,"SaveToPath",file,new UTF8Encoding(false),false);
            group=ReadCapturedGroup(window);
            check("captures the saved one-line CRLF setting",saved&&File.ReadAllText(file)==original&&group.Count==1&&group[0].Clean&&group[0].Newline=="\r\n","saved="+saved);
        }finally{CloseSessionProbeWindow(window);}
        if(group.Count!=1)return;
        RecoveryRecord record=group[0];
        const string mixed="first\r\nsecond\nthird\rfourth";
        foreach(string value in new[]{original,"an external edit", "contains\nLF",mixed}){
            File.WriteAllText(file,value,new UTF8Encoding(false));
            var args=new object[]{file,null,null,null,null,null,null};
            record.LoadedText=(string)Call(null,"ReadTextFileForOpen",args);
            record.LoadEncoding=(Encoding)args[2];record.LoadFingerprint=(string)args[3];record.LoadBytes=(byte[])args[4];
            record.LoadNewline=(string)args[5];record.LoadAlreadyNormalized=(bool)args[6];
            check("clean session reader detects mixed delimiters",record.LoadAlreadyNormalized==(value!=mixed),"normalized="+record.LoadAlreadyNormalized);
            window=NewSessionProbeWindow();
            try{
                Call(window,"RestoreSessionGroup",group);
                string expected=value==original||value==mixed?"CRLF":"LF";
                string expectedBuffer=value==mixed?"first\r\nsecond\r\nthird\r\nfourth":value;
                check("clean session uses "+expected+" for ["+FlatText(value)+"]",window.DocumentNewlineCaption==expected&&!Unsaved(window)&&SourceText(window)==expectedBuffer,"newline="+window.DocumentNewlineCaption);
            }finally{CloseSessionProbeWindow(window);}
        }
    }
    static void VerifySessionPlacement(Action<string,bool,string> check){
        string root=RecoveryStore.Root;
        string missing=Path.Combine(root,"session-removed.txt"),locked=Path.Combine(root,"session-locked.txt"),available=Path.Combine(root,"session-available.txt");
        File.WriteAllText(locked,"retry later",new UTF8Encoding(false));
        File.WriteAllText(available,"restore now",new UTF8Encoding(false));
        var ids=new List<string>();
        foreach(string file in new[]{missing,available,locked}){
            string id=Guid.NewGuid().ToString("N").Substring(0,12);ids.Add(id);
            if(!RecoveryStore.WriteSession(id,ids.Count,0,new RecoveryRecord {Clean=true,OriginalPath=file,Name=Path.GetFileName(file)},null,""))
                throw new InvalidOperationException("Generated session write failed",RecoveryStore.LastError);
        }
        RecoveryStore.ReleaseTestOwner();
        var records=RecoveryStore.ReadSessions().FindAll(delegate(RecoveryRecord record){return ids.Contains(record.SessionGroup);});
        var gone=records.Find(delegate(RecoveryRecord record){return record.OriginalPath==missing;});
        var retry=records.Find(delegate(RecoveryRecord record){return record.OriginalPath==locked;});
        var ready=records.Find(delegate(RecoveryRecord record){return record.OriginalPath==available;});
        if(gone==null||retry==null||ready==null)throw new InvalidOperationException("Generated session records were not found");
        MainWindow window=NewSessionProbeWindow();
        try{
            int before=CountMainWindows();
            using(var hold=new FileStream(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                foreach(var record in records)Call(null,"ReadSessionRecord",record);
                var groups=(List<List<RecoveryRecord>>)Call(null,"GroupSessions",records);
                window.RestoreSessionGroupsAndLaunch(groups);Pump();
                check("only the readable group uses the existing launch window",Field<string>(window,"path")==available&&SourceText(window)=="restore now"&&CountMainWindows()==before,
                    "windows="+CountMainWindows()+"/"+before);
                check("missing clean record is retired and locked clean record is retained",gone.LoadFailed&&!File.Exists(gone.File)&&retry.LoadFailed&&File.Exists(retry.File),
                    "missing record="+File.Exists(gone.File)+", locked record="+File.Exists(retry.File));
            }
            Call(null,"ReadSessionRecord",retry);
            check("a temporarily locked session file is readable on retry",!retry.LoadFailed&&retry.LoadedText=="retry later","load failed="+retry.LoadFailed);
        }finally{CloseSessionProbeWindow(window);}
    }
    static void VerifyCleanSessionReadStamp(Action<string,bool,string> check){
        string file=Path.Combine(RecoveryStore.Root,"session-read-stamp.txt");
        var encoding=new UTF8Encoding(false);
        File.WriteAllText(file,"loaded",encoding);
        var record=new RecoveryRecord {Clean=true,OriginalPath=file,Name=Path.GetFileName(file)};
        Call(null,"ReadSessionRecord",record);
        File.WriteAllText(file,"different after load",encoding);
        MainWindow window=NewSessionProbeWindow();
        try{
            string kind=null;
            MainWindow.ExternalChangeDialog=delegate(string notice,string full){kind=notice;return false;};
            Call(window,"RestoreSessionGroup",new List<RecoveryRecord>{record});
            window.RunExternalCheck();
            check("clean session notices a disk change after its read and before apply",kind=="changed"&&!Unsaved(window)&&SourceText(window)=="loaded",
                "notice="+kind+", text="+SourceText(window));
        }finally{MainWindow.ExternalChangeDialog=null;CloseSessionProbeWindow(window);}
    }
    static void VerifyRevertedTextRecovery(Action<string,bool,string> check){
        string file=Path.Combine(RecoveryStore.Root,"session-reverted.txt");const string body="saved text";
        File.WriteAllText(file,body,new UTF8Encoding(false));
        MainWindow window=NewSessionProbeWindow();
        try{
            Call(window,"LoadFileCore",file);window.SetMode(true);
            var editor=Field<SourceEditor>(window,"source");
            object tab=Field<object>(window,"activeDocument");string id=TabField<string>(tab,"RecoveryId");
            Action type=delegate{editor.Select(editor.Document.TextLength,0);editor.TextArea.PerformTextInput("X");};
            Action backspace=delegate{System.Windows.Documents.EditingCommands.Backspace.Execute(null,editor.TextArea);};
            type();bool wrote=(bool)Call(window,"CaptureRecoveryDraft",tab,true);
            string draft=wrote?DraftFile(id):null;
            backspace();
            bool hadMarks=window.Title.StartsWith("* ",StringComparison.Ordinal)&&TabField<string>(tab,"Caption").StartsWith("• ",StringComparison.Ordinal);
            Call(window,"CaptureRecoveryDrafts");
            check("timer retires a draft after typing and Backspace revert",wrote&&!File.Exists(draft)&&SourceText(window)==body,"draft existed="+wrote+", draft remains="+File.Exists(draft));
            string caption=TabField<string>(tab,"Caption");
            check("the same clean transition refreshes the title and tab caption",hadMarks&&!Unsaved(window)&&!window.Title.StartsWith("* ",StringComparison.Ordinal)&&!caption.StartsWith("• ",StringComparison.Ordinal),
                "started marked="+hadMarks+", title="+window.Title+", caption="+caption);
            type();backspace();
            var group=ReadCapturedGroup(window);
            check("session closes a reverted file as clean",group.Count==1&&group[0].Clean&&group[0].Characters==0&&group[0].OriginalPath==file,"records="+group.Count);
            foreach(var record in group)RecoveryStore.DiscardSession(record.File);
        }finally{CloseSessionProbeWindow(window);}
    }
    static void VerifyDirtySessionDiskChanges(Action<string,bool,string> check){
        foreach(string expected in new[]{"changed-dirty","removed",""}){
            string file=Path.Combine(RecoveryStore.Root,"session-disk-"+Guid.NewGuid().ToString("N")+".txt");
            const string original="original file",local="original file and unsaved text";
            File.WriteAllText(file,original,new UTF8Encoding(false));
            MainWindow window=NewSessionProbeWindow();List<RecoveryRecord> group;
            try{
                Call(window,"LoadFileCore",file);window.SetMode(true);
                var editor=Field<SourceEditor>(window,"source");
                editor.Select(editor.Document.TextLength,0);editor.TextArea.PerformTextInput(" and unsaved text");
                group=ReadCapturedGroup(window);
            }finally{CloseSessionProbeWindow(window);}
            if(expected=="removed")File.Delete(file);
            if(expected=="changed-dirty")File.WriteAllText(file,"a changed disk version",new UTF8Encoding(false));
            foreach(var record in group)Call(null,"ReadSessionRecord",record);
            window=NewSessionProbeWindow();
            try{
                var asked=new List<string>();
                MainWindow.ExternalChangeDialog=delegate(string kind,string name){asked.Add(kind);return false;};
                Call(window,"RestoreSessionGroup",group);
                if(expected=="changed-dirty"){
                    string alias=file+".alias.txt";
                    if(!FileAbuseProbe.CreateHardLinkW(alias,file,IntPtr.Zero))
                        throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                    var target=DiskStamp.Read(alias,null).Target;
                    object tab=Field<object>(window,"activeDocument");
                    var stamp=TabField<DiskStamp>(tab,"Stamp");
                    check("dirty session matches a hardlink before the first external check",
                        target!=null&&Object.ReferenceEquals(Call(window,"FindFileTab",alias,target,true),tab)
                            &&stamp!=null&&stamp.Fingerprint==group[0].Fingerprint&&stamp.Fingerprint!=FileVersion.Read(file),
                        "alias lookup and the pre-restore saved fingerprint");
                    bool proceeds=window.ConfirmOverwriteExternalChange(file);
                    check("save before the restored tab's activation asks before overwrite",!proceeds&&asked.Count==1&&asked[0]=="overwrite","asked="+String.Join(",",asked.ToArray()));
                    stamp.Declined=null;
                    asked.Clear();
                }
                Pump();window.RunExternalCheck();
                string notices=String.Join(",",asked.ToArray());
                check("dirty session disk check ["+expected+"]",notices==expected&&Unsaved(window)&&SourceText(window)==local,"asked=["+notices+"]");
            }finally{MainWindow.ExternalChangeDialog=null;CloseSessionProbeWindow(window);}
        }
    }
    static void VerifyRecreatedFileSession(Action<string,bool,string> check,bool removed=true){
        string file=Path.Combine(RecoveryStore.Root,"session-recreated-"+Guid.NewGuid().ToString("N")+".txt");
        const string body="text kept only in the editor",replacement="written by another program";
        File.WriteAllText(file,body,new UTF8Encoding(false));
        string original=FileVersion.Read(file);
        var asked=new List<string>();
        MainWindow window=NewSessionProbeWindow();List<RecoveryRecord> group;
        try{
            Call(window,"LoadFileCore",file);window.SetMode(true);
            MainWindow.ExternalChangeDialog=delegate(string kind,string name){asked.Add(kind);return false;};
            if(removed){File.Delete(file);window.RunExternalCheck();}
            File.WriteAllText(file,replacement,new UTF8Encoding(false));window.RunExternalCheck();
            group=ReadCapturedGroup(window);
        }finally{MainWindow.ExternalChangeDialog=null;CloseSessionProbeWindow(window);}
        bool held=group.Count==1&&!group[0].Clean;
        foreach(var record in group)Call(null,"ReadSessionRecord",record);
        window=NewSessionProbeWindow();
        try{
            Call(window,"RestoreSessionGroup",group);
            string notices=String.Join(",",asked.ToArray());
            check("declining a "+(removed?"recreated":"changed")+" file keeps the text through a session close",
                notices==(removed?"removed,changed-dirty":"changed")&&held&&Unsaved(window)&&SourceText(window)==body&&File.ReadAllText(file)==replacement
                    &&(removed||Field<string>(window,"documentFingerprint")==original&&Field<DiskStamp>(window,"documentStamp").Fingerprint==original),
                "asked=["+notices+"] held="+held+" text="+SourceText(window));
        }finally{CloseSessionProbeWindow(window);}
    }
    static bool Listed(string id){
        foreach(var item in RecoveryStore.List())if(RecoveryStore.RecordId(item.File)==id)return true;
        return false;
    }
    // A failed open must be a message only: the tab that was open keeps its text, its path, its
    // tab count and its undo history. Both the explicit-encoding route (a CP949 file read as
    // strict UTF-8) and the ordinary auto-detect route (a missing file) are checked on the real
    // queued open path the menu, the recent list and a drop all use.
    static void VerifyFailedOpenKeepsDocument(string outDir,Action<string,bool,string> check){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        MainWindow window=null;
        try{
            window=new MainWindow {ShowInTaskbar=false,Width=900,Height=700};
            window.Show();window.Left=-20000;window.Activate();
            window.SetText("first line\nsecond line");window.SetMode(true);Pump();
            var editor=Field<SourceEditor>(window,"source");
            editor.Select(editor.Document.TextLength,0);Pump();
            editor.TextArea.PerformTextInput("X");Pump();
            int tabsBefore=window.OpenDocumentCount;
            string beforeEdit="first line\nsecond line",edited=SourceText(window);
            string cp949=Path.Combine(outDir,"generated-cp949.txt");
            File.WriteAllBytes(cp949,Encoding.GetEncoding(949).GetBytes("한글 문서"));
            EnqueueEncodingOpen(window,cp949,65001);
            bool finished=WaitForOpenQueue(window,20000);
            Exception error=window.LastFileOpenError;
            bool failed=finished&&error!=null;
            check("explicit UTF-8 open of a generated CP949 file fails",failed,"finished="+finished+", error="+(error==null?"none":error.GetType().Name+": "+error.Message));
            check("failed encoding open keeps the document, its tab and its path",
                SourceText(window)==edited&&window.OpenDocumentCount==tabsBefore,
                "text=["+FlatText(SourceText(window))+"] tabs="+window.OpenDocumentCount+"/"+tabsBefore+", path=["+Field<string>(window,"path")+"]");
            Call(window,"Undo");Pump();
            check("failed encoding open keeps the undo history",SourceText(window)==beforeEdit,
                "text=["+FlatText(SourceText(window))+"] expected=["+FlatText(beforeEdit)+"]");
            Call(window,"Redo");Pump();
            EnqueueEncodingOpen(window,Path.Combine(outDir,"generated-missing-file.txt"),null);
            finished=WaitForOpenQueue(window,20000);
            error=window.LastFileOpenError;
            check("missing file through the ordinary open path fails",finished&&error!=null,"finished="+finished+", error="+(error==null?"none":error.GetType().Name));
            check("failed ordinary open keeps the document, its tab and its path",
                SourceText(window)==edited&&window.OpenDocumentCount==tabsBefore,
                "text=["+FlatText(SourceText(window))+"] tabs="+window.OpenDocumentCount+"/"+tabsBefore+", path=["+Field<string>(window,"path")+"]");
            // Single-window mode ("새 탭으로 보기" off): a file opened while this document is up
            // goes to a new window. That window must not stay as an empty "새 문서" when the read
            // fails: the original document is the only thing left, with the error message.
            Call(window,"SetOpenInTabs",false);Pump();
            int windowsBefore=CountMainWindows();
            EnqueueEncodingOpen(window,cp949,65001);
            WaitForOpenQueue(window,20000);
            WaitForAllOpenQueues(20000);Pump();
            check("failed open in single-window mode leaves no empty new window",
                CountMainWindows()==windowsBefore&&SourceText(window)==edited,
                "windows="+CountMainWindows()+"/"+windowsBefore+", text=["+FlatText(SourceText(window))+"]");
            // A successful open in the same mode still gets its own window with the file applied.
            string valid=Path.Combine(outDir,"generated-single-window.txt");
            File.WriteAllText(valid,"single window body",new UTF8Encoding(false));
            EnqueueEncodingOpen(window,valid,null);
            WaitForOpenQueue(window,20000);WaitForAllOpenQueues(20000);Pump();
            MainWindow opened=ExtraWindow(window);
            check("single-window mode still opens a valid file in its own window",
                opened!=null&&SourceText(opened)=="single window body"&&SourceText(window)==edited,
                "window="+(opened==null?"none":"found")+", text=["+(opened==null?"":FlatText(SourceText(opened)))+"]");
            CloseExtraWindows(window);
        }finally{
            if(window!=null){
                try{typeof(MainWindow).GetField("saved",Members).SetValue(window,SourceText(window));}catch(Exception){}
                window.Close();
            }
        }
    }
    static string SourceText(MainWindow window){return Field<SourceEditor>(window,"source").Document.Text;}
    static string FlatText(string text){return text==null?"null":text.Replace("\r","\\r").Replace("\n","\\n");}
    static void EnqueueEncodingOpen(MainWindow window,string path,int? codePage){
        Type operation=typeof(MainWindow).GetNestedType("FileOperation",Members);
        if(operation==null)throw new MissingMemberException("probe: MainWindow has no nested FileOperation");
        object item=Activator.CreateInstance(operation,true);
        operation.GetField("Name",Members).SetValue(item,path);
        operation.GetField("CodePage",Members).SetValue(item,codePage);
        MethodInfo enqueue=typeof(MainWindow).GetMethod("EnqueueFileOperation",Members);
        if(enqueue==null)throw new MissingMemberException("probe: MainWindow has no EnqueueFileOperation");
        enqueue.Invoke(window,new object[]{item});
    }
    static int CountMainWindows(){
        int count=0;
        if(Application.Current!=null)foreach(Window candidate in Application.Current.Windows)if(candidate is MainWindow)count++;
        return count;
    }
    static bool WaitForAllOpenQueues(int timeoutMilliseconds){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        FieldInfo running=typeof(MainWindow).GetField("fileOpenRunning",Members);
        while(watch.ElapsedMilliseconds<timeoutMilliseconds){
            bool busy=false;
            if(Application.Current!=null)foreach(Window candidate in Application.Current.Windows){
                var editor=candidate as MainWindow;
                if(editor!=null&&running!=null&&Object.Equals(running.GetValue(editor),true))busy=true;
            }
            if(!busy)return true;
            Pump();
            System.Threading.Thread.Sleep(10);
        }
        return false;
    }
    static MainWindow ExtraWindow(MainWindow keep){
        if(Application.Current!=null)foreach(Window candidate in Application.Current.Windows){
            var editor=candidate as MainWindow;
            if(editor!=null&&!Object.ReferenceEquals(editor,keep))return editor;
        }
        return null;
    }
    static void CloseExtraWindows(MainWindow keep){
        var extra=new System.Collections.Generic.List<Window>();
        if(Application.Current!=null)foreach(Window candidate in Application.Current.Windows){
            var editor=candidate as MainWindow;
            if(editor!=null&&!Object.ReferenceEquals(editor,keep))extra.Add(candidate);
        }
        foreach(Window candidate in extra){
            try{typeof(MainWindow).GetField("saved",Members).SetValue(candidate,Field<string>((MainWindow)candidate,"text"));}catch(Exception){}
            try{candidate.Close();}catch(Exception){}
        }
    }
    static bool WaitForOpenQueue(MainWindow window,int timeoutMilliseconds){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        FieldInfo running=typeof(MainWindow).GetField("fileOpenRunning",Members);
        while(watch.ElapsedMilliseconds<timeoutMilliseconds){
            LongLineBench.Idle();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            LongLineBench.Idle();
            if(running!=null&&!Object.Equals(running.GetValue(window),true))return true;
            System.Threading.Thread.Sleep(10);
        }
        return false;
    }
    static void Pump(){LongLineBench.Idle();Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));LongLineBench.Idle();}
    static T Field<T>(MainWindow window,string name){
        FieldInfo field=typeof(MainWindow).GetField(name,Members);
        if(field==null)throw new MissingMemberException("probe: MainWindow has no field '"+name+"'");
        return (T)field.GetValue(window);
    }
    static T Property<T>(MainWindow window,string name){
        PropertyInfo property=typeof(MainWindow).GetProperty(name,Members);
        if(property==null)throw new MissingMemberException("probe: MainWindow has no property '"+name+"'");
        return (T)property.GetValue(window,null);
    }
    static bool Unsaved(MainWindow window){return Property<bool>(window,"HasUnsavedChanges");}
    static T TabField<T>(object tab,string name){
        FieldInfo field=tab.GetType().GetField(name,Members);
        if(field==null)throw new MissingMemberException("probe: DocumentTab has no field '"+name+"'");
        return (T)field.GetValue(tab);
    }
    static object Call(MainWindow window,string name,params object[] args){
        MethodInfo method=typeof(MainWindow).GetMethod(name,Members);
        if(method==null)throw new MissingMemberException("probe: MainWindow has no method '"+name+"'");
        return method.Invoke(window,args);
    }
    static void WriteDraft(string id,RecoveryRecord record,string text){
        RecoveryStore.WriteAsync(id,record,new StringTextSource(text),null).GetAwaiter().GetResult();
        if(RecoveryStore.LastError!=null)throw new InvalidOperationException("Generated draft write failed",RecoveryStore.LastError);
    }
    static string DraftFile(string id){
        string[] files=Directory.GetFiles(RecoveryStore.Root,"*-"+id+".draft");
        if(files.Length!=1)throw new InvalidOperationException("Generated draft file was not found");
        return files[0];
    }
}
}
