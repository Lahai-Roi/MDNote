using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
namespace MDNote {
public partial class MainWindow {
    TabStripDrag tabStripDrag;
    TabItem tabMiddlePressed;
    ContextMenu tabMenu;Separator tabMenuNewSep,tabMenuFileSep;MenuItem tabMenuNew,tabMenuClose,tabMenuOthers,tabMenuRight,tabMenuMove,tabMenuCompare,tabMenuReveal,tabMenuCopy;DocumentTab tabMenuTarget;
    int tabMenuOpens;
    bool reopeningClosedTab;
    sealed class ClosedTab {
        internal string Path,Fingerprint,SavedNewline;
        internal int? ExplicitCodePage,InferredCodePage;
#if PROBES
        internal int? CodePage {get{return ExplicitCodePage;}}
#endif
    }
    List<ClosedTab> closedTabs;
    const int ClosedTabLimit=20;
    void SetupTabStripInput(){
        documentTabs.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){if(args.ClickCount!=1||!CanTransferTabs()){if(tabStripDrag!=null)tabStripDrag.Cancel();return;}GetTabStripDrag().Press(args.OriginalSource as DependencyObject);};
        documentTabs.PreviewMouseMove+=delegate(object sender,MouseEventArgs args){if(tabStripDrag!=null&&tabStripDrag.Move(args.LeftButton==MouseButtonState.Pressed))args.Handled=true;};
        documentTabs.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs args){if(tabStripDrag!=null&&tabStripDrag.Release())args.Handled=true;};
        documentTabs.LostMouseCapture+=delegate{if(tabStripDrag!=null)tabStripDrag.CaptureLost();};
        documentTabs.PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs args){TabStripButtonDown(args);};
        documentTabs.PreviewMouseUp+=delegate(object sender,MouseButtonEventArgs args){TabStripButtonUp(args);};
        PreviewKeyDown+=delegate(object sender,KeyEventArgs args){if(args.Key==Key.Escape&&tabStripDrag!=null&&tabStripDrag.IsDragging){tabStripDrag.Cancel();args.Handled=true;}};
        Closed+=delegate{if(tabStripDrag!=null)tabStripDrag.Cancel();};
    }
    TabStripDrag GetTabStripDrag(){if(tabStripDrag==null)tabStripDrag=new TabStripDrag(this,documentTabs,delegate(int from,int to){MoveDocumentTab(from,to);});return tabStripDrag;}
    internal void StopTransferStripGlides(){if(tabStripDrag!=null)tabStripDrag.StopAllGlides();}
    internal bool MoveDocumentTab(int from,int to){
        if(from<0||to<0||from>=documents.Count||to>=documents.Count||from==to)return false;
        if(documentTabs.Items.Count!=documents.Count)return false;
        var state=documents[from];if(state.Item==null||!Object.ReferenceEquals(documentTabs.Items[from],state.Item))return false;
        var keep=activeDocument;bool previous=switchingTabs;switchingTabs=true;
        try{
            TabStripMath.Move(documents,from,to);
            documentTabs.Items.RemoveAt(from);documentTabs.Items.Insert(to,state.Item);
            if(keep!=null&&keep.Item!=null)documentTabs.SelectedItem=keep.Item;
        }finally{switchingTabs=previous;}
        state.Item.BringIntoView();
        FocusActiveSource();
        NotifyDiffSourcesChanged();
        return true;
    }
    void TabStripButtonDown(MouseButtonEventArgs args){
        bool onButton;
        if(args.ChangedButton==MouseButton.Left){
            var clicked=TabStripDrag.ItemAt(args.OriginalSource as DependencyObject,documentTabs,out onButton);
            if(!onButton&&clicked!=null&&Object.ReferenceEquals(clicked.Tag,activeDocument))tabSelectionIntent++;
            return;
        }
        if(args.ChangedButton!=MouseButton.Middle)return;
        if(tabStripDrag!=null&&tabStripDrag.IsDragging){args.Handled=true;return;}
        tabMiddlePressed=TabStripDrag.ItemAt(args.OriginalSource as DependencyObject,documentTabs,out onButton);
        if(tabMiddlePressed!=null)args.Handled=true;
    }
    void TabStripButtonUp(MouseButtonEventArgs args){
        bool onButton;
        if(args.ChangedButton==MouseButton.Middle){
            var pressed=tabMiddlePressed;tabMiddlePressed=null;
            var item=TabStripDrag.ItemAt(args.OriginalSource as DependencyObject,documentTabs,out onButton);
            if(item==null||!Object.ReferenceEquals(item,pressed))return;
            args.Handled=true;
            CloseTabFromUi(item.Tag as DocumentTab);
            return;
        }
        if(args.ChangedButton!=MouseButton.Right)return;
        args.Handled=true;
        if(tabStripDrag!=null&&tabStripDrag.IsDragging)return;
        var target=TabStripDrag.ItemAt(args.OriginalSource as DependencyObject,documentTabs,out onButton);
        ShowTabMenu(target==null?null:target.Tag as DocumentTab,target);
    }
    string TabFilePath(DocumentTab state){if(state==null)return "";string file=Object.ReferenceEquals(state,activeDocument)?path:state.Path;return file??"";}
    MenuItem TabMenuItem(string key,string commandId,Action<DocumentTab> click){
        var item=new MenuItem {Header=T(key),Tag=key};BindShortcutMenu(item,commandId);
        item.Click+=delegate{
            var target=TakeTabMenuTarget();
            if(!CanRunTabAction())return;
            RunAfterEditorComposition("tab menu",delegate{
                if(CanRunTabAction()&&(target==null||documents.Contains(target)))click(target);
            });
        };
        tabMenu.Items.Add(item);return item;
    }
    void BuildTabMenu(){
        if(tabMenu!=null)return;
        tabMenu=new ContextMenu();
        tabMenu.Closed+=TabMenuClosed;
        tabMenuNew=TabMenuItem("새로 만들기","file.new",delegate{NewFileAfterComposition();});
        tabMenuNewSep=new Separator();tabMenu.Items.Add(tabMenuNewSep);
        tabMenuClose=TabMenuItem("닫기","tabs.close",delegate(DocumentTab state){CloseTab(state);});
        tabMenuOthers=TabMenuItem("다른 탭 모두 닫기","tabs.closeOthers",delegate(DocumentTab state){CloseOtherTabsAfterComposition(state,false);});
        tabMenuRight=TabMenuItem("오른쪽 탭 닫기","tabs.closeRight",delegate(DocumentTab state){CloseOtherTabsAfterComposition(state,true);});
        tabMenuMove=TabMenuItem("새 창으로 옮기기","tabs.moveToNewWindow",delegate(DocumentTab state){MoveTabToNewWindow(state);});
        tabMenuCompare=TabMenuItem("다른 문서와 비교…","file.compare",delegate(DocumentTab state){if(state!=null)ShowDocumentDiff(state,null);});
        tabMenuFileSep=new Separator();tabMenu.Items.Add(tabMenuFileSep);
        tabMenuReveal=TabMenuItem("탐색기에서 보기","tabs.revealInExplorer",delegate(DocumentTab state){if(state!=null)FolderTreeReveal(TabFilePath(state));});
        tabMenuCopy=TabMenuItem("경로 복사","tabs.copyPath",delegate(DocumentTab state){string file=TabFilePath(state);if(file.Length>0)ClipboardRetry.TrySetText(file);});
    }
    DocumentTab TakeTabMenuTarget(){var state=tabMenuTarget;tabMenuTarget=null;return state;}
    void TabMenuClosed(object sender,RoutedEventArgs e){
        int open=tabMenuOpens;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{ReleaseTabMenuTarget(open);}));
    }
    void ReleaseTabMenuTarget(int open){
        if(tabMenu==null||tabMenu.IsOpen||open!=tabMenuOpens)return;
        ClearTabMenuReferences(null);
    }
    void ClearTabMenuReferences(DocumentTab closing){
        if(closing!=null&&!Object.ReferenceEquals(closing,tabMenuTarget)&&(tabMenu==null||closing.Item==null||!Object.ReferenceEquals(closing.Item,tabMenu.PlacementTarget)))return;
        tabMenuTarget=null;
        if(tabMenu!=null){if(tabMenu.IsOpen)tabMenu.IsOpen=false;tabMenu.PlacementTarget=null;}
    }
    void UpdateTabMenu(DocumentTab state){
        BuildTabMenu();
        tabMenuOpens++;
        tabMenuTarget=state;
        foreach(object entry in tabMenu.Items){var item=entry as MenuItem;if(item!=null&&item.Tag is string)item.Header=T((string)item.Tag);}
        int index=documents.IndexOf(state);string file=TabFilePath(state);bool hasFile=file.Length>0;
        bool network=hasFile&&FolderTree.MayUseNetwork(file);
        bool onDisk=hasFile&&!network&&TabFileExists(file);
        if(network)CheckTabMenuFile(state,file,tabMenuOpens);
        tabMenuClose.IsEnabled=index>=0;
        tabMenuOthers.IsEnabled=index>=0&&documents.Count>1;
        tabMenuRight.IsEnabled=index>=0&&index<documents.Count-1;
        tabMenuMove.IsEnabled=CanMoveTabToNewWindow(state);
        tabMenuCompare.IsEnabled=index>=0;
        tabMenuReveal.IsEnabled=onDisk;tabMenuCopy.IsEnabled=hasFile;
        Visibility shown=state!=null?Visibility.Visible:Visibility.Collapsed;
        tabMenuNewSep.Visibility=shown;tabMenuClose.Visibility=shown;tabMenuOthers.Visibility=shown;tabMenuRight.Visibility=shown;tabMenuMove.Visibility=shown;tabMenuCompare.Visibility=shown;
        tabMenuFileSep.Visibility=shown;tabMenuReveal.Visibility=shown;tabMenuCopy.Visibility=shown;
        ApplyMenuSkin(tabMenu);
    }
    static bool TabFileExists(string file){try{return File.Exists(file);}catch(Exception){return false;}}
    async void CheckTabMenuFile(DocumentTab state,string file,int generation){
        await System.Threading.Tasks.Task.Yield();
        bool exists=await System.Threading.Tasks.Task.Run(delegate{return TabFileExists(file);});
        if(!fileOpenClosed&&generation==tabMenuOpens&&tabMenu.IsOpen&&Object.ReferenceEquals(state,tabMenuTarget)&&String.Equals(file,TabFilePath(state),StringComparison.OrdinalIgnoreCase))tabMenuReveal.IsEnabled=exists;
    }
    void ShowTabMenu(DocumentTab state,TabItem item){
        if(!CanRunTabAction()||(item!=null&&(state==null||!documents.Contains(state))))return;
        // This right-click popup takes editor focus; let the current syllable land first.
        CommitCompositionBeforeViewChange();
        if(!CanRunTabAction()||(state!=null&&!documents.Contains(state)))return;
        UpdateTabMenu(state);
        tabMenu.FontFamily=FontFamily;
        tabMenu.PlacementTarget=item!=null?(UIElement)item:documentTabs;tabMenu.Placement=PlacementMode.MousePoint;
        tabMenu.IsOpen=true;
    }
    void CloseOtherTabs(DocumentTab keep,bool rightOnly){
        if(CanRunTabAction())RunAfterEditorComposition("close other tabs",delegate{CloseOtherTabsAfterComposition(keep,rightOnly);});
    }
    void CloseOtherTabsAfterComposition(DocumentTab keep,bool rightOnly){
        if(!CanRunTabAction()||keep==null||!documents.Contains(keep))return;
        int index=documents.IndexOf(keep);
        var targets=new List<DocumentTab>();
        for(int i=0;i<documents.Count;i++){if(i==index||(rightOnly&&i<index))continue;targets.Add(documents[i]);}
        if(targets.Count==0)return;
        if(activeDocument!=null&&targets.Contains(activeDocument)){switchingTabs=true;documentTabs.SelectedItem=keep.Item;switchingTabs=false;SwitchTab(keep);}
        foreach(var state in targets){
            if(!documents.Contains(state))continue;
            if(!CloseTab(state)||!documents.Contains(keep))break;
        }
    }
    void RememberClosedTab(DocumentTab state){
        RememberClosedTab(state.Path,state.ExplicitCodePage,DocumentEncoding.InferredLegacyCodePage(state.ExplicitCodePage,state.Encoding),state.Fingerprint,state.History.SavedNewline);
    }
    void RememberClosedTab(string file,int? explicitCodePage=null,int? inferredCodePage=null,string fingerprint=null,string savedNewline=null){
        if(String.IsNullOrEmpty(file))return;
        if(closeApproved||placementClosed||fileOpenClosed||sessionEnding)return;
        var app=Application.Current;if(app!=null&&app.Dispatcher.HasShutdownStarted)return;
        if(closedTabs==null)closedTabs=new List<ClosedTab>();
        closedTabs.RemoveAll(delegate(ClosedTab entry){return String.Equals(entry.Path,file,StringComparison.OrdinalIgnoreCase);});
        closedTabs.Add(new ClosedTab {Path=file,ExplicitCodePage=explicitCodePage,InferredCodePage=inferredCodePage,Fingerprint=fingerprint,SavedNewline=savedNewline});
        if(closedTabs.Count>ClosedTabLimit)closedTabs.RemoveRange(0,closedTabs.Count-ClosedTabLimit);
    }
    async void ReopenClosedTab(){
        if(closedTabs==null||reopeningClosedTab||!CanRunTabAction())return;
        reopeningClosedTab=true;
        try{
            bool retainedNetworkTab=false;
            for(int index=closedTabs.Count-1;index>=0;index--){
                var entry=closedTabs[index];string file=entry.Path;
                bool network=FolderTree.MayUseNetwork(file);
                bool exists=network?await System.Threading.Tasks.Task.Run(delegate{return TabFileExists(file);}):TabFileExists(file);
                if(fileOpenClosed||placementClosed||!CanRunTabAction())return;
                if(index>=closedTabs.Count||!Object.ReferenceEquals(entry,closedTabs[index]))return;
                if(!exists&&network){retainedNetworkTab=true;continue;}
                if(!exists){closedTabs.RemoveAt(index);continue;}
                if(ActivateOpenFile(file)){closedTabs.Remove(entry);return;}
                var operation=new FileOperation {Name=file,CodePage=entry.ExplicitCodePage,InferredCodePage=entry.InferredCodePage,Fingerprint=entry.Fingerprint,SavedNewline=entry.SavedNewline,Reopen=false};
                if(Program.IsSelfTest&&!entry.ExplicitCodePage.HasValue)LoadFileSynchronously(file,operation:operation);
                else{
                    var completion=new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
                    operation.Completion=completion;EnqueueFileOperation(operation);
                    try{if(!await completion.Task)return;}
                    catch(Exception){return;}
                }
                closedTabs.Remove(entry);
                return;
            }
            if(retainedNetworkTab)ShowStatusNotice(T("파일에 연결할 수 없어 탭을 다시 열지 못했습니다."));
        }finally{reopeningClosedTab=false;}
    }
}
static class TabStripMath {
    internal static int TargetIndex(double[] lefts,double[] widths,int origin,double draggedLeft){
        int count=lefts==null||widths==null?0:Math.Min(lefts.Length,widths.Length);
        if(origin<0||origin>=count)return origin;
        double draggedRight=draggedLeft+widths[origin];
        int target=origin;
        for(int i=origin+1;i<count;i++){if(draggedRight>=lefts[i]+widths[i]/2)target=i;else break;}
        if(target==origin)for(int i=origin-1;i>=0;i--){if(draggedLeft<=lefts[i]+widths[i]/2)target=i;else break;}
        return target;
    }
    internal static double ShiftFor(int index,int origin,int target,double draggedWidth){
        if(index==origin)return 0;
        if(target>origin&&index>origin&&index<=target)return -draggedWidth;
        if(target<origin&&index>=target&&index<origin)return draggedWidth;
        return 0;
    }
    internal static double ClampLeft(double draggedLeft,double[] lefts,double[] widths,int origin){
        int last=lefts.Length-1;if(last<0)return draggedLeft;
        double min=lefts[0],max=lefts[last]+widths[last]-widths[origin];
        return Math.Max(min,Math.Min(max,draggedLeft));
    }
    internal static bool Move<T>(IList<T> list,int from,int to){
        if(list==null||from<0||to<0||from>=list.Count||to>=list.Count||from==to)return false;
        T item=list[from];list.RemoveAt(from);list.Insert(to,item);return true;
    }
    internal static double EdgeStep(double x,double viewWidth,double edge){
        if(viewWidth<=0||edge<=0)return 0;
        if(x<edge)return -Math.Min(30,4+(edge-x)*0.6);
        if(x>viewWidth-edge)return Math.Min(30,4+(x-(viewWidth-edge))*0.6);
        return 0;
    }
}
sealed class TabStripDrag {
    const double EdgeZone=28,TearOutDistance=48;
    readonly MainWindow window;
    readonly TabControl strip;
    readonly Action<int,int> commit;
#if PROBES
    internal Func<IInputElement,Point> Pointer=delegate(IInputElement relative){return Mouse.GetPosition(relative);};
    internal bool SimulateCapture;
    bool simulatedCaptured;
#else
    static Point Pointer(IInputElement relative){return Mouse.GetPosition(relative);}
#endif
    TabTransfer.DragFeedback transferFeedback;
    bool outside;
    TabItem glidingItem;
    TranslateTransform glideShift;
    TabItem pressed;Point pressPoint;double grabOffset,pressScrollOffset;bool armed,dragging;
    Panel panel;ScrollViewer scroll;TabItem[] items;TranslateTransform[] shifts;double[] lefts,widths,shiftTargets;int origin,target;
    DispatcherTimer edgeTimer;
    internal TabStripDrag(MainWindow window,TabControl strip,Action<int,int> commit){this.window=window;this.strip=strip;this.commit=commit;}
#if PROBES
    internal double GrabOffset {get{return grabOffset;}}
    internal double LayoutLeft(int index){return lefts[index];}
    internal bool IsArmed {get{return armed;}}
#endif
    internal bool IsDragging {get{return dragging;}}
    internal int Target {get{return target;}}
    internal static TabItem ItemAt(DependencyObject start,DependencyObject stop,out bool onButton){
        onButton=false;
        for(var node=start;node!=null&&!Object.ReferenceEquals(node,stop);node=ParentOf(node)){
            if(node is ButtonBase)onButton=true;
            var item=node as TabItem;if(item!=null)return item;
        }
        return null;
    }
    static DependencyObject ParentOf(DependencyObject node){
        if(node is Visual||node is System.Windows.Media.Media3D.Visual3D){var parent=VisualTreeHelper.GetParent(node);if(parent!=null)return parent;}
        return LogicalTreeHelper.GetParent(node);
    }
    internal void Press(DependencyObject source){
        if(dragging)return;
        StopAllGlides();Disarm();
        bool onButton;var item=ItemAt(source,strip,out onButton);
        if(item==null||onButton||strip.Items.IndexOf(item)<0)return;
        var pressPanel=VisualTreeHelper.GetParent(item) as Panel;var pressScroll=pressPanel==null?null:ScrollOf(pressPanel,strip);
        pressed=item;pressPoint=Pointer(strip);grabOffset=Pointer(item).X;pressScrollOffset=pressScroll==null?0:pressScroll.HorizontalOffset;armed=true;
    }
    static ScrollViewer ScrollOf(Panel panel,DependencyObject stop){
        for(DependencyObject node=panel;node!=null&&!Object.ReferenceEquals(node,stop);node=VisualTreeHelper.GetParent(node)){var found=node as ScrollViewer;if(found!=null)return found;}
        return null;
    }
    internal bool Move(bool leftPressed){
        if(!armed&&!dragging)return false;
        if(!leftPressed||!window.CanTransferTabs()){Cancel();return false;}
        if(!dragging){
            Point now=Pointer(strip);
            if(Math.Abs(now.X-pressPoint.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(now.Y-pressPoint.Y)<SystemParameters.MinimumVerticalDragDistance)return false;
            if(!Begin()){Finish();return false;}
        }
        Update();
        return dragging;
    }
    internal bool Release(){
        if(!dragging){Disarm();return false;}
        int from=origin,to=target;bool intact=StripUnchanged()&&window.CanTransferTabs();
        if(intact&&
#if PROBES
            !SimulateCapture&&
#endif
            PointerLeftStrip(false)){
            var transfer=transferFeedback;var item=items[origin];
            Finish();transfer.Commit(window,item);return true;
        }
        if(outside&&intact){Finish();return true;}
        TabItem dropped=items!=null&&origin>=0&&origin<items.Length?items[origin]:null;Panel dropPanel=panel;
        double drawnLeft=dropped!=null&&shifts!=null&&shifts[origin]!=null?lefts[origin]+shifts[origin].X:0;
        Finish();
        if(intact&&from!=to&&commit!=null)commit(from,to);
        if(intact)Glide(dropped,dropPanel,drawnLeft);
        return true;
    }
    const double GlideMs=150,SlideMs=200;
    void Glide(TabItem item,Panel inPanel,double drawnLeft){
        if(item==null||inPanel==null||!Object.ReferenceEquals(VisualTreeHelper.GetParent(item),inPanel))return;
        strip.UpdateLayout();
        double from=drawnLeft-item.TranslatePoint(new Point(0,0),inPanel).X;
        if(Math.Abs(from)<0.5)return;
        var shift=new TranslateTransform(from,0);glidingItem=item;glideShift=shift;
        item.RenderTransform=shift;Panel.SetZIndex(item,1);
        var glide=new DoubleAnimation(0,new Duration(TimeSpan.FromMilliseconds(GlideMs))) {EasingFunction=new CubicEase {EasingMode=EasingMode.EaseOut}};
        glide.Completed+=delegate{if(glideShift==shift)ClearGlide();};
        shift.BeginAnimation(TranslateTransform.XProperty,glide);
    }
    void ClearGlide(){
        var item=glidingItem;var shift=glideShift;glidingItem=null;glideShift=null;
        if(shift==null)return;
        shift.BeginAnimation(TranslateTransform.XProperty,null);
        if(Object.ReferenceEquals(item.RenderTransform,shift)){item.ClearValue(UIElement.RenderTransformProperty);item.ClearValue(Panel.ZIndexProperty);}
    }
    internal void StopAllGlides(){if(glidingItem==null)return;ClearGlide();strip.UpdateLayout();}
    internal void Cancel(){if(dragging)Finish();else Disarm();StopAllGlides();}
    internal void CaptureLost(){
        if(!dragging)return;
        if(
#if PROBES
            !SimulateCapture&&
#endif
            Object.ReferenceEquals(Mouse.Captured,strip))return;
        Cancel();
    }
    void Disarm(){armed=false;pressed=null;}
    bool Begin(){
        StopAllGlides();
        int count=strip.Items.Count;origin=strip.Items.IndexOf(pressed);target=origin;
        if(origin<0)return false;
        panel=VisualTreeHelper.GetParent(pressed) as Panel;if(panel==null)return false;
        scroll=ScrollOf(panel,strip);
        if(scroll!=null){scroll.UpdateLayout();grabOffset+=scroll.HorizontalOffset-pressScrollOffset;}
        items=new TabItem[count];lefts=new double[count];widths=new double[count];shiftTargets=new double[count];
        for(int i=0;i<count;i++){
            var item=strip.Items[i] as TabItem;
            if(item==null||!Object.ReferenceEquals(VisualTreeHelper.GetParent(item),panel)||item.ActualWidth<=0)return false;
            items[i]=item;lefts[i]=item.TranslatePoint(new Point(0,0),panel).X;widths[i]=item.ActualWidth;
        }
#if PROBES
        if(SimulateCapture)simulatedCaptured=true;else
#endif
        if(!strip.CaptureMouse())return false;
        dragging=true;
        shifts=new TranslateTransform[count];
        for(int i=0;i<count;i++){shifts[i]=new TranslateTransform();items[i].RenderTransform=shifts[i];}
        Panel.SetZIndex(pressed,1);
        return true;
    }
    void Update(){
        if(!dragging)return;
        if(
#if PROBES
            !SimulateCapture&&
#endif
            PointerLeftStrip(true)){
            if(!outside){
                if(edgeTimer!=null)edgeTimer.Stop();
                for(int i=0;i<shifts.Length;i++){shifts[i].BeginAnimation(TranslateTransform.XProperty,null);shifts[i].X=0;shiftTargets[i]=0;}
                target=origin;outside=true;
            }
            return;
        }
        outside=false;
        double pointerX=Pointer(panel).X;
        double draggedLeft=TabStripMath.ClampLeft(pointerX-grabOffset,lefts,widths,origin);
        shifts[origin].X=draggedLeft-lefts[origin];
        int next=TabStripMath.TargetIndex(lefts,widths,origin,draggedLeft);
        if(next!=target){
            target=next;
            for(int i=0;i<items.Length;i++){
                if(i==origin)continue;
                double to=TabStripMath.ShiftFor(i,origin,target,widths[origin]);
                if(to==shiftTargets[i])continue;
                shiftTargets[i]=to;
                shifts[i].BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(to,new Duration(TimeSpan.FromMilliseconds(SlideMs))) {EasingFunction=new CubicEase {EasingMode=EasingMode.EaseInOut}});
            }
        }
        UpdateEdgeScroll();
    }
    bool PointerLeftStrip(bool show){
        Point point=Pointer(strip);double width=strip.ActualWidth,height=strip.ActualHeight;
        bool far=point.X<=-TearOutDistance||point.X>=width+TearOutDistance||point.Y<=-TearOutDistance||point.Y>=height+TearOutDistance;
        if(transferFeedback==null)transferFeedback=new TabTransfer.DragFeedback();
        return transferFeedback.Update(window,items[origin],point,far,show);
    }
    void UpdateEdgeScroll(){
        if(EdgeStep()==0){if(edgeTimer!=null)edgeTimer.Stop();return;}
        if(edgeTimer==null){edgeTimer=new DispatcherTimer(DispatcherPriority.Input,strip.Dispatcher) {Interval=TimeSpan.FromMilliseconds(30)};edgeTimer.Tick+=delegate{EdgeTick();};}
        if(!edgeTimer.IsEnabled)edgeTimer.Start();
    }
    double EdgeStep(){
        if(scroll==null||scroll.ScrollableWidth<=0.5)return 0;
        double step=TabStripMath.EdgeStep(Pointer(scroll).X,scroll.ViewportWidth,EdgeZone);
        if(step<0&&scroll.HorizontalOffset<=0)return 0;
        if(step>0&&scroll.HorizontalOffset>=scroll.ScrollableWidth)return 0;
        return step;
    }
    internal void EdgeTick(){
        if(!dragging){if(edgeTimer!=null)edgeTimer.Stop();return;}
        double step=EdgeStep();if(step==0){if(edgeTimer!=null)edgeTimer.Stop();return;}
        scroll.ScrollToHorizontalOffset(Math.Max(0,Math.Min(scroll.ScrollableWidth,scroll.HorizontalOffset+step)));
        scroll.UpdateLayout();
        Update();
    }
    void Finish(){
        dragging=false;armed=false;outside=false;
        if(transferFeedback!=null){transferFeedback.Hide();transferFeedback=null;}
        if(edgeTimer!=null)edgeTimer.Stop();
        if(items!=null)for(int i=0;i<items.Length;i++){
            if(shifts!=null&&shifts[i]!=null)shifts[i].BeginAnimation(TranslateTransform.XProperty,null);
            if(items[i]!=null){items[i].ClearValue(UIElement.RenderTransformProperty);items[i].ClearValue(Panel.ZIndexProperty);}
        }
        items=null;shifts=null;lefts=null;widths=null;shiftTargets=null;panel=null;scroll=null;pressed=null;
#if PROBES
        if(simulatedCaptured)simulatedCaptured=false;else
#endif
        if(strip.IsMouseCaptured)strip.ReleaseMouseCapture();
    }
    bool StripUnchanged(){
        if(items==null||strip.Items.Count!=items.Length)return false;
        for(int i=0;i<items.Length;i++)if(!Object.ReferenceEquals(strip.Items[i],items[i]))return false;
        return true;
    }
}
}
