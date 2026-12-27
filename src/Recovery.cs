using System;using System.IO;using System.Text;using System.Collections.Generic;using System.Threading.Tasks;using System.Windows;using System.Windows.Controls;using System.Windows.Input;using System.Windows.Threading;using ICSharpCode.AvalonEdit.Document;
namespace MDNote {public partial class MainWindow {
readonly DispatcherTimer recoveryTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};static bool recoveryOfferShown;bool recoveredDocument;static bool sessionRestoreAttempted;static string[] pendingLaunchFiles;List<RecoveryRecord> pendingSessionGroup;string sessionGroup;int sessionOrder;string sessionEndGroup,cancelledSessionGroup;static int sessionWindowSerial;
void SetupRecovery(MenuItem file){var option=new MenuItem {Header=T("복구할 문서…")};option.Click+=async delegate{await OfferRecovery(false);};int recentAt=recentMenu==null?-1:file.Items.IndexOf(recentMenu);file.Items.Insert(recentAt>=0?recentAt+1:Math.Min(3,file.Items.Count),option);recoveryTimer.Tick+=delegate{CaptureRecoveryDrafts();};Loaded+=async delegate{if(RecoveryStore.Enabled)recoveryTimer.Start();if(pendingSessionGroup!=null){var pending=pendingSessionGroup;pendingSessionGroup=null;RestoreSessionGroup(pending);return;}if(Program.IsSelfTest||recoveryOfferShown)return;recoveryOfferShown=true;try{bool launchesDocuments=pendingLaunchFiles!=null;if(!launchesDocuments)await Task.Delay(300);await Task.Run(delegate{RecoveryStore.PurgeOlderThan(TimeSpan.FromDays(7));});await RestoreSession();await OfferRecovery(true);ImageTempCleanup.ScheduleOnce();}finally{DocumentActivation.CompleteStartup(Application.Current);}};Closed+=delegate{recoveryTimer.Stop();if(!recoveryOfferShown)DocumentActivation.CompleteStartup(Application.Current);if(sessionEndFlushed)return;foreach(var document in documents)ForgetRecovery(document);if(cancelledSessionGroup!=null){try{RecoveryStore.DropOwnGroup(cancelledSessionGroup);}catch(Exception){}cancelledSessionGroup=null;}};SourceInitialized+=delegate{var endSource=System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle);if(endSource!=null)endSource.AddHook(SessionEndMessage);};}
static bool sessionEnding;bool sessionEndFlushed;
void ForgetCrashDraft(DocumentTab state){try{RecoveryStore.Remove(state.RecoveryId);RecoveryStore.DiscardGroup(state.RecoveryId);}catch(IOException){}catch(UnauthorizedAccessException){}state.RecoveryVersion=null;state.RecoveryCommittedVersion=null;}
void DiscardRestoredSession(DocumentTab state){
    if(state==null||String.IsNullOrEmpty(state.RestoredSessionFile))return;
    RecoveryStore.DiscardSession(state.RestoredSessionFile);
    state.RestoredSessionFile=null;
}
void ForgetRecovery(DocumentTab state){if(state==null||!RecoveryStore.Enabled)return;ForgetCrashDraft(state);DiscardRestoredSession(state);ForgetPastedImages(state);}
static readonly HashSet<string> capturedSessionGroups=new HashSet<string>(StringComparer.Ordinal);
int sessionPreferenceRevision;
void SetContinueSession(bool value){
    sessionPreferenceRevision++;continueSession=value;if(continueSessionToggle!=null)continueSessionToggle.IsChecked=value;
    SyncOtherWindowPreferences(delegate(MainWindow other){
        other.sessionPreferenceRevision++;other.continueSession=value;
        if(other.continueSessionToggle!=null)other.continueSessionToggle.IsChecked=value;
        if(other.savedPreferences!=null){other.savedPreferences.ContinueSession=value;other.lastPreferences=null;}
    });
    SavePreferences();
    if(!value)PurgeDisabledSessionRecords();
}
static void PurgeDisabledSessionRecords(){
    if(!RecoveryStore.Enabled)return;
    var activeFiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var activeGroups=new HashSet<string>(StringComparer.Ordinal);
    var app=Application.Current;
    if(app!=null)foreach(Window window in app.Windows){
        var editor=window as MainWindow;if(editor==null||editor.fileOpenClosed)continue;
        if(editor.sessionGroup!=null)activeGroups.Add(editor.sessionGroup);
        if(editor.cancelledSessionGroup!=null)activeGroups.Add(editor.cancelledSessionGroup);
        foreach(var tab in editor.documents){
            string file=tab.RestoredSessionFile;if(String.IsNullOrEmpty(file))continue;
            activeFiles.Add(file);
            try{editor.CaptureRecoveryDraft(tab,true);}catch(Exception){}
        }
    }
    foreach(var record in RecoveryStore.ReadSessions(capturedSessionGroups,activeGroups)){
        if(activeFiles.Contains(record.File))continue;
        try{
            if(!record.Clean&&!RecoveryStore.WriteOfferedDraft(RecoveryStore.Read(record.File)))continue;
            RecoveryStore.DiscardSession(record.File);
        }catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
    }
}
sealed class SessionCloseCapture {
    internal readonly string Group;
    internal readonly List<DocumentTab> Replaced=new List<DocumentTab>();
    internal SessionCloseCapture(string group){Group=group;}
}
static bool IsLocallyDeletedFile(string path){
    string full=DiskFile.FullNameOrNull(path);
    if(full==null||FolderTree.MayUseNetwork(full)||!Directory.Exists(Path.GetPathRoot(full)))return false;
    var observed=DiskStamp.Read(full,null);
    return !observed.Exists&&!observed.Unavailable;
}
bool ObserveLocalDeletionForClose(DocumentTab state,string file){
    bool active=state==activeDocument;
    var stamp=active?documentStamp:state.Stamp;
    if(IsMissingDiskStamp(stamp))return true;
    if(!IsKnownPresentDiskStamp(stamp))return false;
    if(!IsLocallyDeletedFile(file))return false;
    var missing=DiskStamp.FromFingerprint(file,"missing");
    string currentFp=active?documentFingerprint:state.Fingerprint;
    missing.LastContent=stamp!=null&&!stamp.Exists?stamp.LastContent:(currentFp=="missing"?null:currentFp);
    state.Stamp=missing;state.Fingerprint="missing";state.FingerprintPath=missing.FullPath;
    if(active){documentStamp=missing;documentFingerprint="missing";documentFingerprintPath=missing.FullPath;UpdateTitle();}
    else RefreshTabCaption(state);
    return true;
}
bool RecoveryNeedsDraft(DocumentTab state,SaveConversionSnapshot held){
    var stamp=state==activeDocument?documentStamp:state.Stamp;
    if(stamp!=null&&stamp.Declined!=null)return true;
    if(held==null)return TabHasUnsavedChanges(state);
    return held.Dirty||IsMissingDiskStamp(stamp);
}
bool TryGetRecoveryBody(DocumentTab state,SaveConversionSnapshot held,SourceEditor editor,out ITextSource snapshot,out string body){
    snapshot=null;body=null;
    if(held!=null){body=held.Before;return body!=null;}
    if(editor!=null&&editor.Document!=null){snapshot=editor.Document.CreateSnapshot();return true;}
    bool active=state==activeDocument;
    if(!(active?bufferTextElided||state.TextElided:state.TextElided)){body=active?text:state.Text;return body!=null;}
    var baseline=active?savedBaseline:state.SavedBaseline;
    bool clean=active?!sourceSnapshotDirty&&!recoveredDocument&&documentNewline==savedNewline&&PlainText==savedTextMode:
        !state.Dirty&&!state.Recovered&&state.Newline==state.History.SavedNewline&&state.PlainText==state.SavedTextMode;
    if(!clean||baseline==null||baseline.Snapshot==null)return false;
    snapshot=baseline.Snapshot;
    return true;
}
bool CaptureSessionForClose(){
    var capture=WriteSessionForClose();
    if(capture==null)return false;
    CommitSessionForClose(capture);
    return true;
}
SessionCloseCapture WriteSessionForClose(){
    if(!RecoveryStore.Enabled)return null;
    SetupSessionGroup();
    string previousGroup=sessionGroup;
    string nextGroup=NewSessionGroupId();
    while(String.Equals(nextGroup,previousGroup,StringComparison.Ordinal)||String.Equals(nextGroup,cancelledSessionGroup,StringComparison.Ordinal))nextGroup=NewSessionGroupId();
    try{FlushDocumentChanges();}catch(Exception){}
    var capture=new SessionCloseCapture(nextGroup);
    for(int i=0;i<documents.Count;i++){
        var state=documents[i];
        try{
            bool active=Object.ReferenceEquals(state,activeDocument);
            var held=RecoverySnapshotUntilSaveCommit(state);
            ObserveLocalDeletionForClose(state,held!=null?held.Path:active?path:state.Path);
            bool dirty=RecoveryNeedsDraft(state,held);
            SourceEditor editor=active?source:state.Source;
            var record=BuildRecoveryRecord(state,held);
            string full=DiskFile.FullNameOrNull(record.OriginalPath);
            bool fallback=!dirty&&FolderTree.MayUseNetwork(full);
            ITextSource snapshot=null;
            string body="";
            if((dirty||fallback)&&!TryGetRecoveryBody(state,held,editor,out snapshot,out body)){RecoveryStore.DropOwnGroup(nextGroup);return null;}
            if(fallback)record.RecoveryOriginalPath=record.OriginalPath;
            record.Fingerprint=(active?documentFingerprint:state.Fingerprint)??"";
            record.Clean=!dirty;record.Active=active;
            bool written=RecoveryStore.WriteSession(nextGroup,sessionOrder,i,record,snapshot,body);
            if(!written){RecoveryStore.DropOwnGroup(nextGroup);return null;}
            if(dirty||state.RecoveryVersion!=null||state.RecoveryCommittedVersion!=null)capture.Replaced.Add(state);
        }catch(Exception){RecoveryStore.DropOwnGroup(nextGroup);return null;}
    }
    return capture;
}
void CommitSessionForClose(SessionCloseCapture capture){
    string previousGroup=sessionGroup,nextGroup=capture.Group;
    sessionGroup=nextGroup;capturedSessionGroups.Add(nextGroup);
    if(!String.IsNullOrEmpty(previousGroup)&&!String.Equals(previousGroup,nextGroup,StringComparison.Ordinal)){
        RecoveryStore.DropOwnGroup(previousGroup);
    }
    if(!String.IsNullOrEmpty(cancelledSessionGroup)&&!String.Equals(cancelledSessionGroup,nextGroup,StringComparison.Ordinal)&&!String.Equals(cancelledSessionGroup,previousGroup,StringComparison.Ordinal)){
        RecoveryStore.DropOwnGroup(cancelledSessionGroup);
    }
    cancelledSessionGroup=null;
    foreach(var state in capture.Replaced)ForgetCrashDraft(state);
    foreach(var state in documents)DiscardRestoredSession(state);
}
static string NewSessionGroupId(){return Guid.NewGuid().ToString("N").Substring(0,12);}
void SetupSessionGroup(){
    if(sessionGroup!=null)return;
    sessionGroup=NewSessionGroupId();
    sessionOrder=System.Threading.Interlocked.Increment(ref sessionWindowSerial);
}
async Task<bool> WaitForSessionRestoreStep(int revision){
    while(!CanTransferTabs())if(!await WaitForStartupRecovery(true))return false;
    if(fileOpenClosed||closeApproved)return false;
    if(!continueSession||revision!=sessionPreferenceRevision){OpenLaunchFiles(false);return false;}
    return true;
}
async Task RestoreSession(){
    if(sessionRestoreAttempted)return;
    sessionRestoreAttempted=true;
    if(fileOpenClosed)return;
    if(!continueSession){if(!preferencesLoadFailed)PurgeDisabledSessionRecords();OpenLaunchFiles(false);return;}
    int revision=sessionPreferenceRevision;
    var records=await Task.Run(delegate{
        var list=RecoveryStore.ReadSessions();
        foreach(var record in list)ReadSessionRecord(record);
        return list;
    });
    await RestoreSessionRecords(records,revision);
}
static void MarkSupersededSessionRecords(List<RecoveryRecord> records){
    var paths=new Dictionary<string,List<RecoveryRecord>>(StringComparer.OrdinalIgnoreCase);
    foreach(var record in records){
        record.Superseded=false;
        if(record.LoadFailed)continue;
        string full=SessionFullPath(record.OriginalPath);
        if(full==null)continue;
        List<RecoveryRecord> matches;
        if(!paths.TryGetValue(full,out matches))paths.Add(full,matches=new List<RecoveryRecord>());
        matches.Add(record);
    }
    foreach(var matches in paths.Values){
        if(matches.Count<2)continue;
        DateTime latest=matches[0].Updated;
        bool tied=false;
        for(int i=1;i<matches.Count;i++){
            DateTime updated=matches[i].Updated;
            if(updated>latest){latest=updated;tied=false;}
            else if(updated==latest)tied=true;
        }
        foreach(var record in matches)record.Superseded=record.Updated<latest||(tied&&!record.Clean);
    }
}
async Task RestoreSessionRecords(List<RecoveryRecord> records,int revision){
    if(!await WaitForSessionRestoreStep(revision))return;
    MarkSupersededSessionRecords(records);
    foreach(var record in records){
        if(record.LoadFailed||!record.Clean||!record.EncodingConflict||String.IsNullOrEmpty(record.OriginalPath))continue;
        if(!await WaitForSessionRestoreStep(revision))return;
        string full=SessionFullPath(record.OriginalPath);
        if(full==null||SessionPathUnavailable(full,record)){
            if(!record.Superseded){record.LoadFailed=true;DiscardSession(record);}
            continue;
        }
        bool reload=AskEncodingConflictReload(full,RecoveryExplicitCodePage(record).Value);
        if(fileOpenClosed||closeApproved)return;
        if(!reload){record.LoadFailed=true;DiscardSession(record);continue;}
        await Task.Run(delegate{ReadSessionFile(record,null,null,null);});
        if(!record.LoadFailed&&record.Clean)record.ExplicitCodePage=0;
    }
    if(!await WaitForSessionRestoreStep(revision))return;
    MarkSupersededSessionRecords(records);
    var groups=GroupSessions(records);
    RestoreSessionGroupsAndLaunch(groups);
}
static int? SessionInferredCodePage(RecoveryRecord record){
    return DocumentEncoding.InferredLegacyCodePage(RecoveryExplicitCodePage(record),record.CodePage>0?SupportedRecoveryEncoding(record.CodePage):null);
}
static void ReadSessionRecord(RecoveryRecord record){
    if(record.Clean){
        if(!String.IsNullOrEmpty(record.OriginalPath))
            ReadSessionFile(record,RecoveryExplicitCodePage(record),SessionInferredCodePage(record),record.Fingerprint);
        return;
    }
    try{record.LoadedText=RecoveryStore.Read(record.File).Text;}catch(Exception){record.LoadFailed=true;return;}
    string full=SessionFullPath(record.OriginalPath);
    record.LoadStamp=null;
    if(full==null)return;
    try{
        DiskStamp observed=DiskStamp.Read(full,null);
        if(observed.Target==null)return;
        string fingerprint=String.IsNullOrEmpty(record.Fingerprint)?null:record.Fingerprint;
        record.LoadStamp=DiskStamp.FromFingerprint(full,fingerprint)??observed;
        record.LoadStamp.Target=observed.Target;
    }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
}
static void ReadSessionFile(RecoveryRecord record,int? codePage,int? inferredCodePage=null,string expectedFingerprint=null){
    string full=null;
    record.EncodingConflict=false;record.LoadFailed=false;
    try{
        full=Path.GetFullPath(record.OriginalPath);
        if((File.GetAttributes(full)&FileAttributes.Directory)!=0){record.LoadFailed=true;DiscardSession(record);return;}
        record.LoadedText=ReadStampedFileForOpen(full,codePage,out record.LoadStamp,out record.LoadEncoding,out record.LoadFingerprint,out record.LoadBytes,out record.LoadNewline,out record.LoadAlreadyNormalized,inferredCodePage,expectedFingerprint);
    }catch(FileNotFoundException){ReadMissingSessionFile(record,full);}
    catch(DirectoryNotFoundException){
        if(full!=null&&Directory.Exists(Path.GetPathRoot(full)))ReadMissingSessionFile(record,full);
        else record.LoadFailed=true;
    }
    catch(Exception error){
        record.EncodingConflict=codePage.HasValue&&(error is InvalidDataException||error is DecoderFallbackException);
        record.LoadFailed=!record.EncodingConflict;
    }
}
static void ReadMissingSessionFile(RecoveryRecord record,string full){
    record.LoadFailed=true;
    if(String.IsNullOrEmpty(record.OriginalPath)||!DiskFile.SamePath(record.OriginalPath,record.RecoveryOriginalPath)){
        DiscardSession(record);return;
    }
    try{record.LoadedText=RecoveryStore.Read(record.File).Text;}
    catch(Exception){return;}
    record.LoadStamp=DiskStamp.FromFingerprint(full,"missing");
    record.LoadStamp.LastContent=String.IsNullOrEmpty(record.Fingerprint)||record.Fingerprint=="missing"?null:record.Fingerprint;
    record.Fingerprint="missing";record.LoadEncoding=null;record.Clean=false;record.LoadFailed=false;
}
internal void RestoreSessionGroupsAndLaunch(List<List<RecoveryRecord>> groups){
    bool restoredHere=false;
    bool keepStartupFocus=!CanReuseSessionStarter()||(pendingLaunchFiles!=null&&pendingLaunchFiles.Length>0);
    foreach(var group in groups){
        if(fileOpenClosed)break;
        if(!group.Exists(delegate(RecoveryRecord record){return !record.LoadFailed;}))continue;
        try{
            if(!restoredHere){restoredHere=RestoreSessionGroup(group);continue;}
            var window=new MainWindow {ShowActivated=!keepStartupFocus};window.Show();
            if(!window.RestoreSessionGroup(group)){window.suppressClosePlacement=true;window.CloseWithApproval();}
        }catch(Exception){}
    }
    OpenLaunchFiles(restoredHere);
}
static List<List<RecoveryRecord>> GroupSessions(List<RecoveryRecord> records){
    var groups=new List<List<RecoveryRecord>>();
    foreach(var record in records){
        List<RecoveryRecord> found=null;
        foreach(var group in groups)if(String.Equals(group[0].SessionGroup,record.SessionGroup,StringComparison.Ordinal)){found=group;break;}
        if(found==null){found=new List<RecoveryRecord>();groups.Add(found);}
        found.Add(record);
    }
    foreach(var group in groups)group.Sort(delegate(RecoveryRecord a,RecoveryRecord b){int order=a.SessionOrder.CompareTo(b.SessionOrder);return order!=0?order:a.SessionIndex.CompareTo(b.SessionIndex);});
    groups.Sort(delegate(List<RecoveryRecord> a,List<RecoveryRecord> b){int order=a[0].SessionOrder.CompareTo(b[0].SessionOrder);return order!=0?order:String.CompareOrdinal(a[0].SessionGroup,b[0].SessionGroup);});
    return groups;
}
bool CanReuseSessionStarter(){
    return documents.Count==1&&CanReuseUntouchedBlankTab();
}
bool SessionFileIsOpen(string full,RecoveryRecord record){
    if(full==null)return false;
    var target=record.LoadStamp==null?null:record.LoadStamp.Target;
    return IsFileOwnedOrReserved(full,target);
}
bool SessionPathUnavailable(string full,RecoveryRecord record){return record.Superseded||SessionFileIsOpen(full,record);}
bool RestoreSessionGroup(List<RecoveryRecord> group){
    if(group==null||group.Count==0)return false;
    var tabs=new List<DocumentTab>();DocumentTab activeTab=null;
    DocumentTab previous=CanReuseSessionStarter()?null:activeDocument;
    foreach(RecoveryRecord record in group){
        if(record.LoadFailed)continue;
        bool restored=false;
        try{
            if(record.Clean){
                if(String.IsNullOrEmpty(record.OriginalPath)){
                    if(tabs.Count!=0||!CanReuseSessionStarter())CreateTab();
                    textMode=record.PlainText;savedTextMode=record.PlainText;
                    explicitCodePage=RecoveryExplicitCodePage(record);
                    SetModeCore(true,false,false);CaptureTab();
                }else{
                    string full=Path.GetFullPath(record.OriginalPath);
                    if(SessionPathUnavailable(full,record)){DiscardSession(record);continue;}
                    int? tabCodePage=RecoveryExplicitCodePage(record);
                    if(record.EncodingConflict){
                        if(!AskEncodingConflictReload(full,RecoveryExplicitCodePage(record).Value)){DiscardSession(record);continue;}
                        ReadSessionFile(record,null,null,null);
                        if(record.LoadFailed)continue;
                        if(SessionPathUnavailable(full,record)){DiscardSession(record);continue;}
                        tabCodePage=null;
                    }
                    if(record.Clean){
                        string body=record.LoadedText;byte[] bytes=record.LoadBytes;
                        string newline=NewlineConverter.RestoreChoice(body,record.LoadNewline??DetectNewline(body),record.Newline,record.LoadFingerprint,record.Fingerprint);
                        string buffer=record.LoadAlreadyNormalized?body:NormalizeBufferNewlines(body,newline,System.Threading.CancellationToken.None);
                        if(buffer==body)bytes=null;
                        if(tabs.Count!=0||!CanReuseSessionStarter())CreateTab();
                        ApplyLoadedFile(full,body,record.LoadEncoding,record.LoadFingerprint,bytes,buffer,newline,tabCodePage,record.LoadStamp);
                        if(record.PlainText!=PlainText){textMode=record.PlainText;savedTextMode=record.PlainText;SetModeCore(editing,false,false);}
                        if(source!=null&&source.Document!=null){RunWithoutNavigationHistory(delegate{SelectClamped(source,record.Caret,0);});activeDocument.NeedsCaretReveal=true;}
                        MarkFilePositionBaseline(activeDocument);
                        CaptureTab();
                    }
                }
            }
            if(!record.Clean){
                string body=record.LoadedText;
                if(body==null)continue;
                string full=SessionFullPath(record.OriginalPath);
                string origin=full==null?record.RecoveryOriginalPath:"";
                if(SessionPathUnavailable(full,record)){origin=full;full=null;}
                if(tabs.Count!=0||!CanReuseSessionStarter())CreateTab();
                ApplyRestoredDraft(record,body,full,origin,String.IsNullOrEmpty(origin)?null:record.Name);
                if(source!=null&&source.Document!=null){RunWithoutNavigationHistory(delegate{SelectClamped(source,record.Caret,0);});activeDocument.NeedsCaretReveal=true;}
                MarkFilePositionBaseline(activeDocument);
                CaptureTab();
            }
            tabs.Add(activeDocument);
            if(record.Active)activeTab=activeDocument;
            restored=true;
        }catch(Exception){}
        if(restored){
            record.LoadedText=null;record.LoadBytes=null;
            if(record.Clean)DiscardSession(record);else if(tabs.Count>0)tabs[tabs.Count-1].RestoredSessionFile=record.File;
        }
    }
    if(tabs.Count>0){
        DocumentTab target=previous!=null&&documents.Contains(previous)?previous:activeTab??tabs[0];
        if(!Object.ReferenceEquals(target,activeDocument)){switchingTabs=true;documentTabs.SelectedItem=target.Item;switchingTabs=false;SwitchTab(target);}
        UpdateTitle();RefreshTabCaption();RefreshOutline();ScheduleExternalCheck();
        if(source!=null&&source.Document!=null){
            if(tabs.Contains(activeDocument)){HoldRestoredCaretRow();MarkFilePositionBaseline(activeDocument);}
            else MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);
        }
    }
    return tabs.Count>0;
}
void OpenLaunchFiles(bool restoredSession){
    string[] files=pendingLaunchFiles;
    pendingLaunchFiles=null;
    if(files==null||files.Length==0)return;
    var app=Application.Current;
    var toOpen=new List<string>();
    foreach(string file in files){
        var owner=WindowWithFile(app,file);
        if(owner!=null&&owner.ActivateOpenedFile(file))continue;
        toOpen.Add(file);
    }
    foreach(string file in toOpen){
        if(restoredSession)EnqueueFileOperation(new FileOperation {Name=file,ForceTab=true});
        else LoadFile(file);
    }
}
internal static void PrepareLaunchFiles(string[] files){
    if(files!=null&&files.Length>0)pendingLaunchFiles=files;
}
static void DiscardSession(RecoveryRecord record){
    if(record==null||record.File==null)return;
    RecoveryStore.DiscardSession(record.File);
}
static string SessionFullPath(string path){
    if(String.IsNullOrEmpty(path))return null;
    try{return Path.GetFullPath(path);}catch(Exception){return null;}
}
bool TryCloseWithSession(){
    if(!continueSession||!RecoveryStore.Enabled)return false;
    bool shutdown=sessionEnding||(Application.Current!=null&&Application.Current.Dispatcher.HasShutdownStarted);
    if(!shutdown&&(!closingBatch||closeBatchCaptureFailed))return false;
    if(!CaptureSessionForClose())return false;
    if(shutdown)sessionEndGroup=sessionGroup;
    return true;
}
void DropCancelledSessionGroupIfDurable(){if(cancelledSessionGroup==null||!AllDirtyDraftsDurable())return;try{RecoveryStore.DropOwnGroup(cancelledSessionGroup);}catch(Exception){}cancelledSessionGroup=null;}
void CaptureRecoveryDrafts(){if(!RecoveryStore.Enabled||fileOpenClosed)return;FlushDocumentChanges();foreach(var state in documents)CaptureRecoveryDraft(state,false);DropCancelledSessionGroupIfDurable();}
sealed class RecoveryDraftVersion {
    internal readonly object TextVersion;
    internal readonly string Newline,Name,OriginalPath,RecoveryOriginalPath;
    internal readonly bool PlainText,Bom;
    internal readonly int CodePage,ExplicitCodePage;
    internal RecoveryDraftVersion(object textVersion,RecoveryRecord record){TextVersion=textVersion;Newline=record.Newline;Name=record.Name;OriginalPath=record.OriginalPath;RecoveryOriginalPath=record.RecoveryOriginalPath;PlainText=record.PlainText;Bom=record.Bom;CodePage=record.CodePage;ExplicitCodePage=record.ExplicitCodePage;}
    internal bool SameAs(RecoveryDraftVersion other){return other!=null&&Object.ReferenceEquals(TextVersion,other.TextVersion)&&Newline==other.Newline&&Name==other.Name&&OriginalPath==other.OriginalPath&&RecoveryOriginalPath==other.RecoveryOriginalPath&&PlainText==other.PlainText&&Bom==other.Bom&&CodePage==other.CodePage&&ExplicitCodePage==other.ExplicitCodePage;}
}
object RecoveryTextVersion(DocumentTab state,SaveConversionSnapshot held){
    if(held!=null)return held.RecoveryVersion;
    bool active=state==activeDocument;
    SourceEditor editor=active?source:state.Source;
    if(editor!=null&&editor.Document!=null)return editor.Document.Version;
    if(active?bufferTextElided||state.TextElided:state.TextElided){
        var baseline=active?savedBaseline:state.SavedBaseline;
        return baseline==null?null:baseline.Snapshot;
    }
    return active?text:state.Text;
}
string RecoveryDraftNewline(DocumentTab state,SaveConversionSnapshot held){return held!=null?held.Newline:state==activeDocument?documentNewline:state.Newline;}
RecoveryRecord BuildRecoveryRecord(DocumentTab state,SaveConversionSnapshot held){
    bool active=state==activeDocument;
    string file=held!=null?held.Path:active?path:state.Path;
    bool plain=held!=null?held.BeforeMode:active?PlainText:IsPlainTextMode(state.TextMode,state.Path);
    Encoding encoding=active?documentEncoding:state.Encoding;
    int? explicitCp=active?explicitCodePage:state.ExplicitCodePage;
    string newline=RecoveryDraftNewline(state,held);
    SourceEditor editor=active?source:state.Source;
    return new RecoveryRecord {Name=file==""?(state.RecoveryName??(plain?T("문서.txt"):T("문서.md"))):Path.GetFileName(file),
        OriginalPath=file,RecoveryOriginalPath=file==""?state.RecoveryOriginalPath:"",PlainText=plain,CodePage=encoding.CodePage,Bom=encoding.GetPreamble().Length>0,
        Newline=newline,ExplicitCodePage=explicitCp??0,Caret=Math.Max(0,held!=null?held.Caret:editor==null?0:editor.CaretIndex)};
}
bool AllDirtyDraftsDurable(){
    if(RecoveryStore.LastError!=null)return false;
    foreach(var state in documents){
        var held=RecoverySnapshotUntilSaveCommit(state);
        if(!RecoveryNeedsDraft(state,held))continue;
        var version=state.RecoveryVersion as RecoveryDraftVersion;
        if(version==null||!Object.ReferenceEquals(state.RecoveryCommittedVersion,version)||!version.SameAs(new RecoveryDraftVersion(RecoveryTextVersion(state,held),BuildRecoveryRecord(state,held))))return false;
    }
    return true;
}
/* Windows shutdown cannot wait for an unfinished IME composition before flushing drafts. */bool FlushRecoveryDraftsForSessionEnd(){if(!RecoveryStore.Enabled)return false;try{FlushDocumentChanges();}catch(Exception){}bool allWritten=true;foreach(var state in new List<DocumentTab>(documents)){try{if(!CaptureRecoveryDraft(state,true))allWritten=false;}catch(Exception){allWritten=false;}}return allWritten;}
void FlushForSessionEnd(){if(sessionEndFlushed)return;sessionEndFlushed=true;if(fileOpenRunning)CancelFileOpen();FinishComposition();try{CaptureAndFlushFilePositions();}catch(Exception){}if(TryCloseWithSession())return;if(FlushRecoveryDraftsForSessionEnd())DropCancelledSessionGroupIfDurable();}
internal static void FlushAllForSessionEnd(){sessionEnding=true;var current=Application.Current;if(current==null)return;var editors=new List<MainWindow>();foreach(Window window in current.Windows){var editor=window as MainWindow;if(editor!=null)editors.Add(editor);}foreach(var editor in editors){try{editor.FlushForSessionEnd();}catch(Exception){}}}
/* Only WM_ENDSESSION with wParam FALSE signals cancellation; Windows can activate the window during a real shutdown. */
IntPtr SessionEndMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
    if(message==0x16&&(wParam.ToInt64()&0xFFFFFFFFL)==0)ResetSessionEndState();
    return IntPtr.Zero;
}
internal static void ResetSessionEndState(){
    var current=Application.Current;if(current==null||current.Dispatcher.HasShutdownStarted)return;
    sessionEnding=false;
    foreach(Window window in current.Windows){
        var editor=window as MainWindow;if(editor==null||!editor.sessionEndFlushed)continue;
        string group=editor.sessionEndGroup;editor.sessionEndGroup=null;
        if(group!=null){
            if(!editor.fileOpenClosed&&editor.FlushRecoveryDraftsForSessionEnd()){
                try{RecoveryStore.DropOwnGroup(group);}catch(Exception){}
            }else{
                editor.cancelledSessionGroup=group;
            }
        }
        editor.sessionEndFlushed=false;
    }
}
bool CaptureRecoveryDraft(DocumentTab state,bool synchronous){
    var held=RecoverySnapshotUntilSaveCommit(state);
    bool active=state==activeDocument;
    if(synchronous)ObserveLocalDeletionForClose(state,held!=null?held.Path:active?path:state.Path);
    bool dirty=RecoveryNeedsDraft(state,held);
    if(!dirty){if(state.RecoveryVersion!=null||state.RecoveryCommittedVersion!=null||!String.IsNullOrEmpty(state.RestoredSessionFile))ForgetRecovery(state);return true;}
    SourceEditor editor=active?source:state.Source;
    ITextSource snapshot;
    string value;
    if(!TryGetRecoveryBody(state,held,editor,out snapshot,out value))return false;
    object textVersion=RecoveryTextVersion(state,held);
    var record=BuildRecoveryRecord(state,held);var version=new RecoveryDraftVersion(textVersion,record);var previous=state.RecoveryVersion as RecoveryDraftVersion;
    bool same=version.SameAs(previous);
    if(!synchronous&&same&&RecoveryStore.LastError==null)return true;
    if(synchronous){
        bool written=RecoveryStore.WriteSync(state.RecoveryId,record,snapshot,value);
        if(written){state.RecoveryVersion=version;state.RecoveryCommittedVersion=version;DiscardRestoredSession(state);}
        else if(!same)state.RecoveryVersion=null;
        return written;
    }
    string restoredSession=state.RestoredSessionFile;
    state.RecoveryVersion=version;
    RecoveryStore.WriteAsync(state.RecoveryId,record,snapshot,value).ContinueWith(delegate(Task<bool> completed){
        bool committed=completed.Status==TaskStatus.RanToCompletion&&completed.Result;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
            if(committed&&String.Equals(state.RestoredSessionFile,restoredSession,StringComparison.Ordinal))DiscardRestoredSession(state);
            if(Object.ReferenceEquals(state.RecoveryVersion,version)){
                if(committed)state.RecoveryCommittedVersion=version;
                else state.RecoveryVersion=null;
            }
            if(committed&&!fileOpenClosed)DropCancelledSessionGroupIfDurable();
        }));
    },System.Threading.CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    return true;
}
async Task OfferRecovery(bool startup){
    while(!CanRunTabAction())if(!startup||!await WaitForStartupRecovery())return;
    var records=await Task.Run(delegate{return RecoveryStore.List();});
    while(!CanRunTabAction())if(!startup||!await WaitForStartupRecovery())return;
records.RemoveAll(delegate(RecoveryRecord record){return RecoveryDocumentIsOpen(RecoveryStore.RecordId(record.File));});if(records.Count==0){if(!startup)ShowDocumentNotice(T("복구할 문서가 없습니다."),"MDNote");return;}EnsureVisibleForeground();var dialog=new Window {Title=T("문서 복구"),Owner=this,Width=560,Height=380,MinWidth=420,MinHeight=260,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,ShowInTaskbar=false};dialog.Resources.MergedDictionaries.Add(Resources);var panel=new DockPanel {Margin=new Thickness(20)};dialog.Content=panel;var heading=new TextBlock {Text=T("저장하지 못한 문서가 있습니다. 복구하면 새 탭으로 열립니다."),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)};DockPanel.SetDock(heading,Dock.Top);panel.Children.Add(heading);var buttons=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);var rows=new StackPanel();panel.Children.Add(new ScrollViewer {Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});var choices=new List<CheckBox>();foreach(var record in records){var choice=new CheckBox {IsChecked=true,Content=record.Name+"  ·  "+record.Characters.ToString("N0")+T("자")+"  ·  "+record.Updated.ToLocalTime().ToString("MM-dd HH:mm"),Margin=new Thickness(0,6,0,6)};if(!String.IsNullOrEmpty(record.OriginalPath)){choice.ToolTip=record.OriginalPath;ToolTipService.SetIsEnabled(choice,false);}choices.Add(choice);rows.Children.Add(choice);}bool restore=false,discard=false,accepted=false;Action accept=delegate{if(accepted)return;accepted=true;restore=true;dialog.DialogResult=true;};var later=new Button {Content=T("나중에"),IsCancel=true,MinWidth=70};later.Click+=delegate{dialog.DialogResult=false;};buttons.Children.Add(later);var remove=new Button {Content=T("선택 복구본 삭제"),Margin=new Thickness(6,0,0,0)};remove.Click+=delegate{if(MessageBox.Show(dialog,T("선택한 복구본을 삭제할까요? 원본 파일은 유지되며 복구본 삭제는 되돌릴 수 없습니다."),"MDNote",MessageBoxButton.YesNo,MessageBoxImage.Warning)==MessageBoxResult.Yes){discard=true;dialog.DialogResult=true;}};buttons.Children.Add(remove);var open=new Button {Content=T("선택 복구"),IsDefault=true,MinWidth=80,Margin=new Thickness(6,0,0,0)};open.Click+=delegate{accept();};buttons.Children.Add(open);
dialog.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;if(!accepted){try{dialog.DialogResult=false;}catch(InvalidOperationException){}}return;}if(e.Key!=Key.Enter||Keyboard.FocusedElement is Button)return;e.Handled=true;accept();};
Point firstPointer=new Point(-1,-1);bool pointerSeen=false,tooltipsArmed=false;
dialog.PreviewMouseMove+=delegate(object sender,MouseEventArgs e){if(tooltipsArmed)return;Point now=e.GetPosition(dialog);if(!pointerSeen){pointerSeen=true;firstPointer=now;return;}if(Math.Abs(now.X-firstPointer.X)+Math.Abs(now.Y-firstPointer.Y)<4)return;tooltipsArmed=true;foreach(var item in choices)ToolTipService.SetIsEnabled(item,true);};
if(choices.Count>0)FocusManager.SetFocusedElement(dialog,choices[0]);
dialog.ContentRendered+=delegate{ForegroundSaveWindow(dialog);if(choices.Count>0)choices[0].Focus();else open.Focus();};
RunModalDialog(delegate{dialog.ShowDialog();});for(int i=0;i<records.Count;i++){if(choices[i].IsChecked!=true)continue;try{if(discard)RecoveryStore.DiscardGroup(RecoveryStore.RecordId(records[i].File));else if(restore)await RestoreRecovery(records[i],startup);}catch(Exception error){if(CanRunTabAction())ShowDocumentNotice(T("복구할 수 없습니다.\n")+error.Message,"MDNote");}}}
async Task<bool> WaitForStartupRecovery(bool requireIdleComposition=false){
    if(fileOpenClosed||closeApproved||Dispatcher.HasShutdownStarted)return false;
    Func<bool> canResume=delegate{return requireIdleComposition?CanTransferTabs():CanRunTabAction();};
    if(canResume())return true;
    var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var timer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(150)};
    EventHandler closed=delegate{ready.TrySetResult(false);};
    timer.Tick+=delegate{
        if(fileOpenClosed||closeApproved||Dispatcher.HasShutdownStarted){timer.Stop();ready.TrySetResult(false);}
        else if(canResume()){timer.Stop();ready.TrySetResult(true);}
    };
    Closed+=closed;Dispatcher.ShutdownStarted+=closed;
    timer.Start();
    try{return await ready.Task;}
    finally{timer.Stop();Closed-=closed;Dispatcher.ShutdownStarted-=closed;}
}
bool RecoveryDocumentIsOpen(string id){
    foreach(var document in documents)if(document.RecoveryId==id)return true;
    var application=Application.Current;if(application==null)return false;
    foreach(Window window in application.Windows){var other=window as MainWindow;if(other==null||Object.ReferenceEquals(other,this))continue;foreach(var document in other.documents)if(document.RecoveryId==id)return true;}
    return false;
}
static Encoding SupportedRecoveryEncoding(int codePage){
    try{return Encoding.GetEncoding(codePage,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);}
    catch(NotSupportedException){return null;}catch(ArgumentException){return null;}
}
static int? RecoveryExplicitCodePage(RecoveryRecord record){
    if(record.ExplicitCodePage>0&&SupportedRecoveryEncoding(record.ExplicitCodePage)!=null)return record.ExplicitCodePage;
    record.ExplicitCodePage=0;
    return null;
}
static Encoding RecoveryEncoding(RecoveryRecord record){
    switch(record.CodePage){
        case 65001:return new UTF8Encoding(record.Bom,true);
        case 1200:return new UnicodeEncoding(false,record.Bom,true);
        case 1201:return new UnicodeEncoding(true,record.Bom,true);
        case 12000:return new UTF32Encoding(false,record.Bom,true);
        case 12001:return new UTF32Encoding(true,record.Bom,true);
    }
    var encoding=SupportedRecoveryEncoding(record.CodePage);
    if(encoding!=null)return encoding;
    record.ExplicitCodePage=0;
    return new UTF8Encoding(record.Bom,true);
}
void SetPreviewSilently(bool value){bool previous=loading;loading=true;try{preview.IsChecked=value;}finally{loading=previous;}}
void ApplyRestoredDraft(RecoveryRecord record,string body,string full,string origin,string name){
    documentEncoding=record.LoadEncoding??RecoveryEncoding(record);explicitCodePage=RecoveryExplicitCodePage(record);
    documentNewline=record.Newline=="\r\n"||record.Newline=="\r"?record.Newline:"\n";
    documentFingerprint=full==null||String.IsNullOrEmpty(record.Fingerprint)?null:record.Fingerprint;
    documentFingerprintPath=full;
    documentStamp=full!=null&&record.LoadStamp!=null&&DiskFile.SamePath(full,record.LoadStamp.FullPath)
        ?record.LoadStamp:DiskStamp.FromFingerprint(full,documentFingerprint);
    documentOriginalBytes=null;SetPreviewSilently(false);textMode=record.PlainText;path=full??"";
    activeDocument.RecoveryOriginalPath=origin;activeDocument.RecoveryName=name;
    recoveredDocument=true;
    string restoredText=NormalizeLineEndings(body,documentNewline);
    SetText(restoredText);StoreSavedBaseline(restoredText,false);
    foreach(string file in TempPicturesUsed(restoredText,DocumentBaseFolder()))RecordStagedImageForUndo(activeDocument,file);
    SetModeCore(true,false,false);
    if(!String.IsNullOrEmpty(origin))RefreshLiveDocumentPath();
}
async Task RestoreRecovery(RecoveryRecord record,bool startup=false){
    while(!CanRunTabAction())if(!startup||!await WaitForStartupRecovery())return;
    string sourceFile=record.File,claimedFile=null,id=null;
    if(RecoveryDocumentIsOpen(RecoveryStore.RecordId(sourceFile)))return;
    try{
        var recovered=await Task.Run(delegate{
            if(!RecoveryStore.TryClaimForRestore(sourceFile,out claimedFile,out id))return null;
            var draft=RecoveryStore.Read(claimedFile);
            draft.LoadEncoding=RecoveryEncoding(draft);
            return draft;
        });
        if(recovered==null)return;
        while(!CanRunTabAction())if(!startup||!await WaitForStartupRecovery())return;
        if(RecoveryDocumentIsOpen(id))return;
        string origin=String.IsNullOrEmpty(recovered.OriginalPath)?recovered.RecoveryOriginalPath:recovered.OriginalPath;
        CreateTab();
        ApplyRestoredDraft(recovered,recovered.Text,null,origin,recovered.Name);
        if(source!=null&&source.Document!=null){RunWithoutNavigationHistory(delegate{SelectClamped(source,recovered.Caret,0);});activeDocument.NeedsCaretReveal=true;}
        CaptureTab();UpdateTitle();
        activeDocument.RecoveryId=id;
        claimedFile=null;
        HoldRestoredCaretRow();
    }finally{if(claimedFile!=null)RecoveryStore.RelinquishRestore(sourceFile,claimedFile);}
}
}}
