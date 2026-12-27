using System;using System.IO;using System.Text;using System.Collections.Generic;using System.Threading;using System.Threading.Tasks;using System.Windows;using System.Windows.Controls;using System.Windows.Documents;using System.Windows.Media;using System.Windows.Threading;
namespace MDNote {public partial class MainWindow {
sealed class FileOperation {internal string Name,Fingerprint,SavedNewline;internal int? CodePage,InferredCodePage;internal bool ConvertMode,ForceTab,ForceEditing,Reopen,Requeued,BringToForeground;internal DocumentTab Document;internal MainWindow HandoffWindow;internal ModeConversionToken ConversionToken;
internal OpenedFile Prepared;internal bool SuppressPositionRestore;
internal bool SaveMode,TargetPlain,Started;internal string SaveTarget,SaveApprovedPath,SaveApprovedVersion,SaveExpectedPath,SaveExpectedVersion;internal DiskFile.Target SaveResolvedTarget;internal bool HasBeforeView,BeforeEditing,BeforePreview;internal Encoding SaveEncoding;internal Action<bool> AfterWrite;internal System.Threading.Tasks.TaskCompletionSource<bool> Completion;}
#if PROBES
internal Action<string> FileOpenMeasurement;
internal Action<double,bool> BenchFileOpenProgressObserver;
#endif
void MeasureFileOpen(string phase){
#if PROBES
    var observer=FileOpenMeasurement;if(observer!=null)observer(phase);
#endif
    if(Dispatcher.CheckAccess())AdvanceFileOpenProgress(phase);
}
bool applyingLoadedFile;
CancellationToken? confirmedReopenSaveCancellation;
void PreparingFileOpenScreen(){fileOpenLabel.Text=T("화면 준비 중…");}
bool fileOpenUnlocked;
void SetFileOpenProgress(double percent){if(!Dispatcher.CheckAccess())return;if(fileOpenProgress==null)return;if(percent<0)percent=0;if(percent>100)percent=100;
#if PROBES
Action<double,bool> benchProgress=BenchFileOpenProgressObserver;bool benchIndeterminate=benchProgress!=null&&fileOpenProgress.IsIndeterminate;
#endif
if(fileOpenProgress.IsIndeterminate)SetFileOpenIndeterminate(false);if(fileOpenProgress.Minimum!=0)fileOpenProgress.Minimum=0;if(fileOpenProgress.Maximum!=100)fileOpenProgress.Maximum=100;if(percent<fileOpenProgress.Value)return;if(Math.Abs(fileOpenProgress.Value-percent)<0.01)return;fileOpenProgress.Value=percent;
#if PROBES
if(benchProgress!=null)benchProgress(percent,benchIndeterminate);
#endif
}
void ResetFileOpenProgress(){if(!Dispatcher.CheckAccess())return;if(fileOpenProgress==null)return;SetFileOpenIndeterminate(false);fileOpenProgress.Minimum=0;fileOpenProgress.Maximum=100;fileOpenProgress.Value=0;}
void AdvanceFileOpenProgress(string phase){
    double percent;
    if(String.Equals(phase,"read-done",StringComparison.Ordinal))percent=2;
    else if(String.Equals(phase,"normalize-done",StringComparison.Ordinal))percent=5;
    else if(String.Equals(phase,"parse-done",StringComparison.Ordinal))percent=70;
    else if(String.Equals(phase,"create-tab-done",StringComparison.Ordinal))percent=71;
    else if(String.Equals(phase,"apply-loaded-done",StringComparison.Ordinal))percent=73;
    else if(String.Equals(phase,"render-source-done",StringComparison.Ordinal))percent=78;
    else if(String.Equals(phase,"render-block-layout-done",StringComparison.Ordinal))percent=84;
    else if(String.Equals(phase,"render-baseline-done",StringComparison.Ordinal))percent=87;
    else if(String.Equals(phase,"render-attach-done",StringComparison.Ordinal))percent=89;
    else if(String.Equals(phase,"render-done",StringComparison.Ordinal))percent=89;
    else if(String.Equals(phase,"open-refresh-done",StringComparison.Ordinal))percent=90;
    else if(String.Equals(phase,"first-layout-done",StringComparison.Ordinal))percent=90;
    else if(String.Equals(phase,"overlay-hidden",StringComparison.Ordinal))percent=100;
    else return;
    SetFileOpenProgress(percent);
}
bool fileOpenLayoutReady;
void PrepareFileOpenLayout(){if(fileOpenLayoutReady)return;fileOpenLayoutReady=true;long probe=BenchProbeStart();documentOperationBusy=false;SchedulePendingTabActivation();LayoutMode();BenchProbeEnd("unlock-layout-mode",probe);probe=BenchProbeStart();UpdateTools();BenchProbeEnd("unlock-tools",probe);probe=BenchProbeStart();UpdateLayout();BenchProbeEnd("unlock-first-layout",probe);}
void CompleteFileOpenUnlock(FileOperation operation){if(fileOpenUnlocked)return;fileOpenUnlocked=true;StopFileOpenScreenProgress();SetFileOpenProgress(100);int generation=fileOpenGeneration;/* 11-01: a .txt opened in the read view left no keyboard focus, so the first Ctrl+E (and every shortcut) went nowhere until a click; give the surface the focus when nothing holds it. */Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{if(generation==fileOpenGeneration&&IsActive&&System.Windows.Input.Keyboard.FocusedElement==null)source.Focus();}));bool owns=OwnsOpenView(operation);long probe=BenchProbeStart();if(!fileOpenLayoutReady){documentOperationBusy=saveRewriteLocked;SchedulePendingTabActivation();LayoutMode();if(owns)UpdateTools();}if(owns)UpdateLayout();BenchProbeEnd("unlock-final-layout",probe);probe=BenchProbeStart();HideFileOpenOverlay();BenchProbeEnd("unlock-overlay",probe);if(operation!=null&&operation.SaveMode&&saveRewriteLocked)saveUnlockMeasurementPending=true;else MeasureFileOpen("editing-unlocked");}
bool OwnsOpenView(FileOperation operation){return operation==null||(operation.ConvertMode?(operation.Document==null||Object.ReferenceEquals(activeDocument,operation.Document)):(operation.Document!=null&&Object.ReferenceEquals(activeDocument,operation.Document)));}
Task DrainFileOpenBackgroundWorkAsync(FileOperation operation){return Task.FromResult(0);}
const double FileOpenBarFallbackWidth=340.0;
static ControlTemplate FileOpenProgressTemplate(){
    var root=new FrameworkElementFactory(typeof(Grid));root.SetValue(UIElement.ClipToBoundsProperty,true);
    var track=new FrameworkElementFactory(typeof(Border));track.Name="PART_Track";track.SetValue(Border.CornerRadiusProperty,new CornerRadius(2));track.SetResourceReference(Border.BackgroundProperty,"Line");
    var indicator=new FrameworkElementFactory(typeof(Border));indicator.Name="PART_Indicator";indicator.SetValue(Border.HorizontalAlignmentProperty,HorizontalAlignment.Left);indicator.SetValue(Border.CornerRadiusProperty,new CornerRadius(2));indicator.SetResourceReference(Border.BackgroundProperty,"Accent");
    var segment=new FrameworkElementFactory(typeof(Border));segment.Name="IndeterminateSegment";segment.SetValue(Border.HorizontalAlignmentProperty,HorizontalAlignment.Left);segment.SetValue(Border.CornerRadiusProperty,new CornerRadius(2));segment.SetValue(UIElement.VisibilityProperty,Visibility.Collapsed);segment.SetResourceReference(Border.BackgroundProperty,"Accent");
    root.AppendChild(track);root.AppendChild(indicator);root.AppendChild(segment);
    return new ControlTemplate(typeof(ProgressBar)){VisualTree=root};
}
bool fileOpenIndeterminateUpdating;
TranslateTransform fileOpenBarShift;
void SetFileOpenIndeterminate(bool value){
    if(fileOpenProgress==null||fileOpenIndeterminateUpdating)return;
    fileOpenIndeterminateUpdating=true;
    try{
        fileOpenProgress.IsIndeterminate=value;
        ControlTemplate template=fileOpenProgress.Template;
        if(template!=null)fileOpenProgress.ApplyTemplate();
        var indicator=template==null?null:template.FindName("PART_Indicator",fileOpenProgress) as UIElement;
        var segment=template==null?null:template.FindName("IndeterminateSegment",fileOpenProgress) as Border;
        if(value){if(indicator!=null)indicator.Visibility=Visibility.Collapsed;StartFileOpenBarAnimation(segment);}
        else{StopFileOpenBarAnimation(segment);if(indicator!=null)indicator.Visibility=Visibility.Visible;}
    }finally{fileOpenIndeterminateUpdating=false;}
}void StartFileOpenBarAnimation(Border segment){
    if(segment==null)return;
    double width=fileOpenProgress.ActualWidth;if(!(width>0))width=FileOpenBarFallbackWidth;
    double length=Math.Max(24.0,width*0.3);
    segment.Width=length;segment.Visibility=Visibility.Visible;
    var shift=segment.RenderTransform as TranslateTransform;if(shift==null){shift=new TranslateTransform();segment.RenderTransform=shift;}
    if(fileOpenBarShift!=null&&!Object.ReferenceEquals(fileOpenBarShift,shift))fileOpenBarShift.BeginAnimation(TranslateTransform.XProperty,null);
    fileOpenBarShift=shift;
    shift.BeginAnimation(TranslateTransform.XProperty,null);shift.X=0;
#if PROBES
    if(!Program.IsSelfTest||FileOpenBarStandInSelfTest)
#endif
    {StartFileOpenBarStand(segment);segment.Visibility=Visibility.Collapsed;}
}
void StopFileOpenBarAnimation(Border segment){
    var shift=segment==null?null:segment.RenderTransform as TranslateTransform;
    if(shift!=null)shift.BeginAnimation(TranslateTransform.XProperty,null);
    if(fileOpenBarShift!=null&&!Object.ReferenceEquals(fileOpenBarShift,shift))fileOpenBarShift.BeginAnimation(TranslateTransform.XProperty,null);
    fileOpenBarShift=null;
    if(segment!=null)segment.Visibility=Visibility.Collapsed;
    StopFileOpenBarStand();
}
void StartFileOpenScreenProgress(){if(fileOpenLabel!=null)fileOpenLabel.Text=T("화면 구성 중…");SetFileOpenIndeterminate(true);}
void StopFileOpenScreenProgress(){SetFileOpenIndeterminate(false);}
bool fileOpenSaveCommitting;
int fileOpenGeneration;
FileOperation activeSaveConversionOperation;
Button fileOpenCancel;
void BeginFileOpenSaveCommit(CancellationToken cancellation){
    cancellation.ThrowIfCancellationRequested();
    fileOpenSaveCommitting=true;
    if(fileOpenCancel!=null)fileOpenCancel.IsEnabled=false;
    if(fileOpenLabel!=null)fileOpenLabel.Text=T("저장을 마무리하는 중…");
}
readonly Queue<FileOperation> fileOpenQueue=new Queue<FileOperation>();bool documentOperationBusy;CancellationTokenSource fileOpenCancellation;bool fileOpenRunning,fileOpenClosed;internal Exception LastFileOpenError;Border fileOpenOverlay;TextBlock fileOpenLabel;ProgressBar fileOpenProgress;DispatcherTimer fileOpenOverlayDelay;
void EnsureFileOpenOverlay(){if(fileOpenOverlay==null){var panel=new StackPanel {Width=340,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};fileOpenLabel=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};panel.Children.Add(fileOpenLabel);fileOpenProgress=new ProgressBar {Height=5,IsIndeterminate=false,Minimum=0,Maximum=100,Value=0,Margin=new Thickness(0,0,0,16),Template=FileOpenProgressTemplate()};fileOpenProgress.SizeChanged+=delegate{if(fileOpenProgress!=null&&fileOpenProgress.IsIndeterminate)SetFileOpenIndeterminate(true);UpdateFileOpenBarStandBounds();};panel.Children.Add(fileOpenProgress);fileOpenCancel=new Button {Content=T("취소"),HorizontalAlignment=HorizontalAlignment.Right,MinWidth=70};fileOpenCancel.Click+=delegate{CancelFileOpen();};panel.Children.Add(fileOpenCancel);fileOpenOverlay=new Border {Child=panel};Panel.SetZIndex(fileOpenOverlay,200);}fileOpenOverlay.SetResourceReference(Border.BackgroundProperty,"Paper");fileOpenLabel.SetResourceReference(TextBlock.ForegroundProperty,"Ink");if(!area.Children.Contains(fileOpenOverlay))area.Children.Add(fileOpenOverlay);ResetFileOpenProgress();fileOpenCancel.IsEnabled=!fileOpenSaveCommitting;fileOpenOverlay.Visibility=Visibility.Collapsed;if(fileOpenOverlayDelay==null){fileOpenOverlayDelay=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(400)};fileOpenOverlayDelay.Tick+=delegate{fileOpenOverlayDelay.Stop();if(documentOperationBusy&&fileOpenOverlay!=null){fileOpenOverlay.Visibility=Visibility.Visible;fileOpenOverlay.UpdateLayout();UpdateFileOpenBarStandBounds();}};}fileOpenOverlayDelay.Stop();fileOpenOverlayDelay.Start();documentOperationBusy=true;LayoutMode();}
void HideFileOpenOverlay(){StopFileOpenScreenProgress();StopFileOpenBarStand();if(fileOpenOverlayDelay!=null)fileOpenOverlayDelay.Stop();if(fileOpenOverlay!=null)fileOpenOverlay.Visibility=Visibility.Collapsed;MeasureFileOpen("overlay-hidden");}
void CancelFileOpen(){
    if(fileOpenSaveCommitting)return;
    FailQueuedFileOpens();
    var cancellation=fileOpenCancellation;
    if(fileOpenRunning){
        fileOpenGeneration++;
        fileOpenRunning=false;
        fileOpenCancellation=null;
    }
    if(cancellation!=null)cancellation.Cancel();
    fileOpenLayoutReady=false;
    var conversion=activeSaveConversionOperation;
    if(conversion!=null){
        activeSaveConversionOperation=null;
        try{RollbackSaveConversion(conversion.Document);}
        finally{try{SetSaveRewriteLock(false);}finally{CompleteFileOpenUnlock(conversion);ScheduleDiskCompare();}}
        return;
    }
    HideFileOpenOverlay();documentOperationBusy=saveRewriteLocked;SchedulePendingTabActivation();ScheduleDiskCompare();LayoutMode();
}
void QueueFileOpen(string name){EnqueueFileOperation(new FileOperation {Name=name});}
void QueueModeConversion(){EnqueueFileOperation(NewModeConversionOperation(false,false,false));}
void QueueModeConversion(bool beforeEditing,bool beforePreview){EnqueueFileOperation(NewModeConversionOperation(true,beforeEditing,beforePreview));}
FileOperation NewModeConversionOperation(bool hasBeforeView,bool beforeEditing,bool beforePreview){
    var token=CaptureModeConversionToken();
    return new FileOperation {
        ConvertMode=true,
        Document=token.Tab,
        ConversionToken=token,
        HasBeforeView=hasBeforeView,
        BeforeEditing=beforeEditing,
        BeforePreview=beforePreview
    };
}
bool IsModeConversionOwned(FileOperation operation){
    if(operation==null)return true;
    if(operation.SaveMode)return operation.TargetPlain==PlainText?ModeConversionIdentityCurrent(operation.ConversionToken):ModeConversionTokenCurrent(operation.ConversionToken);
    if(!operation.ConvertMode)return true;
    return ModeConversionTokenCurrent(operation.ConversionToken);
}
async Task<bool> RunModeConversionForSaveAsync(bool targetPlain,string target,DiskFile.Target resolvedTarget,Encoding encoding,string approvedPath,string approvedVersion,string expectedPath,string expectedVersion,Action<bool> afterWrite){
    var token=CaptureModeConversionToken();
    var operation=new FileOperation {ConvertMode=true,SaveMode=true,TargetPlain=targetPlain,SaveTarget=target,SaveResolvedTarget=resolvedTarget,SaveApprovedPath=approvedPath,SaveApprovedVersion=approvedVersion,SaveExpectedPath=expectedPath,SaveExpectedVersion=expectedVersion,SaveEncoding=encoding,AfterWrite=afterWrite,Document=token.Tab,ConversionToken=token,Completion=new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously)};
    if(confirmedReopenSaveCancellation.HasValue)
        await RunFileOperationAsync(operation,confirmedReopenSaveCancellation.Value);
    else EnqueueFileOperation(operation);
    return await operation.Completion.Task;
}
#if PROBES
internal static Action<string> FileOpenErrorNotice=null;
#endif
void ReportFileOpenError(Exception error){string message=T("파일을 열 수 없습니다.\n")+error.Message;
#if PROBES
Action<string> notice=FileOpenErrorNotice;if(notice!=null){try{notice(message);}catch(Exception){}return;}
#endif
if(!Program.IsSelfTest&&!fileOpenClosed){EnsureVisibleForeground();ShowDocumentNotice(message,"MDNote");}}
void EnqueueFileOperation(FileOperation operation){if(fileOpenClosed){if(operation.AfterWrite!=null){var afterWrite=operation.AfterWrite;operation.AfterWrite=null;try{afterWrite(false);}catch(Exception){}}if(operation.Completion!=null)operation.Completion.TrySetResult(false);return;}if(!operation.ConvertMode)MeasureFileOpen("request");int ahead=operation.SaveMode?fileOpenQueue.Count:0;fileOpenQueue.Enqueue(operation);for(int i=0;i<ahead;i++)fileOpenQueue.Enqueue(fileOpenQueue.Dequeue());StartFileOpenDrain();}
bool CanDrainFileOpens(){return !fileOpenClosed&&fileOpenCancellation==null&&fileOpenQueue.Count>0&&(!DeferTabActivation||fileOpenQueue.Peek().SaveMode);}
void RequeueFileOperation(FileOperation operation){
    if(operation==null||fileOpenClosed)return;
    operation.Requeued=true;
    var items=new List<FileOperation>(fileOpenQueue.Count+1);
    bool inserted=false;
    while(fileOpenQueue.Count>0){
        var existing=fileOpenQueue.Dequeue();
        if(!inserted&&!existing.SaveMode){items.Add(operation);inserted=true;}
        items.Add(existing);
    }
    if(!inserted)items.Add(operation);
    for(int i=0;i<items.Count;i++)fileOpenQueue.Enqueue(items[i]);
}
void FailQueuedFileOpens(){while(fileOpenQueue.Count>0){var pending=fileOpenQueue.Dequeue();if(pending.AfterWrite!=null){var afterWrite=pending.AfterWrite;pending.AfterWrite=null;try{afterWrite(false);}catch(Exception){}}if(pending.Completion!=null)pending.Completion.TrySetResult(false);}}
void StartFileOpenDrain(){
    SchedulePendingTabActivation();
    if(fileOpenRunning||!CanDrainFileOpens())return;
    fileOpenRunning=true;
    int generation=++fileOpenGeneration;
    Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(async delegate{await DrainFileOpens(generation);}));
}
event Action fileOpenCompositionSurfaceChanging;
async Task<bool> WaitForFileOpenCompositionAsync(CancellationToken cancellation){
    if(cancellation.IsCancellationRequested||fileOpenClosed||placementClosed)return false;
    if(!EditorOwnsComposition())return true;
    var owner=source;
    var tab=activeDocument;
    if(owner==null||tab==null||!documents.Contains(tab))return false;
    var doc=owner.Document;
    var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    int switchGeneration=tabSwitchGeneration;
    Action invalidate=delegate{ready.TrySetResult(false);};
    EventHandler invalidated=delegate{invalidate();};
    fileOpenCompositionSurfaceChanging+=invalidate;
    Closed+=invalidated;
    owner.DocumentChanged+=invalidated;
    try{
        using(cancellation.Register(invalidate)){
            RunAfterEditorComposition("file open",delegate{ready.TrySetResult(!EditorOwnsComposition());},true,invalidate);
            return await ready.Task&&!cancellation.IsCancellationRequested&&!fileOpenClosed&&!placementClosed&&
                switchGeneration==tabSwitchGeneration&&Object.ReferenceEquals(tab,activeDocument)&&Object.ReferenceEquals(owner,source)&&
                Object.ReferenceEquals(doc,owner.Document)&&!EditorOwnsComposition();
        }
    }finally{
        fileOpenCompositionSurfaceChanging-=invalidate;
        Closed-=invalidated;
        owner.DocumentChanged-=invalidated;
    }
}
async Task DrainFileOpens(int generation){
    try{
        while(generation==fileOpenGeneration&&CanDrainFileOpens()){
            var operation=fileOpenQueue.Dequeue();
            using(var cancellation=new CancellationTokenSource()){
                fileOpenCancellation=cancellation;
                if(!operation.SaveMode&&operation.Completion!=null)
                    cancellation.Token.Register(delegate{if(operation.Completion!=null)operation.Completion.TrySetResult(false);});
                try{await RunFileOperationAsync(operation,cancellation.Token);}
                finally{if(generation==fileOpenGeneration)fileOpenCancellation=null;}
            }
        }
    }finally{
        if(generation==fileOpenGeneration){
            if(fileOpenClosed)FailQueuedFileOpens();
            fileOpenRunning=false;SchedulePendingTabActivation();ScheduleDiskCompare();
        }
    }
}
async Task RunFileOperationAsync(FileOperation operation,CancellationToken cancellation){
    int generation=fileOpenGeneration;
    fileOpenUnlocked=false;fileOpenLayoutReady=false;ResetFileOpenProgress();
    operation.Requeued=false;
    bool complete=false,completeResult=false;Exception completeError=null;
    try{
        cancellation.ThrowIfCancellationRequested();
        if(!await WaitForFileOpenCompositionAsync(cancellation)||cancellation.IsCancellationRequested||fileOpenClosed)throw new OperationCanceledException();
        LastFileOpenError=null;
        bool owned=IsModeConversionOwned(operation);
        if((operation.SaveMode||operation.ConvertMode)&&!owned){complete=true;completeResult=false;}
        else if(operation.SaveMode&&operation.TargetPlain==PlainText){}
        else if(operation.ConvertMode){
            operation.Started=true;
            if(operation.SaveMode)activeSaveConversionOperation=operation;
            await ConvertTextModeCoreAsync(cancellation,operation.HasBeforeView?(bool?)operation.BeforeEditing:null,operation.HasBeforeView?(bool?)operation.BeforePreview:null,operation.ConversionToken,operation.SaveMode);
            cancellation.ThrowIfCancellationRequested();
        }
        else{
            await OpenPreparedFileAsync(operation.Name,operation.CodePage,cancellation,operation);
            cancellation.ThrowIfCancellationRequested();
        }
        if(operation.SaveMode&&owned){
            bool ready=operation.TargetPlain==PlainText&&ModeConversionIdentityCurrent(operation.ConversionToken);
            if(ready){
                cancellation.ThrowIfCancellationRequested();
                await WriteConvertedToPathAsync(CaptureForSave(),operation.SaveTarget,operation.SaveEncoding,true,operation.SaveApprovedPath,operation.SaveApprovedVersion,operation.SaveExpectedPath,operation.SaveExpectedVersion,operation.SaveResolvedTarget,
                    beforeCommit:delegate{Dispatcher.Invoke(new Action(delegate{BeginFileOpenSaveCommit(cancellation);}),DispatcherPriority.Background);});
            }else{
                RollbackSaveConversion(operation.Document);
                if(operation.Started)LastSaveReported=true;
            }
            complete=true;completeResult=ready;
        }else if(operation.Completion!=null&&!operation.SaveMode&&!complete&&!operation.Requeued){complete=true;completeResult=!operation.ConvertMode||operation.TargetPlain==PlainText;}
    }catch(OperationCanceledException){
        if(operation.SaveMode&&generation==fileOpenGeneration){try{RollbackSaveConversion(operation.Document);}catch(Exception){}}
        if(operation.Completion!=null){complete=true;completeResult=false;}
    }
    catch(Exception error){
        if(generation==fileOpenGeneration){
            if(operation.SaveMode){try{RollbackSaveConversion(operation.Document);}catch(Exception){}}
            else{LastFileOpenError=error;ReportFileOpenError(error);}
            if(!operation.SaveMode||!cancellation.IsCancellationRequested||fileOpenSaveCommitting)completeError=error;
        }
        if(operation.Completion!=null)complete=true;
    }finally{
        if(activeSaveConversionOperation==operation)activeSaveConversionOperation=null;
        if(complete&&completeError==null&&operation.AfterWrite!=null){
            var afterWrite=operation.AfterWrite;operation.AfterWrite=null;
            try{afterWrite(completeResult);}catch(Exception afterError){if(operation.Completion!=null)completeError=afterError;}
        }
        if(generation==fileOpenGeneration){
            try{if(operation.Started)CompleteFileOpenUnlock(operation);}
            finally{if(operation.SaveMode)fileOpenSaveCommitting=false;}
        }
        if(complete&&operation.Completion!=null){if(completeError!=null)operation.Completion.TrySetException(completeError);else operation.Completion.TrySetResult(completeResult);}
    }
}
DocumentTab pendingActivateTab;
string pendingActivateAnchorFile,pendingActivateAnchorFragment;
DiskFile.Target pendingActivateAnchorTarget;
bool pendingTabActivationQueued;
bool DeferTabActivation {get{return SaveAlreadyPending||IsDocumentDialogOpen;}}
bool DeferExternalTabActivation {get{return DeferTabActivation||fileOpenRunning||documentOperationBusy;}}
void SchedulePendingTabActivation(){
    if(pendingTabActivationQueued||fileOpenClosed||placementClosed||closeApproved||DeferExternalTabActivation)return;
    if(pendingActivateTab==null&&pendingActivateAnchorFragment==null)return;
    pendingTabActivationQueued=true;
    Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
        pendingTabActivationQueued=false;
        FlushPendingTabActivation();
    }));
}
async void FlushPendingTabActivation(){
    if(fileOpenClosed||placementClosed||closeApproved||DeferExternalTabActivation)return;
    if(EditorOwnsComposition()){
        var awaitingTab=pendingActivateTab;var awaitingFragment=pendingActivateAnchorFragment;
        var awaitingFile=pendingActivateAnchorFile;var awaitingTarget=pendingActivateAnchorTarget;
        pendingTabActivationQueued=true;
        bool ready;
        try{ready=await WaitForFileOpenCompositionAsync(CancellationToken.None);}
        finally{pendingTabActivationQueued=false;}
        if(!ready){
            if(Object.ReferenceEquals(awaitingTab,pendingActivateTab))pendingActivateTab=null;
            if(awaitingFragment==pendingActivateAnchorFragment&&awaitingFile==pendingActivateAnchorFile&&Object.ReferenceEquals(awaitingTarget,pendingActivateAnchorTarget)){
                pendingActivateAnchorFile=pendingActivateAnchorFragment=null;pendingActivateAnchorTarget=null;
            }
            SchedulePendingTabActivation();
            return;
        }
        if(fileOpenClosed||placementClosed||closeApproved||DeferExternalTabActivation)return;
    }
    if(pendingActivateTab!=null){
        var tab=pendingActivateTab;pendingActivateTab=null;
        if(documents.Contains(tab)&&!Object.ReferenceEquals(tab,activeDocument))SelectTabForSwitch(tab);
    }
    if(pendingActivateAnchorFragment!=null){
        string file=pendingActivateAnchorFile,fragment=pendingActivateAnchorFragment;
        var target=pendingActivateAnchorTarget;
        pendingActivateAnchorFile=pendingActivateAnchorFragment=null;pendingActivateAnchorTarget=null;
        GoToLinkAnchor(file,fragment,target);
    }
}
bool ActivateOpenFile(string full,DiskFile.Target target=null,bool ownedByRunningOperation=false){
    var tab=FindFileTab(full,target);if(tab==null)return false;
    if(!ownedByRunningOperation&&pendingActivateAnchorFragment!=null&&!TabMatchesFile(tab,pendingActivateAnchorFile,pendingActivateAnchorTarget)){pendingActivateAnchorFile=pendingActivateAnchorFragment=null;pendingActivateAnchorTarget=null;}
    if((ownedByRunningOperation?DeferTabActivation:DeferExternalTabActivation)||EditorOwnsComposition()){
        if(!ownedByRunningOperation||pendingActivateTab==null)pendingActivateTab=tab;
        SchedulePendingTabActivation();
        return true;
    }
    if(!ownedByRunningOperation)pendingActivateTab=null;
    SelectTabForSwitch(tab);return true;
}
sealed class OpenBuffer {
    internal string Text;
    internal ICSharpCode.AvalonEdit.Document.RopeTextSource Snapshot;
    internal ICSharpCode.AvalonEdit.Utils.Rope<char> Prefix;
    internal int BodyOffset;
    public static implicit operator OpenBuffer(string value){return value==null?null:new OpenBuffer {Text=value};}
    public static implicit operator string(OpenBuffer buffer){
        if(Object.ReferenceEquals(buffer,null))return null;
        if(buffer.Text==null){
            var text=new ExactTextBuffer(buffer.Snapshot.TextLength);
            text.Append(buffer.Snapshot,0,buffer.Snapshot.TextLength);
            buffer.Text=text.Finish();
        }
        return buffer.Text;
    }
}
sealed class OpenedFile {internal string Text,Newline,Fingerprint;internal OpenBuffer Buffer;internal bool HasBreaks;internal Encoding Encoding;internal byte[] Bytes;internal DiskStamp Stamp;internal Exception Error;internal DiskFile.Target Target {get{return Stamp==null?null:Stamp.Target;}}}
internal sealed class ExactTextBuffer {
    readonly DecodedBuffer result;
    readonly char[] block;
    int used;
    internal ExactTextBuffer(int length){
        result=new DecodedBuffer(length);
        block=new char[Math.Min(TranscodeChars,Math.Max(1,length))];
    }
    void Flush(){result.Append(block,used);used=0;}
    internal void Append(string value,int start,int count){
        while(count>0){
            int n=Math.Min(count,block.Length-used);
            value.CopyTo(start,block,used,n);
            used+=n;start+=n;count-=n;
            if(used==block.Length)Flush();
        }
    }
    internal void Append(ICSharpCode.AvalonEdit.Document.ITextSource source,int start,int count){
        if(count==0)return;
        var tree=source as ICSharpCode.AvalonEdit.Document.RopeTextSource;
        var rope=tree==null?null:tree.GetRope();
        using(var reader=rope==null?source.CreateReader(start,count):null){
            while(count>0){
                int n=Math.Min(count,block.Length-used);
                if(rope!=null)rope.CopyTo(start,block,used,n);
                else if(reader.ReadBlock(block,used,n)!=n)throw new EndOfStreamException();
                used+=n;start+=n;count-=n;
                if(used==block.Length)Flush();
            }
        }
    }
    internal string Finish(){if(used>0)Flush();return result.Finish();}
}
static string NormalizeBufferNewlines(string value,string newline,CancellationToken cancellation){
    if(value.Length<SavedBaseline.LargeThresholdChars||(newline!="\n"&&newline!="\r"&&newline!="\r\n"))
        return NormalizeLineEndings(value,newline);
    int first=newline=="\n"?value.IndexOf('\r'):0;
    if(first<0||newline=="\r"&&value.IndexOf('\n')<0)return value;
    int length=value.Length,changed=-1,run=0;
    ExactTextBuffer result=null;
    for(;;){
        cancellation.ThrowIfCancellationRequested();
        for(int i=first;i<value.Length;i++){
            char c=value[i];
            if(c!='\r'&&c!='\n')continue;
            int width=c=='\r'&&i+1<value.Length&&value[i+1]=='\n'?2:1;
            if(width!=newline.Length||c!=newline[0]){
                if(result==null){
                    if(changed<0)changed=i;
                    length=checked(length+(newline.Length-width));
                }else{
                    result.Append(value,run,i-run);result.Append(newline,0,newline.Length);
                    run=i+width;
                }
            }
            i+=width-1;
        }
        if(result!=null){result.Append(value,run,value.Length-run);return result.Finish();}
        if(changed<0)return value;
        result=new ExactTextBuffer(length);
        first=changed;
    }
}
static void NormalizeOpenSnapshot(OpenBuffer buffer,byte[] bytes,Encoding encoding,string newline,CancellationToken cancellation){
    var rope=buffer.Prefix;
    var decoder=encoding.GetDecoder();
    char[] input=new char[TranscodeChars],output=null;
    int offset=buffer.BodyOffset,skip=rope.Length,carry=0;
    for(;;){
        cancellation.ThrowIfCancellationRequested();
        int take=Math.Min(bytes.Length-offset,ReadChunkBytes),read,decoded;
        bool complete;
        decoder.Convert(bytes,offset,take,input,carry,input.Length-carry,offset+take==bytes.Length,out read,out decoded,out complete);
        offset+=read;
        bool last=complete&&offset==bytes.Length;
        int count=carry+decoded;
        if(skip>0){
            int trim=Math.Min(count,skip);
            count-=trim;skip-=trim;
            if(count>0)Array.Copy(input,trim,input,0,count);
        }
        carry=!last&&count!=0&&input[count-1]=='\r'?1:0;
        count-=carry;
        if(count>0){
            int used=NormalizeBlock(input,count,newline,ref output);
            if(used<0)rope.InsertRange(rope.Length,input,0,count);
            else rope.InsertRange(rope.Length,output,0,used);
        }
        if(last)break;
        if(carry!=0)input[0]='\r';
    }
    if(skip!=0)throw new EndOfStreamException();
    buffer.Snapshot=new ICSharpCode.AvalonEdit.Document.RopeTextSource(rope);
    buffer.Prefix=null;
}
static string ReadStampedFileForOpen(string full,int? codePage,out DiskStamp stamp,out Encoding encoding,out string fingerprint,out byte[] bytes,out string newline,out bool alreadyNormalized,int? inferredCodePage=null,string expectedFingerprint=null){
    var result=new OpenedFile();
    string value=ReadTextStreamVersion(full,codePage,true,out encoding,out fingerprint,out bytes,out newline,out alreadyNormalized,delegate(DiskStamp captured){result.Stamp=captured;},default(CancellationToken),inferredCodePage,expectedFingerprint);
    stamp=result.Stamp;
    return value;
}
static OpenedFile ReadOpenCandidate(string full,int? codePage,string folderError,CancellationToken cancellation,Action<string> measure=null,int? inferredCodePage=null,string expectedFingerprint=null,string savedNewline=null){
    cancellation.ThrowIfCancellationRequested();
    var result=new OpenedFile();
    try{
        if(Directory.Exists(full))throw new IOException(folderError);
        bool normalized;
        result.Text=ReadTextStreamVersion(full,codePage,true,out result.Encoding,out result.Fingerprint,out result.Bytes,out result.Newline,out normalized,delegate(DiskStamp stamp){result.Stamp=stamp;},cancellation,inferredCodePage,expectedFingerprint,result);
        cancellation.ThrowIfCancellationRequested();
        if(measure!=null)measure("read-done");
        cancellation.ThrowIfCancellationRequested();
        result.Newline=NewlineConverter.RestoreChoice(result.Text,result.Newline,savedNewline,result.Fingerprint,expectedFingerprint,result.HasBreaks);
        if(Object.ReferenceEquals(result.Buffer,null))result.Buffer=normalized?result.Text:NormalizeBufferNewlines(result.Text,result.Newline,cancellation);
        else if(!normalized)NormalizeOpenSnapshot(result.Buffer,result.Bytes,result.Encoding,result.Newline,cancellation);
        if(!normalized)result.Text=null;
        cancellation.ThrowIfCancellationRequested();
        if(measure!=null)measure("normalize-done");
    }catch(OperationCanceledException){throw;}
    catch(Exception error){result.Error=error;}
    cancellation.ThrowIfCancellationRequested();
    return result;
}
async Task OpenPreparedFileAsync(string name,int? codePage,CancellationToken cancellation,FileOperation operation=null){
    int generation=fileOpenGeneration;
    fileOpenUnlocked=false;fileOpenLayoutReady=false;
    try{await OpenPreparedFileCoreAsync(name,codePage,cancellation,operation);}
    finally{if(generation==fileOpenGeneration)CompleteFileOpenUnlock(operation);}
}
async Task<bool> SaveConfirmedReopenAsync(CancellationToken cancellation){
    if(cancellation.IsCancellationRequested)return false;
    confirmedReopenSaveCancellation=cancellation;
    try{return await SaveTaskOnDispatcher(false);}
    finally{confirmedReopenSaveCancellation=null;}
}
async Task<bool> ReopenFileWithEncoding(string full,DiskFile.Target target,int? codePage,CancellationToken cancellation,FileOperation operation){
    cancellation.ThrowIfCancellationRequested();
    if(fileOpenClosed)return true;
    if(!await WaitForFileOpenCompositionAsync(cancellation))throw new OperationCanceledException();
    if(operation!=null&&!operation.SaveMode&&DeferTabActivation){RequeueFileOperation(operation);return true;}
    var tab=FindFileTab(full,target);
    if(tab==null){
        var owner=FindFileWindow(Application.Current,full,target);
        if(owner==null||owner==this)return false;
        owner.EnsureVisibleForeground();
        owner.EnqueueFileOperation(new FileOperation {Name=full,CodePage=codePage,Reopen=true});
        return true;
    }
    if(SaveAlreadyPending)return true;
    ActivateOpenFile(full,target,ownedByRunningOperation:true);
    if(activeDocument!=tab)return true;
    if(operation!=null)operation.Document=tab;
    int generation=tabSwitchGeneration;
    string reopenPath=path;
    if(HasConfirmedUnsavedChanges()){
        if(documentOperationBusy){documentOperationBusy=false;SchedulePendingTabActivation();HideFileOpenOverlay();LayoutMode();}
        if(!await ConfirmDocumentAsync(delegate{return SaveConfirmedReopenAsync(cancellation);}))return true;
    }
    if(!await WaitForFileOpenCompositionAsync(cancellation))throw new OperationCanceledException();
    if(cancellation.IsCancellationRequested||activeDocument!=tab||generation!=tabSwitchGeneration||fileOpenClosed||placementClosed||closeApproved||SaveAlreadyPending)return true;
    fileOpenUnlocked=false;fileOpenLayoutReady=false;
    if(!SameFullPath(reopenPath,path)){if(operation!=null)operation.Document=null;return false;}
    var stamp=documentStamp;
    EnsureFileOpenOverlay();fileOpenLabel.Text=T("파일을 읽는 중…")+"\n"+Path.GetFileName(reopenPath);
    await ReloadDiskCore(reopenPath,codePage,delegate{return !fileOpenClosed&&!placementClosed&&!closeApproved&&!SaveAlreadyPending&&generation==tabSwitchGeneration&&activeDocument==tab&&Object.ReferenceEquals(stamp,documentStamp);},cancellation:cancellation);
    return true;
}
async Task OpenPreparedFileCoreAsync(string name,int? codePage,CancellationToken cancellation,FileOperation operation){
    string full=Path.GetFullPath(name);
    bool reopen=operation!=null?operation.Reopen:codePage.HasValue;
    bool bringToForeground=operation!=null&&operation.BringToForeground;
    EnsureOpenTargetNotReserved(full,null);
    if(reopen?await ReopenFileWithEncoding(full,null,codePage,cancellation,operation):ActivateTargetFile(full,null,bringToForeground,ownedByRunningOperation:true))return;
    if(!await WaitForFileOpenCompositionAsync(cancellation))throw new OperationCanceledException();
    EnsureFileOpenOverlay();fileOpenLabel.Text=T("파일을 읽는 중…")+"\n"+Path.GetFileName(full);LastFileOpenError=null;
    OpenedFile loaded=operation==null?null:operation.Prepared;
    if(loaded==null){
        string folderError=T("폴더는 열 수 없습니다. MDNote는 파일만 열 수 있습니다.");
        loaded=await Task.Run(delegate{return ReadOpenCandidate(full,codePage,folderError,cancellation,MeasureFileOpen,
            operation==null?null:operation.InferredCodePage,operation==null?null:operation.Fingerprint,operation==null?null:operation.SavedNewline);},cancellation);
    }
    cancellation.ThrowIfCancellationRequested();if(fileOpenClosed)return;
    if(!await WaitForFileOpenCompositionAsync(cancellation))throw new OperationCanceledException();
    EnsureOpenTargetNotReserved(full,loaded.Target);
    if(operation!=null&&!operation.SaveMode&&DeferTabActivation){operation.Prepared=loaded;RequeueFileOperation(operation);return;}
    if(reopen?await ReopenFileWithEncoding(full,loaded.Target,codePage,cancellation,operation):ActivateTargetFile(full,loaded.Target,bringToForeground,ownedByRunningOperation:true))return;
    if(loaded.Error!=null)throw loaded.Error;
    MeasureFileOpen("parse-done");PreparingFileOpenScreen();SetFileOpenProgress(72);
    await Dispatcher.InvokeAsync(new Action(delegate{}),DispatcherPriority.Background);
    cancellation.ThrowIfCancellationRequested();
    if(fileOpenClosed)return;
    if(!await WaitForFileOpenCompositionAsync(cancellation))throw new OperationCanceledException();
    EnsureOpenTargetNotReserved(full,loaded.Target);
    if(operation!=null&&!operation.SaveMode&&DeferTabActivation){operation.Prepared=loaded;RequeueFileOperation(operation);return;}
    if(reopen?await ReopenFileWithEncoding(full,loaded.Target,codePage,cancellation,operation):ActivateTargetFile(full,loaded.Target,bringToForeground,ownedByRunningOperation:true))return;
    bool blank=(operation==null||!operation.ForceTab)&&CanReuseUntouchedBlankTab();
    if(!blank){if(!openInTabs&&(operation==null||!operation.ForceTab)){OpenFileInNewWindow(full,codePage,loaded,reopen,operation!=null&&operation.ForceEditing,operation);return;}CreateTab();}
    if(bringToForeground)EnsureVisibleForeground();
    if(fileOpenOverlay!=null&&!area.Children.Contains(fileOpenOverlay))area.Children.Add(fileOpenOverlay);
    MeasureFileOpen("create-tab-done");
    if(operation!=null)operation.Document=activeDocument;
    ApplyLoadedFile(full,loaded.Text,loaded.Encoding,loaded.Fingerprint,loaded.Bytes,loaded.Buffer,loaded.Newline,codePage,loaded.Stamp,operation!=null&&operation.ForceEditing?(bool?)true:null);
    if(operation!=null)operation.Prepared=null;
    MeasureFileOpen("apply-loaded-done");MarkFilePositionBaseline(activeDocument);RememberRecent(full);CaptureTab();RefreshTabCaption();MeasureFileOpen("open-refresh-done");
    DocumentTab restoreTab=operation!=null&&operation.SuppressPositionRestore?null:activeDocument;var restoreDocument=source==null?null:source.Document;object restoreVersion=restoreDocument==null?null:restoreDocument.Version;
    if(rememberFilePosition&&restoreTab!=null&&restoreDocument!=null)restoreTab.PositionPending=true;
    try{
        await Dispatcher.InvokeAsync(new Action(delegate{}),DispatcherPriority.Background);
        await Dispatcher.InvokeAsync(new Action(delegate{if(fileOpenClosed||cancellation.IsCancellationRequested)return;UpdateLayout();MeasureFileOpen("first-layout-done");}),DispatcherPriority.Loaded);
        await DrainFileOpenBackgroundWorkAsync(operation);
        await Dispatcher.InvokeAsync(new Action(delegate{
            if(fileOpenClosed||cancellation.IsCancellationRequested)return;
            bool untouchedBeforeLayout=source!=null&&Object.ReferenceEquals(source.Document,restoreDocument)&&IsInitialHomeCaret(source,restoreDocument)&&source.SelectionLength==0&&source.VerticalOffset<=.5&&source.HorizontalOffset<=.5;
            if(OwnsOpenView(operation))PrepareFileOpenLayout();
            int expectedHome=untouchedBeforeLayout&&source!=null&&Object.ReferenceEquals(source.Document,restoreDocument)&&source.SelectionLength==0&&source.VerticalOffset<=.5&&source.HorizontalOffset<=.5?source.CaretIndex:-1;
            if(!TryRestoreFilePosition(restoreTab,full,restoreDocument,restoreVersion,expectedHome)&&untouchedBeforeLayout&&Object.ReferenceEquals(restoreTab,activeDocument))MarkFilePositionBaseline(restoreTab);
            CompleteFileOpenUnlock(operation);
        }),DispatcherPriority.Loaded);
    }finally{if(restoreTab!=null)restoreTab.PositionPending=false;}
}
void OpenFileInNewWindow(string full,int? codePage,OpenedFile prepared,bool reopen,bool forceEditing,FileOperation handoff=null){var other=new MainWindow();other.SetOpenInTabs(false);other.Show();other.EnsureVisibleForeground();var next=new FileOperation {Name=full,CodePage=codePage,Prepared=prepared,Reopen=reopen,ForceEditing=forceEditing};if(handoff!=null){next.SuppressPositionRestore=handoff.SuppressPositionRestore;next.InferredCodePage=handoff.InferredCodePage;next.Fingerprint=handoff.Fingerprint;next.SavedNewline=handoff.SavedNewline;if(handoff.Completion!=null){handoff.HandoffWindow=other;next.Completion=handoff.Completion;handoff.Completion=null;}}other.EnqueueFileOperation(next);}
void SetLoadedSource(ICSharpCode.AvalonEdit.Document.RopeTextSource snapshot,string buffer,bool fresh){
    viewTransition=false;viewTransitionVersion++;ClearTransitionMask();CancelEditorRefresh();DropReloadedSelection();
    History.Clear();LineMarks.Clear(source.Document);savedTextMode=PlainText;
    if(!fresh)FlushDocumentChanges();
    loading=true;
    try{
        source.TableRectangleGuard=!PlainText;
        documentText=buffer??"";bufferTextElided=snapshot!=null;sourceSnapshotDirty=false;sourceMirrorOutdated=false;
        if(fresh){
            LargeHeapTrim.NoteActivity();
            var model=snapshot==null?new ICSharpCode.AvalonEdit.Document.TextDocument(buffer):new ICSharpCode.AvalonEdit.Document.TextDocument(snapshot.GetRope());
            if(livePreview!=null)DetachLivePreview(false);
            source.Document=model;
        }else source.Document.Replace(0,source.Document.TextLength,snapshot);
        source.CaretIndex=0;source.TextArea.ClearSelection();source.Document.UndoStack.ClearAll();
    }finally{loading=false;}
    RenderSurface(false);
    if(activeDocument!=null)ResetTabNavigationHistory(activeDocument,source.Document);
}
void ApplyLoadedFile(string name,string value,Encoding encoding,string fingerprint,byte[] originalBytes,OpenBuffer normalizedBuffer=null,string newline=null,int? explicitCodePage=null,DiskStamp stamp=null,bool? openEditing=null,bool restoreSourceView=false){
    bool fresh=source!=null&&source.Document!=null&&!source.Document.IsInUpdate&&CanReuseUntouchedBlankTab()&&!source.OwnsActiveComposition;
    recoveredDocument=false;documentEncoding=encoding;this.explicitCodePage=explicitCodePage;
    documentFingerprint=fingerprint;documentFingerprintPath=Path.GetFullPath(name);TakeLoadedFileStamp(documentFingerprintPath,stamp);
    documentNewline=newline??DetectNewline(value);
    bool prepared=!Object.ReferenceEquals(normalizedBuffer,null);
    var snapshot=prepared&&source!=null&&source.Document!=null?normalizedBuffer.Snapshot:null;
    if(snapshot!=null&&snapshot.TextLength<SavedBaseline.LargeThresholdChars)snapshot=null;
    string buffer=snapshot!=null?null:prepared?(string)normalizedBuffer:NormalizeBufferNewlines(value,documentNewline,CancellationToken.None);
    documentOriginalBytes=prepared?originalBytes:buffer==value?null:originalBytes;
    textMode=IsPlainTextPath(name);path=documentFingerprintPath;
    ClearSavedState();SetPreviewSilently(false);
    bool previous=applyingLoadedFile;applyingLoadedFile=true;bool targetEditing=openEditing??alwaysEditing;
    try{
        loading=true;editing=targetEditing;loading=false;
        if(snapshot!=null||fresh)SetLoadedSource(snapshot,buffer,fresh);else SetText(buffer);
        SetModeRestoring(targetEditing,restoreSourceView);source.ScrollToHome();
    }finally{applyingLoadedFile=previous;}
    if(snapshot!=null&&!recoveredDocument&&source.Document.TextLength==snapshot.TextLength)
        StoreCommittedBaseline(null,SavedBaseline.Capture(source.Document),documentNewline,PlainText,true,false);
    else StoreSavedBaseline(snapshot==null?buffer:(string)normalizedBuffer,true);
    UpdateTitle();
}
Window fileOpenBarStand;
System.Threading.Thread fileOpenBarStandThread;
System.Windows.Threading.Dispatcher fileOpenBarStandDispatcher;
volatile bool fileOpenBarStandWanted;
volatile bool fileOpenBarStandShow=true;
readonly object fileOpenBarStandSync=new object();
bool fileOpenBarStandEventsHooked;
System.Windows.Media.Color fileOpenBarAccent=System.Windows.Media.Color.FromRgb(37,99,235);
System.Windows.Media.Color fileOpenBarTrack=System.Windows.Media.Color.FromRgb(199,206,217);
double fileOpenBarStandWidth=FileOpenBarFallbackWidth;
void StartFileOpenBarStand(Border segment){
    if(fileOpenProgress==null)return;
    HookFileOpenBarStandEvents();
    fileOpenBarStandWanted=true;fileOpenBarStandShow=IsActive&&WindowState!=WindowState.Minimized;
    var accent=(SolidColorBrush)TryFindResource("Accent");if(accent!=null)fileOpenBarAccent=accent.Color;
    var track=(SolidColorBrush)TryFindResource("Line");if(track!=null)fileOpenBarTrack=track.Color;
    double width=fileOpenProgress.ActualWidth>0?fileOpenProgress.ActualWidth:FileOpenBarFallbackWidth;
    fileOpenBarStandWidth=width;
    UpdateFileOpenBarStandBounds();
    lock(fileOpenBarStandSync){
        if(fileOpenBarStandThread!=null&&fileOpenBarStandThread.IsAlive)return;
        var thread=new System.Threading.Thread(FileOpenBarStandMain);
        thread.IsBackground=true;
        thread.Name="MDNote file-open bar";
        try{thread.SetApartmentState(System.Threading.ApartmentState.STA);}catch(PlatformNotSupportedException){}
        fileOpenBarStandThread=thread;
        thread.Start();
    }
}
void HookFileOpenBarStandEvents(){
    if(fileOpenBarStandEventsHooked)return;
    fileOpenBarStandEventsHooked=true;
    Activated+=delegate{UpdateFileOpenBarStandForeground(true);};
    Deactivated+=delegate{UpdateFileOpenBarStandForeground(false);};
    StateChanged+=delegate{UpdateFileOpenBarStandForeground(IsActive);};
    Closed+=delegate{StopFileOpenBarStand();};
    LocationChanged+=delegate{UpdateFileOpenBarStandBounds();};
    SizeChanged+=delegate{if(fileOpenBarStandWanted)Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(UpdateFileOpenBarStandBounds));};
}
void UpdateFileOpenBarStandForeground(bool foreground){
    fileOpenBarStandShow=foreground&&WindowState!=WindowState.Minimized;
}
volatile int fileOpenBarStandX,fileOpenBarStandY,fileOpenBarStandWidthDip;
volatile bool fileOpenBarStandHasBounds;
void UpdateFileOpenBarStandBounds(){
    if(!fileOpenBarStandWanted||fileOpenProgress==null||!fileOpenProgress.IsVisible)return;
    try{
        var origin=fileOpenProgress.PointToScreen(new Point(0,0));
        var source=PresentationSource.FromVisual(fileOpenProgress);
        if(source==null||source.CompositionTarget==null)return;
        var toDevice=source.CompositionTarget.TransformToDevice;
        if(!(toDevice.M11>0)||!(toDevice.M22>0))return;
        fileOpenBarStandX=(int)Math.Round(origin.X/toDevice.M11);
        fileOpenBarStandY=(int)Math.Round(origin.Y/toDevice.M22);
        fileOpenBarStandWidthDip=(int)Math.Round(fileOpenProgress.ActualWidth);
        if(fileOpenBarStandWidthDip>0)fileOpenBarStandHasBounds=true;
    }catch(InvalidOperationException){}
}
void StopFileOpenBarStand(){
    fileOpenBarStandWanted=false;fileOpenBarStandShow=false;fileOpenBarStandHasBounds=false;
}
void CloseFileOpenBarStand(Window window){
    if(window==null)return;
    lock(fileOpenBarStandSync){if(Object.ReferenceEquals(fileOpenBarStand,window))fileOpenBarStand=null;}
    try{window.Hide();window.Close();}catch(InvalidOperationException){}
}
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern int GetWindowLong(IntPtr hwnd,int index);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern int SetWindowLong(IntPtr hwnd,int index,int value);
const int GwlExStyle=-20;
const int WsExTransparent=0x20,WsExToolWindow=0x80,WsExNoActivate=0x08000000;
void MakeFileOpenStandPassive(IntPtr handle){
    if(handle==IntPtr.Zero)return;
    int style=GetWindowLong(handle,GwlExStyle);
    int wanted=style|WsExTransparent|WsExToolWindow|WsExNoActivate;
    if(wanted!=style)SetWindowLong(handle,GwlExStyle,wanted);
#if PROBES
    FileOpenBarStandLastStyle=GetWindowLong(handle,GwlExStyle);
#endif
}
#if PROBES
internal static bool FileOpenBarStandInSelfTest;
internal static int FileOpenBarStandLastStyle;
internal static bool FileOpenBarStandPlacedBeforeShow;
internal static int FileOpenBarStandShowCount;
internal bool HasFileOpenBarStandWindow(){
    lock(fileOpenBarStandSync)return fileOpenBarStand!=null;
}
internal bool HasFileOpenBarStandThread(){
    lock(fileOpenBarStandSync)return fileOpenBarStandThread!=null&&fileOpenBarStandThread.IsAlive;
}
#endif
void FileOpenBarStandMain(){
    var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
    lock(fileOpenBarStandSync)fileOpenBarStandDispatcher=dispatcher;
    Window window=null;
    try{
        double width=fileOpenBarStandWidthDip>0?fileOpenBarStandWidthDip:FileOpenBarFallbackWidth;
        window=new Window { WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, ShowInTaskbar=false, ShowActivated=false, Topmost=true, Focusable=false, AllowsTransparency=true, Background=Brushes.Transparent, IsHitTestVisible=false, Width=width, Height=5 };
        var grid=new Grid { ClipToBounds=true };
        grid.Children.Add(new Border { CornerRadius=new CornerRadius(2), Background=new SolidColorBrush(fileOpenBarTrack) });
        var segment=new Border { CornerRadius=new CornerRadius(2), Background=new SolidColorBrush(fileOpenBarAccent), HorizontalAlignment=HorizontalAlignment.Left, Width=Math.Max(24.0,width*0.3) };
        var shift=new TranslateTransform();segment.RenderTransform=shift;
        grid.Children.Add(segment);
        window.Content=grid;
        var animation=new System.Windows.Media.Animation.DoubleAnimation(-segment.Width,width,TimeSpan.FromSeconds(1.4));
        animation.RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever;
        animation.EasingFunction=new System.Windows.Media.Animation.CubicEase {EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut};
        shift.BeginAnimation(TranslateTransform.XProperty,animation);
        lock(fileOpenBarStandSync)fileOpenBarStand=window;
        double placedWidth=width,placedLeft=fileOpenBarStandX,placedTop=fileOpenBarStandY;
        window.Width=placedWidth;window.Left=placedLeft;window.Top=placedTop;
        var interop=new System.Windows.Interop.WindowInteropHelper(window);
        MakeFileOpenStandPassive(interop.EnsureHandle());
        bool shown=false;
        while(true){
            while(fileOpenBarStandWanted){
                int targetWidth=fileOpenBarStandWidthDip,targetX=fileOpenBarStandX,targetY=fileOpenBarStandY;
                if(targetWidth>0&&Math.Abs(placedWidth-targetWidth)>0.5){window.Width=targetWidth;placedWidth=targetWidth;}
                if(Math.Abs(placedLeft-targetX)>0.5){window.Left=targetX;placedLeft=targetX;}
                if(Math.Abs(placedTop-targetY)>0.5){window.Top=targetY;placedTop=targetY;}
                bool wantShow=fileOpenBarStandShow&&fileOpenBarStandHasBounds;
                if(wantShow&&!shown){
#if PROBES
                    FileOpenBarStandPlacedBeforeShow=!Double.IsNaN(window.Left)&&window.Left==placedLeft&&!Double.IsNaN(window.Top)&&window.Top==placedTop;
                    FileOpenBarStandShowCount++;
#endif
                    window.Show();shown=true;
                }
                else if(!wantShow&&shown){window.Hide();shown=false;}
                dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.SystemIdle,new Action(delegate{}));
                System.Threading.Thread.Sleep(40);
            }
            lock(fileOpenBarStandSync){
                if(fileOpenBarStandWanted)continue;
                if(Object.ReferenceEquals(fileOpenBarStandThread,System.Threading.Thread.CurrentThread))fileOpenBarStandThread=null;
                break;
            }
        }
        dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.SystemIdle,new Action(delegate{}));
    }catch(Exception){}
    finally{
        try{CloseFileOpenBarStand(window);}catch(InvalidOperationException){}
        lock(fileOpenBarStandSync){
            if(Object.ReferenceEquals(fileOpenBarStandDispatcher,dispatcher))fileOpenBarStandDispatcher=null;
            if(Object.ReferenceEquals(fileOpenBarStandThread,System.Threading.Thread.CurrentThread))fileOpenBarStandThread=null;
        }
        try{dispatcher.InvokeShutdown();}catch(InvalidOperationException){}
    }
}
}}
