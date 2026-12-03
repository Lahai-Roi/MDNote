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
/* 2.7.0 tab strip: drag to reorder (like Edge/Chrome/Whale), middle click closes, a right-click
   menu, and Ctrl+Shift+T reopens the last closed file tab. The drag is a mouse capture inside the
   strip, never an OLE DragDrop, so it never meets the window's "drop a file to open" handler.
   Nothing here is created before the strip is first pressed or right-clicked. */
public partial class MainWindow {
    TabStripDrag tabStripDrag;
    TabItem tabMiddlePressed;
    ContextMenu tabMenu;Separator tabMenuNewSep,tabMenuFileSep;MenuItem tabMenuNew,tabMenuClose,tabMenuOthers,tabMenuRight,tabMenuReveal,tabMenuCopy;DocumentTab tabMenuTarget;
    // Counts opens of the one reusable tab menu, so the release scheduled by a close never clears the next open's target (BodyContextMenu.cs does the same).
    int tabMenuOpens;
    /* A closed file tab: its path and the code page the user chose with "인코딩 지정해 열기" (null: auto-detect). The
       choice has to travel with the path, or a BOM-less Shift JIS file would reopen as auto-detected text. */
    sealed class ClosedTab {internal string Path;internal int? CodePage;}
    // Closed file tabs, most recent last; created on the first close of a tab with a file.
    List<ClosedTab> closedTabs;
    const int ClosedTabLimit=20;
    /* The hook-up BuildTabs calls. The Esc handler is added here, before Editor.cs adds Keys to the
       same window event, so a drag in progress takes Esc before the find bar or the mode switch. */
    void SetupTabStripInput(){
        /* A double click never arms a drag (only a single press can start one). */
        documentTabs.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){if(args.ClickCount!=1||!CanDragTabs()){if(tabStripDrag!=null)tabStripDrag.Cancel();return;}if(tabStripDrag==null)tabStripDrag=new TabStripDrag(documentTabs,delegate(int from,int to){MoveDocumentTab(from,to);});tabStripDrag.Press(args.OriginalSource as DependencyObject);};
        documentTabs.PreviewMouseMove+=delegate(object sender,MouseEventArgs args){if(tabStripDrag!=null&&tabStripDrag.Move(args.LeftButton==MouseButtonState.Pressed))args.Handled=true;};
        documentTabs.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs args){if(tabStripDrag!=null&&tabStripDrag.Release())args.Handled=true;};
        documentTabs.LostMouseCapture+=delegate{if(tabStripDrag!=null)tabStripDrag.CaptureLost();};
        documentTabs.PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs args){TabStripButtonDown(args);};
        documentTabs.PreviewMouseUp+=delegate(object sender,MouseButtonEventArgs args){TabStripButtonUp(args);};
        PreviewKeyDown+=delegate(object sender,KeyEventArgs args){if(args.Key==Key.Escape&&tabStripDrag!=null&&tabStripDrag.IsDragging){tabStripDrag.Cancel();args.Handled=true;}};
    }
    /* A reorder never runs under a modal prompt or while an open/save holds the document. */
    bool CanDragTabs(){return documents.Count>1&&!IsDocumentDialogOpen&&!documentOperationBusy;}
    /* The one reorder owner: the document list (session save, Ctrl+Tab) and the strip's items move
       together, so their orders can never differ; the active tab stays active and selected. */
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
        /* Taking the TabItem out of the strip drops the keyboard focus it may hold since the press. */
        FocusActiveSource();
        return true;
    }
    void TabStripButtonDown(MouseButtonEventArgs args){
        if(args.ChangedButton!=MouseButton.Middle)return;
        if(tabStripDrag!=null&&tabStripDrag.IsDragging){args.Handled=true;return;}
        bool onButton;tabMiddlePressed=TabStripDrag.ItemAt(args.OriginalSource as DependencyObject,documentTabs,out onButton);
        if(tabMiddlePressed!=null)args.Handled=true;
    }
    /* Middle click closes on release over the same tab (as browsers do); right click opens the
       tab menu for the tab under the pointer, which need not be the active one. Neither starts or
       touches a drag. */
    void TabStripButtonUp(MouseButtonEventArgs args){
        bool onButton;
        if(args.ChangedButton==MouseButton.Middle){
            var pressed=tabMiddlePressed;tabMiddlePressed=null;
            var item=TabStripDrag.ItemAt(args.OriginalSource as DependencyObject,documentTabs,out onButton);
            if(item==null||!Object.ReferenceEquals(item,pressed))return;
            args.Handled=true;
            var state=item.Tag as DocumentTab;if(state!=null&&documents.Contains(state)&&!IsDocumentDialogOpen)CloseTab(state);
            return;
        }
        if(args.ChangedButton!=MouseButton.Right)return;
        if(tabStripDrag!=null&&tabStripDrag.IsDragging){args.Handled=true;return;}
        var target=TabStripDrag.ItemAt(args.OriginalSource as DependencyObject,documentTabs,out onButton);
        /* 12-03 user test ("탭이 없는 그 빈 공간 자체를 클릭했을 때도"): the strip's empty part opens the same menu with 새로 만들기 only. */
        if(target==null){
            if(IsDocumentDialogOpen)return;
            args.Handled=true;
            CommitCompositionBeforeViewChange();
            ShowTabMenu(null,null);
            return;
        }
        var tab=target.Tag as DocumentTab;if(tab==null||!documents.Contains(tab)||IsDocumentDialogOpen)return;
        args.Handled=true;
        /* The window's press handler commits a live IME composition for the left button only; the
           menu takes the keyboard focus from the editor, so the composition goes into the document first. */
        CommitCompositionBeforeViewChange();
        if(!documents.Contains(tab))return;
        ShowTabMenu(tab,target);
    }
    string TabFilePath(DocumentTab state){if(state==null)return "";string file=Object.ReferenceEquals(state,activeDocument)?path:state.Path;return file??"";}
    MenuItem TabMenuItem(string key,Action click){var item=new MenuItem {Header=T(key),Tag=key};item.Click+=delegate{click();};tabMenu.Items.Add(item);return item;}
    void BuildTabMenu(){
        if(tabMenu!=null)return;
        tabMenu=new ContextMenu();
        tabMenu.Closed+=TabMenuClosed;
        /* 12-03 user test ("탭 줄에서 우클릭하면 새로만들기"): first, on a tab and on the strip's empty part (the 파일 menu's NewFile). */
        tabMenuNew=TabMenuItem("새로 만들기",delegate{TakeTabMenuTarget();if(!IsDocumentDialogOpen)NewFile();});tabMenuNew.InputGestureText="Ctrl+N";
        tabMenuNewSep=new Separator();tabMenu.Items.Add(tabMenuNewSep);
        tabMenuClose=TabMenuItem("닫기",delegate{var state=TakeTabMenuTarget();if(state!=null&&documents.Contains(state))CloseTab(state);});
        tabMenuOthers=TabMenuItem("다른 탭 모두 닫기",delegate{CloseOtherTabs(TakeTabMenuTarget(),false);});
        tabMenuRight=TabMenuItem("오른쪽 탭 닫기",delegate{CloseOtherTabs(TakeTabMenuTarget(),true);});
        tabMenuFileSep=new Separator();tabMenu.Items.Add(tabMenuFileSep);
        tabMenuReveal=TabMenuItem("탐색기에서 보기",delegate{var state=TakeTabMenuTarget();if(state!=null&&documents.Contains(state))FolderTreeReveal(TabFilePath(state));});
        /* The Win32 clipboard writer (HANDOFF: never WPF Clipboard.SetText, which stalls with Win+V history on). */
        tabMenuCopy=TabMenuItem("경로 복사",delegate{var state=TakeTabMenuTarget();if(state==null||!documents.Contains(state))return;string file=TabFilePath(state);if(file.Length>0)ClipboardRetry.TrySetText(file);});
    }
    DocumentTab TakeTabMenuTarget(){var state=tabMenuTarget;tabMenuTarget=null;return state;}
    /* The popup closed (an item, Esc, a click elsewhere): drop what this open pointed at, so the reused menu holds no
       closed tab's DocumentTab or TabItem. An item's Click is raised after the menu has hidden (MenuItem queues it at
       Render priority), so the release waits below that; an open in between (the count moved, or the menu is up again)
       keeps its own target. */
    void TabMenuClosed(object sender,RoutedEventArgs e){
        int open=tabMenuOpens;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{ReleaseTabMenuTarget(open);}));
    }
    void ReleaseTabMenuTarget(int open){
        if(tabMenu==null||tabMenu.IsOpen||open!=tabMenuOpens)return;
        ClearTabMenuReferences(null);
    }
    /* The one release of the tab menu's references: the tab it was opened on and the TabItem it is placed against.
       closing: a tab going away (only its own references go; ReleaseTabSurfaces calls this), null for all (the popup
       closed, or the window closed). */
    void ClearTabMenuReferences(DocumentTab closing){
        if(closing!=null&&!Object.ReferenceEquals(closing,tabMenuTarget)&&(tabMenu==null||closing.Item==null||!Object.ReferenceEquals(closing.Item,tabMenu.PlacementTarget)))return;
        tabMenuTarget=null;
        if(tabMenu!=null){if(tabMenu.IsOpen)tabMenu.IsOpen=false;tabMenu.PlacementTarget=null;}
    }
    /* The menu is built once and lives outside the window tree (Localization's pass never reaches
       it), so every opening re-reads the captions in the current language and the item states for
       the tab it was opened on. */
    void UpdateTabMenu(DocumentTab state){
        BuildTabMenu();
        tabMenuOpens++;
        tabMenuTarget=state;
        foreach(object entry in tabMenu.Items){var item=entry as MenuItem;if(item!=null&&item.Tag is string)item.Header=T((string)item.Tag);}
        int index=documents.IndexOf(state);string file=TabFilePath(state);bool hasFile=file.Length>0;
        bool onDisk=false;if(hasFile){try{onDisk=File.Exists(file);}catch(Exception){onDisk=false;}}
        tabMenuClose.IsEnabled=index>=0;
        tabMenuOthers.IsEnabled=index>=0&&documents.Count>1;
        tabMenuRight.IsEnabled=index>=0&&index<documents.Count-1;
        /* Explorer can only select a file that is still there; the path is worth copying either way. */
        tabMenuReveal.IsEnabled=onDisk;tabMenuCopy.IsEnabled=hasFile;
        /* Opened on the empty strip (state null): only 새로 만들기. */
        Visibility shown=state!=null?Visibility.Visible:Visibility.Collapsed;
        tabMenuNewSep.Visibility=shown;tabMenuClose.Visibility=shown;tabMenuOthers.Visibility=shown;tabMenuRight.Visibility=shown;
        tabMenuFileSep.Visibility=shown;tabMenuReveal.Visibility=shown;tabMenuCopy.Visibility=shown;
    }
    void ShowTabMenu(DocumentTab state,TabItem item){
        UpdateTabMenu(state);
        tabMenu.FontFamily=FontFamily;
        tabMenu.PlacementTarget=item!=null?(UIElement)item:documentTabs;tabMenu.Placement=PlacementMode.MousePoint;
        tabMenu.IsOpen=true;
    }
    /* "다른 탭 모두 닫기" / "오른쪽 탭 닫기": one tab at a time through CloseTab, so an unsaved tab still
       asks; Cancel on any prompt (or a failed save) stops the rest. CloseTab is void, so a tab that is
       not closed (false) ends the loop. When the active tab is one of those to close,
       the kept tab comes forward first so each close returns to it. */
    void CloseOtherTabs(DocumentTab keep,bool rightOnly){
        if(keep==null||!documents.Contains(keep)||IsDocumentDialogOpen)return;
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
    /* CloseTab's own record of a closed tab: every close path (×, Ctrl+W, middle click, the menu)
       lands there. A window that is closing, or a Windows shutdown, records nothing. */
    void RememberClosedTab(string file){RememberClosedTab(file,null);}
    /* codePage: the tab's explicit code page (DocumentTab.ExplicitCodePage, captured by CaptureTab before this runs), null for an auto-detected file. */
    void RememberClosedTab(string file,int? codePage){
        if(String.IsNullOrEmpty(file))return;
        if(closeApproved||placementClosed||fileOpenClosed||sessionEnding)return;
        var app=Application.Current;if(app!=null&&app.Dispatcher.HasShutdownStarted)return;
        if(closedTabs==null)closedTabs=new List<ClosedTab>();
        closedTabs.RemoveAll(delegate(ClosedTab entry){return String.Equals(entry.Path,file,StringComparison.OrdinalIgnoreCase);});
        closedTabs.Add(new ClosedTab {Path=file,CodePage=codePage});
        if(closedTabs.Count>ClosedTabLimit)closedTabs.RemoveRange(0,closedTabs.Count-ClosedTabLimit);
    }
    /* Ctrl+Shift+T (Editor.cs Keys): the most recently closed file that still exists. A file that is
       already open only brings its tab forward; a missing one is dropped and the next is tried, so
       LoadFile never answers with "file not found". A file closed with an explicit encoding reopens
       through the encoding-aware open (the "인코딩 지정해 열기" queue), which also hands a file another window
       holds to that window; without one it reopens as LoadFile always did. */
    void ReopenClosedTab(){
        if(closedTabs==null||IsDocumentDialogOpen)return;
        while(closedTabs.Count>0){
            var entry=closedTabs[closedTabs.Count-1];closedTabs.RemoveAt(closedTabs.Count-1);
            string file=entry.Path;
            bool exists;try{exists=File.Exists(file);}catch(Exception){exists=false;}
            if(!exists)continue;
            if(ActivateOpenFile(file))return;
            if(entry.CodePage.HasValue){EnqueueFileOperation(new FileOperation {Name=file,CodePage=entry.CodePage});return;}
            LoadFile(file);
            return;
        }
    }
}
/* Pure strip arithmetic over the tabs' layout slots (left edge and width in the items panel, before
   any drag transform). Tabs differ in width, so a slot is decided by the POINTER: the dragged tab takes
   a neighbour's slot once the pointer passes that neighbour's midpoint (as browsers do). The tab's own
   width and where it was grabbed play no part, so any tab can reach the first and the last slot with the
   pointer at the strip's end, however wide it is and wherever it is held. */
static class TabStripMath {
    /* The index the dragged tab would hold after the drop (its final index in the list). draggedLeft is the
       dragged tab's left as drawn (ClampLeft, the items panel's coordinates, scroll offset included).
       12-03 user test ("엣지처럼 드래그한 탭이 다른 탭의 절반쯤 가면 순서가 바뀌게"): a neighbour is passed once the
       dragged tab's leading edge covers half of it (its right edge moving right, its left edge moving left), so
       tabs of one width swap after half a tab. Fully right the clamped right edge is the last tab's end, fully
       left the left edge is the first tab's start, so both end slots stay reachable. */
    internal static int TargetIndex(double[] lefts,double[] widths,int origin,double draggedLeft){
        int count=lefts==null||widths==null?0:Math.Min(lefts.Length,widths.Length);
        if(origin<0||origin>=count)return origin;
        double draggedRight=draggedLeft+widths[origin];
        int target=origin;
        for(int i=origin+1;i<count;i++){if(draggedRight>=lefts[i]+widths[i]/2)target=i;else break;}
        if(target==origin)for(int i=origin-1;i>=0;i--){if(draggedLeft<=lefts[i]+widths[i]/2)target=i;else break;}
        return target;
    }
    /* How far a tab that is not dragged moves aside so the target slot opens. */
    internal static double ShiftFor(int index,int origin,int target,double draggedWidth){
        if(index==origin)return 0;
        if(target>origin&&index>origin&&index<=target)return -draggedWidth;
        if(target<origin&&index>=target&&index<origin)return draggedWidth;
        return 0;
    }
    /* Keeps the dragged tab between the first slot and the last one. */
    internal static double ClampLeft(double draggedLeft,double[] lefts,double[] widths,int origin){
        int last=lefts.Length-1;if(last<0)return draggedLeft;
        double min=lefts[0],max=lefts[last]+widths[last]-widths[origin];
        return Math.Max(min,Math.Min(max,draggedLeft));
    }
    /* Moves one entry so it ends at index `to`; false (and no change) for a drop on itself or a bad index. */
    internal static bool Move<T>(IList<T> list,int from,int to){
        if(list==null||from<0||to<0||from>=list.Count||to>=list.Count||from==to)return false;
        T item=list[from];list.RemoveAt(from);list.Insert(to,item);return true;
    }
    /* Pixels per tick to scroll an overflowing strip while the pointer is near (or past) one of its
       ends: faster the further in, capped; 0 in the middle. */
    internal static double EdgeStep(double x,double viewWidth,double edge){
        if(viewWidth<=0||edge<=0)return 0;
        if(x<edge)return -Math.Min(30,4+(edge-x)*0.6);
        if(x>viewWidth-edge)return Math.Min(30,4+(x-(viewWidth-edge))*0.6);
        return 0;
    }
}
/* The drag state machine for one window's tab strip. A left press on a tab (not on its ×) only arms
   it: the TabItem still selects on the same press, and a release without movement is a plain click.
   Past the system drag distance the strip takes the mouse capture, the pressed tab follows the
   pointer (TranslateTransform) and the others slide aside (SlideMs) to show the target slot. Release
   commits the move through the window's MoveDocumentTab; Esc, a lost capture or a strip that changed
   under the drag puts every tab back. */
sealed class TabStripDrag {
    const double EdgeZone=28,TearOutDistance=48;
    readonly TabControl strip;
    readonly Action<int,int> commit;
    /* Where the pointer is relative to an element; the probe swaps in a synthetic pointer. */
    internal Func<IInputElement,Point> Pointer=delegate(IInputElement relative){return Mouse.GetPosition(relative);};
    /* The probe drives the machine without taking the real mouse (the user may be using the PC). */
    internal bool SimulateCapture;
    /* Tear-out hook (not used in 2.7.0): asked while dragging once the pointer is well above or below
       the strip; true ends the drag here with no reorder so another owner (a new window, another
       window's strip) can take the tab. */
    internal Func<TabItem,Point,bool> PointerLeftStrip;
    /* grabOffset: where the pointer held the tab (tab-local X) at the press; pressScrollOffset: the strip's
       scroll offset then. Selecting a clipped tab scrolls it into view between the press and the drag start. */
    TabItem pressed;Point pressPoint;double grabOffset,pressScrollOffset;bool armed,dragging,simulatedCaptured;
    Panel panel;ScrollViewer scroll;TabItem[] items;TranslateTransform[] shifts;double[] lefts,widths,shiftTargets;int origin,target;
    DispatcherTimer edgeTimer;
    internal TabStripDrag(TabControl strip,Action<int,int> commit){this.strip=strip;this.commit=commit;}
    internal bool IsArmed {get{return armed;}}
    internal bool IsDragging {get{return dragging;}}
    internal int Target {get{return target;}}
    /* The tab a pointer event came from, and whether it came through a button inside the tab (×). */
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
        Disarm();
        bool onButton;var item=ItemAt(source,strip,out onButton);
        if(item==null||onButton||strip.Items.IndexOf(item)<0)return;
        var pressPanel=VisualTreeHelper.GetParent(item) as Panel;var pressScroll=pressPanel==null?null:ScrollOf(pressPanel,strip);
        pressed=item;pressPoint=Pointer(strip);grabOffset=Pointer(item).X;pressScrollOffset=pressScroll==null?0:pressScroll.HorizontalOffset;armed=true;
    }
    static ScrollViewer ScrollOf(Panel panel,DependencyObject stop){
        for(DependencyObject node=panel;node!=null&&!Object.ReferenceEquals(node,stop);node=VisualTreeHelper.GetParent(node)){var found=node as ScrollViewer;if(found!=null)return found;}
        return null;
    }
    /* True while the move belongs to a drag (the caller marks the event handled). */
    internal bool Move(bool leftPressed){
        if(!armed&&!dragging)return false;
        if(!leftPressed){Cancel();return false;}
        if(!dragging){
            Point now=Pointer(strip);
            if(Math.Abs(now.X-pressPoint.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(now.Y-pressPoint.Y)<SystemParameters.MinimumVerticalDragDistance)return false;
            if(!Begin()){Finish();return false;}
        }
        Update();
        return dragging;
    }
    /* True when the release ended a drag; a plain click returns false and stays untouched. */
    internal bool Release(){
        if(!dragging){Disarm();return false;}
        int from=origin,to=target;bool intact=StripUnchanged();
        /* 12-03 user test ("스프링처럼 튕기는 게 심하다 … 엣지 탭 바꿀 때 애니메이션처럼"): the dropped tab used to jump from
           the pointer to its slot at once. Like Edge, it now glides there from where it was drawn (GlideMs, ease-out). */
        TabItem dropped=items!=null&&origin>=0&&origin<items.Length?items[origin]:null;Panel dropPanel=panel;
        double drawnLeft=dropped!=null&&shifts!=null&&shifts[origin]!=null?lefts[origin]+shifts[origin].X:0;
        Finish();
        if(intact&&from!=to&&commit!=null)commit(from,to);
        if(intact)Glide(dropped,dropPanel,drawnLeft);
        return true;
    }
    /* SlideMs: 12-03 user "자리가 바뀌는 속도가 너무 빨라 이즈인아웃? 그 느낌으로" — 100 ms ease-out became 200 ms ease-in-out. */
    const double GlideMs=150,SlideMs=200;
    void Glide(TabItem item,Panel inPanel,double drawnLeft){
        if(item==null||inPanel==null||!Object.ReferenceEquals(VisualTreeHelper.GetParent(item),inPanel))return;
        strip.UpdateLayout();
        double from=drawnLeft-item.TranslatePoint(new Point(0,0),inPanel).X;
        if(Math.Abs(from)<0.5)return;
        var shift=new TranslateTransform(from,0);item.RenderTransform=shift;Panel.SetZIndex(item,1);
        var glide=new DoubleAnimation(0,new Duration(TimeSpan.FromMilliseconds(GlideMs))) {EasingFunction=new CubicEase {EasingMode=EasingMode.EaseOut}};
        /* A drag that starts on it meanwhile has replaced the transform; leave that one alone. */
        glide.Completed+=delegate{if(Object.ReferenceEquals(item.RenderTransform,shift)){shift.BeginAnimation(TranslateTransform.XProperty,null);item.ClearValue(UIElement.RenderTransformProperty);item.ClearValue(Panel.ZIndexProperty);}};
        shift.BeginAnimation(TranslateTransform.XProperty,glide);
    }
    internal void Cancel(){if(dragging)Finish();else Disarm();}
    internal void CaptureLost(){
        if(!dragging)return;
        if(!SimulateCapture&&Object.ReferenceEquals(Mouse.Captured,strip))return;
        Cancel();
    }
    void Disarm(){armed=false;pressed=null;}
    bool Begin(){
        int count=strip.Items.Count;origin=strip.Items.IndexOf(pressed);target=origin;
        if(count<2||origin<0)return false;
        panel=VisualTreeHelper.GetParent(pressed) as Panel;if(panel==null)return false;
        scroll=ScrollOf(panel,strip);
        /* The press selected the tab, and a partly clipped tab is scrolled into view by that selection: the
           pointer now holds the tab that much further along, so the grab point moves with the scroll. */
        if(scroll!=null){scroll.UpdateLayout();grabOffset+=scroll.HorizontalOffset-pressScrollOffset;}
        items=new TabItem[count];lefts=new double[count];widths=new double[count];shiftTargets=new double[count];
        for(int i=0;i<count;i++){
            var item=strip.Items[i] as TabItem;
            if(item==null||!Object.ReferenceEquals(VisualTreeHelper.GetParent(item),panel)||item.ActualWidth<=0)return false;
            items[i]=item;lefts[i]=item.TranslatePoint(new Point(0,0),panel).X;widths[i]=item.ActualWidth;
        }
        if(SimulateCapture)simulatedCaptured=true;else if(!strip.CaptureMouse())return false;
        dragging=true;
        shifts=new TranslateTransform[count];
        for(int i=0;i<count;i++){shifts[i]=new TranslateTransform();items[i].RenderTransform=shifts[i];}
        Panel.SetZIndex(pressed,1);
        return true;
    }
    void Update(){
        if(!dragging)return;
        /* The slot comes from the dragged tab as drawn (its leading edge against each neighbour's midpoint,
           TargetIndex). The drawing is kept inside the strip, so the first and last slots stay reachable for any
           width or grab point (round 2: a centre rule had left a wide tab held off-centre short of the ends). */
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
        if(PointerLeftStrip!=null){Point inStrip=Pointer(strip);if((inStrip.Y<-TearOutDistance||inStrip.Y>strip.ActualHeight+TearOutDistance)&&PointerLeftStrip(items[origin],inStrip))Cancel();}
    }
    /* An overflowing strip advances on its own while the pointer stays near an end; each tick moves
       the view and re-runs the slot pass, so the dragged tab keeps following the pointer. */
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
        dragging=false;armed=false;
        if(edgeTimer!=null)edgeTimer.Stop();
        if(items!=null)for(int i=0;i<items.Length;i++){
            if(shifts!=null&&shifts[i]!=null)shifts[i].BeginAnimation(TranslateTransform.XProperty,null);
            if(items[i]!=null){items[i].ClearValue(UIElement.RenderTransformProperty);items[i].ClearValue(Panel.ZIndexProperty);}
        }
        items=null;shifts=null;lefts=null;widths=null;shiftTargets=null;panel=null;scroll=null;pressed=null;
        if(simulatedCaptured)simulatedCaptured=false;else if(strip.IsMouseCaptured)strip.ReleaseMouseCapture();
    }
    bool StripUnchanged(){
        if(items==null||strip.Items.Count!=items.Length)return false;
        for(int i=0;i<items.Length;i++)if(!Object.ReferenceEquals(strip.Items[i],items[i]))return false;
        return true;
    }
}
}
