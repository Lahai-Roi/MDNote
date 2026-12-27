using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal static partial class MarkdownLivePreview {
    internal sealed partial class Session {
        internal bool ParkForTabSwitch(){
            if(disposed||Document.IsInUpdate||replaceBatchActive||Editor.OwnsActiveComposition||Editor.IsMouseCaptureWithin||compositionLive||frozen||scrolling||
                tableDragAnchor>=0||wordDrag||pendingFootnoteId!=null||TocSeen||mermaid!=null||htmlTables!=null||codeCopyFlash>=0)return false;
            if(tableWork!=null||referenceScan!=null||referenceSync!=null||footnotesScanning||refRunWork!=null||(referenceIdle!=null&&referenceIdle.IsEnabled)||
                widthRedraw!=null||formatterRedraw!=null||layoutWork!=null||activeFlushWork!=null)return false;
            foreach(var table in tables)if(table.HasImages)return false;
            foreach(var visual in visible){
                LineInfo info;
                if(visual.IsDisposed||!lines.TryGetValue(visual.FirstDocumentLine,out info))continue;
                foreach(var item in info.Replacements)if(item.Kind==ReplacementKind.Image)return false;
            }
            ClearPointerHover();CancelBlockWarmup();tableIdle.Stop();
            if(caretGuardWork!=null){caretGuardWork.Abort();caretGuardWork=null;}
            View.LayoutUpdated-=ViewLayoutUpdated;attachedSessions.Remove(this);
            images.Dispose();images=new ImageCache(this);
            HostPaste=null;HostCutCopy=null;HasArmedTypingStyle=null;
            Options.ApplyArmedTypingStyle=null;Options.Notice=null;Options.Newline=null;Options.TocRequested=null;
            return true;
        }
        internal void ResumeAfterTabSwitch(){
            attachedSessions.Add(this);View.LayoutUpdated+=ViewLayoutUpdated;
            ResumePendingTableRemeasures();
        }
    }
}
public partial class MainWindow {
    internal sealed class DocumentTab {internal DocumentHistory History=new DocumentHistory();internal string RecoveryId=RecoveryStore.NewDraftId(),RecoveryName,RecoveryOriginalPath;internal object RecoveryVersion,RecoveryCommittedVersion;internal bool Recovered;internal string Path="",Text="",Saved="",Fingerprint,FingerprintPath;internal SavedBaseline SavedBaseline;internal bool TextElided;internal bool? TextMode;internal bool Editing,Preview=false;internal Encoding Encoding=new UTF8Encoding(false,true);internal string Newline="\n";internal TabItem Item;internal SourceEditor Source;internal byte[] OriginalBytes;internal EventHandler SourceLayout;internal string ViewSignature;internal SearchHighlight SourceHighlight;internal OutlineState OutlineState;
        internal NavigationHistory NavHistory=new NavigationHistory();
        internal MarkdownLivePreview.Session ParkedPreview;
        internal bool Dirty,PositionPending,NeedsCaretReveal,CaptionDirty;internal string Caption;
        internal WeakReference ViewBaselineVersion;internal int ViewBaselineCaret;internal double ViewBaselineTop,ViewBaselineLeft;
        internal string CaptionTip;
        internal DiskStamp Stamp;
        internal int? ExplicitCodePage;
        internal string RestoredSessionFile;
        internal bool SavedTextMode;
        internal bool PlainText {get{return IsPlainTextMode(TextMode,Path);}}
        }
    readonly TabControl documentTabs=new TabControl {Height=31,BorderThickness=new Thickness(0),Padding=new Thickness(0)};
    readonly List<DocumentTab> documents=new List<DocumentTab>();
    Encoding documentEncoding=new UTF8Encoding(false,true);string documentNewline="\n";
    int? explicitCodePage;bool savedTextMode;
    int documentDialogDepth,modalDialogDepth;
    System.Diagnostics.Stopwatch modalDialogClock;
    long ModalDialogTicks {get{return modalDialogClock==null?0:modalDialogClock.ElapsedTicks;}}
    internal bool IsDocumentDialogOpen {get{return documentDialogDepth>0||saveConfirmationDialog!=null;}}
    bool DocumentActionBlocked {get{return documentOperationBusy||SaveAlreadyPending||IsDocumentDialogOpen;}}
    internal static bool HasOpenDocumentDialog(Application app){
        if(saveConfirmationDialog!=null)return true;
        if(app==null)return false;
        foreach(Window candidate in app.Windows){var editor=candidate as MainWindow;if(editor!=null&&editor.IsDocumentDialogOpen)return true;}
        return false;
    }
    void BeginDocumentDialog(){documentDialogDepth++;if(documentDialogDepth==1)RefreshReplaceButtonState();}
    internal static void NotifyDocumentDialogClosed(){
        if(saveConfirmationDialog!=null)return;
        ResumeDeferredCloses();
        var app=Application.Current;
        if(app==null||app.Dispatcher.HasShutdownStarted)return;
        foreach(Window candidate in app.Windows){
            var editor=candidate as MainWindow;
            if(editor==null||editor.fileOpenClosed||editor.placementClosed||editor.closeApproved)continue;
            if(editor.documentDialogDepth==0){editor.RefreshDiffAfterDialog();editor.StartFileOpenDrain();editor.ScheduleDiskCompare();}
        }
        app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
            DocumentActivation.FlushDeferredDispatch(app);
            FlushDeferredLinkedOpens();
            foreach(Window candidate in app.Windows){
                var editor=candidate as MainWindow;
                if(editor!=null&&!editor.fileOpenClosed&&!editor.placementClosed&&editor.readingImmersion&&editor.immersionBarPinned&&editor.IsActive&&!editor.IsDocumentDialogOpen)editor.ShowImmersionBar();
            }
        }));
    }
    void EndDocumentDialog(){
        if(documentDialogDepth>0&&--documentDialogDepth==0)RefreshReplaceButtonState();
        if(documentDialogDepth==0&&saveConfirmationDialog==null)NotifyDocumentDialogClosed();
    }
    internal int DocumentDialogDepth {get{return documentDialogDepth;}}
    internal T RunModalDialog<T>(Func<T> show){return RunModalDialog(show,false);}
    internal T RunModalDialog<T>(Func<T> show,bool requireSameTab){return RunDocumentDialog(show,requireSameTab,true);}
    T RunOwnerlessModalDialog<T>(Func<T> show){return RunDocumentDialog(show,false,true,true);}
    T RunDocumentDialog<T>(Func<T> show,bool requireSameTab,bool modal,bool ownerless=false){
        if(show==null)return default(T);
        DocumentTab expectedTab=requireSameTab?activeDocument:null;
        SourceEditor expectedEditor=requireSameTab?source:null;
        object expectedDoc=requireSameTab&&source!=null?source.Document:null;
        BeginDocumentDialog();
        if(modal&&modalDialogDepth++==0){if(modalDialogClock==null)modalDialogClock=new System.Diagnostics.Stopwatch();modalDialogClock.Start();}
        try{
            if(modal&&!ownerless&&WindowState==WindowState.Minimized)EnsureVisibleForeground();
            T result=show();
            if(requireSameTab&&(fileOpenClosed||!Object.ReferenceEquals(expectedTab,activeDocument)||!Object.ReferenceEquals(expectedEditor,source)||(expectedDoc!=null&&(source==null||!Object.ReferenceEquals(expectedDoc,source.Document)))))return default(T);
            return result;
        }finally{
            if(modal&&--modalDialogDepth==0)modalDialogClock.Stop();
            EndDocumentDialog();
        }
    }
    internal MessageBoxResult ShowDocumentNotice(string text,string caption,MessageBoxButton buttons=MessageBoxButton.OK,MessageBoxImage icon=MessageBoxImage.None,MessageBoxResult defaultResult=MessageBoxResult.None){
        return RunModalDialog(delegate{return MessageBox.Show(this,text,caption,buttons,icon,defaultResult);});
    }
    internal void RunModalDialog(Action show){RunModalDialog(delegate{if(show!=null)show();return true;},false);}
    internal async System.Threading.Tasks.Task<T> RunModalDialogAsync<T>(Func<System.Threading.Tasks.Task<T>> body){
        if(body==null)return default(T);
        BeginDocumentDialog();
        try{return await body();}
        finally{EndDocumentDialog();}
    }
    byte[] documentOriginalBytes;
    bool surfacesReady;
    string ViewSignature {get{return fontSize+"|"+family+"|"+dark+"|"+customColor+"|"+linePercent;}}
    MenuItem openTabsOption;
    DocumentTab activeDocument;bool switchingTabs,openInTabs=true;int tabSwitchGeneration;
    bool TabMatchesFile(DocumentTab tab,string full,DiskFile.Target target,bool forActivation=true){
        bool current=Object.ReferenceEquals(tab,activeDocument);
        string tabFull=DiskFile.FullNameOrNull(current?path:tab.Path);
        if(full==null||tabFull==null)return false;
        if(String.Equals(full,tabFull,StringComparison.OrdinalIgnoreCase))return true;
        var stamp=current?documentStamp:tab.Stamp;
        var cached=stamp==null?null:stamp.Target;
        if(!DiskFile.Target.Matches(full,target,tabFull,cached))return false;
        var expected=target??cached;
        if(expected==null||FolderTree.MayUseNetwork(tabFull)||FolderTree.MayUseNetwork(expected.Path)
            ||(cached!=null&&FolderTree.MayUseNetwork(cached.Path)))return true;
        var live=DiskStamp.Read(tabFull,null);
        if(live.Unavailable)return true;
        if(!live.Exists)return !forActivation||!expected.Exists;
        if(live.Target==null||!expected.Exists)return true;
        if(live.Target.HasFileIdentity&&expected.HasFileIdentity)return live.Target.SameIdentity(expected);
        return !forActivation||DiskFile.SamePath(live.Target.Path,target==null?full:expected.Path);
    }
    DocumentTab FindFileTab(string full,DiskFile.Target target,bool includeActive=true){
        return FindMatchingFileTab(full,target,includeActive,true);
    }
    DocumentTab FindMatchingFileTab(string full,DiskFile.Target target,bool includeActive,bool forActivation){
        foreach(var tab in documents)if((includeActive||tab!=activeDocument)&&TabMatchesFile(tab,full,target,forActivation))return tab;
        return null;
    }
    internal bool ContainsFile(string file){return FindFileTab(DiskFile.FullNameOrNull(file),null)!=null;}
    bool OwnsOpenFiles {get{return !placementClosed&&!closeApproved;}}
    internal bool CanTakeForwardedFile {get{return !placementClosed&&!IsClosePending();}}
    internal static MainWindow WindowWithFile(Application app,string file){return FindFileWindow(app,DiskFile.FullNameOrNull(file),null);}
    static MainWindow FindFileWindow(Application app,string full,DiskFile.Target target,bool forActivation=true){
        if(app==null||full==null)return null;
        foreach(Window candidate in app.Windows){var editor=candidate as MainWindow;if(editor==null||!(forActivation?editor.CanTakeForwardedFile:editor.OwnsOpenFiles))continue;if(editor.FindMatchingFileTab(full,target,true,forActivation)!=null)return editor;}
        return null;
    }
    internal bool ActivateOpenedFile(string file){return ActivateMatchedFile(DiskFile.FullNameOrNull(file),null);}
    bool ActivateMatchedFile(string full,DiskFile.Target target){
        if(!ActivateOpenFile(full,target))return false;
        EnsureVisibleForeground();
        return true;
    }
    bool ActivateTargetFile(string full,DiskFile.Target target,bool bringToForeground,bool ownedByRunningOperation=false){
        if(ActivateOpenFile(full,target,ownedByRunningOperation)){if(bringToForeground)EnsureVisibleForeground();return true;}
        return ActivateOtherFile(full,target);
    }
    internal bool ActivateFileInOtherWindow(string file){return IsLoaded&&ActivateOtherFile(DiskFile.FullNameOrNull(file),null);}
    bool ActivateOtherFile(string full,DiskFile.Target target){
        MainWindow owner=FindFileWindow(Application.Current,full,target);
        return owner!=null&&owner!=this&&owner.ActivateMatchedFile(full,target);
    }
    sealed class SaveTargetReservation:IDisposable {
        static readonly List<SaveTargetReservation> active=new List<SaveTargetReservation>();
        internal readonly DiskFile.Target Target;
        internal SaveTargetReservation(DiskFile.Target target){Target=target;active.Add(this);}
        internal static bool Matches(string full,DiskFile.Target target){
            foreach(var entry in active)if(DiskFile.Target.Matches(full,target,entry.Target.Name,entry.Target))return true;
            return false;
        }
        public void Dispose(){active.Remove(this);}
    }
    SaveTargetReservation ReserveSaveTarget(DiskFile.Target target){
        EnsureSaveTargetAvailable(target,false);
        return new SaveTargetReservation(target);
    }
    static void EnsureOpenTargetNotReserved(string full,DiskFile.Target target){
        if(SaveTargetReservation.Matches(full,target))throw new IOException(SaveLease.BusyMessage());
    }
    bool IsFileOwnedOrReserved(string full,DiskFile.Target target){
        if(full==null)return false;
        return SaveTargetReservation.Matches(full,target)||FindMatchingFileTab(full,target,true,false)!=null||FindFileWindow(Application.Current,full,target,forActivation:false)!=null;
    }
    void EnsureSaveTargetAvailable(DiskFile.Target target,bool includeActive){
        if(SaveTargetReservation.Matches(target.Name,target)||HoldsSaveTarget(target,includeActive))throw new SaveTargetInUseException();
        var app=Application.Current;if(app==null)return;
        foreach(Window candidate in app.Windows){
            var editor=candidate as MainWindow;
            if(editor!=null&&editor!=this&&editor.OwnsOpenFiles&&editor.HoldsSaveTarget(target,true))throw new SaveTargetInUseException();
        }
    }
    bool HoldsSaveTarget(DiskFile.Target target,bool includeActive){return FindMatchingFileTab(target.Name,target,includeActive,false)!=null;}
    internal int OpenDocumentCount {get{return documents.Count;}}
#if PROBES
    internal void ConfigureActivationTest(bool tabs){if(!Program.IsSelfTest)throw new InvalidOperationException();openInTabs=tabs;documentTabs.Visibility=tabs?Visibility.Visible:Visibility.Collapsed;}
#endif
    void BuildTabs(MenuItem view){
        DockPanel.SetDock(documentTabs,Dock.Top);root.Children.Insert(1,documentTabs);documentTabs.SetResourceReference(Control.BackgroundProperty,"Ribbon");
        documentTabs.SelectionChanged+=DocumentTabSelectionChanged;
        documentTabs.PreviewMouseWheel+=delegate(object sender,System.Windows.Input.MouseWheelEventArgs args){
            var scroll=ScrollViewerIn(documentTabs);if(scroll==null||scroll.ScrollableWidth<=0.5)return;
            scroll.ScrollToHorizontalOffset(Math.Max(0,Math.Min(scroll.ScrollableWidth,scroll.HorizontalOffset-args.Delta)));
            args.Handled=true;
        };
        SetupTabStripInput();
        var option=openTabsOption=new MenuItem {Header="새 탭으로 보기",IsCheckable=true,IsChecked=openInTabs};option.Click+=delegate{SetOpenInTabs(option.IsChecked);};view.Items.Insert(0,option);view.Items.Insert(1,new Separator());
        activeDocument=AddBlankTab();textMode=activeDocument.TextMode;savedTextMode=activeDocument.SavedTextMode;editing=activeDocument.Editing;documentEncoding=activeDocument.Encoding;
    }
    void SetOpenInTabs(bool value){
        if(!value&&documents.Count>1&&!CanTransferTabs()){if(openTabsOption!=null)openTabsOption.IsChecked=openInTabs;return;}
        ApplyOpenInTabs(value);SavePreferences();
        if(value||documents.Count<2)return;
        var others=new List<DocumentTab>(documents);others.Remove(activeDocument);
        foreach(var state in others)if(TabTransfer.MoveToNewWindow(this,state.Item,null,false)==null)break;
        if(!Program.IsSelfTest)Activate();
    }
    internal void ApplyOpenInTabs(bool value){
        openInTabs=value;if(openTabsOption!=null)openTabsOption.IsChecked=value;SyncTabStripVisibility();
    }
    void SyncTabStripVisibility(){documentTabs.Visibility=!readingImmersion&&(openInTabs||documents.Count>1)?Visibility.Visible:Visibility.Collapsed;}
    bool TabActionReady(){
        return Dispatcher.CheckAccess()&&!placementClosed&&!closeApproved&&!fileOpenClosed&&!sessionEnding&&!loading&&!pipelineBusy
            &&!fileOpenRunning&&!saveWaitingForIme;
    }
    bool CanRunTabAction(){return TabActionReady()&&!DocumentActionBlocked;}
    bool CanDeferTabSwitchForSave(){
        return TabActionReady()&&!documentOperationBusy&&saveCommandPending&&SaveAlreadyPending&&documentDialogDepth<=1&&saveConfirmationDialog==null;
    }
    sealed class PostSaveTabSwitch {
        internal DocumentTab Target;
        internal int Intent,Series,Steps;
    }
    PostSaveTabSwitch pendingPostSaveTabSwitch;
    void RunQueuedTabSwitch(DocumentTab target,int intent,int series,int steps){
        if(intent!=tabSelectionIntent||EditorOwnsComposition())return;
        if(target==null){
            if(series!=cycleSeries||lastCycleIntent!=intent)return;
        }else if(target==activeDocument||!documents.Contains(target))return;
        if(CanRunTabAction()){
            if(target==null)CycleTabNow(steps);else SelectTabForSwitch(target);
        }else if(CanDeferTabSwitchForSave()){
            var pending=pendingPostSaveTabSwitch;
            if(target==null&&pending!=null&&pending.Target==null&&pending.Series==series)steps+=pending.Steps;
            pendingPostSaveTabSwitch=new PostSaveTabSwitch{Target=target,Intent=intent,Series=series,Steps=steps};
        }
    }
    void FinishPendingPostSaveTabSwitch(bool saveSucceeded){
        var pending=pendingPostSaveTabSwitch;
        pendingPostSaveTabSwitch=null;
        if(pending==null||!saveSucceeded||diskCompareTab!=null||diskCompareQueued||pendingActivateTab!=null||fileOpenQueue.Count!=0||!CanRunTabAction())return;
        RunQueuedTabSwitch(pending.Target,pending.Intent,pending.Series,pending.Steps);
    }
    internal bool CanTransferTabs(){return CanRunTabAction()&&!CompositionOwnsStore();}
    int tabSelectionIntent;
    void DocumentTabSelectionChanged(object sender,SelectionChangedEventArgs e){
        if(switchingTabs||!Object.ReferenceEquals(e.OriginalSource,documentTabs))return;
        var item=documentTabs.SelectedItem as TabItem;var state=item==null?null:item.Tag as DocumentTab;
        if(state==null||state==activeDocument)return;
        bool ready=CanRunTabAction();
        if(ready&&!MustQueueEditorAction()){tabSelectionIntent++;pendingActivateTab=null;SwitchTab(state);return;}
        switchingTabs=true;
        try{documentTabs.SelectedItem=activeDocument==null?null:activeDocument.Item;}finally{switchingTabs=false;}
        if(!CanRunTabAction()&&!CanDeferTabSwitchForSave())return;
        int intent=++tabSelectionIntent;
        pendingActivateTab=null;
        RunAfterEditorComposition("switch tab",delegate{RunQueuedTabSwitch(state,intent,0,0);});
    }
    internal bool CanMoveTabToNewWindow(DocumentTab state){return state!=null&&documents.Count>1&&documents.Contains(state)&&CanTransferTabs();}
    internal bool MoveTabToNewWindow(){return MoveTabToNewWindow(activeDocument);}
    bool MoveTabToNewWindow(DocumentTab state){return state!=null&&TabTransfer.MoveToNewWindow(this,state.Item,null,openInTabs)!=null;}
    internal bool OpensInTabs {get{return openInTabs;}}
    internal TabControl TransferStrip {get{return documentTabs;}}
    internal bool CanReceiveTabDrop {get{return CanTransferTabs()&&IsVisible&&IsEnabled&&!readingImmersion&&WindowState!=WindowState.Minimized&&documentTabs.IsVisible;}}
    internal bool CanTransferTab(TabItem item){if(item==null||!CanTransferTabs())return false;var state=item.Tag as DocumentTab;return state!=null&&state.Item==item&&documents.Contains(state);}
    internal TabTransferPayload DetachTabForTransfer(TabItem item){
        if(!CanTransferTab(item))return null;
        var state=(DocumentTab)item.Tag;int index=documents.IndexOf(state);
        bool current=Object.ReferenceEquals(state,activeDocument);
        if(current){FlushDocumentChanges();CaptureTabCore(true);}
        var oldSource=state.Source;
        var payload=new TabTransferPayload {Tab=state,Document=oldSource==null?null:oldSource.Document};
        if(payload.Document!=null){
            oldSource.BreakTypingRun();payload.Caret=oldSource.CaretIndex;
            var selection=oldSource.TextArea.Selection;
            if(!selection.IsEmpty&&!(selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection)){payload.SelectionAnchor=payload.Document.GetOffset(selection.StartPosition.Location);payload.SelectionEnd=payload.Document.GetOffset(selection.EndPosition.Location);}
            else if(!selection.IsEmpty){payload.SelectionRectangle=true;payload.RectangleStart=selection.StartPosition;payload.RectangleEnd=selection.EndPosition;payload.RectangleCaret=oldSource.TextArea.Caret.Position;}
            payload.Top=oldSource.VerticalOffset;payload.Left=oldSource.HorizontalOffset;
        }
        if(tabStripDrag!=null)tabStripDrag.Cancel();
        pastedImages.TryGetValue(state,out payload.PastedImages);pastedImages.Remove(state);
        stagedUndoImages.TryGetValue(state,out payload.StagedUndoImages);stagedUndoImages.Remove(state);
        ReleaseTabSurfaces(state,true);
        RemoveTabFromStrip(state);
        if(current&&documents.Count>0){
            SelectTabForSwitch(documents[Math.Min(index,documents.Count-1)]);
        }else if(current){
            if(source!=null&&source.IsKeyboardFocusWithin)System.Windows.Input.Keyboard.ClearFocus();
            System.Windows.Input.FocusManager.SetFocusedElement(this,null);
            path="";documentText="";saved="";savedBaseline=null;
        }
        SyncTabStripVisibility();
        return payload;
    }
    static void TabCloseButtonClicked(object sender,RoutedEventArgs args){
        var button=sender as DependencyObject;if(button==null)return;
        var owner=Window.GetWindow(button) as MainWindow;
        if(owner==null)return;
        var tabItem=Ancestor<TabItem>(button);
        if(tabItem==null){
            DependencyObject node=button;
            while(node!=null&&tabItem==null){tabItem=node as TabItem;node=node is System.Windows.Media.Visual?System.Windows.Media.VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);}
        }
        if(tabItem==null)return;
        var current=tabItem.Tag as DocumentTab;
        owner.CloseTabFromUi(current);
    }
    static void DetachTabHeader(TabItem item){
        if(item==null)return;
        var header=item.Header as StackPanel;
        if(header!=null){
            for(int i=0;i<header.Children.Count;i++){
                var button=header.Children[i] as System.Windows.Controls.Primitives.ButtonBase;
                if(button!=null)button.Click-=TabCloseButtonClicked;
                var element=header.Children[i] as FrameworkElement;
                if(element!=null)element.ToolTip=null;
            }
            header.Children.Clear();
        }
        item.Header=null;item.Content=null;item.ToolTip=null;item.Tag=null;
    }
    void RemoveTabFromStrip(DocumentTab state){
        bool previous=switchingTabs;switchingTabs=true;
        try{
            var item=state.Item;
            documents.Remove(state);
            if(pendingPostSaveTabSwitch!=null&&pendingPostSaveTabSwitch.Target==state)pendingPostSaveTabSwitch=null;
            if(item!=null){
                if(Object.ReferenceEquals(documentTabs.SelectedItem,item))documentTabs.SelectedItem=null;
                documentTabs.Items.Remove(item);
                if(tabMiddlePressed==item)tabMiddlePressed=null;
                DetachTabHeader(item);
                var stripPeer=System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(documentTabs);
                if(stripPeer!=null)stripPeer.ResetChildrenCache();
            }
            state.Item=null;state.Caption=null;state.CaptionTip=null;
            if(Object.ReferenceEquals(state,activeDocument))activeDocument=null;
            else if(activeDocument!=null)documentTabs.SelectedItem=activeDocument.Item;
        }finally{switchingTabs=previous;}
        NotifyDiffSourcesChanged();
    }
    void SelectTabForSwitch(DocumentTab state,TextDocument transferred=null){SelectTabForSwitchCore(state,transferred,true);}
    void SelectTabForSwitchCore(DocumentTab state,TextDocument transferred,bool focusSource){
        bool previous=switchingTabs;switchingTabs=true;
        try{documentTabs.SelectedItem=state.Item;}finally{switchingTabs=previous;}
        SwitchTabCore(state,transferred,focusSource);
    }
    internal void AttachTransferredTab(TabTransferPayload payload,int insertIndex,bool replaceInitialTab){
        if(tabStripDrag!=null)tabStripDrag.Cancel();
        if(replaceInitialTab){var empty=activeDocument;ReleaseTabSurfaces(empty);RemoveTabFromStrip(empty);}
        var state=payload.Tab;CreateTabHeader(state);
        if(payload.PastedImages!=null)pastedImages.Add(state,payload.PastedImages);
        if(payload.StagedUndoImages!=null)stagedUndoImages[state]=payload.StagedUndoImages;
        insertIndex=Math.Max(0,Math.Min(insertIndex,documents.Count));
        bool previous=switchingTabs;switchingTabs=true;
        try{documents.Insert(insertIndex,state);documentTabs.Items.Insert(insertIndex,state.Item);}finally{switchingTabs=previous;}
        SyncTabStripVisibility();SelectTabForSwitch(state,payload.Document);
        if(payload.Document!=null)RunWithoutNavigationHistory(delegate{RestoreMovedTabView(payload);});
        NotifyDiffSourcesChanged();
    }
    void RestoreMovedTabView(TabTransferPayload payload){RestoreMovedTabView(payload.Caret,payload.Left,payload.Top,payload.SelectionAnchor,payload.SelectionEnd,payload);}
    void RestoreMovedTabView(int caret,double top){if(source!=null&&source.Document!=null)RestoreMovedTabView(caret,-1,top,-1,-1,null);}
    void RestoreMovedTabView(int caret,double left,double top,int selectionAnchor,int selectionEnd,TabTransferPayload rectangle){
        int textLength=source.Document.TextLength;
        source.Select(Math.Max(0,Math.Min(caret,textLength)),0);
        if(selectionAnchor>=0&&selectionEnd>=0){
            int anchor=Math.Min(selectionAnchor,textLength),end=Math.Min(selectionEnd,textLength);
            source.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(source.TextArea,anchor,end);
            source.CaretIndex=caret;
        }else if(rectangle!=null&&rectangle.SelectionRectangle){
            source.TextArea.Caret.Position=rectangle.RectangleCaret;
            source.TextArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(source.TextArea,rectangle.RectangleStart,rectangle.RectangleEnd);
        }
        int placed=source.CaretIndex,generation=tabSwitchGeneration;var document=source.Document;var version=document.Version;
        Action scroll=delegate{
            if(fileOpenClosed||generation!=tabSwitchGeneration||source.Document!=document||document.Version!=version||source.CaretIndex!=placed)return;
            if(left>=0)source.ScrollToHorizontalOffset(left);source.ScrollToVerticalOffset(Math.Max(0,top));
        };
        scroll();Dispatcher.BeginInvoke(DispatcherPriority.Loaded,scroll);Dispatcher.BeginInvoke(DispatcherPriority.Background,scroll);
    }
    internal void CloseAfterLastTabTransfer(){
        if(source!=null&&source.IsKeyboardFocusWithin)System.Windows.Input.Keyboard.ClearFocus();
        System.Windows.Input.FocusManager.SetFocusedElement(this,null);
        suppressClosePlacement=true;closeApproved=true;Close();
    }
#if PROBES
    internal static Action<string> AtomicWriteObserver=null;
#endif
    void CaptureTab(){CaptureTabCore(false);}
    void CaptureTabCore(bool keepDocument){
        if(activeDocument==null)return;
        SyncCleanFromSource();
        activeDocument.Stamp=documentStamp;
        if(surfacesReady){activeDocument.SourceHighlight=sourceHighlight;activeDocument.Source=source;activeDocument.ViewSignature=ViewSignature;}
        if(displayedOutlineDocument!=null&&source!=null&&displayedOutlineDocument==source.Document)activeDocument.OutlineState=CaptureOutlineState();
        activeDocument.Recovered=recoveredDocument;
        activeDocument.Fingerprint=documentFingerprint;
        activeDocument.FingerprintPath=documentFingerprintPath;
        activeDocument.Encoding=documentEncoding;
        activeDocument.ExplicitCodePage=explicitCodePage;
        activeDocument.Newline=documentNewline;
        activeDocument.OriginalBytes=documentOriginalBytes;
        activeDocument.TextMode=textMode;
        activeDocument.SavedTextMode=savedTextMode;
        activeDocument.Path=path;
        bool elideTabText=activeDocument.Source!=null&&activeDocument.Source.Document!=null&&(bufferTextElided||savedBaseline!=null||activeDocument.Source.Document.TextLength>=SavedBaseline.LargeThresholdChars||(keepDocument&&sourceSnapshotDirty));
        if(elideTabText){
            activeDocument.Text="";activeDocument.TextElided=true;bufferTextElided=true;documentText="";
        }else{
            activeDocument.Text=text;activeDocument.TextElided=false;
        }
        activeDocument.SavedBaseline=savedBaseline;
        activeDocument.Saved=saved;
        activeDocument.Dirty=HasUnsavedEdits;
        activeDocument.Editing=editing;
        activeDocument.Preview=preview.IsChecked==true;
    }
    void RefreshTabCaption(){foreach(var state in documents)RefreshTabCaption(state);}
    void RefreshTabCaption(DocumentTab state){
        if(state==null)return;
        bool active=Object.ReferenceEquals(state,activeDocument);
        SetTabCaption(state,active?HasUnsavedChanges:state.Dirty||IsMissingDiskStamp(state.Stamp),active?path:state.Path);
    }
    void SetTabCaption(DocumentTab state,bool dirty,string target){
        if(state==null||state.Item==null)return;
        string name=target==""?(state.RecoveryName??T("새 문서")):target;
        if(state.Caption!=null&&state.CaptionDirty==dirty&&state.CaptionTip==name)return;
        var header=state.Item.Header as StackPanel;if(header==null)return;
        state.CaptionDirty=dirty;string caption=(dirty?"• ":"")+(target==""?name:System.IO.Path.GetFileName(target));
        if(!String.Equals(name,state.CaptionTip,StringComparison.Ordinal)){state.CaptionTip=name;state.Item.ToolTip=name;((TextBlock)header.Children[0]).ToolTip=name;}
        if(String.Equals(caption,state.Caption,StringComparison.Ordinal))return;state.Caption=caption;((TextBlock)header.Children[0]).Text=caption;}
    DocumentTab AddBlankTab(){
        var state=new DocumentTab {Editing=true,TextMode=newDocumentsText?(bool?)true:null,SavedTextMode=newDocumentsText};
        CreateTabHeader(state);documents.Add(state);SyncTabStripVisibility();
        bool previous=switchingTabs;switchingTabs=true;
        try{documentTabs.Items.Add(state.Item);documentTabs.SelectedItem=state.Item;}finally{switchingTabs=previous;}
        return state;
    }
    void CreateTab(){
        CommitCompositionBeforeViewChange();
        SwitchTab(AddBlankTab());
    }
    void CreateTabHeader(DocumentTab state){
        var item=new TabItem {Tag=state};state.Item=item;var header=new StackPanel {Orientation=Orientation.Horizontal};header.Children.Add(new TextBlock {Text=T("새 문서"),VerticalAlignment=VerticalAlignment.Center,MaxWidth=180,TextTrimming=TextTrimming.CharacterEllipsis});var close=new Button {Content="×",Padding=new Thickness(3,0,3,0),MinHeight=18,Margin=new Thickness(9,0,0,0),Focusable=false,ToolTip=T("탭 닫기 (Ctrl+W)")};close.Click+=TabCloseButtonClicked;header.Children.Add(close);item.Header=header;
    }
    void DropSearchCache(bool clearScope=true){if(clearScope)ClearSearchScope();SearchCacheReset();searchCacheSource=null;searchCacheVersion=null;searchCacheKey=new SearchProjectionKey();ClearProtectedActiveMatch();ClearRawLfCache();CancelParallelSearch();if(livePreview!=null)livePreview.ReleaseVisibleSearchCache();DisarmSearchSelectionCollapse();}
    void SwitchTab(DocumentTab state){SwitchTabCore(state,null);}
    void ParkTabPreview(DocumentTab tab){
        if(!LivePreviewAttached||!LongLinesAttached||tab.Dirty||tab.History.CanUndo||tab.History.CanRedo||!livePreview.ParkForTabSwitch())return;
        livePreview.LinkActivated-=OpenLiveLink;livePreview.TocJump-=LiveTocJump;livePreview.Edited-=LivePreviewEdited;
        source.TryApplyArmedTypingStyle=null;
        tab.ParkedPreview=livePreview;livePreview=null;longLines=null;
    }
    void ResumeTabPreview(DocumentTab tab){
        var session=tab.ParkedPreview;
        if(session==null)return;
        tab.ParkedPreview=null;
        if(livePreview!=null)DetachLivePreview(false);
        UpdateLongLines(false);
        longLines=LongLineWindow.Find(source);
        if(session.IsDisposed||session.Editor!=source||session.Document!=source.Document){session.Dispose();return;}
        livePreview=session;
        session.LinkActivated+=OpenLiveLink;session.TocJump+=LiveTocJump;session.Edited+=LivePreviewEdited;
        HookLiveCodeMenu(source.TextArea);session.ResumeAfterTabSwitch();
    }
    void SwitchTabCore(DocumentTab state,TextDocument transferred,bool focusSource=true){
        /* AvalonEdit cancels active IME composition when detaching the editor causes focus loss. */
        CommitCompositionBeforeViewChange();
        if(state==activeDocument)return;
        pendingPostSaveTabSwitch=null;
        ViewHold.End(source);
        if(fileOpenCompositionSurfaceChanging!=null)fileOpenCompositionSurfaceChanging();
        CancelOutlineDrag();
        CancelLiveLinkSearch();
        CloseRibbonPopups();
        tabSwitchGeneration++;
        if(activeDocument!=null){
            FlushDocumentChanges();
            CancelEditorRefresh();CaptureCurrentFilePosition();CaptureTab();DropSearchCache();
            SetTabCaption(activeDocument,activeDocument.Dirty||IsMissingDiskStamp(activeDocument.Stamp),activeDocument.Path);
            if(activeDocument.SourceLayout!=null)source.LayoutUpdated-=activeDocument.SourceLayout;
            ParkTabPreview(activeDocument);
        }
        activeDocument=state;loading=true;
        /* AvalonEdit's Text setter resets the caret and selection even when reassigning the same text. */
        bool reused=state.Source!=null||transferred!=null;sourceHighlight=state.SourceHighlight;bool cached=state.Source!=null&&state.ViewSignature==ViewSignature;
        if(source!=null)area.Children.Remove(source);
        if(transitionMask!=null)area.Children.Remove(transitionMask);
        if(fileOpenOverlay!=null&&!documentOperationBusy)area.Children.Remove(fileOpenOverlay);
        if(state.Source!=null){
            source=state.Source;area.Children.Insert(0,source);
            if(state.SourceLayout!=null)source.LayoutUpdated+=state.SourceLayout;
        }else{source=new SourceEditor();SetupSurfaces();SetupTableKeys(source);}
        releasedSource=null;
        if(fileOpenOverlay!=null&&documentOperationBusy&&!area.Children.Contains(fileOpenOverlay))area.Children.Add(fileOpenOverlay);
        recoveredDocument=state.Recovered;documentFingerprint=state.Fingerprint;documentFingerprintPath=state.FingerprintPath;documentStamp=state.Stamp;documentEncoding=state.Encoding;explicitCodePage=state.ExplicitCodePage;documentNewline=state.Newline;documentOriginalBytes=state.OriginalBytes;path=state.Path;textMode=state.TextMode;savedTextMode=state.SavedTextMode;savedBaseline=state.SavedBaseline;saved=state.Saved;
        if(state.TextElided&&reused){documentText="";bufferTextElided=true;sourceMirrorOutdated=false;sourceSnapshotDirty=state.Dirty&&!state.Recovered;}
        else{documentText=state.Text??"";sourceSnapshotDirty=false;sourceMirrorOutdated=!reused&&documentText.Length!=0;bufferTextElided=false;}
        editing=state.Editing;preview.IsChecked=state.Preview;
        if(transferred!=null){source.Document=transferred;state.History.RebindSurface(source);}
        ResumeTabPreview(state);
        loading=false;
        Ui.ReapplyIconTheme(dark,this);
        if(state.Source!=null){
            ApplySourcePalette();
            var focus=FocusSurface.Of(source);if(focus!=null)focus.RefreshTheme();
        }
        if(cached)ApplyWrap();else PrepareSource(false,fontSize);
        SyncEditCaption();LayoutMode();UpdateTitle();RefreshSurfaceTools(!cached);
        SyncSearchInvalidation();
        if(state.Item!=null&&!tabRevealQueued){
            if(state.Item.ActualWidth>0)state.Item.BringIntoView();
            else{
                tabRevealQueued=true;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                    tabRevealQueued=false;
                    if(!fileOpenClosed&&activeDocument!=null&&activeDocument.Item!=null)activeDocument.Item.BringIntoView();
                }));
            }
        }
        focusSourceOnActivation=!focusSource;if(focusSource)FocusActiveSource();
        ScheduleExternalCheck();
        if(readingImmersion)SyncImmersionForTabSwitch();
        if(source!=null)state.NavHistory.BindDocument(source.Document);
        SyncNavigationCaret();
        if(activeDocument!=null&&activeDocument.NeedsCaretReveal){HoldRestoredCaretRow();MarkFilePositionBaseline(activeDocument);}
    }
    bool focusSourceOnActivation,tabRevealQueued;
    /* WPF restores focus to the editor that the tab switch detached, so the first key would reach nothing. */
    void RestoreSourceFocus(){
        if(!focusSourceOnActivation)return;
        focusSourceOnActivation=false;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{
            var focused=System.Windows.Input.Keyboard.FocusedElement as System.Windows.Media.Visual;
            if(!fileOpenClosed&&IsActive&&(focused==null||focused==this||!IsAncestorOf(focused)))FocusActiveSource();
        }));
    }
    internal void FocusActiveSource(){
        if(source==null)return;
        if((query!=null&&query.IsKeyboardFocusWithin)||(replacement!=null&&replacement.IsKeyboardFocusWithin)||sizes.IsKeyboardFocusWithin||(sidebarSearchBox!=null&&sidebarSearchBox.IsKeyboardFocusWithin))return;
        source.Focus();
    }
    static ScrollViewer ScrollViewerIn(DependencyObject root){
        var scroll=root as ScrollViewer;if(scroll!=null)return scroll;
        int count=root==null?-1:System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for(int i=0;i<count;i++){var found=ScrollViewerIn(System.Windows.Media.VisualTreeHelper.GetChild(root,i));if(found!=null)return found;}
        return null;
    }
    int lastCycleIntent,cycleSeries;
    void CycleTab(int direction){RequestTabCycle(direction,HasQueuedEditorActions());}
    void RequestTabCycle(int direction,bool defer){
        if(!CanRunTabAction()||documents.Count<2||!documents.Contains(activeDocument))return;
        if(lastCycleIntent!=tabSelectionIntent)cycleSeries++;
        lastCycleIntent=++tabSelectionIntent;
        pendingActivateTab=null;
        if(!defer){CycleTabNow(direction);return;}
        int series=cycleSeries;
        source.RunAfterComposition(delegate{
            RunQueuedTabSwitch(null,lastCycleIntent,series,direction);
        });
    }
    void CycleTabNow(int direction){
        int index=documents.IndexOf(activeDocument);
        if(index<0||documents.Count<2)return;
        int count=documents.Count;
        var target=documents[((index+direction)%count+count)%count];
        if(target!=activeDocument)SelectTabForSwitch(target);
    }
    static void ReleaseHighlight(SearchHighlight highlight){if(highlight==null)return;var layer=System.Windows.Documents.AdornerLayer.GetAdornerLayer(highlight.AdornedElement);if(layer!=null){var adorners=layer.GetAdorners(highlight.AdornedElement);if(adorners!=null&&Array.IndexOf(adorners,highlight)>=0)layer.Remove(highlight);}highlight.Clear();}
    bool releasingSurface;
    SourceEditor releasedSource;
    void ReleaseTabSurfaces(DocumentTab state,bool transferring=false){
        ClearTabMenuReferences(state);
        if(state!=null&&state.ParkedPreview!=null){state.ParkedPreview.Dispose();state.ParkedPreview=null;}
        bool isActive=state==null||Object.ReferenceEquals(state,activeDocument);
        var oldSource=state==null?source:(state.Source??(isActive?source:null));
        var oldDocument=oldSource==null?null:oldSource.Document;
        int releasedChars=oldDocument==null?0:oldDocument.TextLength;
        bool releasesActiveSurface=isActive||Object.ReferenceEquals(oldSource,source);
        if(releasesActiveSurface){
            if(fileOpenCompositionSurfaceChanging!=null)fileOpenCompositionSurfaceChanging();
            CancelEditorRefresh();
            CancelLiveLinkSearch();
            EndLiveLinkWait();
            ClearTypingStyle();
        }
        if(oldSource!=null){
            oldSource.TryApplyArmedTypingStyle=null;
            if(oldSource.IsKeyboardFocusWithin)System.Windows.Input.Keyboard.ClearFocus();
            var focused=System.Windows.Input.FocusManager.GetFocusedElement(this) as DependencyObject;
            if(focused!=null&&(Object.ReferenceEquals(focused,oldSource)||((focused is System.Windows.Media.Visual||focused is System.Windows.Media.Media3D.Visual3D)&&oldSource.IsAncestorOf(focused))))System.Windows.Input.FocusManager.SetFocusedElement(this,null);
            ClearBodyMenuReferences(oldSource);
            if(livePreview!=null&&(Object.ReferenceEquals(livePreview.Editor,oldSource)||(oldDocument!=null&&Object.ReferenceEquals(livePreview.Document,oldDocument))))DetachLivePreview(false);
            var longLine=LongLineWindow.Find(oldSource);
            if(longLine!=null){if(Object.ReferenceEquals(longLines,longLine))longLines=null;longLine.Dispose();}
            var focusSurface=FocusSurface.Of(oldSource);
            if(focusSurface!=null)focusSurface.Release();
            ViewHold.End(oldSource);
            oldSource.TextArea.Caret.Hide();
            oldSource.ClearDragSource();
            ForgetTableKeySource(oldSource);
            UnhookOutlineSourceDocumentChanged(oldSource);
            if(state!=null&&state.SourceLayout!=null)oldSource.LayoutUpdated-=state.SourceLayout;
            if(Object.ReferenceEquals(textGutter.Editor,oldSource))textGutter.Editor=null;
            textGutter.ReleaseColumns(oldDocument);
            if(oldDocument!=null&&Object.ReferenceEquals(outlineTrackedDocument,oldDocument))UnhookOutlineDocument();
            if(oldDocument!=null&&Object.ReferenceEquals(displayedOutlineDocument,oldDocument))ClearOutlineItems();
            else if(Object.ReferenceEquals(outlineCaretSource,oldSource))UnhookOutlineCaret();
            if(isActive&&tocHeadingsQueued!=null){tocHeadingsQueued.Abort();tocHeadingsQueued=null;}
            if(isActive||(oldDocument!=null&&(Object.ReferenceEquals(sourceOutlineDocument,oldDocument)||Object.ReferenceEquals(outlineStateDocument,oldDocument))))CancelSourceOutline();
            if(oldDocument!=null&&Object.ReferenceEquals(outlineStateDocument,oldDocument))outlineStateDocument=null;
            if(tocData!=null&&oldDocument!=null&&Object.ReferenceEquals(tocData.Document,oldDocument))tocData=null;
            if(Object.ReferenceEquals(tableLevelSource,oldSource))UnhookTableLevelEdits();
            if(oldDocument!=null&&Object.ReferenceEquals(tableLevelDocument,oldDocument)){tableLevelDocument=null;tableLevelValid=false;}
            if(oldDocument!=null&&Object.ReferenceEquals(liveAlignDocument,oldDocument)){liveAlignDocument=null;liveAlignColumns=null;liveTableFirst=0;liveAlignDirty=false;}
            if(oldDocument!=null&&frontMatterCacheDoc!=null&&Object.ReferenceEquals(frontMatterCacheDoc.Target,oldDocument)){frontMatterCacheDoc=null;frontMatterCacheWatchEnd=-1;}
            if(Object.ReferenceEquals(focusEditor,oldSource))focusEditor=null;
            if(Object.ReferenceEquals(insetSurface,oldSource))insetSurface=null;
            if(oldDocument!=null&&Object.ReferenceEquals(insetDocument,oldDocument))insetDocument=null;
            if(Object.ReferenceEquals(searchHookSource,oldSource)){
                searchHookSource.TextChanged-=SearchSourceChanged;
                searchHookSource.DocumentChanged-=SearchSourceDocumentReplaced;
                searchHookSource=null;
            }
            if(oldDocument!=null&&Object.ReferenceEquals(searchHookDocument,oldDocument)){
                searchHookDocument.Changing-=SearchDocumentChanging;
                searchHookDocument=null;
            }
        }
        if(state!=null){
            if(Object.ReferenceEquals(sourceHighlight,state.SourceHighlight))sourceHighlight=null;
            ReleaseHighlight(state.SourceHighlight);
        }else if(sourceHighlight!=null){
            var highlight=sourceHighlight;sourceHighlight=null;
            ReleaseHighlight(highlight);
        }
        bool swapDocument=oldSource!=null&&!(state==null&&Object.ReferenceEquals(oldSource,releasedSource));
        if(swapDocument){
            bool previousLoading=loading,previousReleasing=releasingSurface;
            loading=true;releasingSurface=true;
            try{oldSource.Document=new TextDocument();}
            finally{releasingSurface=previousReleasing;loading=previousLoading;}
            if(transferring&&oldDocument!=null&&!oldDocument.IsInUpdate)oldDocument.UndoStack=new UndoStack {SizeLimit=0};
            if(Object.ReferenceEquals(insetSurface,oldSource))insetSurface=null;
            if(insetDocument!=null&&(Object.ReferenceEquals(insetDocument,oldDocument)||Object.ReferenceEquals(insetDocument,oldSource.Document)))insetDocument=null;
            if(Object.ReferenceEquals(oldSource,source))releasedSource=oldSource;
        }
        if(state!=null){
            state.Source=null;state.SourceLayout=null;state.SourceHighlight=null;state.ViewSignature=null;
            if(!transferring){state.NavHistory.BindDocument(null);stagedUndoImages.Remove(state);state.Text=state.Saved="";state.SavedBaseline=null;state.TextElided=false;state.History=new DocumentHistory();state.OriginalBytes=null;state.RecoveryVersion=null;state.RecoveryCommittedVersion=null;LargeHeapTrim.Released(releasedChars);}
        }else if(fileOpenClosed&&documents.Count==0){
            System.Windows.Input.FocusManager.SetFocusedElement(this,null);
            if(oldSource!=null&&area!=null&&area.Children.Contains(oldSource))area.Children.Remove(oldSource);
            source=null;releasedSource=null;insetSurface=null;insetDocument=null;
            LargeHeapTrim.Released(releasedChars);
        }
        if(releasesActiveSurface)DropSearchCache(true);
    }
    void CloseTabFromUi(DocumentTab state){
        if(!CanRunTabAction()||state==null||!documents.Contains(state))return;
        if(!Object.ReferenceEquals(state,activeDocument)&&!TabHasUnsavedChanges(state)&&!ObserveLocalDeletionForClose(state,state.Path)){CloseTabCore(state,false);return;}
        RunAfterEditorComposition("close tab",delegate{CloseTab(state);});
    }
    bool PrepareTabForDestructiveClose(DocumentTab state,bool observeDeletion=true){
        bool active=state==activeDocument;
        if(observeDeletion)ObserveLocalDeletionForClose(state,active?path:state.Path);
        if(!IsMissingDiskStamp(active?documentStamp:state.Stamp))return true;
        var editor=active?source:state.Source;
        if((editor!=null&&editor.Document!=null)||!(active?bufferTextElided||state.TextElided:state.TextElided))return true;
        ITextSource snapshot;
        string body;
        if(!TryGetRecoveryBody(state,null,editor,out snapshot,out body))return false;
        if(snapshot!=null)body=snapshot.Text;
        if(active)text=body;
        state.Text=body;state.TextElided=false;
        return true;
    }
    bool CloseTab(DocumentTab state){return CloseTabCore(state,true);}
    bool CloseTabCore(DocumentTab state,bool observeDeletion){
        if(!CanRunTabAction()||state==null||!documents.Contains(state))return false;
        var previous=activeDocument;
        bool current=Object.ReferenceEquals(state,previous);
        return RunDocumentDialog(delegate{
            if(!PrepareTabForDestructiveClose(state,observeDeletion))return false;
            if(!current&&!TabHasUnsavedChanges(state)){
                RememberClosedTab(state);
                ForgetRecovery(state);
                ReleaseTabSurfaces(state);RemoveTabFromStrip(state);SyncTabStripVisibility();
                return true;
            }
            CommitCompositionBeforeViewChange();
            if(!current)SelectTabForSwitch(state);
            if(!Confirm()){
                if(previous!=null&&documents.Contains(previous))SelectTabForSwitch(previous);
                FocusActiveSource();return false;
            }
            if(!documents.Contains(state)||!Object.ReferenceEquals(state,activeDocument))return false;
            CaptureFilePosition(null,false);CaptureTab();
            RememberClosedTab(state);
            ForgetRecovery(state);
            int index=documents.IndexOf(state);ReleaseTabSurfaces(state);tabSwitchGeneration++;RemoveTabFromStrip(state);
            if(documents.Count==0){path="";text="";ClearSavedState();CreateTab();}
            else{
                DocumentTab next;
                if(previous!=null&&!current&&documents.Contains(previous))next=previous;
                else next=documents[Math.Min(Math.Max(index,0),documents.Count-1)];
                SelectTabForSwitch(next);
            }
            SyncTabStripVisibility();
            return true;
        },false,false);
    }
    bool ConfirmTabs(){return RunDocumentDialog(delegate{CaptureTab();var previous=activeDocument;try{foreach(var state in new List<DocumentTab>(documents)){if(!documents.Contains(state))continue;if(!PrepareTabForDestructiveClose(state))return false;bool current=Object.ReferenceEquals(state,activeDocument);if(!current&&!TabHasUnsavedChanges(state))continue;if(!current){switchingTabs=true;documentTabs.SelectedItem=state.Item;switchingTabs=false;SwitchTab(state);}if(!Object.ReferenceEquals(state,activeDocument)||!Confirm())return false;}return true;}finally{if(previous!=null&&documents.Contains(previous)&&!Object.ReferenceEquals(activeDocument,previous)){switchingTabs=true;documentTabs.SelectedItem=previous.Item;switchingTabs=false;SwitchTab(previous);}}},false,false);}
    readonly List<string> recentFiles=new List<string>();MenuItem recentMenu,recentClearItem,recentOffItem;bool recentOff;
    void BuildRecent(MenuItem file){recentMenu=new MenuItem {Header="최근 파일"};int at=Math.Min(2,file.Items.Count);for(int i=0;i<file.Items.Count;i++){if(file.Items[i] is Separator){at=i+1;break;}}file.Items.Insert(at,recentMenu);file.Items.Insert(at+1,new Separator());recentClearItem=new MenuItem {Header="최근 파일 기록 삭제"};recentClearItem.Click+=delegate{ClearRecentFiles();};recentOffItem=new MenuItem {Header="최근 파일 사용 안 함",IsCheckable=true,IsChecked=recentOff};recentOffItem.Click+=delegate{SetRecentOff(recentOffItem.IsChecked);};RefreshRecent();}
    void RefreshRecent(){if(recentMenu==null)return;recentMenu.Items.Clear();if(!recentOff)foreach(string entry in recentFiles){string name=entry;var item=new MenuItem {Header=new FileSystemLabel {Text=System.IO.Path.GetFileName(name)},ToolTip=name};ToolTipService.SetPlacement(item,System.Windows.Controls.Primitives.PlacementMode.Right);item.Click+=delegate{LoadFile(name);};recentMenu.Items.Add(item);}if(recentMenu.Items.Count>0)recentMenu.Items.Add(new Separator());recentMenu.Items.Add(recentClearItem);recentMenu.Items.Add(recentOffItem);if(recentClearItem!=null)recentClearItem.IsEnabled=recentFiles.Count>0;}
    void RememberRecent(string file){if(recentOff)return;recentFiles.RemoveAll(delegate(string item){return String.Equals(item,file,StringComparison.OrdinalIgnoreCase);});recentFiles.Insert(0,file);if(recentFiles.Count>10)recentFiles.RemoveRange(10,recentFiles.Count-10);RefreshRecent();SavePreferences();}
    void ClearRecentFiles(){recentFiles.Clear();RefreshRecent();SavePreferences();}
    void AdoptRecent(ViewPreferences merged,bool fromSibling=false){
        bool keepLocalOff=fromSibling&&savedPreferences!=null&&recentOff!=savedPreferences.RecentOff;
        bool nextOff=keepLocalOff?recentOff:merged.RecentOff;
        List<string> nextRecent;
        if(!fromSibling||savedPreferences==null){
            nextRecent=nextOff?new List<string>():new List<string>(merged.Recent);
        }else if(nextOff){
            nextRecent=new List<string>();
        }else if(recentFiles.Count==0&&savedPreferences.Recent.Count>0){
            nextRecent=new List<string>();
        }else{
            nextRecent=ViewPreferences.MergeRecents(recentFiles,savedPreferences.Recent,merged.Recent);
        }
        bool same=recentOff==nextOff&&recentFiles.Count==nextRecent.Count;
        for(int i=0;same&&i<recentFiles.Count;i++)same=String.Equals(recentFiles[i],nextRecent[i],StringComparison.Ordinal);
        if(!same){
            recentOff=nextOff;recentFiles.Clear();if(!recentOff)recentFiles.AddRange(nextRecent);
        }
        if(savedPreferences!=null){savedPreferences.RecentOff=merged.RecentOff;savedPreferences.Recent=new List<string>(merged.Recent);}
        lastPreferences=null;
        if(same)return;
        if(recentOffItem!=null)recentOffItem.IsChecked=recentOff;
        RefreshRecent();
    }
    void SetRecentOff(bool value){recentOff=value;if(recentOffItem!=null)recentOffItem.IsChecked=value;if(value)recentFiles.Clear();RefreshRecent();SavePreferences();}
    void InsertImage(){if(!DocumentActionBlocked)LiveImage();}
    internal bool AcceptImageDrop(string[] files,Point? viewerPoint){
        try{
            if(!MarkdownCommands.AllImageFiles(files))return false;
            if(PlainText){ShowImageTxtNotice();return true;}
            string[] present=MarkdownCommands.ExistingImageFiles(files);
            if(present.Length==0)return true;
            return InsertImageFilesAtCaret(present);
        }catch(Exception ex){
            System.Diagnostics.Trace.TraceError("MDNote image drop: {0}: {1}",ex.GetType().Name,ex.Message);return false;
        }
    }
    bool InsertImageFilesAtCaret(string[] files){AcceptDroppedImageFiles(files);return true;}
    internal void AcceptDroppedImageFiles(string[] files,TextAnchor insertAnchor=null){
        if(files==null||files.Length==0||fileOpenClosed)return;
        if(DocumentActionBlocked){ShowImageBusyNotice();return;}
        if(PlainText||source==null||source.Visibility!=Visibility.Visible){ShowImageTxtNotice();return;}
        var owner=source;var document=owner.Document;
        Action insert=delegate{
            if(fileOpenClosed||DocumentActionBlocked||PlainText||!editing||!Object.ReferenceEquals(owner,source)||!Object.ReferenceEquals(document,source.Document))return;
            if(insertAnchor!=null&&insertAnchor.IsDeleted)return;
            try{
                string[] staged=ImageFilesForInsert(files);
                if(staged==null)return;
                var references=new List<string>();
                var alts=new List<string>();
                foreach(string file in staged){references.Add(ImageLinkReference(file));alts.Add(System.IO.Path.GetFileNameWithoutExtension(file));}
                FlushDocumentChanges();
                int offset=Math.Max(0,Math.Min(insertAnchor!=null?insertAnchor.Offset:source.CaretIndex,source.Document.TextLength));
                CommandResult result=MarkdownCommands.InsertImages(source.Document,offset,references,alts,documentNewline);
                if(result!=null){ApplyCommandResult(result);source.Focus();}
            }catch(Exception ex){ReportCommandFailure(ex);}
        };
        try{
            if(!editing){
                bool toggleDeferred=MustQueueEditorAction();
                Toggle();
                if(!editing&&!toggleDeferred){ShowImageTxtNotice();return;}
            }
            if(DocumentActionBlocked){ShowImageBusyNotice();return;}
            RunAfterEditorComposition("image drop",insert);
        }catch(Exception ex){ReportCommandFailure(ex);}
    }
#if PROBES
    internal static Action<string> ImageDropNotice=null;
#endif
    void ShowImageTxtNotice(){
        string message=T("이미지는 MD 문서에서만 넣을 수 있습니다.");
#if PROBES
        var observer=ImageDropNotice;
        if(observer!=null){try{observer(message);}catch(Exception){}return;}
#endif
        try{ShowDocumentNotice(message,"MDNote");}catch(Exception){}
    }
    void ShowImageBusyNotice(){
        string message=T("지금은 이미지를 넣을 수 없습니다. 파일을 여는/저장하는 작업이 끝난 뒤 다시 시도해 주세요.");
#if PROBES
        var observer=ImageDropNotice;
        if(observer!=null){try{observer(message);}catch(Exception){}return;}
#endif
        try{ShowDocumentNotice(message,"MDNote");}catch(Exception){}
    }
    void OpenDefaultAppsSettings(){
        if(DocumentActionBlocked||Program.IsSelfTest)return;
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:defaultapps?registeredAppMachine=MDNote") {UseShellExecute=true});return;}
        catch(Exception){}
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:defaultapps") {UseShellExecute=true});}
        catch(Exception ex){ShowDocumentNotice(T("Windows 기본 앱 설정을 열지 못했습니다.")+"\n"+ex.Message,"MDNote");}
    }
    void ShowAbout(){if(DocumentActionBlocked)return;var dialog=new Window {Owner=this,Title=T("MDNote 정보"),Width=430,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=(System.Windows.Media.Brush)Resources["Paper"],Foreground=(System.Windows.Media.Brush)Resources["Ink"],FontFamily=FontFamily,FontSize=13};dialog.Resources.MergedDictionaries.Add(Resources);var panel=new StackPanel {Margin=new Thickness(24)};dialog.Content=panel;panel.Children.Add(new TextBlock {Text="MDNote",FontSize=24,FontWeight=FontWeights.SemiBold});panel.Children.Add(new TextBlock {Text=((System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(MainWindow).Assembly,typeof(System.Reflection.AssemblyInformationalVersionAttribute))).InformationalVersion,Margin=new Thickness(0,3,0,12)});panel.Children.Add(new TextBlock {Text=T("가벼운 Markdown / TXT 편집기"),Margin=new Thickness(0,0,0,18)});panel.Children.Add(new TextBlock {Text="Copyright (c) 2026 Lahai-Roi(shs7034)\nGNU General Public License v3.0",Margin=new Thickness(0,0,0,6)});var repoLink=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("github.com/Lahai-Roi/MDNote")) {Foreground=(System.Windows.Media.Brush)Resources["Accent"]};repoLink.Click+=delegate{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/Lahai-Roi/MDNote") {UseShellExecute=true});}catch(Exception){}};var repoText=new TextBlock {Margin=new Thickness(0,0,0,18)};repoText.Inlines.Add(repoLink);panel.Children.Add(repoText);var buttons=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right};panel.Children.Add(buttons);var license=new Button {Content=T("라이선스 보기")};license.Click+=delegate{ShowLicense(dialog);};buttons.Children.Add(license);var usage=new Button {Content=T("MDNote 사용법")};usage.Click+=delegate{dialog.Close();OpenAppUsage();};buttons.Children.Add(usage);var okay=new Button {Content=T("확인"),IsDefault=true,IsCancel=true,MinWidth=64,Margin=new Thickness(16,0,2,0)};okay.Click+=delegate{dialog.Close();};buttons.Children.Add(okay);dialog.Loaded+=delegate{foreach(var child in buttons.Children){var button=child as Button;if(button==null)continue;button.ApplyTemplate();var label=button.Template==null?null:button.Template.FindName("ButtonContent",button) as UIElement;if(label!=null)label.RenderTransform=System.Windows.Media.Transform.Identity;}};RunModalDialog(delegate{dialog.ShowDialog();});}
    void ShowLicense(Window owner){string file=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"LICENSE");if(!File.Exists(file))return;string licenseText;try{licenseText=File.ReadAllText(file);}catch(IOException){return;}catch(UnauthorizedAccessException){return;}var dialog=new Window {Owner=owner,Title="GNU GPL v3 — MDNote",Width=700,Height=520,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=FontFamily};dialog.Resources.MergedDictionaries.Add(Resources);dialog.SetResourceReference(BackgroundProperty,"Paper");dialog.SetResourceReference(ForegroundProperty,"Ink");dialog.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Escape){dialog.Close();e.Handled=true;}};var box=new TextBox {Style=null,Text=licenseText,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(20),BorderThickness=new Thickness(0)};box.SetResourceReference(Control.BackgroundProperty,"Paper");box.SetResourceReference(Control.ForegroundProperty,"Ink");dialog.Content=box;RunModalDialog(delegate{dialog.ShowDialog();});}
    void OpenAppUsage(){string name=language=="ko"?"MDNote 사용법.md":"MDNote-guide."+language+".md";LoadFile(HelpFile(name));}
    void OpenUsage(){string name=language=="ko"?"마크다운 작성 예제.md":"example."+language+".md";LoadFile(HelpFile(name));}
    static string HelpFile(string name){string folder=AppDomain.CurrentDomain.BaseDirectory;string inHelp=System.IO.Path.Combine(System.IO.Path.Combine(folder,"help"),name);return System.IO.File.Exists(inHelp)?inHelp:System.IO.Path.Combine(folder,name);}
    public void LoadFile(string name){if(!Program.IsSelfTest){if(!EditorOwnsComposition()&&ActivateFileInOtherWindow(name))return;QueueFileOpen(name);return;}LoadFileSynchronously(name);}
    internal void LoadForwardedFile(string name){
        if(!Program.IsSelfTest){
            bool composing=EditorOwnsComposition();
            if(!composing&&ActivateFileInOtherWindow(name))return;
            bool claimedEarly=!composing&&(openInTabs||(CanReuseUntouchedBlankTab()&&!fileOpenRunning&&fileOpenQueue.Count==0));
            if(claimedEarly)EnsureVisibleForeground();
            EnqueueFileOperation(new FileOperation {Name=name,BringToForeground=!claimedEarly});
            return;
        }
        LoadFileSynchronously(name,true);
    }
    void LoadFileSynchronously(string name,bool bringToForeground=false,FileOperation operation=null){
        CommitCompositionBeforeViewChange();
        string full;try{full=System.IO.Path.GetFullPath(name);}catch(Exception ex){ShowDocumentNotice(ex.Message,"MDNote");return;}
        if(SaveAlreadyPending){EnqueueFileOperation(operation??new FileOperation {Name=full,BringToForeground=bringToForeground});return;}
        int? codePage=operation==null?null:operation.CodePage;
        OpenedFile loaded;
        try{
            EnsureOpenTargetNotReserved(full,null);
            if(ActivateTargetFile(full,null,bringToForeground))return;
            loaded=ReadOpenCandidate(full,codePage,T("폴더는 열 수 없습니다. MDNote는 파일만 열 수 있습니다."),System.Threading.CancellationToken.None,
                inferredCodePage:operation==null?null:operation.InferredCodePage,expectedFingerprint:operation==null?null:operation.Fingerprint,savedNewline:operation==null?null:operation.SavedNewline);
            EnsureOpenTargetNotReserved(full,loaded.Target);
        }catch(IOException error){ReportFileOpenError(error);return;}
        if(ActivateTargetFile(full,loaded.Target,bringToForeground))return;
        if(loaded.Error!=null){if(loaded.Error is FileNotFoundException){ReportFileOpenError(loaded.Error);return;}throw loaded.Error;}
        bool blank=CanReuseUntouchedBlankTab();
        if(!blank&&!openInTabs){var other=new MainWindow();other.SetOpenInTabs(false);other.ApplySynchronousOpen(full,loaded,codePage);other.Show();other.EnsureVisibleForeground();return;}
        if(!blank)CreateTab();
        if(bringToForeground)EnsureVisibleForeground();
        ApplySynchronousOpen(full,loaded,codePage);
    }
    bool CanReuseUntouchedBlankTab(){
        return path==""&&IsActiveTextEmpty&&!HasSavedBaseline&&!recoveredDocument&&!HasUnsavedEdits&&!History.CanUndo&&!History.CanRedo;
    }
    void ApplySynchronousOpen(string full,OpenedFile loaded,int? codePage){
        ApplyLoadedFile(full,loaded.Text,loaded.Encoding,loaded.Fingerprint,loaded.Bytes,loaded.Buffer,loaded.Newline,codePage,loaded.Stamp);
        MarkFilePositionBaseline(activeDocument);
        RememberRecent(full);CaptureTab();RefreshTabCaption();
    }
}
}

