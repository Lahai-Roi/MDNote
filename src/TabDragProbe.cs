using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Runtime.CompilerServices;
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
    internal void ProbeSetActiveBodyText(string text){if(source!=null&&source.Document!=null)source.Document.Text=text;}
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
    internal TabStripDrag ProbeTabDrag(){return GetTabStripDrag();}
    /* 12-03: the visible, enabled item captions of the tab menu opened on tab index, or on the empty strip (index -1). */
    internal string ProbeTabMenuShown(int index){UpdateTabMenu(index<0?null:documents[index]);tabMenuTarget=null;var text=new System.Text.StringBuilder();foreach(object entry in tabMenu.Items){var item=entry as MenuItem;if(item!=null&&item.Visibility==Visibility.Visible&&item.IsEnabled)text.Append((string)item.Tag).Append("|");}return text.ToString();}
    internal void ProbeTabMenuNewClick(){UpdateTabMenu(null);tabMenuNew.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,tabMenuNew));}
    internal bool ProbeNewCommandsBlocked(){
        int count=documents.Count;var active=activeDocument;
        bool tabs=openInTabs,busy=documentOperationBusy,saving=saveInProgress,opening=fileOpenRunning;
        openInTabs=true;
        try{
            ExecuteShortcut("file.new");
            bool keyboardBlocked=documents.Count==count&&activeDocument==active&&documentOperationBusy==busy&&saveInProgress==saving&&fileOpenRunning==opening;
            quickNew.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,quickNew));
            return keyboardBlocked&&documents.Count==count&&activeDocument==active&&documentOperationBusy==busy&&saveInProgress==saving&&fileOpenRunning==opening;
        }finally{openInTabs=tabs;}
    }
    internal bool ProbeTabMenuNewUsesBinding(){
        UpdateTabMenu(null);string id;
        return shortcutMenus.TryGetValue(tabMenuNew,out id)&&id=="file.new"&&tabMenuNew.InputGestureText==ShortcutStore.DisplayText(id);
    }
    internal void ProbeTabMenuMoveClick(int index){ProbeTabMenuHold(index);if(tabMenuMove.IsEnabled)tabMenuMove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,tabMenuMove));}
    internal bool[] ProbeTabMenuStates(int index){UpdateTabMenu(documents[index]);tabMenuTarget=null;return new[]{tabMenuClose.IsEnabled,tabMenuOthers.IsEnabled,tabMenuRight.IsEnabled,tabMenuReveal.IsEnabled,tabMenuCopy.IsEnabled};}
    internal Queue<SaveChoice> ProbeSaveQueue {get{return queuedSaveChoices;}}
    internal void ProbeType(string value){source.TextArea.PerformTextInput(value);FlushDocumentChanges();}
    internal bool ProbeActiveDirty {get{return HasUnsavedChanges;}}
    internal SourceEditor ProbeTransferEditor {get{return source;}}
    internal DocumentTab ProbeTransferTab {get{return activeDocument;}}
    internal void ProbeReleaseActiveSurface(bool transferring){if(activeDocument!=null)ReleaseTabSurfaces(activeDocument,transferring);}
    internal void ProbeRemoveTabItemOnly(int index){
        var state=documents[index];
        bool previous=switchingTabs;switchingTabs=true;
        try{
            var item=state.Item;
            if(item!=null){
                if(Object.ReferenceEquals(documentTabs.SelectedItem,item))documentTabs.SelectedItem=null;
                documentTabs.Items.Remove(item);
                DetachTabHeader(item);
            }
        }finally{switchingTabs=previous;}
    }
    internal void ProbeClearDocumentsOnly(){documents.Clear();activeDocument=null;}
    internal bool ProbeWindowClosed {get{return placementClosed;}}
    internal void ProbeTransferGuards(bool busy,bool saving,bool opening,bool composing){
        documentOperationBusy=busy;saveInProgress=saving;fileOpenRunning=opening;
        if(composing)source.SimulateImeComposition();else if(source.ImeComposing)source.ResetCompositionSimulation();
    }
    internal void ProbeSplitTabs(){SetOpenInTabs(false);}
    internal void ProbeTransferUndo(bool redo){RestoreEditorHistory(redo);}
    internal void ProbePrepareTransfer(string mode,string originalPath){
        textMode=mode=="TXT"?(bool?)true:null;
        SetLiveMode(mode=="Live");
        documentNewline="\r\n";documentEncoding=Encoding.GetEncoding(932);explicitCodePage=932;documentOriginalBytes=new byte[]{0x20};
        var body=new StringBuilder();for(int i=0;i<220;i++)body.Append("transfer line ").Append(i).Append("\r\n");
        string seed=body.ToString();SetText(seed);StoreSavedBaseline(seed,false);
        savedBaseline=SavedBaseline.Capture(source.Document);saved="";documentText="";bufferTextElided=true;
        source.Document.Insert(0,"A");source.BreakTypingRun();source.Document.Insert(16,"B");RestoreEditorHistory(false);
        SetModeRestoring(mode!="Read",mode=="Raw");
        activeDocument.RecoveryName="transfer draft";activeDocument.RecoveryOriginalPath=originalPath;
        activeDocument.RestoredSessionFile="tab-drag-probe-session";
        activeDocument.RecoveryVersion=new object();activeDocument.RecoveryCommittedVersion=new object();
        recoveredDocument=mode=="Read";
        PastedImagesOf(activeDocument).Add(originalPath+".png");
        EnsureSearchBuilt();SyncSearchInvalidation();
    }
    internal string ProbeTransferMode {get{return PlainText?"TXT":!editing?"Read":preview.IsChecked==true&&!LivePreviewAttached?"Raw":LivePreviewAttached?(hideMarkers?"Basic":"Live"):"missing preview";}}
    internal List<string> ProbeTransferImages(){List<string> images;return pastedImages.TryGetValue(activeDocument,out images)?images:null;}
    internal bool ProbeOwnsTransferDocument(ICSharpCode.AvalonEdit.Document.TextDocument document){return searchHookDocument==document||outlineTrackedDocument==document||(livePreview!=null&&livePreview.Document==document);}
    internal bool ProbeTransferMetadata(string originalPath){return documentNewline=="\r\n"&&savedNewline=="\r\n"&&documentEncoding.CodePage==932&&explicitCodePage==932&&documentOriginalBytes!=null&&documentOriginalBytes.Length==1&&(!recoveredDocument||DocumentBasePath()==originalPath);}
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
    static void PumpPriority(DispatcherPriority priority){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(priority,new Action(delegate{frame.Continue=false;}));Dispatcher.PushFrame(frame);}
    static void PumpIdle(int rounds){for(int i=0;i<rounds;i++){PumpPriority(DispatcherPriority.ApplicationIdle);PumpPriority(DispatcherPriority.SystemIdle);}}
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
            RegrabDuringGlide(window);
            ExtremeSlotChecks(window);
            OffCentreSlotChecks(window);
            ScrolledGrabChecks(window);
            EdgeChecks(window);
            Check("new tab menu uses file.new presentation",window.ProbeTabMenuNewUsesBinding(),"");
            int guardedCount=window.OpenDocumentCount;
            for(int guard=0;guard<3;guard++){
                window.ProbeTransferGuards(guard==0,guard==1,guard==2,false);
                try{
                    bool closed=window.ProbeCloseTab(0);
                    window.ProbeTabMenuNewClick();
                    Check("tab close and menu click blocked by operation "+guard,!closed&&window.OpenDocumentCount==guardedCount,"");
                    Check("R5-23 keyboard and toolbar New blocked by operation "+guard,window.ProbeNewCommandsBlocked(),"");
                }finally{window.ProbeTransferGuards(false,false,false,false);}
            }
            MiddleClickAndMenuChecks(window,fixtures);
            TabMenuReleaseChecks(window);
            ClosedStackChecks(window,files,fixtures);
            CloseOthersChecks(window);
            Check("no unexpected save prompt",window.ProbeSaveQueue.Count==3,"guard choices left="+window.ProbeSaveQueue.Count);
            TransferChecks(fixtures);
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
    static void RegrabDuringGlide(MainWindow window){
        var drag=SyntheticDrag(window);var ids=Ids(window);
        BeginDragTo(window,drag,0,2);bool dropped=drag.IsDragging&&drag.Target==2&&drag.Release();
        var item=window.ProbeTabItem(2);var glide=item.RenderTransform as TranslateTransform;
        Check("glide regrab: animation is still running before the press",dropped&&glide!=null&&Math.Abs(glide.X)>=0.5,"");
        /* No dispatcher wait: measure the next grab before the first glide can finish. */
        fake=Centre(window,2);drag.Press(TabLabel(window,2));
        var strip=window.ProbeTabStrip;var panel=VisualTreeHelper.GetParent(item) as Panel;
        double cleanGrab=strip.TranslatePoint(fake,item).X;
        var cleanLefts=new double[window.OpenDocumentCount];
        for(int i=0;i<cleanLefts.Length;i++)cleanLefts[i]=window.ProbeTabItem(i).TranslatePoint(new Point(),panel).X;
        Check("glide regrab: Press clears render transforms before sampling the grab",UntransformedNow(window)&&Math.Abs(drag.GrabOffset-cleanGrab)<0.000001,"");
        fake.X+=SystemParameters.MinimumHorizontalDragDistance+1;
        bool exact=drag.Move(true)&&drag.IsDragging&&Math.Abs(drag.GrabOffset-cleanGrab)<0.000001;
        if(exact)for(int i=0;i<cleanLefts.Length;i++)exact&=Math.Abs(drag.LayoutLeft(i)-cleanLefts[i])<0.000001;
        Check("glide regrab: Begin takes every layout left with zero drift",exact,"");
        drag.Cancel();if(dropped)window.MoveDocumentTab(2,0);
        Check("glide regrab: cancel clears transforms and keeps the strip valid",UntransformedNow(window)&&SameIds(ids,Ids(window))&&window.ProbeStripMatches(),"");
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
        Check("menu: a tab can move into a new window",window.ProbeTabMenuShown(0).Contains("새 창으로 옮기기|"),"");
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
        MainWindow other=TransferWindow();
        try{
            other.ProbeRememberClosed(sjis,932);
            other.ProbeReopen();
            var openWait=Stopwatch.StartNew();
            while(openWait.ElapsedMilliseconds<10000&&(!other.ContainsFile(sjis)||other.ProbeOperationBusy))PumpFor(30);
            other.ProbeSetActiveBodyText("unsaved draft");
            other.ProbeSaveQueue.Clear();
            other.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
            window.ProbeRememberClosed(sjis,932);
            window.ProbeReopen();
            var crossWait=Stopwatch.StartNew();
            while(crossWait.ElapsedMilliseconds<3000&&(window.ProbeOperationBusy||other.ProbeOperationBusy||window.ProbeClosedTabs().Count>0))PumpFor(30);
            PumpFor(150);
            Check("explicit encoding: reopen focuses another window's open tab without prompting or reloading",
                !window.ContainsFile(sjis)&&other.ProbeActiveBodyText=="unsaved draft"&&other.ProbeSaveQueue.Count==1,
                "otherBody="+other.ProbeActiveBodyText+" queue="+other.ProbeSaveQueue.Count);
        }finally{CloseTransferWindow(other);}
    }
    static MainWindow TransferWindow(){var window=new MainWindow();window.Show();window.UpdateLayout();Pump();return window;}
    static void CloseTransferWindow(MainWindow window){
        if(window==null||window.ProbeWindowClosed)return;
        window.ProbeSaveQueue.Clear();for(int i=0;i<window.OpenDocumentCount;i++)window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
        window.Close();
    }
    static void TransferChecks(string fixtures){
        string original=Path.Combine(fixtures,"original.md");
        foreach(string mode in new[]{"Basic","Live","Raw","TXT","Read"}){
            MainWindow origin=TransferWindow(),target=null;
            try{
                WeakReference retired;target=TearForProbe(origin,mode,original,out retired);
                if(retired!=null&&mode=="Basic")Check("tear: retired editor is collectible while both windows and the document live",Collect(retired),"");
                GC.KeepAlive(origin);GC.KeepAlive(target);
            }finally{CloseTransferWindow(target);CloseTransferWindow(origin);}
        }
        MainWindow receiver=TransferWindow();
        try{
            WeakReference owner;WeakReference retired;MergeLastForProbe(receiver,original,out owner,out retired);
            /* 12-05 leak hunt result (bisect V1-V5, then a ClrMD heap read of the paused probe and a 10 s run):
               a window that has had two tabs is held after its close only until the next window is closed — the
               heap read found no managed root at all (the holder is outside managed statics: WPF/UIA native side),
               and the merge and close-tab windows were freed as soon as later windows closed. One closed window at
               most, never a pile-up. So the editor must go at once, and closed windows must not ACCUMULATE. */
            bool editorCollected=retired!=null&&Collect(retired);
            Check("merge: the old editor is released at once",editorCollected,editorCollected?"":"editor alive=True");
            WeakReference closeOwner;WeakReference closedItem;CloseTabThenWindowForProbe(original,out closeOwner,out closedItem);
            bool closedTabCollected=Collect(closedItem);
            Check("tab close: the closed tab is released at once",closedTabCollected,closedTabCollected?"":"closed tab alive=True");
            WeakReference twoOwner;TwoTabsThenWindowForProbe(original,out twoOwner);
            WeakReference flushOwner;WeakReference flushEditor;CloseWithoutTransferForProbe(original,out flushOwner,out flushEditor);
            bool collected=owner!=null&&Collect(owner,closeOwner,twoOwner);
            Check("closed windows do not pile up: merge, tab-close and two-tab windows are released once a later window closes",collected,collected?"":
                "merge window alive="+(owner!=null&&owner.IsAlive)+", close-tab window alive="+closeOwner.IsAlive+", two-tab window alive="+twoOwner.IsAlive);
            if(!collected){
                MainWindow originWindow=owner==null?null:owner.Target as MainWindow;
                SourceEditor originEditor=retired==null?null:retired.Target as SourceEditor;
                var movedDocument=receiver.ProbeTransferEditor==null?null:receiver.ProbeTransferEditor.Document;
                Note("merge buffer strong handlers: "+StrongDocumentHandlers(movedDocument,originWindow,originEditor,receiver));
                Note("merge buffer state: "+MovedDocumentState(movedDocument,originWindow,originEditor,receiver));
                Note("merge origin state: "+OriginRetentionState(originWindow,originEditor,movedDocument));
                Note("merge focus/input: "+MergeFocusAndInputState(originWindow,originEditor,receiver));
                Note("merge wpf services: "+MergeWpfServicesState(originWindow,originEditor,receiver));
                Note("merge tabPeer/queue: tabPeer="+DumpTabControlAutomationPeer(originWindow,null)+"; queue="+DumpDispatcherQueue(originWindow,null,receiver));
                Note("merge reference paths: "+FindRetentionPaths(receiver,originWindow,originEditor));
                Note("merge static/wpf paths: "+FindStaticAndWpfRootPaths(originWindow,originEditor));
                originWindow=null;originEditor=null;movedDocument=null;
                WeakReference ctrlOwner;WeakReference ctrlRetired;
                var heldPayload=DetachCloseControlForProbe(original,true,out ctrlOwner,out ctrlRetired);
                Collect(ctrlOwner,ctrlRetired);
                Note("detach+close keep-payload control: window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive));
                GC.KeepAlive(heldPayload);heldPayload=null;
                DetachCloseControlForProbe(original,false,out ctrlOwner,out ctrlRetired);
                Collect(ctrlOwner,ctrlRetired);
                Note("detach+close drop-payload control: window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive));
                CloseWithoutTransferForProbe(original,out ctrlOwner,out ctrlRetired);
                Collect(ctrlOwner,ctrlRetired);
                Note("ordinary close control: window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive)+", layoutEvents="+CountLayoutEvents());
                BisectV1DetachOrdinaryCloseForProbe(original,out ctrlOwner,out ctrlRetired);
                Collect(ctrlOwner,ctrlRetired);
                Note("bisect V1 (detach + ordinary close): window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive));
                BisectV2ApprovedCloseNoDetachForProbe(original,out ctrlOwner,out ctrlRetired);
                Collect(ctrlOwner,ctrlRetired);
                Note("bisect V2 (closeApproved=true, no detach): window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive));
                BisectV3SurfaceReleaseOnlyForProbe(original,out ctrlOwner,out ctrlRetired);
                Collect(ctrlOwner,ctrlRetired);
                Note("bisect V3 (ReleaseTabSurfaces only + ordinary close): window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive));
                WeakReference ctrlTab;string v4PreGc;
                BisectV4RemoveTabItemOnlyForProbe(original,receiver,out ctrlOwner,out ctrlRetired,out ctrlTab,out v4PreGc);
                Note("bisect V4 pre-GC: "+v4PreGc);
                Collect(ctrlOwner,ctrlRetired,ctrlTab);
                Note("bisect V4 (ReleaseTabSurfaces + remove TabItem only): window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive)+", tabItem alive="+(ctrlTab!=null&&ctrlTab.IsAlive));
                BisectV4bRemoveTabItemPumpIdleForProbe(original,out ctrlOwner,out ctrlRetired,out ctrlTab);
                PumpIdle(5);
                Collect(ctrlOwner,ctrlRetired,ctrlTab);
                Note("bisect V4b (V4 + ApplicationIdle/SystemIdle x5 before GC): window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive)+", tabItem alive="+(ctrlTab!=null&&ctrlTab.IsAlive));
                BisectV5ClearDocumentsOnlyForProbe(original,out ctrlOwner,out ctrlRetired);
                Collect(ctrlOwner,ctrlRetired);
                Note("bisect V5 (ReleaseTabSurfaces + clear documents only): window alive="+(ctrlOwner!=null&&ctrlOwner.IsAlive)+", editor alive="+(ctrlRetired!=null&&ctrlRetired.IsAlive));
            }
            GC.KeepAlive(receiver);
        }finally{CloseTransferWindow(receiver);}
        LastTabDetachChecks(original);
        SplitOptionCheck();
    }
    /* Check the handoff before Close or the receiver can also clean up. This fixture registers
       only editor/window consumers; AvalonEdit's weak-event bridge is not a strong UI listener. */
    static void LastTabDetachChecks(string original){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();
            var document=origin.ProbeTransferEditor.Document;
            string before=StrongDocumentHandlers(document);
            Check("last tab detach: fixture registers the status column hook",before.Contains("TextGutter.ColumnChanged"),before);
            var payload=origin.DetachTabForTransfer(origin.ProbeTabItem(0));
            string after=StrongDocumentHandlers(document);
            Check("last tab detach: same buffer has no strong surface handlers before close or attach",payload!=null&&payload.Document==document&&after.Length==0,after);
        }finally{CloseTransferWindow(origin);}
    }
    static string StrongDocumentHandlers(ICSharpCode.AvalonEdit.Document.TextDocument document){
        return StrongDocumentHandlers(document,null,null,null);
    }
    static string HandlerTypeName(Type type){
        if(type==null)return "null";
        return type.IsNested&&type.DeclaringType!=null?type.DeclaringType.Name+"."+type.Name:type.Name;
    }
    static MainWindow WindowOfObject(object target){
        var window=target as MainWindow;if(window!=null)return window;
        var dep=target as DependencyObject;
        if(dep!=null){var owned=Window.GetWindow(dep) as MainWindow;if(owned!=null)return owned;}
        var liveSession=target as MarkdownLivePreview.Session;
        if(liveSession!=null&&liveSession.Editor!=null)return Window.GetWindow(liveSession.Editor) as MainWindow;
        var longSession=target as LongLineWindow.Session;
        if(longSession!=null&&longSession.Editor!=null)return Window.GetWindow(longSession.Editor) as MainWindow;
        var gutter=target as TextGutter;
        if(gutter!=null&&gutter.Editor!=null)return Window.GetWindow(gutter.Editor) as MainWindow;
        var tableSelection=target as LiveTableSelectionLayer;
        if(tableSelection!=null){
            var areaField=typeof(LiveTableSelectionLayer).GetField("textArea",BindingFlags.Instance|BindingFlags.NonPublic);
            var area=areaField==null?null:areaField.GetValue(tableSelection) as DependencyObject;
            if(area!=null)return Window.GetWindow(area) as MainWindow;
        }
        return null;
    }
    static SourceEditor EditorOfObject(object target){
        var editor=target as SourceEditor;if(editor!=null)return editor;
        var liveSession=target as MarkdownLivePreview.Session;if(liveSession!=null)return liveSession.Editor;
        var longSession=target as LongLineWindow.Session;if(longSession!=null)return longSession.Editor;
        var gutter=target as TextGutter;if(gutter!=null)return gutter.Editor;
        var tableSelection=target as LiveTableSelectionLayer;
        if(tableSelection!=null){
            var areaField=typeof(LiveTableSelectionLayer).GetField("textArea",BindingFlags.Instance|BindingFlags.NonPublic);
            var node=areaField==null?null:areaField.GetValue(tableSelection) as DependencyObject;
            while(node!=null){
                var found=node as SourceEditor;if(found!=null)return found;
                node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
            }
        }
        return null;
    }
    static string HandlerOwnerLabel(object target,MainWindow origin,SourceEditor originEditor,MainWindow receiver){
        MainWindow window=WindowOfObject(target);
        if(window!=null){
            if(origin!=null&&Object.ReferenceEquals(window,origin))return "origin";
            if(receiver!=null&&Object.ReferenceEquals(window,receiver))return "receiver";
            return "other";
        }
        SourceEditor editor=EditorOfObject(target);
        if(editor!=null){
            if(originEditor!=null&&Object.ReferenceEquals(editor,originEditor))return "origin";
            if(receiver!=null&&Object.ReferenceEquals(editor,receiver.ProbeTransferEditor))return "receiver";
        }
        return "unknown";
    }
    static string StrongDocumentHandlers(ICSharpCode.AvalonEdit.Document.TextDocument document,MainWindow origin,SourceEditor originEditor,MainWindow receiver){
        if(document==null)return "<null document>";
        bool labelOwners=origin!=null||originEditor!=null||receiver!=null;
        var handlers=new List<string>();
        foreach(var field in typeof(ICSharpCode.AvalonEdit.Document.TextDocument).GetFields(BindingFlags.Instance|BindingFlags.NonPublic)){
            if(!typeof(Delegate).IsAssignableFrom(field.FieldType))continue;
            var callbacks=field.GetValue(document) as Delegate;if(callbacks==null)continue;
            foreach(var callback in callbacks.GetInvocationList()){
                if(callback.Target==null||callback.Target is WeakEventManager)continue;
                string typeName=HandlerTypeName(callback.Target.GetType());
                string prefix=labelOwners?HandlerOwnerLabel(callback.Target,origin,originEditor,receiver)+":":"";
                handlers.Add(field.Name+"="+prefix+typeName+"."+callback.Method.Name);
            }
        }
        return String.Join(", ",handlers.ToArray());
    }
    sealed class ReferenceEqualityComparer : IEqualityComparer<object> {
        internal static readonly ReferenceEqualityComparer Instance=new ReferenceEqualityComparer();
        public new bool Equals(object x,object y){return Object.ReferenceEquals(x,y);}
        public int GetHashCode(object obj){return RuntimeHelpers.GetHashCode(obj);}
    }
    sealed class TraceNode {
        internal readonly object Value;
        internal readonly TraceNode Parent;
        internal readonly string Edge;
        internal readonly int Depth;
        internal TraceNode(object value,TraceNode parent,string edge,int depth){Value=value;Parent=parent;Edge=edge;Depth=depth;}
    }
    static string MovedDocumentState(ICSharpCode.AvalonEdit.Document.TextDocument document,MainWindow origin,SourceEditor originEditor,MainWindow receiver){
        if(document==null)return "doc=null";
        var parts=new List<string>();
        var undo=document.UndoStack;
        if(undo==null){
            parts.Add("undo=null");
        }else{
            var descField=typeof(ICSharpCode.AvalonEdit.Document.UndoStack).GetField("lastGroupDescriptor",BindingFlags.Instance|BindingFlags.NonPublic);
            object desc=descField==null?null:descField.GetValue(undo);
            parts.Add("undo(limit="+undo.SizeLimit+",canUndo="+undo.CanUndo+",canRedo="+undo.CanRedo+",desc="+(desc==null?"null":HandlerTypeName(desc.GetType()))+")");
        }
        var trackers=new List<string>();
        var targetField=typeof(ICSharpCode.AvalonEdit.Document.WeakLineTracker).GetField("targetObject",BindingFlags.Instance|BindingFlags.NonPublic);
        foreach(ICSharpCode.AvalonEdit.Document.ILineTracker tracker in document.LineTrackers){
            if(tracker==null){trackers.Add("null");continue;}
            var weak=tracker as ICSharpCode.AvalonEdit.Document.WeakLineTracker;
            if(weak!=null&&targetField!=null){
                var wr=targetField.GetValue(weak) as WeakReference;
                object target=wr==null?null:wr.Target;
                trackers.Add("Weak("+(target==null?"dead":HandlerOwnerLabel(target,origin,originEditor,receiver)+":"+HandlerTypeName(target.GetType()))+")");
            }else{
                trackers.Add(HandlerOwnerLabel(tracker,origin,originEditor,receiver)+":"+HandlerTypeName(tracker.GetType()));
            }
        }
        parts.Add("trackers["+trackers.Count+"]=["+String.Join(",",trackers.ToArray())+"]");
        var spField=typeof(ICSharpCode.AvalonEdit.Document.TextDocument).GetField("serviceProvider",BindingFlags.Instance|BindingFlags.NonPublic);
        object sp=spField==null?null:spField.GetValue(document);
        parts.Add("sp="+(sp==null?"null":HandlerTypeName(sp.GetType())));
        return String.Join("; ",parts.ToArray());
    }
    static string ElementRelation(DependencyObject element,MainWindow originWindow,SourceEditor originEditor){
        if(element==null)return "null";
        string tag=HandlerTypeName(element.GetType());
        bool isVisual=element is Visual||element is System.Windows.Media.Media3D.Visual3D;
        if(originEditor!=null&&(Object.ReferenceEquals(element,originEditor)||(isVisual&&originEditor.IsAncestorOf(element))))return "originEditor:"+tag;
        if(originWindow!=null&&(Object.ReferenceEquals(element,originWindow)||(isVisual&&originWindow.IsAncestorOf(element))))return "originWindow:"+tag;
        return tag;
    }
    static string OriginRetentionState(MainWindow originWindow,SourceEditor originEditor,ICSharpCode.AvalonEdit.Document.TextDocument movedDocument){
        var parts=new List<string>();
        if(originWindow!=null){
            bool inWindows=false;
            var app=Application.Current;
            if(app!=null)foreach(Window candidate in app.Windows)if(Object.ReferenceEquals(candidate,originWindow)){inWindows=true;break;}
            parts.Add("inAppWindows="+inWindows);
            parts.Add("isMain="+(app!=null&&Object.ReferenceEquals(app.MainWindow,originWindow)));
            parts.Add("isActive="+Object.ReferenceEquals(DocumentActivation.ActiveWindow,originWindow));
            parts.Add("closed="+originWindow.ProbeWindowClosed);
            parts.Add("docs="+originWindow.OpenDocumentCount);
            parts.Add("sourceNull="+(originWindow.ProbeTransferEditor==null));
            var focusElem=FocusManager.GetFocusedElement(originWindow) as DependencyObject;
            parts.Add("focusScope="+ElementRelation(focusElem,originWindow,originEditor));
            var kbd=Keyboard.FocusedElement as DependencyObject;
            parts.Add("kbdFocus="+ElementRelation(kbd,originWindow,originEditor));
            parts.Add("winPres="+(PresentationSource.FromVisual(originWindow)!=null));
        }else{
            parts.Add("originWindow=dead");
        }
        if(originEditor!=null){
            parts.Add("edLoaded="+originEditor.IsLoaded);
            parts.Add("edPres="+(PresentationSource.FromVisual(originEditor)!=null));
            DependencyObject vParent=VisualTreeHelper.GetParent(originEditor);
            DependencyObject lParent=LogicalTreeHelper.GetParent(originEditor);
            parts.Add("edVParent="+(vParent==null?"null":HandlerTypeName(vParent.GetType())));
            parts.Add("edLParent="+(lParent==null?"null":HandlerTypeName(lParent.GetType())));
            parts.Add("edLive="+(MarkdownLivePreview.SessionFor(originEditor)!=null));
            parts.Add("edLong="+(LongLineWindow.Find(originEditor)!=null));
            parts.Add("edDocSame="+Object.ReferenceEquals(originEditor.Document,movedDocument));
        }else{
            parts.Add("originEditor=dead");
        }
        return String.Join(", ",parts.ToArray());
    }
    static bool SkipGraphType(Type type,bool skipGlobals){
        if(type==null||type.IsPrimitive||type.IsEnum||type.IsPointer||type.IsByRef||type==typeof(string)||type==typeof(decimal)||type==typeof(DateTime)||type==typeof(TimeSpan)||type==typeof(Guid)||type==typeof(IntPtr)||type==typeof(UIntPtr))return true;
        if(typeof(MemberInfo).IsAssignableFrom(type)||typeof(Assembly).IsAssignableFrom(type)||typeof(Module).IsAssignableFrom(type)||typeof(ParameterInfo).IsAssignableFrom(type))return true;
        if(typeof(WeakReference).IsAssignableFrom(type)||typeof(Thread).IsAssignableFrom(type))return true;
        if(skipGlobals&&(typeof(WeakEventManager).IsAssignableFrom(type)||typeof(Dispatcher).IsAssignableFrom(type)||typeof(Application).IsAssignableFrom(type)))return true;
        if(type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(WeakReference<>))return true;
        return false;
    }
    static MainWindow OwningWindowDeep(object value){
        if(value==null)return null;
        var win=value as MainWindow;
        if(win!=null)return win;
        var dep=value as DependencyObject;
        if(dep!=null){
            var owned=Window.GetWindow(dep) as MainWindow;
            if(owned!=null)return owned;
            DependencyObject node=dep;
            for(int hop=0;hop<64&&node!=null;hop++){
                win=node as MainWindow;
                if(win!=null)return win;
                DependencyObject parent=null;
                if(node is Visual||node is System.Windows.Media.Media3D.Visual3D){try{parent=VisualTreeHelper.GetParent(node);}catch(Exception){parent=null;}}
                if(parent==null){try{parent=LogicalTreeHelper.GetParent(node);}catch(Exception){parent=null;}}
                node=parent;
            }
            return null;
        }
        return WindowOfObject(value);
    }
    static string WindowLabel(object value,MainWindow origin,MainWindow receiver){
        if(value==null)return "null";
        MainWindow owner=OwningWindowDeep(value);
        if(owner!=null){
            if(origin!=null&&Object.ReferenceEquals(owner,origin))return "origin";
            if(receiver!=null&&Object.ReferenceEquals(owner,receiver))return "receiver";
            var app=Application.Current;
            if(app!=null&&Object.ReferenceEquals(owner,app.MainWindow))return "main";
            return "other";
        }
        if(value is DependencyObject)return "detached";
        return "none";
    }
    static string DescribeWithOwner(object value,MainWindow origin,MainWindow receiver){
        if(value==null)return "null";
        return WindowLabel(value,origin,receiver)+":"+HandlerTypeName(value.GetType());
    }
    static bool TargetOwnedByOrigin(object target,MainWindow origin){
        if(target==null||origin==null)return false;
        if(Object.ReferenceEquals(target,origin))return true;
        if(Object.ReferenceEquals(OwningWindowDeep(target),origin))return true;
        Type type=target.GetType();
        if(type.Name.IndexOf('<')>=0){
            foreach(var field in type.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)){
                if(SkipGraphType(field.FieldType,true))continue;
                object val;
                try{val=field.GetValue(target);}catch(Exception){continue;}
                if(val==null)continue;
                if(Object.ReferenceEquals(val,origin)||Object.ReferenceEquals(OwningWindowDeep(val),origin))return true;
            }
        }
        return false;
    }
    static string MergeFocusAndInputState(MainWindow originWindow,SourceEditor originEditor,MainWindow receiver){
        var parts=new List<string>();
        parts.Add("kbdFocus="+DescribeWithOwner(Keyboard.FocusedElement,originWindow,receiver));
        parts.Add("receiverFocus="+(receiver==null?"null":DescribeWithOwner(FocusManager.GetFocusedElement(receiver),originWindow,receiver)));
        var app=Application.Current;
        if(app!=null){
            parts.Add("appMain="+DescribeWithOwner(app.MainWindow,originWindow,receiver));
            parts.Add("appWinCount="+app.Windows.Count);
            var winFocus=new List<string>();
            foreach(Window candidate in app.Windows){
                if(candidate==null)continue;
                var focused=FocusManager.GetFocusedElement(candidate);
                winFocus.Add(WindowLabel(candidate,originWindow,receiver)+"->"+DescribeWithOwner(focused,originWindow,receiver));
            }
            parts.Add("allWinFocus=["+String.Join(",",winFocus.ToArray())+"]");
        }
        parts.Add("mouseCaptured="+DescribeWithOwner(Mouse.Captured,originWindow,receiver));
        parts.Add("mouseOver="+DescribeWithOwner(Mouse.DirectlyOver,originWindow,receiver));
        var inputMgr=InputManager.Current;
        if(inputMgr!=null){
            var dev=inputMgr.MostRecentInputDevice;
            parts.Add("recentDev="+(dev==null?"null":HandlerTypeName(dev.GetType())+"->"+DescribeWithOwner(dev.Target,originWindow,receiver)));
        }
        if(originWindow!=null){
            System.Windows.Automation.Peers.AutomationPeer peer=null;
            try{peer=System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(originWindow);}catch(Exception){}
            parts.Add("originPeer="+(peer==null?"null":HandlerTypeName(peer.GetType())));
        }
        return String.Join(", ",parts.ToArray());
    }
    static object GetPopupControlService(){
        try{
            var prop=typeof(FrameworkElement).GetProperty("PopupControlService",BindingFlags.Static|BindingFlags.NonPublic);
            if(prop!=null)return prop.GetValue(null,null);
        }catch(Exception){}
        try{
            var type=typeof(FrameworkElement).Assembly.GetType("System.Windows.Controls.PopupControlService");
            var prop=type==null?null:type.GetProperty("Current",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            if(prop!=null)return prop.GetValue(null,null);
        }catch(Exception){}
        return null;
    }
    static object GetKeyboardNavigationCurrent(){
        try{
            var prop=typeof(KeyboardNavigation).GetProperty("Current",BindingFlags.Static|BindingFlags.NonPublic);
            if(prop!=null)return prop.GetValue(null,null);
        }catch(Exception){}
        return null;
    }
    static object GetContextLayoutManager(){
        try{
            var type=typeof(UIElement).Assembly.GetType("System.Windows.ContextLayoutManager");
            var method=type==null?null:type.GetMethod("From",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            if(method!=null)return method.Invoke(null,new object[]{Dispatcher.CurrentDispatcher});
        }catch(Exception){}
        return null;
    }
    static object GetMediaContext(){
        try{
            var type=typeof(CompositionTarget).Assembly.GetType("System.Windows.Media.MediaContext");
            var method=type==null?null:type.GetMethod("From",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            if(method!=null)return method.Invoke(null,new object[]{Dispatcher.CurrentDispatcher});
        }catch(Exception){}
        return null;
    }
    static string DumpServiceFields(object service,MainWindow originWindow,MainWindow receiver){
        if(service==null)return "null";
        var entries=new List<string>();
        for(Type t=service.GetType();t!=null&&t!=typeof(object);t=t.BaseType){
            foreach(var f in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)){
                if(f.FieldType.IsPrimitive||f.FieldType.IsEnum||f.FieldType==typeof(string))continue;
                object val;
                try{val=f.GetValue(service);}catch(Exception){continue;}
                if(val==null)continue;
                var wr=val as WeakReference;
                if(wr!=null){
                    object target=wr.Target;
                    if(target!=null)entries.Add(f.Name+"=weak("+DescribeWithOwner(target,originWindow,receiver)+")");
                    continue;
                }
                entries.Add(f.Name+"="+DescribeWithOwner(val,originWindow,receiver));
            }
        }
        return entries.Count==0?"empty":String.Join(",",entries.ToArray());
    }
    static string DescribeDelegateTargets(Delegate del,MainWindow originWindow,MainWindow receiver){
        if(del==null)return "null";
        Delegate[] list;
        try{list=del.GetInvocationList();}catch(Exception){list=new[]{del};}
        var items=new List<string>();
        for(int i=0;i<list.Length;i++){
            var cb=list[i];
            if(cb==null)continue;
            string method=cb.Method==null?"?":cb.Method.Name;
            if(cb.Target==null){
                items.Add("static:"+(cb.Method==null?"?":HandlerTypeName(cb.Method.DeclaringType))+"."+method);
                continue;
            }
            string owner=WindowLabel(cb.Target,originWindow,receiver);
            if(owner=="none"){
                try{
                    foreach(var f in cb.Target.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)){
                        if(SkipGraphType(f.FieldType,true))continue;
                        object fv=f.GetValue(cb.Target);
                        if(fv==null)continue;
                        string sub=WindowLabel(fv,originWindow,receiver);
                        if(sub!="none"&&sub!="null"){owner=sub+"("+f.Name+")";break;}
                    }
                }catch(Exception){}
            }
            items.Add(owner+":"+HandlerTypeName(cb.Target.GetType())+"."+method);
        }
        return items.Count==0?"empty":String.Join(",",items.ToArray());
    }
    static bool ValueMatchesOriginOrItem(object value,MainWindow originWindow,TabItem removedItem,out bool matchedOrigin,out bool matchedItem){
        matchedOrigin=false;matchedItem=false;
        if(value==null)return false;
        if(removedItem!=null&&Object.ReferenceEquals(value,removedItem))matchedItem=true;
        if(originWindow!=null&&(Object.ReferenceEquals(value,originWindow)||TargetOwnedByOrigin(value,originWindow)))matchedOrigin=true;
        var arr=value as object[];
        if(arr!=null){
            for(int i=0;i<arr.Length;i++){
                bool mo,mi;
                if(ValueMatchesOriginOrItem(arr[i],originWindow,removedItem,out mo,out mi)){matchedOrigin|=mo;matchedItem|=mi;}
            }
            return matchedOrigin||matchedItem;
        }
        Type t=value.GetType();
        if(!matchedItem&&removedItem!=null&&!SkipGraphType(t,true)){
            foreach(var f in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)){
                if(SkipGraphType(f.FieldType,true))continue;
                object fv;try{fv=f.GetValue(value);}catch(Exception){continue;}
                if(fv==null)continue;
                if(Object.ReferenceEquals(fv,removedItem)){matchedItem=true;break;}
                if(originWindow!=null&&!matchedOrigin&&(Object.ReferenceEquals(fv,originWindow)||Object.ReferenceEquals(OwningWindowDeep(fv),originWindow)))matchedOrigin=true;
            }
        }
        return matchedOrigin||matchedItem;
    }
    static object ReadMemberValue(object instance,string name){
        if(instance==null)return null;
        for(Type t=instance.GetType();t!=null&&t!=typeof(object);t=t.BaseType){
            var f=t.GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(f!=null){try{return f.GetValue(instance);}catch(Exception){return null;}}
            var p=t.GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(p!=null&&p.GetIndexParameters().Length==0){try{return p.GetValue(instance,null);}catch(Exception){return null;}}
        }
        return null;
    }
    static string DumpLayoutQueueSummary(object clm,string memberName,MainWindow originWindow,TabItem removedItem){
        try{
            object q=ReadMemberValue(clm,memberName);
            if(q==null)return "null";
            object node=ReadMemberValue(q,"_head");
            int total=0,originHits=0,itemHits=0;
            while(node!=null&&total<2000){
                total++;
                object target=ReadMemberValue(node,"Target");
                var del=target as Delegate;
                object check=del!=null?del.Target:target;
                bool mo,mi;
                if(ValueMatchesOriginOrItem(check,originWindow,removedItem,out mo,out mi)){if(mo)originHits++;if(mi)itemHits++;}
                node=ReadMemberValue(node,"Next");
            }
            return total+"(origin="+originHits+",item="+itemHits+")";
        }catch(Exception){return "err";}
    }
    static string DumpDispatcherQueue(MainWindow originWindow,TabItem removedItem,MainWindow receiver){
        try{
            var disp=Dispatcher.CurrentDispatcher;
            object pq=ReadMemberValue(disp,"_queue");
            if(pq==null)return "queue=null";
            var ops=new List<DispatcherOperation>();
            object node=ReadMemberValue(pq,"_head");
            int guard=0;
            while(node!=null&&guard<2000){
                guard++;
                var op=ReadMemberValue(node,"_data") as DispatcherOperation;
                if(op==null)op=ReadMemberValue(node,"Data") as DispatcherOperation;
                if(op!=null)ops.Add(op);
                node=ReadMemberValue(node,"_sequentialNext")??ReadMemberValue(node,"SequentialNext");
            }
            if(ops.Count==0){
                var chains=ReadMemberValue(pq,"_priorityChains") as System.Collections.IDictionary;
                if(chains!=null){
                    foreach(System.Collections.DictionaryEntry de in chains){
                        object cn=ReadMemberValue(de.Value,"_head");
                        int cguard=0;
                        while(cn!=null&&cguard<2000){
                            cguard++;
                            var op=ReadMemberValue(cn,"_data") as DispatcherOperation;
                            if(op==null)op=ReadMemberValue(cn,"Data") as DispatcherOperation;
                            if(op!=null)ops.Add(op);
                            cn=ReadMemberValue(cn,"_chainNext")??ReadMemberValue(cn,"ChainNext");
                        }
                    }
                }
            }
            var items=new List<string>();
            int originOps=0,itemOps=0;
            for(int i=0;i<ops.Count;i++){
                var op=ops[i];
                var method=ReadMemberValue(op,"_method") as Delegate;
                object args=ReadMemberValue(op,"_args");
                bool mo=false,mi=false,amo=false,ami=false;
                if(method!=null)ValueMatchesOriginOrItem(method.Target,originWindow,removedItem,out mo,out mi);
                if(args!=null)ValueMatchesOriginOrItem(args,originWindow,removedItem,out amo,out ami);
                mo|=amo;mi|=ami;
                if(mo)originOps++;
                if(mi)itemOps++;
                if(items.Count<24){
                    string tag=(mo?"[ORIGIN]":"")+(mi?"[ITEM]":"");
                    items.Add(op.Priority+":"+DescribeDelegateTargets(method,originWindow,receiver)+tag);
                }
            }
            object clm=GetContextLayoutManager();
            string clmInfo=clm==null?"clm=null":("measure="+DumpLayoutQueueSummary(clm,"_measureQueue",originWindow,removedItem)+",arrange="+DumpLayoutQueueSummary(clm,"_arrangeQueue",originWindow,removedItem)+",autoEvents="+DumpLayoutQueueSummary(clm,"AutomationEvents",originWindow,removedItem));
            return "count="+ops.Count+"(origin="+originOps+",item="+itemOps+")["+String.Join(" | ",items.ToArray())+"] "+clmInfo;
        }catch(Exception ex){return "err:"+ex.GetType().Name;}
    }
    static string InspectPeerStorage(object storage,TabItem removedItem,object removedPeer){
        if(storage==null)return "null";
        int count=0;bool holdsItem=false,holdsPeer=false;
        var samples=new List<string>();
        Action<object,object> inspectPair=delegate(object key,object val){
            count++;
            var wrKey=key as WeakReference;if(wrKey!=null)key=wrKey.Target;
            var wrVal=val as WeakReference;if(wrVal!=null)val=wrVal.Target;
            object innerItem=key!=null?ReadMemberValue(key,"Target"):null;
            if(innerItem!=null)key=innerItem;
            if(removedItem!=null&&(Object.ReferenceEquals(key,removedItem)||Object.ReferenceEquals(val,removedItem)))holdsItem=true;
            if(removedPeer!=null&&(Object.ReferenceEquals(key,removedPeer)||Object.ReferenceEquals(val,removedPeer)))holdsPeer=true;
            if(val!=null&&removedItem!=null){
                object peerItem=ReadMemberValue(val,"_item")??ReadMemberValue(val,"Item");
                if(Object.ReferenceEquals(peerItem,removedItem))holdsItem=true;
            }
            if(samples.Count<6)samples.Add((key==null?"null":HandlerTypeName(key.GetType()))+"->"+(val==null?"null":HandlerTypeName(val.GetType())));
        };
        var dict=storage as System.Collections.IDictionary;
        if(dict!=null){
            foreach(System.Collections.DictionaryEntry de in dict)inspectPair(de.Key,de.Value);
            return "dict("+count+",holdsItem="+holdsItem+",holdsPeer="+holdsPeer+")["+String.Join(",",samples.ToArray())+"]";
        }
        object ht=ReadMemberValue(storage,"_hashtable");
        var htDict=ht as System.Collections.IDictionary;
        if(htDict!=null){
            foreach(System.Collections.DictionaryEntry de in htDict)inspectPair(de.Key,de.Value);
            return "storageHt("+count+",holdsItem="+holdsItem+",holdsPeer="+holdsPeer+")["+String.Join(",",samples.ToArray())+"]";
        }
        object listObj=ReadMemberValue(storage,"_list");
        var listEnum=listObj as System.Collections.IEnumerable;
        if(listEnum!=null){
            foreach(object kv in listEnum)inspectPair(ReadMemberValue(kv,"Key"),ReadMemberValue(kv,"Value"));
            return "storageList("+count+",holdsItem="+holdsItem+",holdsPeer="+holdsPeer+")["+String.Join(",",samples.ToArray())+"]";
        }
        var en=storage as System.Collections.IEnumerable;
        if(en!=null&&!(storage is string)){
            foreach(object entry in en)inspectPair(null,entry);
            return "list("+count+",holdsItem="+holdsItem+",holdsPeer="+holdsPeer+")["+String.Join(",",samples.ToArray())+"]";
        }
        return HandlerTypeName(storage.GetType());
    }
    static string DumpTabControlAutomationPeer(MainWindow originWindow,TabItem removedItem){
        if(originWindow==null)return "origin=null";
        try{
            var parts=new List<string>();
            var winPeer=System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(originWindow);
            var strip=originWindow.ProbeTabStrip;
            var tabPeer=strip==null?null:System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(strip);
            var itemPeer=removedItem==null?null:System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(removedItem);
            parts.Add("winPeer="+(winPeer==null?"null":HandlerTypeName(winPeer.GetType())));
            parts.Add("tabPeer="+(tabPeer==null?"null":HandlerTypeName(tabPeer.GetType())));
            parts.Add("itemPeer="+(itemPeer==null?"null":HandlerTypeName(itemPeer.GetType())));
            parts.Add("stripItems="+(strip==null?-1:strip.Items.Count));
            if(tabPeer!=null){
                parts.Add("dataChildren="+InspectPeerStorage(ReadMemberValue(tabPeer,"_dataChildren")??ReadMemberValue(tabPeer,"ItemPeers"),removedItem,itemPeer));
                parts.Add("weakProxies="+InspectPeerStorage(ReadMemberValue(tabPeer,"_weakRefElementProxyStorage"),removedItem,itemPeer));
                parts.Add("children="+InspectPeerStorage(ReadMemberValue(tabPeer,"_children"),removedItem,itemPeer));
                object parentPeer=ReadMemberValue(tabPeer,"_parent");
                parts.Add("parent="+(parentPeer==null?"null":HandlerTypeName(parentPeer.GetType())));
            }
            if(winPeer!=null){
                parts.Add("winChildren="+InspectPeerStorage(ReadMemberValue(winPeer,"_children"),removedItem,itemPeer));
            }
            return String.Join(",",parts.ToArray());
        }catch(Exception ex){return "err:"+ex.GetType().Name;}
    }
    static string CountLayoutEvents(){
        try{
            var clm=GetContextLayoutManager();
            if(clm==null)return "null";
            var eventsProp=clm.GetType().GetProperty("LayoutEvents",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            object layoutEvents=eventsProp==null?null:eventsProp.GetValue(clm,null);
            if(layoutEvents==null)return "null";
            var headField=layoutEvents.GetType().GetField("_head",BindingFlags.Instance|BindingFlags.NonPublic);
            object node=headField==null?null:headField.GetValue(layoutEvents);
            int count=0,inUse=0;
            FieldInfo nextField=null,inUseField=null;
            while(node!=null&&count<5000){
                count++;
                if(nextField==null)nextField=node.GetType().GetField("Next",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                if(inUseField==null)inUseField=node.GetType().GetField("InUse",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                if(inUseField!=null){object flag=inUseField.GetValue(node);if(flag is bool&&(bool)flag)inUse++;}
                node=nextField==null?null:nextField.GetValue(node);
            }
            return count+"(inUse="+inUse+")";
        }catch(Exception){return "err";}
    }
    static void CollectOriginDelegateHits(Delegate del,string sourceLabel,MainWindow originWindow,List<string> hits){
        if(del==null||originWindow==null)return;
        Delegate[] list;
        try{list=del.GetInvocationList();}catch(Exception){list=new[]{del};}
        for(int i=0;i<list.Length;i++){
            var cb=list[i];
            if(cb!=null&&cb.Target!=null&&TargetOwnedByOrigin(cb.Target,originWindow))
                hits.Add(sourceLabel+":"+HandlerTypeName(cb.Target.GetType())+"."+cb.Method.Name);
        }
    }
    static string MergeWpfServicesState(MainWindow originWindow,SourceEditor originEditor,MainWindow receiver){
        var parts=new List<string>();
        parts.Add("popupSvc={"+DumpServiceFields(GetPopupControlService(),originWindow,receiver)+"}");
        parts.Add("kbdNav={"+DumpServiceFields(GetKeyboardNavigationCurrent(),originWindow,receiver)+"}");
        var hits=new List<string>();
        // ShortcutStore static delegate fields
        foreach(var f in typeof(ShortcutStore).GetFields(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)){
            if(!typeof(Delegate).IsAssignableFrom(f.FieldType))continue;
            try{CollectOriginDelegateHits(f.GetValue(null) as Delegate,"ShortcutStore."+f.Name,originWindow,hits);}catch(Exception){}
        }
        // CommandManager static & per-thread Current fields / RequerySuggested
        object cmdMgrCurrent=null;
        try{
            var curProp=typeof(CommandManager).GetProperty("Current",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            if(curProp!=null)cmdMgrCurrent=curProp.GetValue(null,null);
        }catch(Exception){}
        var cmdFields=new List<KeyValuePair<string,object>>();
        foreach(var f in typeof(CommandManager).GetFields(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)){
            object val;try{val=f.GetValue(null);}catch(Exception){continue;}
            if(val!=null)cmdFields.Add(new KeyValuePair<string,object>("CommandManager."+f.Name,val));
        }
        if(cmdMgrCurrent!=null){
            foreach(var f in cmdMgrCurrent.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)){
                object val;try{val=f.GetValue(cmdMgrCurrent);}catch(Exception){continue;}
                if(val!=null)cmdFields.Add(new KeyValuePair<string,object>("CommandManager.Current."+f.Name,val));
            }
        }
        for(int i=0;i<cmdFields.Count;i++){
            string label=cmdFields[i].Key;
            object val=cmdFields[i].Value;
            var del=val as Delegate;
            if(del!=null){CollectOriginDelegateHits(del,label,originWindow,hits);continue;}
            var list=val as System.Collections.IEnumerable;
            if(list!=null&&!(val is string)){
                try{
                    foreach(object item in list){
                        object actual=item is WeakReference?((WeakReference)item).Target:item;
                        var itemDel=actual as Delegate;
                        if(itemDel!=null)CollectOriginDelegateHits(itemDel,label,originWindow,hits);
                        else if(actual!=null&&TargetOwnedByOrigin(actual,originWindow))hits.Add(label+":"+HandlerTypeName(actual.GetType()));
                    }
                }catch(Exception){}
            }
        }
        // Dispatcher active timers
        try{
            var timersField=typeof(Dispatcher).GetField("_timers",BindingFlags.Instance|BindingFlags.NonPublic);
            var timers=timersField==null?null:timersField.GetValue(Dispatcher.CurrentDispatcher) as System.Collections.ICollection;
            int timerCount=timers==null?0:timers.Count;
            var timerDesc=new List<string>();
            if(timers!=null){
                var tickField=typeof(DispatcherTimer).GetField("Tick",BindingFlags.Instance|BindingFlags.NonPublic);
                foreach(object entry in timers){
                    var timer=entry as DispatcherTimer;
                    if(timer==null||tickField==null)continue;
                    var tickDel=tickField.GetValue(timer) as Delegate;
                    CollectOriginDelegateHits(tickDel,"DispatcherTimer",originWindow,hits);
                    timerDesc.Add(((int)timer.Interval.TotalMilliseconds)+"ms:"+DescribeDelegateTargets(tickDel,originWindow,receiver));
                }
            }
            parts.Add("dispTimers="+timerCount+(timerDesc.Count>0?"["+String.Join(" | ",timerDesc.ToArray())+"]":""));
        }catch(Exception){}
        // ContextLayoutManager LayoutEvents
        try{
            var clm=GetContextLayoutManager();
            if(clm!=null){
                var eventsProp=clm.GetType().GetProperty("LayoutEvents",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                object layoutEvents=eventsProp==null?null:eventsProp.GetValue(clm,null);
                if(layoutEvents!=null){
                    var headField=layoutEvents.GetType().GetField("_head",BindingFlags.Instance|BindingFlags.NonPublic);
                    object node=headField==null?null:headField.GetValue(layoutEvents);
                    int count=0,inUse=0,originCount=0;
                    FieldInfo nextField=null,targetField=null,inUseField=null;
                    PropertyInfo targetProp=null;
                    while(node!=null&&count<5000){
                        count++;
                        if(nextField==null)nextField=node.GetType().GetField("Next",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                        if(inUseField==null)inUseField=node.GetType().GetField("InUse",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                        if(targetField==null&&targetProp==null){
                            targetField=node.GetType().GetField("Target",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                            if(targetField==null)targetProp=node.GetType().GetProperty("Target",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                        }
                        if(inUseField!=null){object flag=inUseField.GetValue(node);if(flag is bool&&(bool)flag)inUse++;}
                        object target=targetField!=null?targetField.GetValue(node):(targetProp!=null?targetProp.GetValue(node,null):null);
                        var del=target as Delegate;
                        int beforeHits=hits.Count;
                        if(del!=null)CollectOriginDelegateHits(del,"LayoutUpdated",originWindow,hits);
                        else if(target!=null&&TargetOwnedByOrigin(target,originWindow))hits.Add("LayoutUpdated:"+HandlerTypeName(target.GetType()));
                        if(hits.Count>beforeHits)originCount++;
                        node=nextField==null?null:nextField.GetValue(node);
                    }
                    parts.Add("layoutEvents="+count+"(inUse="+inUse+",origin="+originCount+")");
                }
            }
        }catch(Exception){}
        // MediaContext Rendering
        try{
            var mc=GetMediaContext();
            if(mc!=null){
                foreach(var f in mc.GetType().GetFields(BindingFlags.Instance|BindingFlags.NonPublic)){
                    if(!typeof(Delegate).IsAssignableFrom(f.FieldType))continue;
                    CollectOriginDelegateHits(f.GetValue(mc) as Delegate,"MediaContext."+f.Name,originWindow,hits);
                }
            }
        }catch(Exception){}
        // SystemEvents static handlers
        try{
            var handlersField=typeof(Microsoft.Win32.SystemEvents).GetField("_handlers",BindingFlags.Static|BindingFlags.NonPublic);
            var table=handlersField==null?null:handlersField.GetValue(null) as System.Collections.IDictionary;
            if(table!=null){
                foreach(System.Collections.DictionaryEntry de in table){
                    var list=de.Value as System.Collections.IEnumerable;
                    if(list==null)continue;
                    foreach(object invokeInfo in list){
                        if(invokeInfo==null)continue;
                        var delField=invokeInfo.GetType().GetField("_delegate",BindingFlags.Instance|BindingFlags.NonPublic);
                        var del=delField==null?null:delField.GetValue(invokeInfo) as Delegate;
                        if(del!=null)CollectOriginDelegateHits(del,"SystemEvents",originWindow,hits);
                    }
                }
            }
        }catch(Exception){}
        parts.Add("originHits=["+(hits.Count==0?"none":String.Join(" | ",hits.ToArray()))+"]");
        return String.Join("; ",parts.ToArray());
    }
    static string RunRetentionBfs(List<KeyValuePair<string,object>> roots,Dictionary<object,string> targets,MainWindow originWindow,bool skipGlobals,bool skipOtherWindows,int maxDepth,int maxInspected){
        var visited=new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue=new Queue<TraceNode>();
        var fieldCache=new Dictionary<Type,FieldInfo[]>();
        Action<object,TraceNode,string,int> enqueue=delegate(object value,TraceNode parent,string edge,int depth){
            if(value==null||depth>maxDepth)return;
            if(value is MainWindow&&!Object.ReferenceEquals(value,originWindow)&&(skipOtherWindows||parent!=null))return;
            Type valueType=value.GetType();
            if(SkipGraphType(valueType,skipGlobals))return;
            if(!valueType.IsValueType&&!visited.Add(value))return;
            queue.Enqueue(new TraceNode(value,parent,edge,depth));
        };
        for(int i=0;i<roots.Count;i++)enqueue(roots[i].Value,null,roots[i].Key,0);
        var hits=new List<string>();
        int inspected=0;
        while(queue.Count>0&&inspected<maxInspected&&hits.Count<6){
            var current=queue.Dequeue();
            object value=current.Value;
            string hitLabel;
            if(targets.TryGetValue(value,out hitLabel)){
                hits.Add(FormatTracePath(current,hitLabel));
                continue;
            }
            inspected++;
            if(current.Depth>=maxDepth)continue;
            Type type=value.GetType();
            var array=value as Array;
            if(array!=null){
                Type elemType=type.GetElementType();
                if(array.Rank==1&&elemType!=null&&!SkipGraphType(elemType,skipGlobals)){
                    int len=Math.Min(array.Length,2048);
                    for(int i=0;i<len;i++){
                        object item;
                        try{item=array.GetValue(i);}catch(Exception){continue;}
                        enqueue(item,current,"["+i+"]",current.Depth+1);
                    }
                }
                continue;
            }
            var del=value as Delegate;
            if(del!=null){
                Delegate[] list;
                try{list=del.GetInvocationList();}catch(Exception){list=new[]{del};}
                for(int i=0;i<list.Length;i++){
                    var cb=list[i];
                    if(cb!=null&&cb.Target!=null)enqueue(cb.Target,current,"del("+HandlerTypeName(cb.Target.GetType())+"."+cb.Method.Name+")",current.Depth+1);
                }
                continue;
            }
            var dep=value as DependencyObject;
            if(dep!=null){
                try{
                    var local=dep.GetLocalValueEnumerator();
                    while(local.MoveNext()){
                        var entry=local.Current;
                        if(entry.Property!=null&&entry.Value!=null)enqueue(entry.Value,current,"dp("+entry.Property.Name+")",current.Depth+1);
                    }
                }catch(Exception){}
            }
            FieldInfo[] fields;
            if(!fieldCache.TryGetValue(type,out fields)){
                var collectedFields=new List<FieldInfo>();
                for(Type t=type;t!=null&&t!=typeof(object);t=t.BaseType){
                    foreach(var f in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)){
                        if(!SkipGraphType(f.FieldType,skipGlobals))collectedFields.Add(f);
                    }
                }
                fields=collectedFields.ToArray();
                fieldCache[type]=fields;
            }
            for(int i=0;i<fields.Length;i++){
                object fieldVal;
                try{fieldVal=fields[i].GetValue(value);}catch(Exception){continue;}
                if(fieldVal!=null)enqueue(fieldVal,current,fields[i].Name,current.Depth+1);
            }
        }
        return hits.Count>0?String.Join(" | ",hits.ToArray()):("none (inspected="+inspected+")");
    }
    static Dictionary<object,string> BuildRetentionTargets(MainWindow originWindow,SourceEditor originEditor){
        var targets=new Dictionary<object,string>(ReferenceEqualityComparer.Instance);
        if(originWindow!=null)targets[originWindow]="originWindow";
        if(originEditor!=null){
            targets[originEditor]="originEditor";
            if(originEditor.TextArea!=null){
                targets[originEditor.TextArea]="originTextArea";
                if(originEditor.TextArea.TextView!=null)targets[originEditor.TextArea.TextView]="originTextView";
            }
        }
        return targets;
    }
    static string FormatTracePath(TraceNode node,string targetLabel){
        var steps=new List<string>();
        for(var cur=node;cur!=null;cur=cur.Parent)steps.Add(cur.Edge);
        steps.Reverse();
        return String.Join(".",steps.ToArray())+" => "+targetLabel;
    }
    static string FindRetentionPaths(MainWindow receiver,MainWindow originWindow,SourceEditor originEditor){
        if(receiver==null||(originWindow==null&&originEditor==null))return "none";
        var roots=new List<KeyValuePair<string,object>>();
        var tab=receiver.ProbeTransferTab;
        var movedDoc=receiver.ProbeTransferEditor==null?null:receiver.ProbeTransferEditor.Document;
        roots.Add(new KeyValuePair<string,object>("movedDoc",movedDoc));
        roots.Add(new KeyValuePair<string,object>("movedTab",tab));
        if(tab!=null){
            roots.Add(new KeyValuePair<string,object>("movedHistory",tab.History));
            roots.Add(new KeyValuePair<string,object>("movedBaseline",tab.SavedBaseline));
        }
        roots.Add(new KeyValuePair<string,object>("movedImages",receiver.ProbeTransferImages()));
        roots.Add(new KeyValuePair<string,object>("receiverEditor",receiver.ProbeTransferEditor));
        roots.Add(new KeyValuePair<string,object>("receiver",receiver));
        return RunRetentionBfs(roots,BuildRetentionTargets(originWindow,originEditor),originWindow,true,false,14,20000);
    }
    static void AddStaticFields(Type type,string prefix,List<KeyValuePair<string,object>> roots){
        if(type==null||type.ContainsGenericParameters)return;
        foreach(var f in type.GetFields(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)){
            if(SkipGraphType(f.FieldType,false))continue;
            object val;
            try{val=f.GetValue(null);}catch(Exception){continue;}
            if(val!=null)roots.Add(new KeyValuePair<string,object>(prefix+"."+f.Name,val));
        }
    }
    static string FindStaticAndWpfRootPaths(MainWindow originWindow,SourceEditor originEditor){
        if(originWindow==null&&originEditor==null)return "none";
        var targets=BuildRetentionTargets(originWindow,originEditor);
        var mdnoteRoots=new List<KeyValuePair<string,object>>();
        try{
            foreach(Type t in typeof(MainWindow).Assembly.GetTypes()){
                if(t==typeof(TabDragProbe)||t.Name.EndsWith("Probe",StringComparison.Ordinal))continue;
                AddStaticFields(t,"mdnote:"+HandlerTypeName(t),mdnoteRoots);
            }
        }catch(Exception){}
        string mdnoteHits=RunRetentionBfs(mdnoteRoots,targets,originWindow,false,true,10,15000);
        var wpfRoots=new List<KeyValuePair<string,object>>();
        wpfRoots.Add(new KeyValuePair<string,object>("wpf:PopupControlService",GetPopupControlService()));
        wpfRoots.Add(new KeyValuePair<string,object>("wpf:KeyboardNavigation",GetKeyboardNavigationCurrent()));
        wpfRoots.Add(new KeyValuePair<string,object>("wpf:InputManager",InputManager.Current));
        wpfRoots.Add(new KeyValuePair<string,object>("wpf:ContextLayoutManager",GetContextLayoutManager()));
        wpfRoots.Add(new KeyValuePair<string,object>("wpf:MediaContext",GetMediaContext()));
        wpfRoots.Add(new KeyValuePair<string,object>("wpf:Dispatcher",Dispatcher.CurrentDispatcher));
        wpfRoots.Add(new KeyValuePair<string,object>("wpf:Application",Application.Current));
        AddStaticFields(typeof(CommandManager),"wpf:CommandManager",wpfRoots);
        AddStaticFields(typeof(FocusManager),"wpf:FocusManager",wpfRoots);
        AddStaticFields(typeof(Mouse),"wpf:Mouse",wpfRoots);
        AddStaticFields(typeof(Keyboard),"wpf:Keyboard",wpfRoots);
        AddStaticFields(typeof(PresentationSource),"wpf:PresentationSource",wpfRoots);
        AddStaticFields(typeof(ToolTipService),"wpf:ToolTipService",wpfRoots);
        AddStaticFields(typeof(Microsoft.Win32.SystemEvents),"wpf:SystemEvents",wpfRoots);
        AddStaticFields(typeof(CompositionTarget),"wpf:CompositionTarget",wpfRoots);
        AddStaticFields(typeof(System.Windows.Automation.Peers.AutomationPeer),"wpf:AutomationPeer",wpfRoots);
        AddStaticFields(typeof(System.Windows.Interop.HwndSource),"wpf:HwndSource",wpfRoots);
        AddStaticFields(typeof(EventManager),"wpf:EventManager",wpfRoots);
        string wpfHits=RunRetentionBfs(wpfRoots,targets,originWindow,false,true,14,35000);
        return "mdnote=["+mdnoteHits+"] ; wpf=["+wpfHits+"]";
    }
    static bool Collect(params WeakReference[] weak){
        for(int attempt=0;attempt<10;attempt++){
            Pump();GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            bool dead=true;foreach(var reference in weak)dead&=!reference.IsAlive;
            if(dead)return true;
            /* 12-05 heap read (ClrMD) at a "leak": the closed window had no GC root left — it was only released a moment
               after the old 10x40 ms window. Wait up to ~5 s before calling a window retained. */
            PumpFor(500);
        }
        return false;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static MainWindow TearForProbe(MainWindow origin,string mode,string original,out WeakReference retired){
        retired=null;string keep=origin.ProbeTabId(0);
        origin.ProbeNewTab();origin.ProbePrepareTransfer(mode,original);origin.UpdateLayout();Pump();
        var editor=origin.ProbeTransferEditor;var document=editor.Document;var state=origin.ProbeTransferTab;
        editor.Select(document.GetLineByNumber(83).Offset+3,0);
        editor.ScrollToLine(83);origin.UpdateLayout();Pump();
        if(editor.VerticalOffset<=0){editor.ScrollToVerticalOffset(600);origin.UpdateLayout();Pump();}
        int caret=editor.CaretIndex;double top=editor.VerticalOffset;
        string id=state.RecoveryId,body=document.Text;var history=state.History;var images=origin.ProbeTransferImages();
        var recoveryVersion=state.RecoveryVersion;var committed=state.RecoveryCommittedVersion;
        origin.ProbeTabMenuHold(1);var header=origin.ProbeTabItem(1);
        bool initiallyDirty=origin.ProbeActiveDirty;bool bothDirections=history.CanUndo&&history.CanRedo;
        MainWindow target;
        if(mode=="Basic"){origin.ProbeTabMenuMoveClick(1);target=FindSingleTabWindow(id);}
        else target=TabTransfer.MoveToNewWindow(origin,header,null,true);
        Check("tear "+mode+": creates exactly one tab in the new window",target!=null&&target.OpenDocumentCount==1&&target.ProbeTabId(0)==id,"");
        if(target==null)return null;
        retired=new WeakReference(editor);
        target.UpdateLayout();Pump();
        Check("tear "+mode+": origin keeps its other tab and drops the menu and document hooks",origin.OpenDocumentCount==1&&origin.ProbeTabId(0)==keep&&origin.ProbeStripMatches()&&origin.ProbeTabMenuPlacementIndex==-1&&origin.ProbeTabMenuTargetIndex==-1&&!origin.ProbeOwnsTransferDocument(document),"");
        target.ProbeActivateTab(0);var next=target.ProbeTransferEditor;
        Check("tear "+mode+": editor is fresh but document, tab and history are the same",target.ProbeStripMatches()&&next!=editor&&editor.Document!=document&&next.Document==document&&target.ProbeTransferTab==state&&state.History==history,"");
        Check("tear "+mode+": mode, dirty flag, caret and scroll follow the tab",target.ProbeTransferMode==mode&&initiallyDirty&&target.ProbeActiveDirty&&next.CaretIndex==caret&&top>0&&Math.Abs(next.VerticalOffset-top)<=1,"caret="+next.CaretIndex+" expected="+caret+" scroll="+N(next.VerticalOffset)+" expected="+N(top));
        if(mode=="Basic"){
            var movedVersion=document.Version;
            origin.ProbeType("kept tab");
            Check("tear: the tab left in the source still accepts edits independently",origin.ProbeActiveBodyText=="kept tab"&&document.Version==movedVersion,"");
        }
        Check("tear "+mode+": image list, recovery fields and disk format follow the tab",target.ProbeTransferImages()==images&&images!=null&&images.Count==1&&state.RecoveryOriginalPath==original&&state.RecoveryName=="transfer draft"&&state.RestoredSessionFile=="tab-drag-probe-session"&&state.RecoveryVersion==recoveryVersion&&state.RecoveryCommittedVersion==committed&&target.ProbeTransferMetadata(original),"");
        if(mode!="Read"){
            target.ProbeTransferUndo(true);bool redid=next.Document.Text!=body;
            target.ProbeTransferUndo(false);bool undid=next.Document.Text==body;
            target.ProbeTransferUndo(false);bool clean=!target.ProbeActiveDirty;
            target.ProbeTransferUndo(true);
            Check("tear "+mode+": redo and undo replay in the new editor, including the clean save point",bothDirections&&redid&&undid&&clean&&target.ProbeActiveDirty&&next.Document.Text==body,"");
        }
        return target;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static TabTransferPayload DetachCloseControlForProbe(string original,bool keepPayload,out WeakReference owner,out WeakReference retired){
        var origin=TransferWindow();TabTransferPayload payload=null;
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();Arm(origin);
            var editor=origin.ProbeTransferEditor;var item=origin.ProbeTabItem(0);
            payload=origin.DetachTabForTransfer(item);
            origin.CloseAfterLastTabTransfer();
            owner=new WeakReference(origin);retired=new WeakReference(editor);
            return keepPayload?payload:null;
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CloseWithoutTransferForProbe(string original,out WeakReference owner,out WeakReference retired){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();
            owner=new WeakReference(origin);retired=new WeakReference(origin.ProbeTransferEditor);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CloseTabThenWindowForProbe(string original,out WeakReference owner,out WeakReference closedItem){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.ProbeNewTab();origin.UpdateLayout();Pump();
            closedItem=new WeakReference(origin.ProbeTabItem(1));
            origin.ProbeCloseTab(1);origin.UpdateLayout();Pump();
            owner=new WeakReference(origin);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void TwoTabsThenWindowForProbe(string original,out WeakReference owner){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.ProbeNewTab();origin.UpdateLayout();Pump();
            owner=new WeakReference(origin);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BisectV1DetachOrdinaryCloseForProbe(string original,out WeakReference owner,out WeakReference retired){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();Arm(origin);
            var editor=origin.ProbeTransferEditor;var item=origin.ProbeTabItem(0);
            origin.DetachTabForTransfer(item);
            owner=new WeakReference(origin);retired=new WeakReference(editor);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BisectV2ApprovedCloseNoDetachForProbe(string original,out WeakReference owner,out WeakReference retired){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();Arm(origin);
            var editor=origin.ProbeTransferEditor;
            origin.CloseAfterLastTabTransfer();
            owner=new WeakReference(origin);retired=new WeakReference(editor);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BisectV3SurfaceReleaseOnlyForProbe(string original,out WeakReference owner,out WeakReference retired){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();
            var editor=origin.ProbeTransferEditor;
            origin.ProbeReleaseActiveSurface(true);
            owner=new WeakReference(origin);retired=new WeakReference(editor);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BisectV4RemoveTabItemOnlyForProbe(string original,MainWindow receiver,out WeakReference owner,out WeakReference retired,out WeakReference removedTab,out string preGcDiag){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();
            var editor=origin.ProbeTransferEditor;
            var item=origin.ProbeTabItem(0);
            origin.ProbeReleaseActiveSurface(true);
            origin.ProbeRemoveTabItemOnly(0);
            CloseTransferWindow(origin);
            preGcDiag="queue="+DumpDispatcherQueue(origin,item,receiver)+"; tabPeer="+DumpTabControlAutomationPeer(origin,item);
            owner=new WeakReference(origin);retired=new WeakReference(editor);removedTab=new WeakReference(item);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BisectV4bRemoveTabItemPumpIdleForProbe(string original,out WeakReference owner,out WeakReference retired,out WeakReference removedTab){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();
            var editor=origin.ProbeTransferEditor;
            var item=origin.ProbeTabItem(0);
            origin.ProbeReleaseActiveSurface(true);
            origin.ProbeRemoveTabItemOnly(0);
            owner=new WeakReference(origin);retired=new WeakReference(editor);removedTab=new WeakReference(item);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BisectV5ClearDocumentsOnlyForProbe(string original,out WeakReference owner,out WeakReference retired){
        var origin=TransferWindow();
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();
            var editor=origin.ProbeTransferEditor;
            origin.ProbeReleaseActiveSurface(true);
            origin.ProbeClearDocumentsOnly();
            owner=new WeakReference(origin);retired=new WeakReference(editor);
        }finally{CloseTransferWindow(origin);}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void MergeLastForProbe(MainWindow receiver,string original,out WeakReference owner,out WeakReference retired){
        var origin=TransferWindow();owner=null;retired=null;
        try{
            origin.ProbePrepareTransfer("Basic",original);origin.UpdateLayout();Pump();Arm(origin);
            var editor=origin.ProbeTransferEditor;var document=editor.Document;string id=origin.ProbeTabId(0);var item=origin.ProbeTabItem(0);
            var neighbour=receiver.ProbeTabItem(0);var strip=receiver.ProbeTabStrip;
            double middle=neighbour.TranslatePoint(new Point(neighbour.ActualWidth/2,0),strip).X;
            var insert=TabTransfer.InsertionAt(receiver,middle-1);var append=TabTransfer.InsertionAt(receiver,middle+1);
            Check("merge: destination insertion switches at the tab midpoint",insert.Index==0&&append.Index==1,"");
            Check("tear: a single tab cannot create another window",TabTransfer.MoveToNewWindow(origin,item,null,true)==null,"");
            for(int guard=0;guard<4;guard++){
                MainWindow held=guard%2==0?origin:receiver;
                held.ProbeTransferGuards(guard==0,guard==1,guard==2,guard==3);
                bool refused=!TabTransfer.Move(origin,item,receiver,0);
                held.ProbeTransferGuards(false,false,false,false);
                Check("merge: refuses "+new[]{"busy","saving","opening","composing"}[guard],refused&&origin.OpenDocumentCount==1&&receiver.OpenDocumentCount==1,"");
                if(!refused)return;
            }
            bool moved=TabTransfer.Move(origin,item,receiver,insert.Index);
            Check("merge: insert in order and close the empty source without a save prompt",moved&&receiver.OpenDocumentCount==2&&receiver.ProbeTabId(0)==id&&receiver.ProbeActiveTabIndex==0&&receiver.ProbeStripMatches()&&origin.ProbeWindowClosed&&origin.ProbeSaveQueue.Count==3,"");
            bool originCmdSafe=true;
            try{System.Windows.Input.ApplicationCommands.Undo.CanExecute(null,origin);System.Windows.Input.ApplicationCommands.Undo.Execute(null,origin);}catch(Exception){originCmdSafe=false;}
            Check("fb3: closed origin window handles command query without NRE",originCmdSafe,"");
            Check("merge: receiving tab owns the same live document",moved&&receiver.ProbeTransferEditor.Document==document&&receiver.ProbeActiveDirty,"");
            if(moved){owner=new WeakReference(origin);retired=new WeakReference(editor);}
        }finally{CloseTransferWindow(origin);}
    }
    static MainWindow FindSingleTabWindow(string id){
        foreach(Window candidate in Application.Current.Windows){var window=candidate as MainWindow;if(window!=null&&window.OpenDocumentCount==1&&window.ProbeTabId(0)==id)return window;}
        return null;
    }
    static void SplitOptionCheck(){
        var origin=TransferWindow();MainWindow split=null;
        try{
            string moved=origin.ProbeTabId(0);var buffer=origin.ProbeTransferEditor.Document;
            origin.ProbeNewTab();string keep=origin.ProbeTabId(1);origin.ProbeSplitTabs();
            split=FindSingleTabWindow(moved);
            Check("open-in-tabs off: keeps active tab and uses the same zero-copy move for background tabs",origin.OpenDocumentCount==1&&origin.ProbeTabId(0)==keep&&split!=null&&split.ProbeTransferEditor.Document==buffer&&split.ProbeTabStrip.Visibility==Visibility.Collapsed,"");
        }finally{CloseTransferWindow(split);CloseTransferWindow(origin);}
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
