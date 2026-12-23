using System;using System.Globalization;using System.Windows;using System.Windows.Interop;using System.Windows.Threading;using System.Runtime.InteropServices;using System.Collections.Generic;
namespace MDNote {public partial class MainWindow {
static string rememberedWindow="",lastClosedPlacement="";WindowState lastRestorableState=WindowState.Normal;static WeakReference lastMovedWindow;static bool lastInteractionWasClose;static int closeInFlight;bool placementReady,closeApproved,placementClosed,suppressClosePlacement,closeInFlightCounted;Rect requestedPlacement,reservedPlacement;bool placementReserved;
#if PROBES
static bool testDeferredClose;
#endif
static bool ImmediateSelfTestClose(){
#if PROBES
    return Program.IsSelfTest&&!testDeferredClose;
#else
    return Program.IsSelfTest;
#endif
}
// Applying maximization before SourceInitialized can make WPF select the primary monitor instead of the saved one.
bool restoreMaximized;
void RestoreWindowPlacement(){ApplySavedPlacement(rememberedWindow);}
void ApplySavedPlacement(string saved){try{RestoreWindowPlacementCore(saved);}catch(Exception){restoreMaximized=false;WindowStartupLocation=WindowStartupLocation.CenterScreen;}}
void RestoreWindowPlacementCore(string saved){if(Program.IsSelfTest||String.IsNullOrEmpty(saved))return;string[] parts=saved.Split('|');double left,top,width,height;if(parts.Length!=5||!Double.TryParse(parts[0],NumberStyles.Float,CultureInfo.InvariantCulture,out left)||!Double.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out top)||!Double.TryParse(parts[2],NumberStyles.Float,CultureInfo.InvariantCulture,out width)||!Double.TryParse(parts[3],NumberStyles.Float,CultureInfo.InvariantCulture,out height)||Double.IsNaN(left)||Double.IsInfinity(left)||Double.IsNaN(top)||Double.IsInfinity(top)||Double.IsNaN(width)||Double.IsNaN(height)||width<200||width>16000||height<150||height>16000)return;double scale=ScreenScale();var screen=MonitorArea.WorkFromRect((int)(left/scale),(int)(top/scale),(int)(width/scale),(int)(height/scale));var work=new Rect(screen.Left*scale,screen.Top*scale,screen.Width*scale,screen.Height*scale);Width=Math.Max(MinWidth,Math.Min(width,work.Width));Height=Math.Max(MinHeight,Math.Min(height,work.Height));Left=Math.Max(work.Left,Math.Min(left,work.Right-Width));Top=Math.Max(work.Top,Math.Min(top,work.Bottom-Height));WindowStartupLocation=WindowStartupLocation.Manual;restoreMaximized=parts[4]=="max";lastRestorableState=restoreMaximized?WindowState.Maximized:WindowState;}
void RememberWindowPlacement(){if(Program.IsSelfTest)return;WindowState effective;Rect bounds;PlacementToSave(out bounds,out effective);if(!UsablePlacement(bounds))return;rememberedWindow=String.Join("|",new[]{bounds.Left.ToString("R",CultureInfo.InvariantCulture),bounds.Top.ToString("R",CultureInfo.InvariantCulture),bounds.Width.ToString("R",CultureInfo.InvariantCulture),bounds.Height.ToString("R",CultureInfo.InvariantCulture),effective==WindowState.Maximized?"max":"normal"});SaveWindowPlacement();}
internal void PlacementToSave(out Rect bounds,out WindowState effective){if(TryImmersionPlacement(out bounds,out effective))return;effective=WindowState==WindowState.Minimized?lastRestorableState:WindowState;bounds=WindowState!=WindowState.Normal?RestoreBounds:new Rect(Left,Top,ActualWidth,ActualHeight);}

static bool FinitePlacement(double value){return !Double.IsNaN(value)&&!Double.IsInfinity(value);}
internal static bool UsablePlacement(Rect bounds){return !bounds.IsEmpty&&FinitePlacement(bounds.Left)&&FinitePlacement(bounds.Top)&&FinitePlacement(bounds.Width)&&FinitePlacement(bounds.Height)&&bounds.Width>0&&bounds.Height>0&&bounds.Left>-30000&&bounds.Top>-30000;}
internal static bool TryActualPlacement(MainWindow window,out Rect bounds){bounds=Rect.Empty;if(window==null||window.readingImmersion||window.changingImmersionBounds||window.WindowState!=WindowState.Normal||!window.IsLoaded||!(window.ActualWidth>0)||!(window.ActualHeight>0))return false;var actual=new Rect(window.Left,window.Top,window.ActualWidth,window.ActualHeight);if(!UsablePlacement(actual))return false;bounds=actual;return true;}
internal static bool TryPlacementBounds(MainWindow window,MainWindow self,out Rect bounds){bounds=Rect.Empty;if(window==null||window==self||window.placementClosed)return false;WindowState immersedState;if(window.TryImmersionPlacement(out bounds,out immersedState))return true;if(TryActualPlacement(window,out bounds))return true;if(window.WindowState==WindowState.Minimized||window.WindowState==WindowState.Maximized){Rect restore=window.RestoreBounds;if(UsablePlacement(restore)){bounds=restore;return true;}}if(window.placementReserved&&UsablePlacement(window.reservedPlacement)){bounds=window.reservedPlacement;return true;}if(UsablePlacement(window.requestedPlacement)){bounds=window.requestedPlacement;return true;}bounds=Rect.Empty;return false;}
internal static Rect CenteredPlacement(Rect work,Size size){double width=Math.Max(0,Math.Min(size.Width,work.Width)),height=Math.Max(0,Math.Min(size.Height,work.Height));return new Rect(work.Left+(work.Width-width)/2,work.Top+(work.Height-height)/2,width,height);}
Rect ReadRequestedPlacement(){double width=FinitePlacement(Width)&&Width>0?Width:(FinitePlacement(ActualWidth)&&ActualWidth>0?ActualWidth:MinWidth),height=FinitePlacement(Height)&&Height>0?Height:(FinitePlacement(ActualHeight)&&ActualHeight>0?ActualHeight:MinHeight);if(FinitePlacement(Left)&&FinitePlacement(Top))return new Rect(Left,Top,width,height);Rect work=SystemParameters.WorkArea;if(!(work.Width>0)||!(work.Height>0))work=new Rect(0,0,SystemParameters.PrimaryScreenWidth,SystemParameters.PrimaryScreenHeight);return CenteredPlacement(work,new Size(width,height));}
void ReservePlacement(Rect bounds){if(!UsablePlacement(bounds))return;reservedPlacement=bounds;placementReserved=true;}
internal bool RefreshReservedPlacement(){Rect bounds;if(!TryActualPlacement(this,out bounds))return false;ReservePlacement(bounds);return true;}
internal MainWindow FindPlacementAnchor(){if(lastMovedWindow!=null){var target=lastMovedWindow.Target as MainWindow;Rect latest;if(target!=null&&TryPlacementBounds(target,this,out latest))return target;}MainWindow anchor=null;if(Application.Current!=null)foreach(Window candidate in Application.Current.Windows){var other=candidate as MainWindow;Rect bounds;if(other==null||!TryPlacementBounds(other,this,out bounds))continue;if(other==DocumentActivation.ActiveWindow)return other;if(anchor==null)anchor=other;}return anchor;}
internal void ClaimPlacementAnchor(){if(lastInteractionWasClose)return;var latest=lastMovedWindow==null?null:lastMovedWindow.Target as MainWindow;if(latest==null||latest==this||latest.placementClosed){lastMovedWindow=new WeakReference(this);return;}Rect bounds;if(!TryPlacementBounds(latest,this,out bounds))lastMovedWindow=new WeakReference(this);}
void BeginCloseInFlight(){if(closeInFlightCounted)return;closeInFlightCounted=true;closeInFlight++;}
void EndCloseInFlight(){if(!closeInFlightCounted)return;closeInFlightCounted=false;if(closeInFlight>0)closeInFlight--;}
void RecordCloseAnchor(){if(Program.IsSelfTest||suppressClosePlacement)return;lastClosedPlacement=rememberedWindow;lastInteractionWasClose=true;lastMovedWindow=null;BeginCloseInFlight();}
internal void NoteWindowInteraction(bool updateReserved){
    if(Program.IsSelfTest||placementClosed||!placementReady||closeInFlight>0)return;
    if(updateReserved){Rect moved;if(!TryActualPlacement(this,out moved))return;ReservePlacement(moved);}
    if(!lastInteractionWasClose&&lastMovedWindow!=null&&Object.ReferenceEquals(lastMovedWindow.Target,this))return;
    lastInteractionWasClose=false;lastMovedWindow=new WeakReference(this);
}

[DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
[DllImport("user32.dll")]static extern bool BringWindowToTop(IntPtr hwnd);[DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
[DllImport("user32.dll")]internal static extern bool AllowSetForegroundWindow(int process);

#if PROBES
internal static Action<MainWindow> ForegroundRequested;
#endif
internal void EnsureVisibleForeground(){
#if PROBES
    var observer=ForegroundRequested;if(observer!=null)observer(this);
#endif
    if(WindowState==WindowState.Minimized){IntPtr restoring=new WindowInteropHelper(this).Handle;int flag=1;if(restoring!=IntPtr.Zero)DwmSetWindowAttribute(restoring,3,ref flag,4);WindowState=lastRestorableState==WindowState.Maximized?WindowState.Maximized:WindowState.Normal;flag=0;if(restoring!=IntPtr.Zero)DwmSetWindowAttribute(restoring,3,ref flag,4);}if(Program.IsSelfTest)return;if(!IsVisible)Show();Activate();IntPtr handle=new WindowInteropHelper(this).Handle;if(handle!=IntPtr.Zero){BringWindowToTop(handle);SetForegroundWindow(handle);}}
internal void ForegroundAfterDrop(){if(source!=null)source.NoteInactiveImeFocus();EnsureVisibleForeground();}
void ApplyTitleTheme(){IntPtr handle=new WindowInteropHelper(this).Handle;if(handle==IntPtr.Zero)return;try{int enabled=dark?1:0;if(DwmSetWindowAttribute(handle,20,ref enabled,4)!=0)DwmSetWindowAttribute(handle,19,ref enabled,4);int caption=dark?0x202020:-1;DwmSetWindowAttribute(handle,35,ref caption,4);int ink=dark?0xE8E8E8:-1;DwmSetWindowAttribute(handle,36,ref ink,4);}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}}
static double ScreenScale(){double pixels=MonitorArea.PrimaryWorkHeight();double scale=pixels>0?SystemParameters.WorkArea.Height/pixels:1;return scale>0&&!Double.IsInfinity(scale)?scale:1;}
static Rect ScreenWorkArea(MonitorArea.PixelRect screen,double scale){return new Rect(screen.Left*scale,screen.Top*scale,screen.Width*scale,screen.Height*scale);}
static Rect WorkAreaFor(Rect bounds){return WorkAreaFor(null,bounds);}
static Rect WorkAreaFor(Window window,Rect bounds){
    try{
        double scale=ScreenScale();MonitorArea.PixelRect screen;
        if(window!=null&&(window.WindowState!=WindowState.Normal||!FinitePlacement(window.Left)||!FinitePlacement(window.Top))){
            IntPtr handle=new WindowInteropHelper(window).Handle;
            if(handle!=IntPtr.Zero&&MonitorArea.TryWorkFromWindow(handle,out screen))return ScreenWorkArea(screen,scale);
        }
        if(!bounds.IsEmpty&&MonitorArea.TryWorkFromRect((int)(bounds.Left/scale),(int)(bounds.Top/scale),(int)(bounds.Width/scale),(int)(bounds.Height/scale),out screen))return ScreenWorkArea(screen,scale);
    }catch(Exception){}
    return SystemParameters.WorkArea;
}
internal static Rect ClampPlacement(Rect requested,Rect work){
    if(!(work.Width>0)||!(work.Height>0))return requested;
    double width=Math.Max(0,Math.Min(requested.Width,work.Width)),height=Math.Max(0,Math.Min(requested.Height,work.Height));
    double left=Math.Max(work.Left,Math.Min(requested.Left,work.Right-width)),top=Math.Max(work.Top,Math.Min(requested.Top,work.Bottom-height));
    return new Rect(left,top,width,height);
}
void ResetNormalPlacement(){restoreMaximized=false;WindowState=WindowState.Normal;lastRestorableState=WindowState.Normal;}
internal void PlaceTornOutWindow(Point screenPixels,Size size){
    MonitorArea.PixelRect screen;
    if(!MonitorArea.TryWorkFromPoint(screenPixels,out screen))return;
    double scale=ScreenScale();var work=new Rect(screen.Left*scale,screen.Top*scale,screen.Width*scale,screen.Height*scale);
    var next=ClampPlacement(new Rect(new Point(screenPixels.X*scale-24,screenPixels.Y*scale-16),size),work);
    if(!UsablePlacement(next))return;
    ResetNormalPlacement();
    WindowStartupLocation=WindowStartupLocation.Manual;
    Left=next.Left;Top=next.Top;Width=next.Width;Height=next.Height;requestedPlacement=next;ReservePlacement(next);
}
internal static Rect CascadeBounds(Rect previous,Size size,Rect work){double width=Math.Min(size.Width,work.Width),height=Math.Min(size.Height,work.Height);double left=Math.Max(work.Left,Math.Min(previous.Left+28,work.Right-width));double top=previous.Top+28;if(top+height>work.Bottom)top=work.Top;top=Math.Max(work.Top,top);return new Rect(left,top,width,height);}
internal bool ReserveInitialPlacement(bool cascade){bool useClosed=cascade&&lastInteractionWasClose;if(useClosed&&!String.IsNullOrEmpty(lastClosedPlacement))ApplySavedPlacement(lastClosedPlacement);requestedPlacement=ReadRequestedPlacement();bool cascaded=false;if(cascade&&!useClosed){MainWindow previous=FindPlacementAnchor();if(previous!=null){Rect old;if(TryPlacementBounds(previous,this,out old)){Rect next=CascadeBounds(old,new Size(requestedPlacement.Width,requestedPlacement.Height),WorkAreaFor(previous,old));ResetNormalPlacement();WindowStartupLocation=WindowStartupLocation.Manual;Left=next.Left;Top=next.Top;Width=next.Width;Height=next.Height;requestedPlacement=next;cascaded=true;}}}if(!cascaded&&!Program.IsSelfTest){Rect target=ClampPlacement(requestedPlacement,WorkAreaFor(requestedPlacement));if(UsablePlacement(target)){WindowStartupLocation=WindowStartupLocation.Manual;Left=target.Left;Top=target.Top;Width=Math.Max(MinWidth,target.Width);Height=Math.Max(MinHeight,target.Height);requestedPlacement=target;}}ReservePlacement(ReadRequestedPlacement());if(cascade)lastInteractionWasClose=false;lastMovedWindow=new WeakReference(this);return cascaded;}
internal bool ReserveMovedPlacement(Rect bounds){if(WindowState!=WindowState.Normal||!UsablePlacement(bounds))return false;ReservePlacement(bounds);lastInteractionWasClose=false;lastMovedWindow=new WeakReference(this);return true;}
static bool IsNonInteractionKey(System.Windows.Input.KeyEventArgs e){
    if((System.Windows.Input.Keyboard.Modifiers&(System.Windows.Input.ModifierKeys.Alt|System.Windows.Input.ModifierKeys.Windows))!=0)return true;
    var key=e.Key==System.Windows.Input.Key.System?e.SystemKey:e.Key;
    return key==System.Windows.Input.Key.LeftShift||key==System.Windows.Input.Key.RightShift||
        key==System.Windows.Input.Key.LeftCtrl||key==System.Windows.Input.Key.RightCtrl||
        key==System.Windows.Input.Key.LeftAlt||key==System.Windows.Input.Key.RightAlt||
        key==System.Windows.Input.Key.LWin||key==System.Windows.Input.Key.RWin;
}
void SetupWindowPlacement(){SetupSessionGroup();ReserveInitialPlacement(!Program.IsSelfTest);Closed+=delegate{placementClosed=true;placementReserved=false;EndCloseInFlight();if(lastMovedWindow!=null&&lastMovedWindow.Target==this)lastMovedWindow=null;};SourceInitialized+=delegate{if(restoreMaximized&&WindowState==WindowState.Normal)WindowState=WindowState.Maximized;restoreMaximized=false;ApplyTitleTheme();var handle=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);if(handle!=null)handle.AddHook(WindowMessage);};ContentRendered+=delegate{placementReady=true;RefreshReservedPlacement();ClaimPlacementAnchor();};Activated+=delegate{NoteWindowInteraction(false);};LocationChanged+=delegate{NoteWindowInteraction(true);};SizeChanged+=delegate{NoteWindowInteraction(true);};PreviewMouseDown+=delegate{if(IsActive)NoteWindowInteraction(false);};PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){if(!e.IsRepeat&&IsActive&&!IsNonInteractionKey(e))NoteWindowInteraction(false);};}
IntPtr WindowMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){/* Windows can repeatedly post WM_CLOSE after WM_QUERYENDSESSION without delivering WM_ENDSESSION; do not defer these closes. */if(sessionEnding)return IntPtr.Zero;if(!closeApproved&&!ImmediateSelfTestClose()&&(message==0x10||message==0x112&&(wParam.ToInt64()&0xFFF0)==0xF060)){QueueWindowClose(this);handled=true;}return IntPtr.Zero;}
internal void SetupMinimizedClosePriority(){SourceInitialized+=delegate{var hwnd=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);if(hwnd!=null)hwnd.AddHook(MinimizedCloseMessage);};}
IntPtr MinimizedCloseMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
    if(closeApproved||sessionEnding||WindowState!=WindowState.Minimized||ImmediateSelfTestClose())return IntPtr.Zero;
    if(!(message==0x10||message==0x112&&(wParam.ToInt64()&0xFFF0)==0xF060))return IntPtr.Zero;
#if PROBES
    closeTraceHook=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
    if(!closeRequests.Contains(this))closeRequests.Enqueue(this);
    var dialog=saveConfirmationDialog;
    if(dialog!=null){ForegroundSaveWindow(dialog);if(!closingBatch)ScheduleCloseRetry();}
    else{if(IsDocumentDialogOpen)ForegroundSaveWindow(this);if(!closingBatch)Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(ProcessWindowCloses));}
    handled=true;return IntPtr.Zero;
}
#if PROBES
internal static long closeTraceHook,closeTraceProcess,closeTraceShow,closeTraceRendered;
#endif
static readonly Queue<MainWindow> closeRequests=new Queue<MainWindow>();static readonly List<MainWindow> activeCloseBatch=new List<MainWindow>();static DispatcherTimer closeTimer;static bool closingBatch,closeBatchCaptureFailed;
internal bool IsClosePending(){return closeApproved||closeDeferred||closeRequests.Contains(this)||activeCloseBatch.Contains(this);}
bool CloseBlockedByDialog {get{return IsDocumentDialogOpen;}}
static bool IsLastOpenWindow(MainWindow closing){var app=Application.Current;if(app==null)return false;foreach(Window candidate in app.Windows){var editor=candidate as MainWindow;if(editor!=null&&!Object.ReferenceEquals(editor,closing)&&!editor.placementClosed&&!editor.closeApproved)return false;}return true;}
static void FlushBeforeLastWindowClose(){var app=Application.Current;DocumentActivation.EndStartupForLastClose();foreach(string[] batch in DocumentActivation.CloseInbox())DocumentActivation.DispatchQueued(app,batch);DocumentActivation.FlushDeferredDispatch(app);FlushDeferredLinkedOpens();if(!IsLastOpenWindow(null))DocumentActivation.ReopenInbox();}
void OnWindowClosing(object sender,System.ComponentModel.CancelEventArgs args){if(closeApproved){if(fileOpenRunning)CancelFileOpen();if(!suppressClosePlacement)RememberWindowPlacement();RecordCloseAnchor();if(IsLastOpenWindow(this))FlushBeforeLastWindowClose();return;}if(ImmediateSelfTestClose()){if(fileOpenRunning)CancelFileOpen();if(!ConfirmTabs()){args.Cancel=true;return;}closeApproved=true;if(IsLastOpenWindow(this))FlushBeforeLastWindowClose();return;}/* WPF ignores Cancel while the application shuts down, so drafts are flushed synchronously instead of queued. */if(sessionEnding||Application.Current!=null&&Application.Current.Dispatcher.HasShutdownStarted){FlushForSessionEnd();if(!suppressClosePlacement)RememberWindowPlacement();RecordCloseAnchor();return;}args.Cancel=true;QueueWindowClose(this);}
static void QueueWindowClose(MainWindow window){if(!closeRequests.Contains(window))closeRequests.Enqueue(window);if(closingBatch)return;
    if(saveConfirmationDialog!=null){ForegroundSaveWindow(saveConfirmationDialog);ScheduleCloseRetry();return;}
    if(window.IsDocumentDialogOpen)ForegroundSaveWindow(window);
    if(closeTimer==null){closeTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(160)};closeTimer.Tick+=delegate{closeTimer.Stop();ProcessWindowCloses();};}if(!closeTimer.IsEnabled)closeTimer.Start();}
static DispatcherTimer closeRetryTimer;
static void ScheduleCloseRetry(){
    if(closeRetryTimer==null){closeRetryTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(200)};closeRetryTimer.Tick+=delegate{if(saveConfirmationDialog!=null)return;closeRetryTimer.Stop();if(closingBatch||closeRequests.Count==0)return;ProcessWindowCloses();};}
    closeRetryTimer.Stop();closeRetryTimer.Start();
}
static DispatcherTimer closeDeferTimer;
static bool closeBatchWaitingForDialog;
static void ResumeDeferredCloses(){
    if(closingBatch||saveConfirmationDialog!=null||closeRequests.Count==0)return;
    bool hasReady=closeBatchWaitingForDialog;
    if(closeBatchWaitingForDialog){foreach(var window in closeRequests)if(window.CloseBlockedByDialog){hasReady=false;break;}}
    else foreach(var window in closeRequests)if(!window.CloseBlockedByDialog){hasReady=true;break;}
    if(!hasReady)return;
    if(closeDeferTimer==null){closeDeferTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(25)};closeDeferTimer.Tick+=delegate{closeDeferTimer.Stop();if(closingBatch||saveConfirmationDialog!=null||closeRequests.Count==0)return;ProcessWindowCloses();};}
    closeDeferTimer.Stop();closeDeferTimer.Start();
}
static async void ProcessWindowCloses(){
    if(closingBatch||saveConfirmationDialog!=null)return;
    closeBatchWaitingForDialog=false;
#if PROBES
    closeTraceProcess=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
    if(closeTimer!=null)closeTimer.Stop();if(closeDeferTimer!=null)closeDeferTimer.Stop();closingBatch=true;
    var batch=new List<MainWindow>(closeRequests);closeRequests.Clear();
    activeCloseBatch.Clear();activeCloseBatch.AddRange(batch);
    try{
        if(!TryCloseSessionBatch(batch))foreach(var window in batch){
            if(window.placementClosed||!window.IsLoaded)continue;
            if(window.CloseBlockedByDialog){window.closeDeferred=true;if(!closeRequests.Contains(window))closeRequests.Enqueue(window);continue;}
            var deferral=window.PrepareCloseDeferralCore(IsLastOpenWindow(window));
            if(deferral==CloseDeferral.Cancel){DropDeferredRequests(batch);break;}
            if(deferral==CloseDeferral.Wait){window.closeDeferred=true;if(!closeRequests.Contains(window))closeRequests.Enqueue(window);continue;}
            window.ResetCloseDeferral();window.FinishComposition();window.FlushDocumentChanges();
            bool confirmed;if(window.WindowState==WindowState.Minimized)confirmed=await window.ConfirmTabsMinimized();else confirmed=await window.ConfirmTabsAsync();
            if(window.placementClosed||!window.IsLoaded)continue;
            if(!confirmed||!window.CloseWithApproval()){DropDeferredRequests(batch);break;}
        }
    }catch(System.IO.InvalidDataException){DropDeferredRequests(batch);}
    catch(System.IO.IOException){DropDeferredRequests(batch);}
    catch(UnauthorizedAccessException){DropDeferredRequests(batch);}
    catch(OperationCanceledException){DropDeferredRequests(batch);}
    finally{activeCloseBatch.Clear();closeBatchCaptureFailed=false;closingBatch=false;ResumeDeferredCloses();}
}
bool CloseWithApproval(){
    closeApproved=true;
    bool last=false;
    try{
        last=IsLastOpenWindow(this);
        if(last)FlushBeforeLastWindowClose();
        Close();
    }finally{
        if(!placementClosed){
            closeApproved=false;
            EndCloseInFlight();
            if(last)DocumentActivation.ReopenInbox();
            if(!sessionEndFlushed&&capturedSessionGroups.Contains(sessionGroup))cancelledSessionGroup=sessionGroup;
        }
    }
    return placementClosed;
}
static bool TryCloseSessionBatch(List<MainWindow> batch){
    var app=Application.Current;
    if(app==null||batch.Count<2||!RecoveryStore.Enabled)return false;
    var remaining=new List<MainWindow>();
    foreach(Window candidate in app.Windows){
        var editor=candidate as MainWindow;
        if(editor==null||editor.placementClosed||editor.closeApproved)continue;
        if(!batch.Contains(editor)||!editor.IsLoaded||!editor.continueSession)return false;
        remaining.Add(editor);
    }
    if(remaining.Count<2)return false;
    bool dialogBlocked=false;
    foreach(var window in remaining)if(window.CloseBlockedByDialog){dialogBlocked=true;break;}
    if(dialogBlocked){
        closeBatchWaitingForDialog=true;
        foreach(var window in remaining){window.closeDeferred=true;if(!closeRequests.Contains(window))closeRequests.Enqueue(window);}
        return true;
    }
    bool deferred=HasActivePendingLinkedRead(2000);
    if(!deferred)foreach(var window in remaining){
        var deferral=window.PrepareCloseDeferralCore(false);
        if(deferral==CloseDeferral.Cancel){DropDeferredRequests(batch);return true;}
        if(deferral==CloseDeferral.Wait)deferred=true;
    }
    if(deferred){
        foreach(var window in remaining){window.closeDeferred=true;if(!closeRequests.Contains(window))closeRequests.Enqueue(window);}
        return true;
    }
    var captures=new List<SessionCloseCapture>();
    try{
        foreach(var window in remaining){
            window.ResetCloseDeferral();window.FinishComposition();
            var capture=window.WriteSessionForClose();
            if(capture==null){closeBatchCaptureFailed=true;return false;}
            captures.Add(capture);
        }
        for(int i=0;i<remaining.Count;i++){
            var window=remaining[i];
            window.CommitSessionForClose(captures[i]);
            if(!window.CloseWithApproval()){DropDeferredRequests(batch);break;}
        }
    }finally{
        for(int i=0;i<captures.Count;i++)if(remaining[i].sessionGroup!=captures[i].Group)RecoveryStore.DropOwnGroup(captures[i].Group);
    }
    return true;
}
static void DropDeferredRequests(List<MainWindow> cancelledBatch){foreach(var cancelled in cancelledBatch)cancelled.ResetCloseDeferral();if(closeRequests.Count==0)return;var kept=new List<MainWindow>();while(closeRequests.Count>0){var window=closeRequests.Dequeue();if(window.closeDeferred||cancelledBatch.Contains(window))window.ResetCloseDeferral();else kept.Add(window);}foreach(var window in kept)closeRequests.Enqueue(window);}
bool closeDeferred;long closeOpenSince,closeComposeSince,closeSettleSince;bool closeCompositionRequested,closeCompositionForced;bool closeOpenCancelled;System.Threading.CancellationTokenSource closeCancelledOpen;
static double CloseWaitMilliseconds(long since){return (System.Diagnostics.Stopwatch.GetTimestamp()-since)*1000.0/System.Diagnostics.Stopwatch.Frequency;}
enum CloseDeferral{Ready,Wait,Cancel}
bool PrepareCloseDeferral(){return PrepareCloseDeferralCore(false)!=CloseDeferral.Ready;}
CloseDeferral PrepareCloseDeferralCore(bool lastWindow){
    long now=System.Diagnostics.Stopwatch.GetTimestamp();
    if(SaveAlreadyPending){
        closeOpenSince=0;closeOpenCancelled=false;closeCancelledOpen=null;
        return CloseDeferral.Wait;
    }
    if(lastWindow&&HasActivePendingLinkedRead(2000))return CloseDeferral.Wait;
    if(fileOpenRunning||fileOpenCancellation!=null){
        if(closeOpenSince==0)closeOpenSince=now;
        if(!closeOpenCancelled||(fileOpenCancellation!=null&&!Object.ReferenceEquals(closeCancelledOpen,fileOpenCancellation))){closeOpenCancelled=true;closeCancelledOpen=fileOpenCancellation;CancelFileOpen();}
        if((!fileOpenRunning&&fileOpenCancellation!=null)||CloseWaitMilliseconds(closeOpenSince)<2000)return CloseDeferral.Wait;
    }
    closeOpenSince=0;closeOpenCancelled=false;closeCancelledOpen=null;
    bool composing=imeComposing||source!=null&&source.OwnsActiveComposition;
    if(composing||closeCompositionRequested){
        if(closeComposeSince==0)closeComposeSince=now;
        double waited=CloseWaitMilliseconds(closeComposeSince);
        if(composing){
            closeSettleSince=0;
            if(waited<500){if(!closeCompositionRequested){closeCompositionRequested=true;FinishComposition();}return CloseDeferral.Wait;}
            if(!sessionEnding){
                if(!closeCompositionForced){closeCompositionForced=true;FinishCompositionCore(true);}
                if(waited<1200)return CloseDeferral.Wait;
                if(imeComposing||source!=null&&source.OwnsActiveComposition){ResetCloseDeferral();return CloseDeferral.Cancel;}
                composing=false;
            }
        }
        if(!composing){
            // IME commit can arrive after composition ends; start the settling delay when composition first appears inactive.
            if(closeSettleSince==0)closeSettleSince=now;
            if(CloseWaitMilliseconds(closeSettleSince)<25)return CloseDeferral.Wait;
        }
        closeCompositionRequested=closeCompositionForced=false;closeComposeSince=0;closeSettleSince=0;
    }
    return CloseDeferral.Ready;
}
void ResetCloseDeferral(){closeDeferred=false;closeOpenSince=0;closeComposeSince=0;closeSettleSince=0;closeCompositionRequested=closeCompositionForced=false;closeOpenCancelled=false;closeCancelledOpen=null;}
}
internal static class MonitorArea{
    [StructLayout(LayoutKind.Sequential)]struct RECT{internal int Left;internal int Top;internal int Right;internal int Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct MONITORINFO{internal int cbSize;internal RECT rcMonitor;internal RECT rcWork;internal int dwFlags;}
    [StructLayout(LayoutKind.Sequential)]internal struct ScreenPoint{internal int X;internal int Y;}
    internal struct PixelRect{internal int Left;internal int Top;internal int Width;internal int Height;}
    const uint MonitorDefaultToPrimary=1,MonitorDefaultToNearest=2;
    [DllImport("user32.dll")]static extern IntPtr MonitorFromRect(ref RECT rect,uint flags);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
    [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(ScreenPoint point,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="GetMonitorInfoW")]static extern bool GetMonitorInfoW(IntPtr monitor,ref MONITORINFO info);
    [DllImport("user32.dll")]static extern bool GetCursorPos(out ScreenPoint point);
    internal static bool TryGetCursor(out ScreenPoint point){return GetCursorPos(out point);}
    internal static int PrimaryWorkHeight(){PixelRect work;return TryPrimaryWork(out work)?work.Height:0;}
    static bool TryPrimaryWork(out PixelRect work){ScreenPoint origin=new ScreenPoint();return TryWork(MonitorFromPoint(origin,MonitorDefaultToPrimary),out work);}
    internal static bool TryWorkFromPoint(Point pixels,out PixelRect work){
        var point=new ScreenPoint {X=(int)Math.Round(pixels.X),Y=(int)Math.Round(pixels.Y)};
        return TryWork(MonitorFromPoint(point,MonitorDefaultToNearest),out work);
    }
    internal static PixelRect WorkFromRect(int left,int top,int width,int height){
        PixelRect work;if(!TryWorkFromRect(left,top,width,height,out work))throw new InvalidOperationException("GetMonitorInfo failed for the placement rectangle");
        return work;
    }
    internal static bool TryWorkFromRect(int left,int top,int width,int height,out PixelRect work){
        RECT bounds=new RECT();bounds.Left=left;bounds.Top=top;bounds.Right=left+width;bounds.Bottom=top+height;
        return TryWork(MonitorFromRect(ref bounds,MonitorDefaultToNearest),out work);
    }
    internal static bool TryWorkFromWindow(IntPtr window,out PixelRect work){return TryWork(MonitorFromWindow(window,MonitorDefaultToNearest),out work);}
    internal static bool TryMonitorFromWindow(IntPtr window,out PixelRect area){
        area=new PixelRect();IntPtr monitor=MonitorFromWindow(window,MonitorDefaultToNearest);if(monitor==IntPtr.Zero)return false;
        MONITORINFO info=new MONITORINFO();info.cbSize=Marshal.SizeOf(typeof(MONITORINFO));
        if(!GetMonitorInfoW(monitor,ref info))return false;
        area.Left=info.rcMonitor.Left;area.Top=info.rcMonitor.Top;area.Width=info.rcMonitor.Right-info.rcMonitor.Left;area.Height=info.rcMonitor.Bottom-info.rcMonitor.Top;return true;
    }
    static bool TryWork(IntPtr monitor,out PixelRect work){
        work=new PixelRect();if(monitor==IntPtr.Zero)return false;
        MONITORINFO info=new MONITORINFO();info.cbSize=Marshal.SizeOf(typeof(MONITORINFO));
        if(!GetMonitorInfoW(monitor,ref info))return false;
        work.Left=info.rcWork.Left;work.Top=info.rcWork.Top;work.Width=info.rcWork.Right-info.rcWork.Left;work.Height=info.rcWork.Bottom-info.rcWork.Top;return true;
    }
}
}
