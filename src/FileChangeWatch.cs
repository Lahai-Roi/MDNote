using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace MDNote {
sealed class DiskStamp {
    internal string FullPath,Fingerprint;internal bool Exists,Unavailable;internal DateTime Utc;internal long Length;
    internal DiskFile.Target Target;
    internal DiskStamp FailedReload,Declined;
    internal long ChangeTime;
    internal string LastContent;
    internal static DiskStamp Read(string full,string fingerprint){return DiskFile.ReadStamp(full,fingerprint);}
    internal static DiskStamp FromFingerprint(string full,string fingerprint){
        return full==null||fingerprint==null?null:new DiskStamp {FullPath=full,Fingerprint=fingerprint,Exists=fingerprint!="missing",Length=-1};
    }
    internal bool SameFile(DiskStamp other){return other!=null&&Exists==other.Exists&&Utc==other.Utc&&Length==other.Length&&(!Exists||Target!=null&&other.Target!=null&&Target.SamePathOrIdentity(other.Target));}
}
public partial class MainWindow {
    DiskStamp documentStamp;
    bool diskFileMissing {get{return IsMissingDiskStamp(documentStamp);}}
    static bool IsMissingDiskStamp(DiskStamp stamp){return stamp!=null&&!stamp.Exists&&stamp.Fingerprint=="missing";}
    static bool IsKnownPresentDiskStamp(DiskStamp stamp){return stamp!=null&&(stamp.Exists||(stamp.Declined!=null&&stamp.Declined.Exists));}
    bool externalChecking,externalCheckQueued;
    enum ExternalChangeAnswer {Decline,Accept,Compare}
#if PROBES
    internal static Func<string,string,bool> ExternalChangeDialog;
    internal static Func<string,string,bool> ExternalCompareDialog;
#endif
    static bool SameFullPath(string a,string b){
        if(a==null||b==null)return false;
        try{return String.Equals(System.IO.Path.GetFullPath(a),System.IO.Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);}catch(Exception){return false;}
    }
    void TakeLoadedFileStamp(string full,DiskStamp stamp){
        if(stamp!=null&&String.Equals(stamp.FullPath,full,StringComparison.OrdinalIgnoreCase)){stamp.Fingerprint=documentFingerprint;documentStamp=stamp;return;}
        documentStamp=DiskStamp.FromFingerprint(full,documentFingerprint);
    }
    void CheckExternalChanges(){ScheduleExternalCheck();}
    void ScheduleExternalCheck(){
        if(externalCheckQueued)return;
#if PROBES
        if(Program.IsSelfTest&&ExternalChangeDialog==null)return;
#endif
        externalCheckQueued=true;
        try{Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{externalCheckQueued=false;RunExternalCheck();}));}
        catch(Exception){externalCheckQueued=false;}
    }
    SourceEditor externalCheckWaiting;
    void ExternalCheckAfterComposition(){
        var owner=source;
        if(Object.ReferenceEquals(externalCheckWaiting,owner))return;
        externalCheckWaiting=owner;
        Action settled=null;
        settled=delegate{
            owner.CompositionSettled-=settled;
            if(Object.ReferenceEquals(externalCheckWaiting,owner))externalCheckWaiting=null;
            ScheduleExternalCheck();
        };
        owner.CompositionSettled+=settled;
    }
    internal async void RunExternalCheck(){
        if(externalChecking)return;
#if PROBES
        if(Program.IsSelfTest&&ExternalChangeDialog==null)return;
#endif
        if(!Program.IsSelfTest&&(!IsActive||WindowState==WindowState.Minimized))return;
        if(activeDocument==null||ExternalCheckBlocked())return;
        DiskStamp stamp=documentStamp;
        if(stamp==null||path==null||path.Length==0||!SameFullPath(stamp.FullPath,path))return;
        if(EditorOwnsComposition()){ExternalCheckAfterComposition();return;}
        int generation=tabSwitchGeneration;
        externalChecking=true;
        try{await EvaluateExternalChange(stamp,generation);}
        catch(Exception ex){System.Diagnostics.Trace.TraceError("MDNote file check: {0}: {1}",ex.GetType().Name,ex.Message);}
        finally{externalChecking=false;if(generation!=tabSwitchGeneration)ScheduleExternalCheck();}
    }
    bool ExternalCheckBlocked(){return DocumentActionBlocked||fileOpenRunning||placementClosed||closeApproved;}
    bool ExternalCheckCurrent(DiskStamp stamp,int generation){return !ExternalCheckBlocked()&&generation==tabSwitchGeneration&&Object.ReferenceEquals(stamp,documentStamp);}
    bool ExternalAnswerCurrent(DiskStamp stamp,DocumentTab tab,ICSharpCode.AvalonEdit.Document.TextDocument document){
        return !placementClosed&&Object.ReferenceEquals(stamp,documentStamp)&&Object.ReferenceEquals(tab,activeDocument)&&Object.ReferenceEquals(document,source==null?null:source.Document);
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct WatchFileInfo {
        internal long Created,Accessed,Written,Changed;
        internal uint Attributes;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle handle,int infoClass,out WatchFileInfo info,uint size);
    static long ObservedChangeTime(FileStream stream){
        WatchFileInfo info;
        return GetFileInformationByHandleEx(stream.SafeFileHandle,0,out info,(uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(WatchFileInfo)))?info.Changed:0;
    }
    static string ReuseObservedVersion(DiskStamp asked,DiskStamp now){
        if(asked==null||now.ChangeTime==0||asked.ChangeTime!=now.ChangeTime||now.Target==null||
            !now.Target.SameIdentity(asked.Target)||!SameObservation(asked,now))return null;
        return asked.Fingerprint;
    }
    static string ReadObservedVersion(DiskStamp stamp,DiskStamp now){
        using(var stream=new FileStream(stamp.FullPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(now.SameFile(DiskFile.StampFromHandle(stamp.FullPath,stream.SafeFileHandle,null)))now.ChangeTime=ObservedChangeTime(stream);
            string known=ReuseObservedVersion(stamp.Declined,now)??ReuseObservedVersion(stamp.FailedReload,now);
            if(known!=null)return known;
            string disk=FileVersion.Read(stream);
            if(now.ChangeTime!=0&&now.ChangeTime!=ObservedChangeTime(stream))now.ChangeTime=0;
            return disk;
        }
    }
    static DiskStamp ObserveExternalChange(DiskStamp stamp){
        var now=DiskStamp.Read(stamp.FullPath,null);
        if(now.Exists&&!now.SameFile(stamp)){
            try{now.Fingerprint=ReadObservedVersion(stamp,now);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return now;
    }
    async Task EvaluateExternalChange(DiskStamp stamp,int generation){
        string full=stamp.FullPath;
        DiskStamp now=Program.IsSelfTest?ObserveExternalChange(stamp):await Task.Run(delegate{return ObserveExternalChange(stamp);});
        if(!ExternalCheckCurrent(stamp,generation)||(!Program.IsSelfTest&&!IsActive))return;
        if(now.Unavailable)return;
        if(!now.Exists){
            if(!IsKnownPresentDiskStamp(stamp))return;
            if(EditorOwnsComposition()){ExternalCheckAfterComposition();return;}
            now.LastContent=stamp.Exists?(documentFingerprint=="missing"?null:documentFingerprint):stamp.LastContent;
            now.Fingerprint="missing";documentStamp=now;documentFingerprint="missing";documentFingerprintPath=full;
            CaptureTab();UpdateTitle();
            AskExternalChange("removed",full);
            return;
        }
        if(now.SameFile(stamp))return;
        string disk=now.Fingerprint;
        if(disk==null||disk=="missing")return;
        if(stamp.Exists&&documentFingerprint!=null&&documentFingerprintPath!=null&&SameFullPath(documentFingerprintPath,full)&&String.Equals(disk,documentFingerprint,StringComparison.Ordinal)){
            now.Fingerprint=documentFingerprint;documentStamp=now;CaptureTab();return;
        }
        if(!stamp.Exists&&stamp.LastContent!=null&&documentFingerprintPath!=null&&SameFullPath(documentFingerprintPath,full)&&String.Equals(disk,stamp.LastContent,StringComparison.Ordinal)){
            documentFingerprint=disk;now.Fingerprint=disk;documentStamp=now;CaptureTab();UpdateTitle();return;
        }
        if(WasAskedAbout(stamp.Declined,now,disk)||WasAskedAbout(stamp.FailedReload,now,disk))return;
        if(EditorOwnsComposition()){ExternalCheckAfterComposition();return;}
        DocumentTab expectedTab=activeDocument;
        var expectedDoc=source==null?null:source.Document;
        FlushDocumentChanges();
        bool dirty=HasConfirmedUnsavedChanges();
        ExternalChangeAnswer answer=AskExternalChange(dirty?"changed-dirty":"changed",full);
        if(!ExternalAnswerCurrent(stamp,expectedTab,expectedDoc))return;
        if(answer==ExternalChangeAnswer.Accept){
            if(!ExternalCheckCurrent(stamp,generation))return;
            now.Fingerprint=disk;stamp.FailedReload=now;
            try{if(await ReloadFromDisk(full,stamp,generation))stamp.FailedReload=null;}
            catch(Exception error){if(ExternalCheckCurrent(stamp,generation)){if(error is IOException||error is UnauthorizedAccessException)stamp.FailedReload=null;ReportFileOpenError(error);}}
            return;
        }
        RecordDeclinedExternalChange(stamp,now,disk);
        if(answer==ExternalChangeAnswer.Compare)RequestDiskCompare(expectedTab);
    }
    static bool SameObservation(DiskStamp asked,DiskStamp now){
        return asked!=null&&DiskFile.Target.Matches(asked.FullPath,asked.Target,now.FullPath,now.Target)&&now.SameFile(asked);
    }
    static bool WasAskedAbout(DiskStamp asked,DiskStamp now,string disk){
        if(!SameObservation(asked,now)||asked.Fingerprint!=null&&!String.Equals(asked.Fingerprint,disk,StringComparison.Ordinal))return false;
        asked.ChangeTime=now.ChangeTime;
        return true;
    }
    void RecordDeclinedExternalChange(DiskStamp stamp,DiskStamp now,string observedFingerprint){
        now.Fingerprint=observedFingerprint;
        stamp.Declined=now;
        CaptureTab();
    }
    Task<bool> ReloadFromDisk(string full,DiskStamp stamp,int generation){
        return ReloadDiskCore(full,explicitCodePage,delegate{return ExternalCheckCurrent(stamp,generation);},stamp);
    }
    async Task<bool> ReloadDiskCore(string full,int? codePage,Func<bool> stillCurrent,DiskStamp stamp=null,CancellationToken cancellation=default(CancellationToken)){
        SourceEditor editor=source;
        var original=editor==null?null:editor.Document;
        var version=original==null?null:original.Version;
        Func<bool> current=delegate{return !cancellation.IsCancellationRequested&&stillCurrent()&&source==editor&&(original==null||editor.Document==original&&original.Version==version);};
        string folderError=T("폴더는 열 수 없습니다. MDNote는 파일만 열 수 있습니다.");
        var loaded=await ReadReloadCandidate(full,codePage,folderError,cancellation);
        if(!current()){if(stamp!=null)stamp.FailedReload=null;return false;}
        if(codePage.HasValue&&(loaded.Error is InvalidDataException||loaded.Error is DecoderFallbackException)){
            bool hadOverlay=documentOperationBusy;
            if(hadOverlay)HideFileOpenOverlay();
            if(!AskEncodingConflictReload(full,codePage.Value))return false;
            if(!current()){if(stamp!=null)stamp.FailedReload=null;return false;}
            if(hadOverlay&&documentOperationBusy)EnsureFileOpenOverlay();
            codePage=null;
            loaded=await ReadReloadCandidate(full,null,folderError,cancellation);
            if(!current()){if(stamp!=null)stamp.FailedReload=null;return false;}
        }
        if(loaded.Error!=null)throw loaded.Error;
        if(EditorOwnsComposition()||(editor!=null&&editor.ImeBusy)){
            if(stamp!=null){stamp.FailedReload=null;ExternalCheckAfterComposition();return false;}
            if(!await WaitForFileOpenCompositionAsync(cancellation)||!current()||EditorOwnsComposition()||(editor!=null&&editor.ImeBusy))return false;
        }
        if(!current()){if(stamp!=null)stamp.FailedReload=null;return false;}
        int line=1,column=0;double top=0;bool sourceView=editing&&preview.IsChecked==true;
        if(original!=null){
            int caret=Math.Max(0,Math.Min(editor.CaretIndex,original.TextLength));
            var row=original.GetLineByOffset(caret);line=row.LineNumber;column=caret-row.Offset;top=editor.VerticalOffset;
        }
        bool? prevMode=textMode;bool prevPlain=PlainText;
        ApplyLoadedFile(full,loaded.Text,loaded.Encoding,loaded.Fingerprint,loaded.Bytes,loaded.Buffer,loaded.Newline,codePage,loaded.Stamp,editing,sourceView);
        if(prevMode.HasValue&&prevPlain!=PlainText){textMode=prevPlain;savedTextMode=prevPlain;SetModeCore(editing,sourceView,false);}
        ForgetRecovery(activeDocument);
        if(source!=null&&source.Document!=null){
            var document=source.Document;int target=Math.Max(1,Math.Min(line,document.LineCount));
            var placed=document.GetLineByNumber(target);int offset=ClampCaretOffset(document,placed.Offset+Math.Max(0,Math.Min(column,placed.Length)));
            RunWithoutNavigationHistory(delegate{RestoreMovedTabView(offset,top);});
        }
        CaptureTab();UpdateTitle();
        return true;
    }
    static async Task<OpenedFile> ReadReloadCandidate(string full,int? codePage,string folderError,CancellationToken cancellation){
        Func<OpenedFile> read=delegate{return ReadOpenCandidate(full,codePage,folderError,cancellation);};
        try{return Program.IsSelfTest?read():await Task.Run(read,cancellation);}
        catch(OperationCanceledException){if(!cancellation.IsCancellationRequested)throw;return null;}
    }
    internal bool ConfirmOverwriteExternalChange(string target){
        string ignoredPath,ignoredVersion;
        return ConfirmOverwriteExternalChange(target,out ignoredPath,out ignoredVersion,null,null);
    }
    internal bool ConfirmOverwriteExternalChange(string target,out string approvedPath,out string approvedVersion,string priorApprovedPath,string priorApprovedVersion){
        DiskFile.Target resolved;
        try{resolved=DiskFile.Resolve(target);}catch(IOException){resolved=null;}catch(UnauthorizedAccessException){resolved=null;}
        catch(ArgumentException){resolved=null;}catch(NotSupportedException){resolved=null;}catch(System.Security.SecurityException){resolved=null;}
        DiskStamp baseline=OverwriteBaseline(resolved);
        return ConfirmObservedOverwrite(resolved,ObserveOverwrite(resolved,baseline),out approvedPath,out approvedVersion,priorApprovedPath,priorApprovedVersion);
    }
    DiskStamp OverwriteBaseline(DiskFile.Target target){
#if PROBES
        if(Program.IsSelfTest&&ExternalChangeDialog==null)return null;
#endif
        return target!=null&&target.Exists&&MatchesDocumentFile(target)?documentStamp:null;
    }
    static DiskStamp ObserveOverwrite(DiskFile.Target target,DiskStamp baseline){
        if(baseline==null)return null;
        DiskStamp now=DiskStamp.Read(target.Name,null);
        if(!now.Exists||now.SameFile(baseline))return null;
        now.Fingerprint=target.ReadVersion();
        return now;
    }
    bool ConfirmObservedOverwrite(DiskFile.Target target,DiskStamp now,out string approvedPath,out string approvedVersion,string priorApprovedPath,string priorApprovedVersion){
        approvedPath=null;approvedVersion=null;
        if(now==null)return true;
        string full=target.Name,disk=now.Fingerprint;
        DiskStamp stamp=documentStamp;
        if(!stamp.Exists&&stamp.LastContent!=null&&String.Equals(disk,stamp.LastContent,StringComparison.Ordinal)){documentFingerprint=disk;now.FullPath=stamp.FullPath;now.Fingerprint=disk;documentStamp=now;return true;}
        if(documentFingerprint!=null&&String.Equals(disk,documentFingerprint,StringComparison.Ordinal)){now.FullPath=stamp.FullPath;now.Fingerprint=documentFingerprint;documentStamp=now;return true;}
        if(target.MatchesVersion(priorApprovedPath,null,priorApprovedVersion,disk)){approvedPath=full;approvedVersion=disk;return true;}
        ExternalChangeAnswer answer=AskExternalChange("overwrite",full);
        if(answer!=ExternalChangeAnswer.Accept){
            RecordDeclinedExternalChange(stamp,now,disk);
            if(answer==ExternalChangeAnswer.Compare)RequestDiskCompare(activeDocument);
            return false;
        }
        approvedPath=full;approvedVersion=disk;
        return true;
    }
    internal bool AskEncodingConflictReload(string full,int codePage){
#if PROBES
        Func<string,string,bool> hook=ExternalChangeDialog;
        if(hook!=null)return hook("encoding-conflict",full);
        if(Program.IsSelfTest)return false;
#endif
        string message=String.Format(T("파일을 지정한 인코딩({0})으로 읽을 수 없습니다.\n{1}\n\n자동 감지로 다시 불러올까요?"),EncodingCaptionForCodePage(codePage),full);
        return ShowExternalChangeDialog(message,T("자동 감지로 다시 불러오기"),T("취소"),false,false)==ExternalChangeAnswer.Accept;
    }
    ExternalChangeAnswer AskExternalChange(string kind,string full){
        bool canCompare=kind!="removed";
#if PROBES
        Func<string,string,bool> compareHook=ExternalCompareDialog;
        if(canCompare&&compareHook!=null&&compareHook(kind,full))return ExternalChangeAnswer.Compare;
        Func<string,string,bool> hook=ExternalChangeDialog;
        if(hook!=null)return hook(kind,full)?ExternalChangeAnswer.Accept:ExternalChangeAnswer.Decline;
#endif
        string message,first,second=null;bool firstIsDefault=true;
        switch(kind){
            case "changed":message=String.Format(T("다른 프로그램에서 이 파일이 바뀌었습니다.\n{0}\n\n다시 불러올까요?"),full);first=T("다시 불러오기");second=T("그대로 두기");break;
            case "changed-dirty":message=String.Format(T("다른 프로그램에서 이 파일이 바뀌었습니다.\n{0}\n\nMDNote에서 수정한 내용은 아직 저장하지 않았습니다. 다시 불러오면 수정한 내용이 사라집니다."),full);first=T("다시 불러오기");second=T("내 변경 내용 유지");firstIsDefault=false;break;
            case "overwrite":message=String.Format(T("저장하려는 파일이 다른 프로그램에서 바뀌었습니다.\n{0}\n\n덮어쓸까요?"),full);first=T("덮어쓰기");second=T("취소");firstIsDefault=false;break;
            default:message=String.Format(T("이 파일이 없어졌습니다(지워졌거나 옮겨졌습니다).\n{0}\n\n지금 내용은 그대로 남아 있고, 저장하면 파일을 다시 만듭니다."),full);first=T("확인");break;
        }
        return ShowExternalChangeDialog(message,first,second,firstIsDefault,canCompare);
    }
    ExternalChangeAnswer ShowExternalChangeDialog(string message,string firstLabel,string secondLabel,bool firstIsDefault,bool canCompare){
        var answer=ExternalChangeAnswer.Decline;
        var dialog=new Window {Owner=this,Title="MDNote",Width=470,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=(System.Windows.Media.Brush)Resources["Paper"],Foreground=(System.Windows.Media.Brush)Resources["Ink"],FontFamily=FontFamily,FontSize=13};
        dialog.Resources.MergedDictionaries.Add(Resources);
        var panel=new StackPanel {Margin=new Thickness(24)};dialog.Content=panel;
        panel.Children.Add(new TextBlock {Text=message,TextWrapping=TextWrapping.Wrap,LineHeight=21,Margin=new Thickness(0,0,0,18)});
        var buttons=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right};panel.Children.Add(buttons);
        var primary=new Button {Content=firstLabel,IsDefault=firstIsDefault||secondLabel==null,IsCancel=secondLabel==null,MinWidth=84,Margin=new Thickness(0,0,8,0)};
        primary.Click+=delegate{answer=ExternalChangeAnswer.Accept;dialog.Close();};buttons.Children.Add(primary);
        if(canCompare){var compare=new Button {Content=T("비교하기"),MinWidth=84,Margin=new Thickness(0,0,8,0)};compare.Click+=delegate{answer=ExternalChangeAnswer.Compare;dialog.Close();};buttons.Children.Add(compare);}
        if(secondLabel!=null){var other=new Button {Content=secondLabel,IsCancel=true,IsDefault=!firstIsDefault,MinWidth=84};other.Click+=delegate{dialog.Close();};buttons.Children.Add(other);}
        RunModalDialog(delegate{dialog.ShowDialog();});
        return answer;
    }
}
}
