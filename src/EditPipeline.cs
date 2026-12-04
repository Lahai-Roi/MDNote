using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Collections.Generic;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {public partial class MainWindow {
    bool sourceSnapshotDirty,bufferTextElided;
    SavedBaseline savedBaseline;
    bool HasSavedBaseline {get{return savedBaseline!=null||!String.IsNullOrEmpty(saved);}}
    bool HasUnsavedChanges {get{return diskFileMissing||HasUnsavedEdits;}}
    bool HasUnsavedEdits {get{
        if(recoveredDocument||documentNewline!=savedNewline||sourceSnapshotDirty||((path.Length>0||HasSavedBaseline)&&PlainText!=savedTextMode))return true;
        if(!String.IsNullOrEmpty(saved)){savedBaseline=null;if(source!=null&&source.Document!=null&&bufferTextElided)return !SavedBaseline.SourceMatchesString(source.Document,saved);return documentText!=saved;}
        if(savedBaseline!=null){if(source!=null&&source.Document!=null)return !savedBaseline.MatchesDocument(source.Document);return !savedBaseline.MatchesString(documentText);}
        return bufferTextElided?(source!=null&&source.Document!=null&&source.Document.TextLength>0):documentText.Length>0;
    }}
    string documentText="";bool sourceMirrorOutdated,pipelineBusy,imeComposing;DispatcherOperation refreshOperation;
    string text {
        get{
            if(sourceSnapshotDirty){
                if(source!=null&&source.Document!=null&&source.Document.TextLength>=SavedBaseline.LargeThresholdChars){documentText="";sourceSnapshotDirty=false;bufferTextElided=true;return source.Text;}
                documentText=source.Text;sourceSnapshotDirty=false;bufferTextElided=false;
            }else if(bufferTextElided&&source!=null&&source.Document!=null)return source.Text;
            return documentText;
        }
        set{documentText=value??"";sourceSnapshotDirty=false;sourceMirrorOutdated=true;bufferTextElided=false;}
    }
    bool IsActiveTextEmpty {get{return (source!=null&&source.Document!=null)?source.Document.TextLength==0:text=="";}}
    void ClearSavedState(){savedBaseline=null;saved="";savedTextMode=PlainText;savedNewline=documentNewline;History.ResetSavePoint();}
    bool BufferMatchesSavedString(string candidate){
        if(!String.IsNullOrEmpty(saved)){savedBaseline=null;return candidate==saved;}
        if(savedBaseline!=null)return savedBaseline.MatchesString(candidate);
        return candidate=="";
    }
    bool TabHasUnsavedChanges(DocumentTab state){
        if(state==null)return false;
        if(Object.ReferenceEquals(state,activeDocument))return HasConfirmedUnsavedChanges();
        bool tabPlain=state.TextMode??String.Equals(System.IO.Path.GetExtension(state.Path??""),".txt",StringComparison.OrdinalIgnoreCase);
        bool hasSaved=!String.IsNullOrEmpty(state.Path)||state.SavedBaseline!=null||!String.IsNullOrEmpty(state.Saved);
        if(IsMissingDiskStamp(state.Stamp)||state.Recovered||state.Newline!=state.History.SavedNewline||(hasSaved&&tabPlain!=state.SavedTextMode))return true;
        if(!String.IsNullOrEmpty(state.Saved)){
            if(state.TextElided&&state.Source!=null&&state.Source.Document!=null)return !SavedBaseline.SourceMatchesString(state.Source.Document,state.Saved);
            return state.Text!=state.Saved;
        }
        if(state.SavedBaseline!=null){
            if(state.Dirty)return true;
            if(state.Source!=null&&state.Source.Document!=null)return !state.SavedBaseline.MatchesDocument(state.Source.Document);
            return !state.SavedBaseline.MatchesString(state.Text);
        }
        if(state.TextElided&&state.Source!=null&&state.Source.Document!=null)return state.Source.Document.TextLength>0;
        return !String.IsNullOrEmpty(state.Text);
    }
    void StoreSavedBaseline(string buffer,bool allowCompact){
        savedTextMode=PlainText;savedNewline=documentNewline;
        bool liveMatches=source!=null&&source.Document!=null&&buffer!=null&&source.Document.TextLength==buffer.Length;
        if(allowCompact&&buffer!=null&&buffer.Length>=SavedBaseline.LargeThresholdChars&&!recoveredDocument&&liveMatches){
            savedBaseline=SavedBaseline.Capture(source.Document);
            saved="";documentText="";sourceSnapshotDirty=false;sourceMirrorOutdated=false;bufferTextElided=true;
        }else{
            savedBaseline=null;saved=buffer??"";
            if(buffer!=null&&buffer.Length>=SavedBaseline.LargeThresholdChars&&liveMatches){documentText="";sourceSnapshotDirty=false;sourceMirrorOutdated=false;bufferTextElided=true;}
            else{documentText=saved;sourceSnapshotDirty=false;sourceMirrorOutdated=false;bufferTextElided=false;}
        }
        if(!recoveredDocument)History.MarkSaved();
    }
    void StoreCommittedBaseline(string buffer,SavedBaseline snapshot,string newline,bool plain,bool current,bool assetBaseChanged){
        if(assetBaseChanged){if(source!=null)source.BreakTypingRun();History.Clear();}
        savedTextMode=plain;savedNewline=newline;
        savedBaseline=snapshot;saved=snapshot==null?buffer:"";
        if(!current){History.ResetSavePoint();sourceSnapshotDirty=true;return;}
        sourceSnapshotDirty=false;sourceMirrorOutdated=false;
        bufferTextElided=snapshot!=null;documentText=bufferTextElided?"":buffer;
        History.MarkSaved();
    }
    bool SyncCleanFromSource(){
        if(!sourceSnapshotDirty||source==null||source.Document==null||!SourceMatchesSaved())return false;
        if(savedBaseline!=null||bufferTextElided){documentText="";bufferTextElided=true;if(savedBaseline!=null)savedBaseline.CleanVersion=new WeakReference(source.Document.Version);}
        else documentText=saved;
        sourceSnapshotDirty=false;
        if(!HasUnsavedChanges)UpdateTitle();
        return true;
    }
    bool HasConfirmedUnsavedChanges(){SyncCleanFromSource();return HasUnsavedChanges;}
    void QueueEditorRefresh(bool content,bool preserveBlockCache=false){if(loading||pipelineBusy)return;if(refreshOperation==null||refreshOperation.Status!=DispatcherOperationStatus.Pending)refreshOperation=Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{refreshOperation=null;if(MenuOwnsFocus()){if(ImeTrace.Enabled)ImeTrace.Write("editor refresh deferred menu focus focus="+FocusName());QueueRefreshAfterMenu();return;}if(!RichCompositionLive)FlushDocumentChanges();}));}
#if PROBES
    internal Action<string,double> PipelineMeasurement=null;
    void MeasurePipeline(string stage,ref long timestamp){if(PipelineMeasurement==null)return;long now=System.Diagnostics.Stopwatch.GetTimestamp();PipelineMeasurement(stage,(now-timestamp)*1000.0/System.Diagnostics.Stopwatch.Frequency);timestamp=now;}
#endif
    void FlushDocumentChanges(){if(loading||pipelineBusy||RichCompositionLive)return;pipelineBusy=true;try{UpdateTools();if(sourceOutlineDirty)RefreshOutlineAfterEdit(false);UpdateTableTools();}finally{pipelineBusy=false;}}
    void CancelEditorRefresh(){if(refreshOperation!=null&&refreshOperation.Status==DispatcherOperationStatus.Pending)refreshOperation.Abort();refreshOperation=null;}
    void RestoreEditorHistory(bool redo){
        if(documentOperationBusy)return;
        FinishComposition();
        if(CompositionOwnsStore())return;
        if(source!=null)source.BreakTypingRun();
        RestoreHistory(redo);UpdateTools();
    }
    void CancelPendingRichHistory(){}
    void FinishComposition(){FinishCompositionCore(false);}
    void FinishCompositionCore(bool forceWindowCommit){
        if(ImeTrace.Enabled)ImeTrace.Write("FinishCompositionCore force="+forceWindowCommit+" source="+(source==null?"-":source.CompositionState())+" focus="+FocusName());
        if(source!=null){
            if(forceWindowCommit)source.CompleteCompositionForViewSwitch();else source.CompleteComposition();
            // WM_CHAR can land on the menu instead of the editor; expire missing results without releasing a live composition.
            source.ExpireLostCommitResult("finish");
            // Korean IME can send END before the final result; END alone is not proof that the commit has landed.
            source.ClearEndedComposition();
        }
        imeComposing=false;
        FlushDocumentChanges();
    }
    // AvalonEdit cancels IMM on focus loss, so request commit before switching or detaching the editor.
    void CommitCompositionBeforeViewChange(){
        if(imeComposing||(source!=null&&(source.ImeBusy||source.ImeCompositionActive())))FinishComposition();
    }
    // WPF can raise LostKeyboardFocus before StateChanged or Deactivated, letting AvalonEdit cancel and release the IMM context first.
    System.Windows.Interop.HwndSource compositionDeactivationSource;
    bool committingDeactivation;
    // A WPF popup can lose its first click if a TSF focus-change commit triggers a background refresh while the popup opens.
    bool MenuOwnsFocus(){
        if(topMenu!=null&&topMenu.IsKeyboardFocusWithin)return true;
        if(System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.MenuItem)return true;
        if(topMenu!=null)foreach(object entry in topMenu.Items){var item=entry as System.Windows.Controls.MenuItem;if(item!=null&&item.IsSubmenuOpen)return true;}
        return false;
    }
    bool menuRefreshDeferred;System.Windows.Threading.DispatcherTimer menuRefreshTimer;
    void QueueRefreshAfterMenu(){
        menuRefreshDeferred=true;
        if(menuRefreshTimer==null){
            menuRefreshTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(40)};
            menuRefreshTimer.Tick+=delegate{
                if(!menuRefreshDeferred){menuRefreshTimer.Stop();return;}
                if(MenuOwnsFocus())return;
                menuRefreshTimer.Stop();menuRefreshDeferred=false;
                if(!RichCompositionLive)FlushDocumentChanges();
            };
            Closed+=delegate{if(menuRefreshTimer!=null)menuRefreshTimer.Stop();menuRefreshDeferred=false;};
        }
        menuRefreshTimer.Start();
    }
    void SetupCompositionDeactivation(){
        SourceInitialized+=delegate{
            compositionDeactivationSource=System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            if(compositionDeactivationSource!=null)compositionDeactivationSource.AddHook(CompositionDeactivationMessage);
        };
        Closed+=delegate{
            var owner=compositionDeactivationSource;compositionDeactivationSource=null;
            if(owner!=null){try{owner.RemoveHook(CompositionDeactivationMessage);}catch(ObjectDisposedException){}}
        };
    }
    IntPtr CompositionDeactivationMessage(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled){
        bool leaving=(msg==0x0006&&(wParam.ToInt64()&0xFFFF)==0)||
            (msg==0x001C&&wParam==IntPtr.Zero)||
            (msg==0x0112&&(wParam.ToInt64()&0xFFF0)==0xF020)||
            msg==0x0008;
        if(leaving){
            // A WPF popup has its own HWND and can cause WM_KILLFOCUS without deactivating the application.
            if(msg==0x0008&&SameProcessWindow(wParam)){
                if(ImeTrace.Enabled)ImeTrace.Write("window deactivation skipped own window msg=0x8 focus="+FocusName());
                return IntPtr.Zero;
            }
            if(msg==0x0008&&MenuOwnsFocus()){
                if(ImeTrace.Enabled)ImeTrace.Write("window deactivation skipped menu focus msg=0x8 focus="+FocusName());
                return IntPtr.Zero;
            }
            if(ImeTrace.Enabled)ImeTrace.Write("window deactivation msg=0x"+msg.ToString("X")+" focus="+FocusName());
            CommitCompositionBeforeDeactivation();
        }
        return IntPtr.Zero;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint processId);
    static readonly uint OwnProcessId=(uint)System.Diagnostics.Process.GetCurrentProcess().Id;
    static bool SameProcessWindow(IntPtr hwnd){if(hwnd==IntPtr.Zero)return false;uint process;GetWindowThreadProcessId(hwnd,out process);return process==OwnProcessId;}
    void CommitCompositionBeforeDeactivation(){
        if(Program.IsSelfTest||loading||committingDeactivation)return;
        committingDeactivation=true;
        try{
            if(source==null||source.Visibility!=Visibility.Visible||!source.TextArea.IsKeyboardFocusWithin)return;
            if(source.ImeBusy||source.ImeCompositionActive())source.CommitCompositionText("window deactivation");
        }finally{committingDeactivation=false;}
    }
}}
