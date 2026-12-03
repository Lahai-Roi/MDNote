using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MDNote {
/* Probe seams for TabDragProbe (test build only): index-based, so the probe never names the private
   DocumentTab type. */
public partial class MainWindow {
    internal static int VerifyTabDrag(string folder){return TabDragProbe.Run(folder);}
    internal string ProbeTabId(int index){return documents[index].RecoveryId;}
    internal int ProbeActiveTabIndex {get{return documents.IndexOf(activeDocument);}}
    internal bool ProbeStripMatches(){if(documentTabs.Items.Count!=documents.Count)return false;for(int i=0;i<documents.Count;i++)if(!Object.ReferenceEquals(documentTabs.Items[i],documents[i].Item))return false;return activeDocument!=null&&Object.ReferenceEquals(documentTabs.SelectedItem,activeDocument.Item);}
    internal void ProbeNewTab(){CreateTab();}
    internal void ProbeActivateTab(int index){var state=documents[index];switchingTabs=true;documentTabs.SelectedItem=state.Item;switchingTabs=false;SwitchTab(state);}
    internal bool ProbeCloseTab(int index){return CloseTab(documents[index]);}
    internal void ProbeCloseOthers(int index,bool rightOnly){CloseOtherTabs(documents[index],rightOnly);}
    internal string ProbeTabPath(int index){return TabFilePath(documents[index]);}
    internal List<string> ProbeClosedTabs(){var paths=new List<string>();if(closedTabs!=null)foreach(var entry in closedTabs)paths.Add(entry.Path);return paths;}
    /* The explicit code page kept with closed-stack entry `index` (0 = oldest); 0 for an auto-detected entry or a bad index. */
    internal int ProbeClosedTabCodePage(int index){if(closedTabs==null||index<0||index>=closedTabs.Count)return 0;int? codePage=closedTabs[index].CodePage;return codePage.HasValue?codePage.Value:0;}
    internal void ProbeClearClosedTabs(){closedTabs=null;}
    internal void ProbeRememberClosed(string file){RememberClosedTab(file);}
    internal void ProbeRememberClosed(string file,int codePage){RememberClosedTab(file,codePage);}
    /* The explicit code page of an open tab (the live field for the active one, as CaptureTab reads it); 0 = none. */
    internal int ProbeTabCodePage(int index){var state=documents[index];int? codePage=Object.ReferenceEquals(state,activeDocument)?explicitCodePage:state.ExplicitCodePage;return codePage.HasValue?codePage.Value:0;}
    internal string ProbeActiveBodyText {get{return source==null||source.Document==null?"":source.Document.Text;}}
    internal bool ProbeOperationBusy {get{return documentOperationBusy;}}
    /* The tab menu's references without a popup: hold = what ShowTabMenu leaves (the target and the TabItem it is placed against). */
    internal void ProbeTabMenuHold(int index){UpdateTabMenu(documents[index]);tabMenu.PlacementTarget=documents[index].Item;}
    internal int ProbeTabMenuTargetIndex {get{return tabMenuTarget==null?-1:documents.IndexOf(tabMenuTarget);}}
    internal int ProbeTabMenuPlacementIndex {get{if(tabMenu==null||tabMenu.PlacementTarget==null)return -1;for(int i=0;i<documents.Count;i++)if(Object.ReferenceEquals(documents[i].Item,tabMenu.PlacementTarget))return i;return -2;}}
    /* The popup's Closed event without opening a popup (an offscreen window cannot show one reliably). */
    internal void ProbeTabMenuRaiseClosed(){if(tabMenu!=null)tabMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent,tabMenu));}
    internal void ProbeClearTabMenuReferences(int index){ClearTabMenuReferences(index<0?null:documents[index]);}
    internal void ProbeReopen(){ReopenClosedTab();}
    internal TabControl ProbeTabStrip {get{return documentTabs;}}
    internal TabItem ProbeTabItem(int index){return documents[index].Item;}
    internal TabStripDrag ProbeTabDrag(){if(tabStripDrag==null)tabStripDrag=new TabStripDrag(documentTabs,delegate(int from,int to){MoveDocumentTab(from,to);});return tabStripDrag;}
    /* 12-03: the visible, enabled item captions of the tab menu opened on tab index, or on the empty strip (index -1). */
    internal string ProbeTabMenuShown(int index){UpdateTabMenu(index<0?null:documents[index]);tabMenuTarget=null;var text=new System.Text.StringBuilder();foreach(object entry in tabMenu.Items){var item=entry as MenuItem;if(item!=null&&item.Visibility==Visibility.Visible&&item.IsEnabled)text.Append((string)item.Tag).Append("|");}return text.ToString();}
    internal void ProbeTabMenuNewClick(){UpdateTabMenu(null);tabMenuNew.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,tabMenuNew));}
    internal bool[] ProbeTabMenuStates(int index){UpdateTabMenu(documents[index]);tabMenuTarget=null;return new[]{tabMenuClose.IsEnabled,tabMenuOthers.IsEnabled,tabMenuRight.IsEnabled,tabMenuReveal.IsEnabled,tabMenuCopy.IsEnabled};}
    internal Queue<SaveChoice> ProbeSaveQueue {get{return queuedSaveChoices;}}
    internal void ProbeType(string value){source.TextArea.PerformTextInput(value);FlushDocumentChanges();}
    internal bool ProbeActiveDirty {get{return HasUnsavedChanges;}}
}
// --tab-drag-probe <folder>: tab reorder math, the window's reorder (documents and strip in one
// order, active tab kept), the drag state machine on a synthetic pointer (no real mouse, no capture),
// middle click, the tab menu states, "close others / to the right" with a cancelled prompt, and the
// Ctrl+Shift+T closed-tab stack. Offscreen windows only; no clipboard, no Explorer, fixtures under
// <folder>\fixtures. Report <folder>\tab-drag-probe.txt plus tab-drag-probe-PASS.txt / -FAIL.txt.
static class TabDragProbe {
    static bool all=true;
    static readonly StringBuilder report=new StringBuilder();
    static Point fake;
    static void Check(string name,bool ok,string detail){report.Append(ok?"PASS ":"FAIL ").Append(name);if(!String.IsNullOrEmpty(detail))report.Append(": ").Append(detail);report.Append('\n');if(!ok)all=false;}
    static void Note(string text){report.Append("INFO ").Append(text).Append('\n');}
    static string N(double value){return value.ToString("0.##",CultureInfo.InvariantCulture);}
    static void Pump(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));Dispatcher.PushFrame(frame);}
    static void PumpFor(int milliseconds){var watch=Stopwatch.StartNew();while(watch.ElapsedMilliseconds<milliseconds){Pump();Thread.Sleep(10);}}

    internal static int Run(string outDir){
        string folder=Path.GetFullPath(outDir);Directory.CreateDirectory(folder);
        string pass=Path.Combine(folder,"tab-drag-probe-PASS.txt"),fail=Path.Combine(folder,"tab-drag-probe-FAIL.txt");
        report.Append("# TabDragProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o",CultureInfo.InvariantCulture)).Append('\n');
        int exit=0;var total=Stopwatch.StartNew();MainWindow window=null;
        try{
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            MathChecks();
            string fixtures=Path.Combine(folder,"fixtures");Directory.CreateDirectory(fixtures);
            var files=new List<string>();
            foreach(string name in new[]{"alpha","bravo","charlie","delta"}){string file=Path.Combine(fixtures,name+".md");File.WriteAllText(file,"# "+name+"\n\nbody\n",new UTF8Encoding(false));files.Add(file);}
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Width=620,Height=420,Left=-20000,Top=-20000};
            window.Show();window.UpdateLayout();Pump();
            /* Guard choices: a clean close never asks, so these stay queued; a prompt nobody expected
               takes one (Cancel, harmless) and the count shows it instead of a modal wait. */
            Arm(window);
            foreach(string file in files)window.LoadFile(file);
            window.UpdateLayout();Pump();
            Check("four file tabs open",window.OpenDocumentCount==4,"count="+window.OpenDocumentCount);
            ReorderChecks(window);
            DragChecks(window);
            ExtremeSlotChecks(window);
            OffCentreSlotChecks(window);
            ScrolledGrabChecks(window);
            EdgeChecks(window);
            MiddleClickAndMenuChecks(window,fixtures);
            TabMenuReleaseChecks(window);
            ClosedStackChecks(window,files,fixtures);
            CloseOthersChecks(window);
            Check("no unexpected save prompt",window.ProbeSaveQueue.Count==3,"guard choices left="+window.ProbeSaveQueue.Count);
        }catch(Exception ex){exit=1;all=false;report.Append("FAIL probe exception: ").Append(ex).Append('\n');}
        finally{
            if(window!=null){try{window.ProbeSaveQueue.Clear();for(int i=0;i<8;i++)window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);window.Close();}catch(Exception){}}
        }
        Note("probe time "+total.ElapsedMilliseconds+" ms");
        report.Append("\n").Append(all?"RESULT PASS":"RESULT FAIL").Append('\n');
        string text=report.ToString();
        File.WriteAllText(Path.Combine(folder,"tab-drag-probe.txt"),text,new UTF8Encoding(false));
        File.WriteAllText(all&&exit==0?pass:fail,text,new UTF8Encoding(false));
        return all&&exit==0?0:1;
    }
    static void Arm(MainWindow window){window.ProbeSaveQueue.Clear();for(int i=0;i<3;i++)window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Cancel);}
    static string Order(MainWindow window){var parts=new List<string>();for(int i=0;i<window.OpenDocumentCount;i++){string file=window.ProbeTabPath(i);parts.Add(file.Length==0?"(new)":Path.GetFileNameWithoutExtension(file));}return String.Join(",",parts.ToArray());}
    static List<string> Ids(MainWindow window){var ids=new List<string>();for(int i=0;i<window.OpenDocumentCount;i++)ids.Add(window.ProbeTabId(i));return ids;}
    static bool SameIds(List<string> a,List<string> b){if(a.Count!=b.Count)return false;for(int i=0;i<a.Count;i++)if(a[i]!=b[i])return false;return true;}
    static string Join(List<int> list){var parts=new List<string>();foreach(int value in list)parts.Add(value.ToString(CultureInfo.InvariantCulture));return String.Join(",",parts.ToArray());}
    static UIElement TabLabel(MainWindow window,int index){return (UIElement)((StackPanel)window.ProbeTabItem(index).Header).Children[0];}
    static UIElement CloseButton(MainWindow window,int index){return (UIElement)((StackPanel)window.ProbeTabItem(index).Header).Children[1];}
    static Point Centre(MainWindow window,int index){var item=window.ProbeTabItem(index);return item.TranslatePoint(new Point(item.ActualWidth/2,item.ActualHeight/2),window.ProbeTabStrip);}
    /* A drop glides into its slot (TabStripDrag.Glide, 150 ms on the render clock), so wait for that to land (at most 3 s). */
    static bool Untransformed(MainWindow window){var wait=Stopwatch.StartNew();while(!UntransformedNow(window)&&wait.ElapsedMilliseconds<3000)PumpFor(30);return UntransformedNow(window);}
    static bool UntransformedNow(MainWindow window){for(int i=0;i<window.OpenDocumentCount;i++){var item=window.ProbeTabItem(i);if(item.ReadLocalValue(UIElement.RenderTransformProperty)!=DependencyProperty.UnsetValue||item.ReadLocalValue(Panel.ZIndexProperty)!=DependencyProperty.UnsetValue)return false;}return true;}
    static ScrollViewer FindScroll(DependencyObject root){var scroll=root as ScrollViewer;if(scroll!=null)return scroll;int count=root==null?0:VisualTreeHelper.GetChildrenCount(root);for(int i=0;i<count;i++){var found=FindScroll(VisualTreeHelper.GetChild(root,i));if(found!=null)return found;}return null;}
    static bool RaiseKey(MainWindow window,Key key){var presentation=PresentationSource.FromVisual(window);if(presentation==null)return false;var args=new KeyEventArgs(Keyboard.PrimaryDevice,presentation,0,key) {RoutedEvent=Keyboard.PreviewKeyDownEvent};window.RaiseEvent(args);return args.Handled;}
    static void RaiseMiddle(UIElement downOn,UIElement upOn){
        downOn.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Middle) {RoutedEvent=Mouse.PreviewMouseDownEvent});
        upOn.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Middle) {RoutedEvent=Mouse.PreviewMouseUpEvent});
    }
    static void Reset(MainWindow window){var scroll=FindScroll(window.ProbeTabStrip);if(scroll!=null)scroll.ScrollToHorizontalOffset(0);window.UpdateLayout();Pump();}

    static void MathChecks(){
        var list=new List<int> {0,1,2,3};
        Check("math move 0->2",TabStripMath.Move(list,0,2)&&Join(list)=="1,2,0,3",Join(list));
        list=new List<int> {0,1,2,3};
        Check("math move 3->0",TabStripMath.Move(list,3,0)&&Join(list)=="3,0,1,2",Join(list));
        list=new List<int> {0,1,2,3};
        Check("math drop on itself is no change",!TabStripMath.Move(list,1,1)&&Join(list)=="0,1,2,3",Join(list));
        Check("math bad index is no change",!TabStripMath.Move(list,-1,2)&&!TabStripMath.Move(list,0,4)&&Join(list)=="0,1,2,3",Join(list));
        double[] lefts={0,100,150,300},widths={100,50,150,80};
        /* 12-03: the slot is decided by the dragged tab's leading edge against each neighbour's midpoint (midpoints here:
           50, 125, 225, 340); the second argument is the dragged tab's left as drawn. */
        Check("math slot stays until the edge reaches a neighbour midpoint",TabStripMath.TargetIndex(lefts,widths,0,20)==0&&TabStripMath.TargetIndex(lefts,widths,0,24)==0,"");
        Check("math slot passes one narrow neighbour (right edge 130 past 125)",TabStripMath.TargetIndex(lefts,widths,0,30)==1,"t="+TabStripMath.TargetIndex(lefts,widths,0,30));
        Check("math slot passes two neighbours of different widths",TabStripMath.TargetIndex(lefts,widths,0,130)==2,"t="+TabStripMath.TargetIndex(lefts,widths,0,130));
        Check("math slot leftwards one (left edge 220 before 225)",TabStripMath.TargetIndex(lefts,widths,3,220)==2,"t="+TabStripMath.TargetIndex(lefts,widths,3,220));
        Check("math slot leftwards to the first",TabStripMath.TargetIndex(lefts,widths,3,40)==0,"t="+TabStripMath.TargetIndex(lefts,widths,3,40));
        double[] even={0,100,200,300},evenW={100,100,100,100};
        Check("math equal tabs swap after half a tab, not before",TabStripMath.TargetIndex(even,evenW,0,49)==0&&TabStripMath.TargetIndex(even,evenW,0,50)==1&&TabStripMath.TargetIndex(even,evenW,2,151)==2&&TabStripMath.TargetIndex(even,evenW,2,150)==1,"");
        Check("math no move, no slot change",TabStripMath.TargetIndex(lefts,widths,1,100)==1&&TabStripMath.TargetIndex(lefts,widths,3,300)==3,"");
        /* Off-centre grabs (round 2): a wide tab held near its left end (10 px in) or near its right end (30 px short of it)
           with the pointer at the strip's end. The clamped drawing puts its edge at the strip's end, which passes every midpoint. */
        double[] wideLast={0,40,80,120},wideLastW={40,40,40,180};
        double clampedLast=TabStripMath.ClampLeft(2-10,wideLast,wideLastW,3);
        Check("math wide last tab: the drawing is clamped to the strip",clampedLast==0,N(clampedLast));
        Check("math wide last tab held 10 px in, pointer at x=2, reaches the first slot",TabStripMath.TargetIndex(wideLast,wideLastW,3,clampedLast)==0,"t="+TabStripMath.TargetIndex(wideLast,wideLastW,3,clampedLast));
        double[] wideFirst={0,180,220,260},wideFirstW={180,40,40,40};
        double clampedFirst=TabStripMath.ClampLeft(300-150,wideFirst,wideFirstW,0);
        Check("math wide first tab: the drawing is clamped to the strip",clampedFirst==120&&TabStripMath.ClampLeft(120,wideFirst,wideFirstW,0)==120,N(clampedFirst));
        Check("math wide first tab held 30 px short of its end, pointer at the strip end (300), reaches the last slot",TabStripMath.TargetIndex(wideFirst,wideFirstW,0,clampedFirst)==3,"t="+TabStripMath.TargetIndex(wideFirst,wideFirstW,0,clampedFirst));
        Check("math shift right drag",TabStripMath.ShiftFor(1,0,2,100)==-100&&TabStripMath.ShiftFor(2,0,2,100)==-100&&TabStripMath.ShiftFor(3,0,2,100)==0&&TabStripMath.ShiftFor(0,0,2,100)==0,"");
        Check("math shift left drag",TabStripMath.ShiftFor(1,3,1,80)==80&&TabStripMath.ShiftFor(2,3,1,80)==80&&TabStripMath.ShiftFor(0,3,1,80)==0,"");
        Check("math clamp",TabStripMath.ClampLeft(-50,lefts,widths,0)==0&&TabStripMath.ClampLeft(1000,lefts,widths,0)==280,N(TabStripMath.ClampLeft(1000,lefts,widths,0)));
        Check("math edge step",TabStripMath.EdgeStep(300,600,28)==0&&TabStripMath.EdgeStep(5,600,28)<0&&TabStripMath.EdgeStep(595,600,28)>0&&TabStripMath.EdgeStep(5000,600,28)==30&&TabStripMath.EdgeStep(-5000,600,28)==-30&&TabStripMath.EdgeStep(10,0,28)==0,"");
    }
    static void ReorderChecks(MainWindow window){
        window.ProbeActivateTab(1);string active=window.ProbeTabId(1);
        Check("reorder 0->2",window.MoveDocumentTab(0,2)&&Order(window)=="bravo,charlie,alpha,delta",Order(window));
        Check("reorder keeps the active tab",window.ProbeActiveTabIndex>=0&&window.ProbeTabId(window.ProbeActiveTabIndex)==active,"active="+window.ProbeActiveTabIndex);
        Check("reorder: strip order = document (session) order, selection = active",window.ProbeStripMatches(),"");
        Check("reorder 3->0",window.MoveDocumentTab(3,0)&&Order(window)=="delta,bravo,charlie,alpha",Order(window));
        Check("reorder 3->0 keeps the active tab and strip",window.ProbeTabId(window.ProbeActiveTabIndex)==active&&window.ProbeStripMatches(),"");
        Check("reorder drop on itself is no change",!window.MoveDocumentTab(2,2)&&Order(window)=="delta,bravo,charlie,alpha",Order(window));
        Check("reorder bad index is refused",!window.MoveDocumentTab(0,9)&&!window.MoveDocumentTab(-1,0)&&Order(window)=="delta,bravo,charlie,alpha",Order(window));
        window.MoveDocumentTab(3,0);window.MoveDocumentTab(1,3);
        Check("reorder restored",Order(window)=="alpha,bravo,charlie,delta"&&window.ProbeStripMatches(),Order(window));
    }
    /* The state machine on a synthetic pointer: `fake` is a point in strip coordinates, converted
       to whatever element the machine asks about. SimulateCapture keeps the real mouse untouched. */
    static TabStripDrag SyntheticDrag(MainWindow window){
        var strip=window.ProbeTabStrip;var drag=window.ProbeTabDrag();drag.SimulateCapture=true;
        drag.Pointer=delegate(IInputElement relative){var element=relative as UIElement;return element==null||Object.ReferenceEquals(element,strip)?fake:strip.TranslatePoint(fake,element);};
        return drag;
    }
    static void BeginDragTo(MainWindow window,TabStripDrag drag,int from,int over){
        Reset(window);
        Point slot=Centre(window,over);fake=Centre(window,from);drag.Press(TabLabel(window,from));
        fake=new Point(slot.X+(over>from?5:over<from?-5:12),fake.Y);drag.Move(true);
    }
    static void DragChecks(MainWindow window){
        var drag=SyntheticDrag(window);string order=Order(window);
        string active=window.ProbeTabId(window.ProbeActiveTabIndex);
        Reset(window);
        fake=Centre(window,0);drag.Press(TabLabel(window,0));
        Check("drag: a press on a tab arms",drag.IsArmed,"");
        bool moved=drag.Move(true);bool released=drag.Release();
        Check("drag: a plain click is no drag and no reorder",!moved&&!released&&!drag.IsDragging&&!drag.IsArmed&&Order(window)==order,Order(window));
        fake=Centre(window,0);drag.Press(TabLabel(window,0));fake=new Point(fake.X+1,fake.Y);
        Check("drag: below the system drag distance nothing starts",!drag.Move(true)&&!drag.IsDragging,"");
        drag.Cancel();
        BeginDragTo(window,drag,0,2);
        Check("drag: past the distance the drag starts on the slot",drag.IsDragging&&drag.Target==2,"target="+drag.Target);
        var follow=window.ProbeTabItem(0).RenderTransform as TranslateTransform;
        Check("drag: the pressed tab follows the pointer",follow!=null&&follow.X>0,follow==null?"no transform":N(follow.X));
        var aside=window.ProbeTabItem(1).RenderTransform as TranslateTransform;double width0=window.ProbeTabItem(0).ActualWidth;
        /* The slide is a 120 ms animation on the render clock; an offscreen window can get few render ticks (the same build
           measured -73 of -99 after a fixed 260 ms), so wait for it to land (at most 3 s) instead of reading it at a fixed time. */
        var slideWait=Stopwatch.StartNew();
        while(slideWait.ElapsedMilliseconds<3000&&(aside==null||Math.Abs(aside.X+width0)>=1)){PumpFor(30);aside=window.ProbeTabItem(1).RenderTransform as TranslateTransform;}
        Check("drag: a passed tab slides aside by the dragged width",aside!=null&&Math.Abs(aside.X+width0)<1,aside==null?"no transform":N(aside.X)+" vs -"+N(width0));
        Check("drag: release reorders",drag.Release()&&Order(window)=="bravo,charlie,alpha,delta",Order(window));
        var glide=window.ProbeTabItem(2).RenderTransform as TranslateTransform;
        Check("drag: the dropped tab glides into its slot",glide!=null&&Math.Abs(glide.X)>=0.5,glide==null?"no transform":N(glide.X));
        Check("drag: release clears every transform",Untransformed(window),"");
        Check("drag: active tab and strip kept",window.ProbeTabId(window.ProbeActiveTabIndex)==active&&window.ProbeStripMatches(),"");
        window.MoveDocumentTab(2,0);order=Order(window);
        BeginDragTo(window,drag,0,2);bool started=drag.IsDragging;bool escaped=RaiseKey(window,Key.Escape);
        Check("drag: Esc cancels",started&&escaped&&!drag.IsDragging&&Order(window)==order&&Untransformed(window),"started="+started+" handled="+escaped+" "+Order(window));
        BeginDragTo(window,drag,0,2);started=drag.IsDragging;drag.CaptureLost();
        Check("drag: a lost capture cancels",started&&!drag.IsDragging&&Order(window)==order&&Untransformed(window),Order(window));
        BeginDragTo(window,drag,0,2);started=drag.IsDragging;drag.Move(false);
        Check("drag: a button released elsewhere cancels",started&&!drag.IsDragging&&Order(window)==order,Order(window));
        BeginDragTo(window,drag,1,1);started=drag.IsDragging;int self=drag.Target;
        Check("drag: drop on its own slot is no change",started&&self==1&&drag.Release()&&Order(window)==order,"target="+self+" "+Order(window));
        Reset(window);fake=Centre(window,0);drag.Press(CloseButton(window,0));
        Check("drag: a press on the tab's x never arms",!drag.IsArmed,"");
        BeginDragTo(window,drag,0,2);started=drag.IsDragging;window.ProbeNewTab();drag.Release();
        Check("drag: a strip that changed under the drag is not reordered",started&&Order(window)==order+",(new)"&&Untransformed(window),Order(window));
        window.ProbeCloseTab(window.OpenDocumentCount-1);
        Check("drag: back to four tabs",Order(window)==order&&window.ProbeStripMatches(),Order(window));
    }
    /* A tab label made long (the tab widens to its 180 px cap) or short ("x"), by the tab's position now. */
    static void SetTabLabels(MainWindow window,int wide){
        for(int i=0;i<window.OpenDocumentCount;i++){var block=TabLabel(window,i) as TextBlock;if(block!=null)block.Text=i==wide?new string('W',30):"x";}
        window.UpdateLayout();Pump();
    }
    /* Presses tab `from`, moves the pointer fully past the strip's right (or left) end and releases; returns the
       slot the drag chose (-1 when no drag began). */
    static int DragFully(MainWindow window,TabStripDrag drag,int from,bool right){
        Reset(window);var strip=window.ProbeTabStrip;
        fake=Centre(window,from);drag.Press(TabLabel(window,from));
        fake=new Point(right?strip.ActualWidth-2:2,fake.Y);drag.Move(true);
        int slot=drag.IsDragging?drag.Target:-1;
        drag.Release();
        return slot;
    }
    /* Tabs of unequal width, dragged all the way to either end (Sol #2): the slot must follow the pointer,
       not the strip-clamped drawing, or a tab wider than the end tab could never pass it. */
    static void ExtremeSlotChecks(MainWindow window){
        var drag=SyntheticDrag(window);string order=Order(window);
        var saved=new List<string>();for(int i=0;i<window.OpenDocumentCount;i++){var block=TabLabel(window,i) as TextBlock;saved.Add(block==null?"":block.Text);}
        try{
            SetTabLabels(window,0);
            Check("extreme: tabs differ in width",window.ProbeTabItem(0).ActualWidth>2*window.ProbeTabItem(1).ActualWidth,N(window.ProbeTabItem(0).ActualWidth)+" vs "+N(window.ProbeTabItem(1).ActualWidth));
            int slot=DragFully(window,drag,0,true);
            Check("extreme: a wide first tab dragged fully right becomes last",slot==3&&Order(window)=="bravo,charlie,delta,alpha"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            SetTabLabels(window,3);
            slot=DragFully(window,drag,3,false);
            Check("extreme: a wide last tab dragged fully left becomes first",slot==0&&Order(window)=="alpha,bravo,charlie,delta"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            SetTabLabels(window,0);
            slot=DragFully(window,drag,3,false);
            Check("extreme: a short last tab dragged fully left becomes first (wide first tab)",slot==0&&Order(window)=="delta,alpha,bravo,charlie"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            SetTabLabels(window,1);
            slot=DragFully(window,drag,0,true);
            Check("extreme: a short first tab dragged fully right becomes last (wide tab among them)",slot==3&&Order(window)=="alpha,bravo,charlie,delta"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            SetTabLabels(window,3);
            slot=DragFully(window,drag,0,true);
            Check("extreme: a short first tab dragged fully right becomes last (wide end tab)",slot==3&&Order(window)=="bravo,charlie,delta,alpha"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            window.MoveDocumentTab(3,0);
            Check("extreme: back to the start order, nothing left transformed",Order(window)==order&&Untransformed(window),Order(window));
        }finally{
            for(int i=0;i<saved.Count&&i<window.OpenDocumentCount;i++){var block=TabLabel(window,i) as TextBlock;if(block!=null)block.Text=saved[i];}
            window.UpdateLayout();Pump();
        }
    }
    /* Presses tab `from` at grabX (tab-local, pixels), moves the pointer to targetX (strip coordinates) and releases;
       returns the slot the drag chose (-1 when no drag began). */
    static int DragGrabbed(MainWindow window,TabStripDrag drag,int from,double grabX,double targetX){
        Reset(window);var strip=window.ProbeTabStrip;var item=window.ProbeTabItem(from);
        fake=item.TranslatePoint(new Point(grabX,item.ActualHeight/2),strip);drag.Press(TabLabel(window,from));
        fake=new Point(targetX,fake.Y);drag.Move(true);
        int slot=drag.IsDragging?drag.Target:-1;
        drag.Release();
        return slot;
    }
    /* Round 2 (Neon #1 / Sol #2): a wide tab held off-centre. The pointer stops at the end of the tabs (the strip or
       monitor edge), and the slot must follow the pointer, not the tab's centre. */
    static void OffCentreSlotChecks(MainWindow window){
        var drag=SyntheticDrag(window);string order=Order(window);
        var saved=new List<string>();for(int i=0;i<window.OpenDocumentCount;i++){var block=TabLabel(window,i) as TextBlock;saved.Add(block==null?"":block.Text);}
        try{
            int last=window.OpenDocumentCount-1;
            SetTabLabels(window,last);Reset(window);
            double firstEdge=window.ProbeTabItem(0).TranslatePoint(new Point(2,10),window.ProbeTabStrip).X;
            double wideWidth=window.ProbeTabItem(last).ActualWidth;
            Check("off-centre: the wide last tab is wider than the others",wideWidth>2*window.ProbeTabItem(0).ActualWidth,N(wideWidth)+" vs "+N(window.ProbeTabItem(0).ActualWidth));
            int slot=DragGrabbed(window,drag,last,10,firstEdge);
            Check("off-centre: a wide last tab held 10 px in, dragged to the first tab's edge, becomes first",slot==0&&Order(window)=="delta,alpha,bravo,charlie"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            SetTabLabels(window,0);Reset(window);
            var lastItem=window.ProbeTabItem(last);
            double lastEdge=lastItem.TranslatePoint(new Point(lastItem.ActualWidth-2,10),window.ProbeTabStrip).X;
            wideWidth=window.ProbeTabItem(0).ActualWidth;
            slot=DragGrabbed(window,drag,0,wideWidth-30,lastEdge);
            Check("off-centre: a wide first tab held 30 px short of its end, dragged to the last tab's edge, becomes last",slot==last&&Order(window)=="alpha,bravo,charlie,delta"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            SetTabLabels(window,1);Reset(window);
            firstEdge=window.ProbeTabItem(0).TranslatePoint(new Point(2,10),window.ProbeTabStrip).X;
            slot=DragGrabbed(window,drag,1,10,firstEdge);
            Check("off-centre: a wide middle tab held 10 px in reaches the first slot",slot==0&&Order(window)=="bravo,alpha,charlie,delta"&&window.ProbeStripMatches(),"slot="+slot+" "+Order(window));
            window.MoveDocumentTab(1,0);
            Check("off-centre: back to the start order, nothing left transformed",Order(window)==order&&Untransformed(window),Order(window));
        }finally{
            for(int i=0;i<saved.Count&&i<window.OpenDocumentCount;i++){var block=TabLabel(window,i) as TextBlock;if(block!=null)block.Text=saved[i];}
            window.UpdateLayout();Pump();
        }
    }
    /* A drag that starts on a partly clipped tab whose selection scrolled the strip between the press and the
       first move (Neon #6): the tab must stay where the pointer holds it (tab-local pointer X unchanged within 1 px)
       instead of jumping by the scroll distance. The scroll is applied by hand, as BringIntoView would. */
    static void ScrolledGrabChecks(MainWindow window){
        var strip=window.ProbeTabStrip;var drag=SyntheticDrag(window);
        for(int i=0;i<8;i++)window.ProbeNewTab();
        window.UpdateLayout();Pump();Reset(window);
        var scroll=FindScroll(strip);
        /* Deterministic setup: an inactive tab whose middle lies past the viewport's right edge when the strip is at
           offset 0 is brought to a scroll offset that puts that edge exactly at its middle (half in, half out). Tab
           positions are read in the items panel (content coordinates, independent of the scroll offset). */
        int clipped=-1;double setOffset=0;string detail="no scroller";
        if(scroll!=null&&scroll.ScrollableWidth>0.5){
            double view=scroll.ViewportWidth;detail="scrollable="+N(scroll.ScrollableWidth)+" viewport="+N(view);
            for(int i=0;i<window.OpenDocumentCount&&clipped<0;i++){
                if(i==window.ProbeActiveTabIndex)continue;
                var candidate=window.ProbeTabItem(i);var itemsPanel=VisualTreeHelper.GetParent(candidate) as Panel;if(itemsPanel==null)continue;
                double left=candidate.TranslatePoint(new Point(0,0),itemsPanel).X,middle=left+candidate.ActualWidth/2;
                double offset=middle-view;
                if(candidate.ActualWidth>56&&offset>=0&&offset<=scroll.ScrollableWidth){clipped=i;setOffset=offset;}
            }
            if(clipped>=0){scroll.ScrollToHorizontalOffset(setOffset);scroll.UpdateLayout();Pump();}
        }
        if(clipped>=0){
            var probeItem=window.ProbeTabItem(clipped);var probePanel=VisualTreeHelper.GetParent(probeItem) as Panel;
            double left=probeItem.TranslatePoint(new Point(0,0),probePanel).X,viewRight=scroll.HorizontalOffset+scroll.ViewportWidth;
            if(!(left<viewRight-24&&left+probeItem.ActualWidth>viewRight+4))clipped=-1;
            detail="tab "+N(left)+".."+N(left+probeItem.ActualWidth)+" view "+N(scroll.HorizontalOffset)+".."+N(viewRight);
        }
        Check("scrolled grab: a partly clipped tab exists in the overflowing strip",clipped>=0,detail);
        if(clipped>=0){
            var tab=window.ProbeTabItem(clipped);
            fake=tab.TranslatePoint(new Point(8,tab.ActualHeight/2),strip);
            drag.Press(TabLabel(window,clipped));
            double offsetBefore=scroll.HorizontalOffset;
            double nudge=offsetBefore+30<=scroll.ScrollableWidth?30:-30;
            scroll.ScrollToHorizontalOffset(Math.Max(0,Math.Min(scroll.ScrollableWidth,offsetBefore+nudge)));scroll.UpdateLayout();Pump();
            double moved=scroll.HorizontalOffset-offsetBefore;
            Check("scrolled grab: the strip scrolled between the press and the move",Math.Abs(moved)>=1,N(offsetBefore)+" -> "+N(scroll.HorizontalOffset));
            /* Pointer-in-tab is measured in the items panel: pointer X minus (the tab's layout left, taken before the
               drag, plus its drag shift). TranslatePoint to the tab does not reliably include the RenderTransform. */
            var tabPanel=VisualTreeHelper.GetParent(tab) as Panel;
            double layoutLeft=tab.TranslatePoint(new Point(0,0),tabPanel).X;
            double heldBefore=strip.TranslatePoint(fake,tabPanel).X-layoutLeft;
            fake=new Point(fake.X+6,fake.Y);
            drag.Move(true);
            var followed=tab.RenderTransform as TranslateTransform;
            double heldAfter=strip.TranslatePoint(fake,tabPanel).X-(layoutLeft+(followed==null?0:followed.X));
            Check("scrolled grab: the drag began on the clipped tab",drag.IsDragging&&followed!=null,"dragging="+drag.IsDragging+" armed="+drag.IsArmed+" transform="+(followed==null?"none":N(followed.X)));
            Check("scrolled grab: the dragged tab stays under the pointer at drag start",drag.IsDragging&&Math.Abs(heldAfter-heldBefore)<=1,"held "+N(heldBefore)+" -> "+N(heldAfter)+" (scrolled "+N(moved)+", shift "+(followed==null?"none":N(followed.X))+", offset now "+N(scroll.HorizontalOffset)+")");
            drag.Cancel();
        }
        for(int i=0;i<8;i++)window.ProbeCloseTab(window.OpenDocumentCount-1);
        Reset(window);
        Check("scrolled grab: back to four tabs",window.OpenDocumentCount==4&&Untransformed(window)&&window.ProbeStripMatches(),"count="+window.OpenDocumentCount);
    }
    static void EdgeChecks(MainWindow window){
        var strip=window.ProbeTabStrip;var drag=SyntheticDrag(window);
        for(int i=0;i<8;i++)window.ProbeNewTab();
        window.UpdateLayout();Pump();Reset(window);
        var scroll=FindScroll(strip);
        Check("edge: strip scroller found",scroll!=null,"");
        if(scroll!=null&&scroll.ScrollableWidth>0.5){
            var ids=Ids(window);
            fake=Centre(window,0);drag.Press(TabLabel(window,0));fake=new Point(strip.ActualWidth-8,fake.Y);drag.Move(true);
            int targetBefore=drag.Target;double offsetBefore=scroll.HorizontalOffset;
            for(int i=0;i<6;i++)drag.EdgeTick();
            Check("edge: dragging at the right end advances the strip",drag.IsDragging&&scroll.HorizontalOffset>offsetBefore+1,N(offsetBefore)+" -> "+N(scroll.HorizontalOffset)+" of "+N(scroll.ScrollableWidth));
            Check("edge: the slot follows the advance",drag.Target>=targetBefore&&drag.Target>0,targetBefore+" -> "+drag.Target);
            drag.Cancel();
            Check("edge: cancel keeps the order",SameIds(ids,Ids(window))&&Untransformed(window),"");
            /* Round 2: once the scrolling is used up the end slot is reachable with the pointer still in the edge zone
               (the last tick scrolls to the end and re-runs the slot pass). */
            Reset(window);int count=window.OpenDocumentCount;
            fake=Centre(window,0);drag.Press(TabLabel(window,0));fake=new Point(strip.ActualWidth-8,fake.Y);drag.Move(true);
            for(int i=0;i<3000&&scroll.HorizontalOffset<scroll.ScrollableWidth-0.5;i++)drag.EdgeTick();
            Check("edge: the strip scrolled to its end",scroll.HorizontalOffset>=scroll.ScrollableWidth-1,N(scroll.HorizontalOffset)+" of "+N(scroll.ScrollableWidth));
            Check("edge: with scrolling exhausted the first tab reaches the last slot",drag.IsDragging&&drag.Target==count-1,"target="+drag.Target+" of "+count);
            drag.Cancel();
            scroll.ScrollToHorizontalOffset(scroll.ScrollableWidth);scroll.UpdateLayout();Pump();
            fake=Centre(window,count-1);drag.Press(TabLabel(window,count-1));fake=new Point(8,fake.Y);drag.Move(true);
            for(int i=0;i<3000&&scroll.HorizontalOffset>0.5;i++)drag.EdgeTick();
            Check("edge: the strip scrolled back to its start",scroll.HorizontalOffset<=1,N(scroll.HorizontalOffset)+" of "+N(scroll.ScrollableWidth));
            Check("edge: with scrolling exhausted the last tab reaches the first slot",drag.IsDragging&&drag.Target==0,"target="+drag.Target);
            drag.Cancel();
            Check("edge: cancel after the long drags keeps the order",SameIds(ids,Ids(window))&&Untransformed(window),"");
        }else Check("edge: strip overflows with 12 tabs",false,scroll==null?"no scroller":"scrollable="+N(scroll.ScrollableWidth));
        for(int i=0;i<8;i++)window.ProbeCloseTab(window.OpenDocumentCount-1);
        Reset(window);
        Check("edge: untitled closes are not recorded",window.OpenDocumentCount==4&&window.ProbeClosedTabs().Count==0,"count="+window.OpenDocumentCount+" closed="+window.ProbeClosedTabs().Count);
    }
    static void MiddleClickAndMenuChecks(MainWindow window,string fixtures){
        bool[] first=window.ProbeTabMenuStates(0);
        Check("menu: a file tab has every item",first[0]&&first[1]&&first[2]&&first[3]&&first[4],"");
        bool[] last=window.ProbeTabMenuStates(3);
        Check("menu: the last tab has no 'close to the right'",last[0]&&last[1]&&!last[2]&&last[3]&&last[4],"");
        Check("menu: a tab offers 새로 만들기 first",window.ProbeTabMenuShown(0).StartsWith("새로 만들기|닫기|"),window.ProbeTabMenuShown(0));
        Check("menu: the empty strip offers 새로 만들기 only",window.ProbeTabMenuShown(-1)=="새로 만들기|",window.ProbeTabMenuShown(-1));
        int before=window.OpenDocumentCount;window.ProbeTabMenuNewClick();
        Check("menu: 새로 만들기 opens a new tab",window.OpenDocumentCount==before+1,"count="+window.OpenDocumentCount);
        window.ProbeCloseTab(window.OpenDocumentCount-1);
        window.ProbeNewTab();
        bool[] blank=window.ProbeTabMenuStates(window.OpenDocumentCount-1);
        Check("menu: an untitled tab has no Explorer / copy path",blank[0]&&blank[1]&&!blank[2]&&!blank[3]&&!blank[4],"");
        window.ProbeCloseTab(window.OpenDocumentCount-1);
        RaiseMiddle(TabLabel(window,0),TabLabel(window,1));
        Check("middle: press and release on different tabs closes nothing",window.OpenDocumentCount==4,"count="+window.OpenDocumentCount);
        string charlie=window.ProbeTabPath(2);
        RaiseMiddle(TabLabel(window,2),TabLabel(window,2));
        var closed=window.ProbeClosedTabs();
        Check("middle: a middle click closes that tab",window.OpenDocumentCount==3&&Order(window)=="alpha,bravo,delta",Order(window));
        Check("middle: the close is recorded for Ctrl+Shift+T",closed.Count==1&&String.Equals(closed[0],charlie,StringComparison.OrdinalIgnoreCase),String.Join("|",closed.ToArray()));
    }
    /* Round 2 (Neon #3): the one reusable menu must not keep a closed tab's DocumentTab or TabItem. A popup cannot be
       shown reliably in an offscreen window, so the references are held the way ShowTabMenu leaves them and the popup's
       Closed event is raised by hand. The ReleaseTabSurfaces and window Closed lines are the orchestrator's (Workspace.cs,
       InteractionLayout.cs), so the "closing a tab clears it" check also proves those two call sites are in. */
    static void TabMenuReleaseChecks(MainWindow window){
        int before=window.OpenDocumentCount;
        window.ProbeTabMenuHold(0);
        Check("menu refs: held after an open",window.ProbeTabMenuTargetIndex==0&&window.ProbeTabMenuPlacementIndex==0,"target="+window.ProbeTabMenuTargetIndex+" placement="+window.ProbeTabMenuPlacementIndex);
        window.ProbeTabMenuRaiseClosed();
        Check("menu refs: not cleared before the item's Click can run (Background priority)",window.ProbeTabMenuTargetIndex==0,"target="+window.ProbeTabMenuTargetIndex);
        Pump();
        Check("menu refs: a dismissed menu releases its target and placement tab",window.ProbeTabMenuTargetIndex==-1&&window.ProbeTabMenuPlacementIndex==-1,"target="+window.ProbeTabMenuTargetIndex+" placement="+window.ProbeTabMenuPlacementIndex);
        window.ProbeTabMenuHold(0);window.ProbeTabMenuRaiseClosed();window.ProbeTabMenuHold(1);
        Pump();
        Check("menu refs: a late release never clears the next open",window.ProbeTabMenuTargetIndex==1&&window.ProbeTabMenuPlacementIndex==1,"target="+window.ProbeTabMenuTargetIndex+" placement="+window.ProbeTabMenuPlacementIndex);
        window.ProbeClearTabMenuReferences(0);
        Check("menu refs: closing another tab keeps this open's references",window.ProbeTabMenuTargetIndex==1&&window.ProbeTabMenuPlacementIndex==1,"target="+window.ProbeTabMenuTargetIndex);
        window.ProbeNewTab();int blank=window.OpenDocumentCount-1;
        window.ProbeTabMenuHold(blank);
        bool closed=window.ProbeCloseTab(blank);
        Check("menu refs: closing the tab the menu was opened on clears both references",closed&&window.ProbeTabMenuTargetIndex==-1&&window.ProbeTabMenuPlacementIndex==-1,"closed="+closed+" target="+window.ProbeTabMenuTargetIndex+" placement="+window.ProbeTabMenuPlacementIndex);
        window.ProbeNewTab();blank=window.OpenDocumentCount-1;
        window.ProbeTabMenuHold(0);window.ProbeClearTabMenuReferences(blank);
        Check("menu refs: closing an unrelated tab (not the target, not the placement tab) clears nothing",window.ProbeTabMenuTargetIndex==0&&window.ProbeTabMenuPlacementIndex==0,"target="+window.ProbeTabMenuTargetIndex);
        window.ProbeCloseTab(blank);
        window.ProbeClearTabMenuReferences(-1);
        Check("menu refs: the window release (null) clears everything",window.ProbeTabMenuTargetIndex==-1&&window.ProbeTabMenuPlacementIndex==-1&&window.OpenDocumentCount==before,"count="+window.OpenDocumentCount);
    }
    static void ClosedStackChecks(MainWindow window,List<string> files,string fixtures){
        window.ProbeReopen();
        Check("reopen: the last closed file comes back",window.OpenDocumentCount==4&&window.ContainsFile(files[2])&&window.ProbeClosedTabs().Count==0,Order(window));
        window.ProbeRememberClosed(files[0]);window.ProbeReopen();
        Check("reopen: an already open file only comes forward",window.OpenDocumentCount==4&&String.Equals(window.ProbeTabPath(window.ProbeActiveTabIndex),files[0],StringComparison.OrdinalIgnoreCase)&&window.ProbeClosedTabs().Count==0,"active="+window.ProbeTabPath(window.ProbeActiveTabIndex));
        int delta=-1;for(int i=0;i<window.OpenDocumentCount;i++)if(String.Equals(window.ProbeTabPath(i),files[3],StringComparison.OrdinalIgnoreCase))delta=i;
        window.ProbeCloseTab(delta);
        string missing=Path.Combine(fixtures,"never-created-"+Guid.NewGuid().ToString("N")+".md");
        window.ProbeRememberClosed(missing);
        window.ProbeReopen();
        Check("reopen: a missing file is skipped for the next one",window.OpenDocumentCount==4&&window.ContainsFile(files[3])&&window.ProbeClosedTabs().Count==0,Order(window)+" closed="+window.ProbeClosedTabs().Count);
        for(int i=0;i<25;i++)window.ProbeRememberClosed(Path.Combine(fixtures,"gone-"+i.ToString(CultureInfo.InvariantCulture)+".md"));
        var stack=window.ProbeClosedTabs();
        Check("stack: at most 20, newest last",stack.Count==20&&stack[19].EndsWith("gone-24.md",StringComparison.Ordinal)&&stack[0].EndsWith("gone-5.md",StringComparison.Ordinal),"count="+stack.Count);
        window.ProbeRememberClosed(Path.Combine(fixtures,"gone-10.md"));stack=window.ProbeClosedTabs();
        Check("stack: a repeated path moves to the top once",stack.Count==20&&stack[19].EndsWith("gone-10.md",StringComparison.Ordinal),"count="+stack.Count);
        window.ProbeReopen();
        Check("reopen: only missing files left opens nothing and drains them",window.OpenDocumentCount==4&&window.ProbeClosedTabs().Count==0,"count="+window.OpenDocumentCount);
        ExplicitEncodingReopenChecks(window,fixtures);
    }
    /* Round 2 (Sol #3): a file opened with "인코딩 지정해 열기" comes back through the encoding-aware open, not through
       auto-detect. The fixture is Shift JIS without a BOM (written from \u escapes so this file stays ASCII). */
    static void ExplicitEncodingReopenChecks(MainWindow window,string fixtures){
        string sjis=Path.Combine(fixtures,"sjis-bomless.md");
        string japanese="日本語のテスト";
        File.WriteAllBytes(sjis,Encoding.GetEncoding(932).GetBytes("# "+japanese+"\n\n"+japanese+"\n"));
        window.ProbeClearClosedTabs();
        window.ProbeRememberClosed(sjis,932);
        Check("explicit encoding: the closed stack keeps the code page with the path",window.ProbeClosedTabs().Count==1&&window.ProbeClosedTabCodePage(0)==932,"cp="+window.ProbeClosedTabCodePage(0));
        window.ProbeRememberClosed(sjis);
        Check("explicit encoding: a repeated path replaces the entry (an auto-detected one has no code page)",window.ProbeClosedTabs().Count==1&&window.ProbeClosedTabCodePage(0)==0,"cp="+window.ProbeClosedTabCodePage(0));
        window.ProbeRememberClosed(sjis,932);
        window.ProbeReopen();
        /* The explicit open is queued (the same FileOperation "인코딩 지정해 열기" queues), so wait for it to land. */
        var wait=Stopwatch.StartNew();
        while(wait.ElapsedMilliseconds<10000&&(!window.ContainsFile(sjis)||window.ProbeOperationBusy||window.OpenDocumentCount<5))PumpFor(30);
        int at=window.ProbeActiveTabIndex;
        Check("explicit encoding: Ctrl+Shift+T reopens the file in a new tab",window.OpenDocumentCount==5&&String.Equals(window.ProbeTabPath(at),sjis,StringComparison.OrdinalIgnoreCase)&&window.ProbeClosedTabs().Count==0,"count="+window.OpenDocumentCount+" active="+window.ProbeTabPath(at));
        Check("explicit encoding: the reopened tab holds the explicit code page",window.ProbeTabCodePage(at)==932,"cp="+window.ProbeTabCodePage(at));
        Check("explicit encoding: the text is decoded as Shift JIS, not guessed",window.ProbeActiveBodyText.IndexOf(japanese,StringComparison.Ordinal)>=0,"head="+window.ProbeActiveBodyText.Substring(0,Math.Min(20,window.ProbeActiveBodyText.Length)).Replace("\n","|"));
        window.ProbeActivateTab(0);window.ProbeRememberClosed(sjis,932);window.ProbeReopen();
        Check("explicit encoding: a file that is already open only comes forward (no second tab)",window.OpenDocumentCount==5&&!window.ProbeOperationBusy&&String.Equals(window.ProbeTabPath(window.ProbeActiveTabIndex),sjis,StringComparison.OrdinalIgnoreCase)&&window.ProbeClosedTabs().Count==0,"count="+window.OpenDocumentCount+" active="+window.ProbeTabPath(window.ProbeActiveTabIndex));
        at=window.ProbeActiveTabIndex;
        window.ProbeCloseTab(at);
        Check("explicit encoding: closing that tab records its code page again (CloseTab passes ExplicitCodePage)",window.OpenDocumentCount==4&&window.ProbeClosedTabs().Count==1&&window.ProbeClosedTabCodePage(0)==932,"count="+window.OpenDocumentCount+" cp="+window.ProbeClosedTabCodePage(0));
        window.ProbeClearClosedTabs();
        string missing=Path.Combine(fixtures,"never-created-sjis-"+Guid.NewGuid().ToString("N")+".md");
        window.ProbeRememberClosed(missing,932);
        window.ProbeReopen();
        Check("explicit encoding: a missing file with a code page is skipped like any other",window.OpenDocumentCount==4&&window.ProbeClosedTabs().Count==0&&!window.ProbeOperationBusy,"count="+window.OpenDocumentCount);
    }
    static void CloseOthersChecks(MainWindow window){
        for(int i=0;i<3;i++)window.ProbeNewTab();
        window.ProbeActivateTab(5);window.ProbeType("unsaved");
        Check("others: the middle new tab is dirty",window.ProbeActiveDirty,"");
        var ids=Ids(window);window.ProbeActivateTab(4);
        window.ProbeSaveQueue.Clear();window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Cancel);
        window.ProbeCloseOthers(4,true);
        Check("others: Cancel on a prompt stops 'close to the right'",SameIds(ids,Ids(window))&&window.ProbeSaveQueue.Count==0,"count="+window.OpenDocumentCount);
        Check("others: Cancel returns to the tab the user was in",window.ProbeActiveTabIndex==4,"active="+window.ProbeActiveTabIndex);
        window.ProbeSaveQueue.Clear();window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
        window.ProbeCloseOthers(4,true);
        Check("others: 'close to the right' closes every tab after it",window.OpenDocumentCount==5&&SameIds(ids.GetRange(0,5),Ids(window))&&window.ProbeSaveQueue.Count==0,"count="+window.OpenDocumentCount);
        Arm(window);
        string keep=window.ProbeTabId(1);int before=window.ProbeClosedTabs().Count;
        window.ProbeCloseOthers(1,false);
        Check("others: 'close all others' keeps only that tab, active",window.OpenDocumentCount==1&&window.ProbeTabId(0)==keep&&window.ProbeActiveTabIndex==0&&window.ProbeStripMatches(),"count="+window.OpenDocumentCount);
        Check("others: the three closed file tabs are recorded",window.ProbeClosedTabs().Count==before+3,"closed="+window.ProbeClosedTabs().Count);
    }
}
}
