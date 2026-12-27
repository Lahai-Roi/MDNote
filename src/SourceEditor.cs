using System;using System.Windows;using System.Windows.Controls;using System.Windows.Media;using ICSharpCode.AvalonEdit;using ICSharpCode.AvalonEdit.Document;using ICSharpCode.AvalonEdit.Rendering;
using EditingCommands=System.Windows.Documents.EditingCommands;
using System.Collections.Generic;
using RectangleSelection=ICSharpCode.AvalonEdit.Editing.RectangleSelection;
using SelectionSegment=ICSharpCode.AvalonEdit.Editing.SelectionSegment;
using Tf=System.Windows.Media.TextFormatting;
namespace MDNote {
public partial class MainWindow {
    internal string SelectedNewlineForIme(SourceEditor editor){return Object.ReferenceEquals(source,editor)?documentNewline:null;}
}
internal sealed class SourceEditor:TextEditor {
// Keep the base peer call non-inlined so a TypeLoadException occurs inside the catch boundary, not while JIT-compiling the override.
sealed class SafeAutomationTextArea:ICSharpCode.AvalonEdit.Editing.TextArea {static bool textPeerBroken;protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer(){if(!textPeerBroken){try{return CreateTextPeer();}catch(Exception){textPeerBroken=true;}}return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);}
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]System.Windows.Automation.Peers.AutomationPeer CreateTextPeer(){return base.OnCreateAutomationPeer();}
int textInputDepth;
internal bool Typing;
internal bool HandlingInput {get{return Typing||textInputDepth!=0;}}
protected override void OnTextEntering(System.Windows.Input.TextCompositionEventArgs e){textInputDepth++;try{base.OnTextEntering(e);}finally{textInputDepth--;if(e.Handled)Typing=false;}}
protected override void OnTextEntered(System.Windows.Input.TextCompositionEventArgs e){textInputDepth++;try{base.OnTextEntered(e);}finally{textInputDepth--;}}
}
SafeAutomationTextArea InputArea {get{return (SafeAutomationTextArea)TextArea;}}
void SelectAllExecuted(object sender,System.Windows.Input.ExecutedRoutedEventArgs e){
    e.Handled=true;
    TextDocument document=Document;if(document==null)return;
    RunAfterComposition(delegate{
        if(!Object.ReferenceEquals(Document,document)||OwnsActiveComposition)return;
        int start,end;var owner=Window.GetWindow(this) as MainWindow;var session=MarkdownLivePreview.SessionFor(this);
        if(owner!=null&&owner.SelectAllUsesCodeBlocks&&(session==null||session.ResolveEditThrough(Math.Min(CaretOffset,document.TextLength),MarkdownLivePreview.CommandBlockScanLimit))&&MarkdownLivePreview.FencedBlockContent(document,document.GetLineByOffset(Math.Min(CaretOffset,document.TextLength)),out start,out end)&&end>start&&!(SelectionStart<=start&&SelectionStart+SelectionLength>=end)){
            TextArea.Caret.Offset=end;TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(TextArea,start,end);return;
        }
        TextArea.Caret.Offset=document.TextLength;TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(TextArea,0,document.TextLength);
    });
}
#if PROBES
internal double MeasureMilliseconds;internal int MeasureCalls;protected override Size MeasureOverride(Size available){var watch=System.Diagnostics.Stopwatch.StartNew();try{return base.MeasureOverride(available);}finally{MeasureCalls++;MeasureMilliseconds+=watch.Elapsed.TotalMilliseconds;}}
#endif
internal event EventHandler SelectionChanged;internal event EventHandler<DocumentChangeEventArgs> ContentDelta;TextDocument trackedDocument;
bool documentUpdating,selectionChangedDuringUpdate;
ITextSourceVersion updateStartVersion;
int updateStartSel,updateStartLen,updateStartCaret;
void TrackDocument(){
    EndAltBoxDrag();selectionChangedDuringUpdate=false;imeRectangleRefused=false;
    ClearCapturedImeResult();ClearDeferredImeSelection();ClearCommitPending();
    var dropped=imeParked;imeParked=null;
    if(dropped!=null&&imeTimer!=null)imeTimer.Stop();
    if(trackedDocument!=null){trackedDocument.Changed-=DocumentDelta;trackedDocument.Changing-=DocumentChanging;trackedDocument.UpdateStarted-=DocumentUpdateStarted;trackedDocument.UpdateFinished-=DocumentUpdateFinished;}
    trackedDocument=Document;
    if(trackedDocument!=null){trackedDocument.UndoStack.SizeLimit=0;trackedDocument.Changed+=DocumentDelta;trackedDocument.Changing+=DocumentChanging;trackedDocument.UpdateStarted+=DocumentUpdateStarted;trackedDocument.UpdateFinished+=DocumentUpdateFinished;}
    lastSelectionStart=-2;lastSelectionLength=lastCaret=-1;documentUpdating=trackedDocument!=null&&trackedDocument.IsInUpdate;BreakTypingRun();
    if(dropped!=null)foreach(var entry in dropped)if(entry.OnDropped!=null)entry.OnDropped();
}
void DocumentDelta(object sender,DocumentChangeEventArgs args){if(ContentDelta!=null)ContentDelta(this,args);}
void DocumentChanging(object sender,DocumentChangeEventArgs args){
    if(altBoxDragging&&(imeCommitInserting||IsImeCommitInput&&InputArea.HandlingInput))altBoxAnchor=RectangleSelectionHelper.AnchorAfter((TextDocument)sender,altBoxAnchor,args);
    else EndAltBoxDrag();
    if(RectangleSelectionHelper.HasMultipleRows(TextArea.Selection as RectangleSelection))TextArea.ClearSelection();
    DocumentHistory.BeforeDocumentChange((TextDocument)sender,args.Offset,args.RemovalLength,args.InsertionLength);
    LineMarks.BeforeChange((TextDocument)sender,args.Offset,args.RemovalLength,args.InsertionLength);
    LargeHeapTrim.NoteActivity();
}
void DocumentUpdateStarted(object sender,EventArgs e){var doc=(TextDocument)sender;documentUpdating=true;selectionChangedDuringUpdate=false;updateStartVersion=doc.Version;updateStartSel=lastSelectionStart;updateStartLen=lastSelectionLength;updateStartCaret=lastCaret;DocumentHistory.BeginEditGroup(doc,SelectionStart,HistorySelectionLength(),InputArea.Typing||typedKeyArmed,typingBroken,typedBackspaceArmed,HasSelectedText());}
void DocumentUpdateFinished(object sender,EventArgs e){
    var doc=(TextDocument)sender;
    bool committed=false;
    try{committed=DocumentHistory.EndEditGroup(SelectionStart,HistorySelectionLength());}finally{documentUpdating=false;EndTypingRun();}
    if(committed&&!DocumentHistory.Applying)typingBroken=false;
    if(selectionChangedDuringUpdate){
        selectionChangedDuringUpdate=false;
        bool moved=lastSelectionStart!=updateStartSel||lastSelectionLength!=updateStartLen||lastCaret!=updateStartCaret;
        if((committed||moved||!Object.ReferenceEquals(updateStartVersion,doc.Version))&&SelectionChanged!=null)SelectionChanged(this,EventArgs.Empty);
    }
    updateStartVersion=null;
}
internal void RunBulkUpdate(Action apply){var document=Document;if(document==null){apply();return;}document.BeginUpdate();try{TextArea.ClearSelection();apply();}finally{document.EndUpdate();}}
int HistorySelectionLength(){var rectangle=TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;if(rectangle!=null&&RectangleSelectionHelper.HasMultipleRows(rectangle))return 0;return SelectionLength;}
bool HasSelectedText(){var rectangle=TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;if(rectangle!=null)return rectangle.Length>0;return SelectionLength>0;}
void TypingEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){InputArea.Typing=true;}void TypingEntered(object sender,System.Windows.Input.TextCompositionEventArgs e){InputArea.Typing=false;}
bool typingBroken;
bool typedKeyArmed;
bool typedBackspaceArmed;
#if PROBES
internal Func<bool> NonKoreanImeLayout;
#endif
void MarkImeCommitText(){ArmTypedInput();}
internal void EndTypingRun(){InputArea.Typing=false;typedKeyArmed=false;typedBackspaceArmed=false;}
internal void BreakTypingRun(){EndTypingRun();typingBroken=true;}
void ArmTypedInput(){typedKeyArmed=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{typedKeyArmed=false;}));}
void ArmTypedBackspace(){ArmTypedInput();typedBackspaceArmed=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{typedBackspaceArmed=false;}));}
bool normalizingBox,altBoxDragging;
RectangleSelectionHelper.BoxState altBoxAnchor;
static bool IsVerticalBoxCommand(System.Windows.Input.ICommand command){
    return command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine||
        command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine;
}
static bool IsHorizontalBoxCommand(System.Windows.Input.ICommand command){
    return command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectLeftByCharacter||
        command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByCharacter||
        command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectLeftByWord||
        command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByWord||
        command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectToLineStart||
        command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectToLineEnd;
}
void EndAltBoxDrag(){altBoxDragging=false;altBoxAnchor=null;}
void AltBoxMouseDown(object sender,System.Windows.Input.MouseButtonEventArgs e){
    EndAltBoxDrag();
    var modifiers=System.Windows.Input.Keyboard.Modifiers;
    if((modifiers&System.Windows.Input.ModifierKeys.Alt)==0||Document==null)return;
    if(imeComposing)CompleteComposition();
    if((modifiers&System.Windows.Input.ModifierKeys.Shift)!=0)altBoxAnchor=RectangleSelectionHelper.DragAnchor(TextArea);
    else{
        var point=AltBoxPoint(e);
        altBoxAnchor=RectangleSelectionHelper.DragAnchor(TextArea,point.X,point.Y);
    }
    altBoxDragging=altBoxAnchor!=null;
}
Point AltBoxPoint(System.Windows.Input.MouseEventArgs e){
    var point=e.GetPosition(TextArea.TextView);var scroll=TextArea.TextView.ScrollOffset;
    return new Point(Math.Max(0,point.X+scroll.X),Math.Max(0,point.Y+scroll.Y));
}
void ExtendAltBox(System.Windows.Input.MouseEventArgs e){
    var point=AltBoxPoint(e);
    normalizingBox=true;
    try{RectangleSelectionHelper.DragBox(TextArea,altBoxAnchor,point.X,point.Y);}
    finally{normalizingBox=false;}
}
void AltBoxMouseUpdate(object sender,System.Windows.Input.MouseEventArgs e){
    if(!altBoxDragging||normalizingBox)return;
    if(e.LeftButton!=System.Windows.Input.MouseButtonState.Pressed){EndAltBoxDrag();return;}
    ExtendAltBox(e);
}
void AltBoxMouseUp(object sender,System.Windows.Input.MouseButtonEventArgs e){
    if(e.ChangedButton!=System.Windows.Input.MouseButton.Left)return;
    try{if(altBoxDragging&&!normalizingBox)ExtendAltBox(e);}
    finally{EndAltBoxDrag();}
}
void TypingCommandExecuting(object sender,System.Windows.Input.ExecutedRoutedEventArgs e){
    bool vertical=IsVerticalBoxCommand(e.Command);
    if(vertical||IsHorizontalBoxCommand(e.Command)){
        BreakTypingRun();
        if(!e.Handled&&(TextArea.Selection is RectangleSelection||TextArea.Options.EnableRectangularSelection))
            e.Handled=vertical?RectangleSelectionHelper.StepBox(TextArea,e.Command==ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine):RectangleSelectionHelper.StepAcross(TextArea,e.Command);
        return;
    }
    if(e.Command==EditingCommands.TabForward||e.Command==EditingCommands.TabBackward){BreakTypingRun();return;}
    if(e.Handled||TryHandleRawRectangleDelete(e))return;
    if(e.Command==EditingCommands.Backspace){ArmTypedBackspace();return;}
    if(e.Command==EditingCommands.Delete||e.Command==EditingCommands.DeletePreviousWord||e.Command==EditingCommands.DeleteNextWord||
        e.Command==System.Windows.Input.ApplicationCommands.Delete||e.Command==System.Windows.Input.ApplicationCommands.Cut||e.Command==System.Windows.Input.ApplicationCommands.Paste)BreakTypingRun();
}
bool TryHandleRawRectangleDelete(System.Windows.Input.ExecutedRoutedEventArgs e){
    if(e.Handled||Document==null)return false;
    var command=e.Command;
    bool back=command==System.Windows.Documents.EditingCommands.Backspace;
    bool del=command==System.Windows.Documents.EditingCommands.Delete;
    bool appDel=command==System.Windows.Input.ApplicationCommands.Delete,cut=command==System.Windows.Input.ApplicationCommands.Cut;
    bool wordBack=command==System.Windows.Documents.EditingCommands.DeletePreviousWord;
    bool wordDel=command==System.Windows.Documents.EditingCommands.DeleteNextWord;
    if(!back&&!del&&!appDel&&!wordBack&&!wordDel&&!cut)return false;
    if(RectangleSelectionHelper.CollapseEmptySpace(TextArea)){BreakTypingRun();e.Handled=true;return true;}
    if(cut||RectangleEditSession!=null||IsReadOnly)return false;
    var rectangle=TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
    if(!RectangleSelectionHelper.HasMultipleRows(rectangle))return false;
    if(RefusesRectangleEdit()){e.Handled=true;return true;}
    BreakTypingRun();
    if(!RectangleSelectionHelper.ApplyTextEdit(this,rectangle,string.Empty,back||wordBack,wordBack||wordDel,selectionOnly:appDel))ShowRectangleRefusal();
    e.Handled=true;
    return true;
}
void RectangleTextEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){
    if(e.Handled||String.IsNullOrEmpty(e.Text)||RectangleEditSession!=null||Document==null)return;
    var rectangle=TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
    if(!RectangleSelectionHelper.HasMultipleRows(rectangle))return;
    e.Handled=true;
    if(IsReadOnly)return;
    if(RefusesRectangleEdit()){EndTypingRun();return;}
    if(!RectangleSelectionHelper.ApplyTextEdit(this,rectangle,e.Text,false,false))ShowRectangleRefusal();
}
void ShowRectangleRefusal(){
    var owner=Window.GetWindow(this) as MainWindow;
    if(owner!=null)owner.ShowRectangleRefusalNotice();
}
void TypingFocusLost(object sender,System.Windows.Input.KeyboardFocusChangedEventArgs e){
    if(IsKeyboardFocusWithin)return;
    EndAltBoxDrag();
    StopPressWatch();DisarmButtonCaret();
    BreakTypingRun();
}
void TypingInputEnded(object sender,System.Windows.Input.TextCompositionEventArgs e){InputArea.Typing=false;}
internal const string DragTokenFormat="MDNoteDragSourceToken";
internal int DragSourceStart=-1,DragSourceLength;internal TextDocument DragSourceDocument;internal string DragSourceToken;int dragSourceTick;
internal void NoteDragSource(){DragSourceStart=SelectionStart;DragSourceLength=SelectionLength;DragSourceDocument=Document;DragSourceToken=Guid.NewGuid().ToString("N");dragSourceTick=Environment.TickCount;}
internal void ClearDragSource(){DragSourceStart=-1;DragSourceLength=0;DragSourceDocument=null;DragSourceToken=null;}
internal bool DragSourceActive(){return DragSourceStart>=0&&DragSourceLength>0&&Object.ReferenceEquals(DragSourceDocument,Document)&&unchecked(Environment.TickCount-dragSourceTick)<60000&&DragSourceStart+DragSourceLength<=Document.TextLength;}
void DragCopying(object sender,System.Windows.DataObjectCopyingEventArgs e){
    if(!e.IsDragDrop){ClearDragSource();return;}
    if(RefusesRectangleEdit()){ClearDragSource();e.CancelCommand();return;}
    NoteDragSource();
    try{e.DataObject.SetData(DragTokenFormat,DragSourceToken);}catch(Exception){}
}
int lastSelectionStart=-2,lastSelectionLength=-1,lastCaret=-1;
void NotifySelectionChanged(){
    int start=SelectionStart,length=SelectionLength,caret=CaretIndex;
    if(!documentUpdating&&start==lastSelectionStart&&length==lastSelectionLength&&caret==lastCaret)return;
    lastSelectionStart=start;lastSelectionLength=length;lastCaret=caret;
    if(documentUpdating){selectionChangedDuringUpdate=true;return;}
    if(!InputArea.HandlingInput&&
        !imeComposing&&imeCommitPending==0&&!imeCapturing&&!imeCommitInserting&&!DocumentHistory.Applying)BreakTypingRun();
    if(SelectionChanged!=null)SelectionChanged(this,EventArgs.Empty);
}
internal void NotifyToolsChanged(){if(SelectionChanged!=null)SelectionChanged(this,EventArgs.Empty);}
internal SourceEditor():base(new SafeAutomationTextArea()){TextArea.CommandBindings.Insert(0,new System.Windows.Input.CommandBinding(System.Windows.Input.ApplicationCommands.SelectAll,SelectAllExecuted));TextArea.KeepImeCompositionWindow=KeepCjkCompositionWindow;DocumentChanged+=delegate{TrackDocument();};TrackDocument();Options.EnableHyperlinks=false;Options.EnableEmailHyperlinks=false;Options.AllowScrollBelowDocument=false;Options.ConvertTabsToSpaces=false;TextArea.SelectionChanged+=delegate{NotifySelectionChanged();};TextArea.Caret.PositionChanged+=delegate{NotifySelectionChanged();ScheduleCompositionFont();CaretPositionChangedForCommit(null,EventArgs.Empty);};TextArea.TextView.VisualLinesChanged+=delegate{ScheduleCompositionFont();};TextArea.TextEntering+=ImeResultEntering;TextArea.TextEntering+=TypingEntering;TextArea.TextEntered+=TypingEntered;TextArea.TextEntering+=CompositionCommitEntering;TextArea.TextEntering+=RectangleTextEntering;TextArea.AddHandler(System.Windows.Input.TextCompositionManager.TextInputEvent,new System.Windows.Input.TextCompositionEventHandler(TypingInputEnded),true);
TextArea.TextView.ScrollOffsetChanged+=OnViewScrollOffsetChanged;
TextArea.AddHandler(System.Windows.Input.CommandManager.PreviewExecutedEvent,new System.Windows.Input.ExecutedRoutedEventHandler(TypingCommandExecuting),true);
AddHandler(System.Windows.Controls.Primitives.ScrollBar.ScrollEvent,new System.Windows.Controls.Primitives.ScrollEventHandler(delegate{ExternalScrollVersion++;}),true);
AddHandler(System.Windows.Input.Mouse.PreviewMouseWheelEvent,new System.Windows.Input.MouseWheelEventHandler(delegate{ExternalScrollVersion++;}),true);
TextArea.PreviewMouseLeftButtonDown+=AltBoxMouseDown;TextArea.AddHandler(System.Windows.Input.Mouse.MouseMoveEvent,new System.Windows.Input.MouseEventHandler(AltBoxMouseUpdate),true);TextArea.AddHandler(System.Windows.Input.Mouse.MouseUpEvent,new System.Windows.Input.MouseButtonEventHandler(AltBoxMouseUp),true);
TextArea.PreviewLostKeyboardFocus+=ImePreviewLostKeyboardFocus;TextArea.LostKeyboardFocus+=TypingFocusLost;TextArea.LostKeyboardFocus+=delegate{Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{RefreshCompositionState("lost focus");}));};System.Windows.DataObject.AddCopyingHandler(TextArea,DragCopying);TextArea.GotKeyboardFocus+=delegate{HookIme();if(imeSource!=null)QueueCompositionFont(imeSource.Handle);ScheduleCompositionFont();};TextArea.PreviewMouseDown+=ImeMouseDown;Loaded+=delegate{HookIme();if(imeParked!=null)ArmImeTimeout();};Unloaded+=delegate{StopPressWatch();DisarmButtonCaret();if(imeTimer!=null)imeTimer.Stop();TextArea.Caret.Hide();UnhookIme();};PresentationSource.AddSourceChangedHandler(this,ImeSourceChanged);if(ImeTrace.Enabled)TraceCompositionEvents();}
void TraceCompositionEvents(){
    TraceRoutedComposition(TextArea,"source TextInput",System.Windows.Input.TextCompositionManager.PreviewTextInputEvent);
    TraceRoutedComposition(TextArea,"source TextInputStart",System.Windows.Input.TextCompositionManager.PreviewTextInputStartEvent);
    TraceRoutedComposition(TextArea,"source TextInputUpdate",System.Windows.Input.TextCompositionManager.PreviewTextInputUpdateEvent);
    TextArea.TextEntering+=delegate(object sender,System.Windows.Input.TextCompositionEventArgs args){ImeTrace.Write("source TextEntering text="+TraceText(args.Text)+" handled="+args.Handled);};
    TextArea.TextEntered+=delegate(object sender,System.Windows.Input.TextCompositionEventArgs args){ImeTrace.Write("source TextEntered text="+TraceText(args.Text));};
    TextArea.AddHandler(System.Windows.Input.Keyboard.PreviewKeyDownEvent,new System.Windows.Input.KeyEventHandler(delegate(object sender,System.Windows.Input.KeyEventArgs args){TraceKey("source PreviewKeyDown",args);}),true);
    TextArea.AddHandler(System.Windows.Input.Keyboard.KeyDownEvent,new System.Windows.Input.KeyEventHandler(delegate(object sender,System.Windows.Input.KeyEventArgs args){TraceKey("source KeyDown",args);}),true);
    TrackTraceDocument();DocumentChanged+=delegate{TrackTraceDocument();};
}
System.Windows.Input.Key TraceKeyOf(System.Windows.Input.KeyEventArgs args){return args.Key==System.Windows.Input.Key.ImeProcessed?args.ImeProcessedKey:(args.Key==System.Windows.Input.Key.System?args.SystemKey:args.Key);}
void TraceKey(string label,System.Windows.Input.KeyEventArgs args){
    var key=TraceKeyOf(args);
    if(key!=System.Windows.Input.Key.Back&&key!=System.Windows.Input.Key.Delete&&key!=System.Windows.Input.Key.Space&&key!=System.Windows.Input.Key.Enter)return;
    ImeTrace.Write(label+" key="+args.Key+(args.Key==System.Windows.Input.Key.ImeProcessed?"("+args.ImeProcessedKey+")":"")+" handled="+args.Handled+" caret="+CaretOffset+" composing="+imeComposing+" pending="+imeCommitPending);
}
TextDocument traceDocument;
void TrackTraceDocument(){
    if(traceDocument!=null)traceDocument.Changed-=TraceDocumentChanged;
    traceDocument=Document;
    if(traceDocument!=null)traceDocument.Changed+=TraceDocumentChanged;
}
void TraceDocumentChanged(object sender,DocumentChangeEventArgs args){ImeTrace.Write("source change at="+args.Offset+" removed="+args.RemovalLength+" inserted="+args.InsertionLength);}
static void TraceRoutedComposition(System.Windows.UIElement target,string label,System.Windows.RoutedEvent routedEvent){
    target.AddHandler(routedEvent,new System.Windows.Input.TextCompositionEventHandler(delegate(object sender,System.Windows.Input.TextCompositionEventArgs args){ImeTrace.Write(label+" text="+TraceText(args.Text)+" handled="+args.Handled);}),true);
}
internal static string TraceText(string value){return value==null?"<null>(0)":"["+value+"]("+value.Length+")";}
internal bool AcceptsReturn {get;set;}internal bool AcceptsTab {get;set;}
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern IntPtr ImmGetContext(IntPtr hWnd);[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmReleaseContext(IntPtr hWnd,IntPtr hIMC);[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmNotifyIME(IntPtr hIMC,int action,int index,int value);
// CPS_COMPLETE can deliver text asynchronously, and the TSF-backed Korean IME can accept it without delivering a result.
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
internal void CompleteComposition(){RequestCompositionCommit(false,"complete");}internal void CompleteCompositionForViewSwitch(){RequestCompositionCommit(true,"view switch");}
void RequestCompositionCommit(bool forceWindowCommit,string reason){
#if PROBES
CompositionRequests++;CompositionRequestCaret=CaretOffset;
#endif
if(!forceWindowCommit&&!TextArea.IsKeyboardFocusWithin)return;if(CommitCompositionText(reason))return;CompleteWindowComposition(TextArea);}
internal static void CompleteWindowComposition(Visual owner){
    var window=PresentationSource.FromVisual(owner) as System.Windows.Interop.HwndSource;
    if(window==null){if(ImeTrace.Enabled)ImeTrace.Write("ImmGetContext skipped: no window for "+owner.GetType().Name);return;}
    IntPtr context=ImmGetContext(window.Handle);
    if(ImeTrace.Enabled)ImeTrace.Write("ImmGetContext hwnd=0x"+window.Handle.ToInt64().ToString("X")+" hIMC=0x"+context.ToInt64().ToString("X")+" owner="+owner.GetType().Name);
    if(context==IntPtr.Zero)return;
    try{
        bool notified=ImmNotifyIME(context,0x15,1,0);
        if(ImeTrace.Enabled)ImeTrace.Write("ImmNotifyIME CPS_COMPLETE hIMC=0x"+context.ToInt64().ToString("X")+" result="+notified);
    }finally{ImmReleaseContext(window.Handle,context);}
}
// Capture before keyboard focus leaves the TextArea: AvalonEdit cancels composition and releases the IMM context on LostKeyboardFocus.
bool imeCapturing;
internal bool CommitCompositionText(string reason){
    if(imeCapturing)return true;
    imeCapturing=true;
    bool captured;
    try{captured=CaptureCompositionText(reason);}finally{imeCapturing=false;}
    if(captured)NotifyCompositionSettledIfIdle();
    return captured;
}
bool CaptureCompositionText(string reason){
    if(imeCommitPending>0){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" pending="+imeCommitPending);return false;}
    if(Document==null)return false;
    if(!TextArea.IsKeyboardFocusWithin){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" no focus");return false;}
    var window=PresentationSource.FromVisual(TextArea) as System.Windows.Interop.HwndSource;
    if(window==null){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" no window");return false;}
    IntPtr context=ImmGetContext(window.Handle);
    if(context==IntPtr.Zero){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" no context focus="+MainWindow.FocusName());return false;}
    int bytes,index;string text;bool cancelled=false;int after;
    try{
        text=NormalizeCommittedNewlines(ReadNormalizedImeStringCore(context,0x0008,true,out index,out bytes));
        bool duplicate=!String.IsNullOrEmpty(text)&&!imeComposing&&CapturedImeResultCurrent()&&String.Equals(text,imeCapturedText,StringComparison.Ordinal);
        if(duplicate){
            ImmNotifyIME(context,0x15,0x4,0);
            EndCompositionInline(false,IntPtr.Zero,false);ClearCommitPending();
            if(ImeTrace.Enabled)ImeTrace.Write("commit capture duplicate reason="+reason+" text="+TraceText(text));
            return true;
        }
        if(!String.IsNullOrEmpty(text))cancelled=ImmNotifyIME(context,0x15,0x4,0);
        after=ImmGetCompositionStringW(context,0x0008,IntPtr.Zero,0);
        if(ImeTrace.Enabled)ImeTrace.Write("commit capture reason="+reason+" hIMC=0x"+context.ToInt64().ToString("X")+" kind="+(index==0x0008?"compstr":"readstr")+" bytes="+bytes+" text="+TraceText(text)+" cancel="+cancelled+" after="+after+" focus="+MainWindow.FocusName());
        if(ImeTrace.Enabled&&String.IsNullOrEmpty(text))DefaultImeWindowProbe(reason,bytes);
    }finally{ImmReleaseContext(window.Handle,context);}
    if(String.IsNullOrEmpty(text))return false;
    EndCompositionInline(false,IntPtr.Zero,false);ClearCommitPending();
    int before=Document.TextLength;
    var version=Document.Version;
    ClearCapturedImeResult();
    if(!IsReadOnly)TextArea.PerformTextInput(text);
    if(!Object.ReferenceEquals(Document.Version,version)){imeCapturedText=text;imeCapturedTick=Environment.TickCount;}
    if(ImeTrace.Enabled)ImeTrace.Write("commit insert reason="+reason+" text="+TraceText(text)+" len="+before+"->"+Document.TextLength+" caret="+CaretOffset);
    return true;
}
void DefaultImeWindowProbe(string reason,int hwndBytes){
    IntPtr defaultWnd=ImmGetDefaultIMEWnd(IntPtr.Zero);
    IntPtr defaultContext=defaultWnd==IntPtr.Zero?IntPtr.Zero:ImmGetContext(defaultWnd);
    int defaultBytes=-1;
    try{if(defaultContext!=IntPtr.Zero)defaultBytes=ImmGetCompositionStringW(defaultContext,0x0008,IntPtr.Zero,0);}
    finally{if(defaultContext!=IntPtr.Zero)ImmReleaseContext(defaultWnd,defaultContext);}
    ImeTrace.Write("commit capture probe reason="+reason+" hwndBytes="+hwndBytes+" defaultWnd=0x"+defaultWnd.ToInt64().ToString("X")+" defaultHIMC=0x"+defaultContext.ToInt64().ToString("X")+" defaultBytes="+defaultBytes);
}
internal static bool IsInOtherTextInput(DependencyObject element,ICSharpCode.AvalonEdit.Editing.TextArea ownArea){
    for(DependencyObject node=element;node!=null;node=TextInputParent(node)){
        if(Object.ReferenceEquals(node,ownArea))return false;
        if(node is System.Windows.Controls.Primitives.TextBoxBase||node is System.Windows.Controls.PasswordBox)return true;
    }
    return false;
}
static DependencyObject TextInputParent(DependencyObject node){
    if(node is System.Windows.Media.Visual||node is System.Windows.Media.Media3D.Visual3D){var parent=System.Windows.Media.VisualTreeHelper.GetParent(node);if(parent!=null)return parent;}
    return LogicalTreeHelper.GetParent(node);
}
internal static bool FocusInOtherTextInput(ICSharpCode.AvalonEdit.Editing.TextArea ownArea){return IsInOtherTextInput(System.Windows.Input.Keyboard.FocusedElement as DependencyObject,ownArea);}
internal bool AcceptLateImeCommit(string text){
    ExpireLostCommitResult("late-commit");
    if(imeCommitPending<=0||String.IsNullOrEmpty(text)||Document==null||TextArea.IsKeyboardFocusWithin||FocusInOtherTextInput(TextArea))return false;
    if(imeCommitTarget<0||!Object.ReferenceEquals(Document,imeCommitTargetDocument))return false;
    int at=imeCommitTarget,landed,consumedPending;
    bool duplicate=ConsumeCapturedImeResult(text,out consumedPending);
    imeCommitPending=Math.Max(0,imeCommitPending-consumedPending);
    bool deferred=imeSelectionRejected||imeCommitDeferredSelection is RectangleSelection||imeDeferredTextSelection;
    if(!duplicate&&TryInsertImeResult(at,text,out landed))imeCommitTarget=landed;
    if(imeCommitPending<=0){ClearCommitPending();if(deferred)CancelCompositionSession();NotifyCompositionSettledIfIdle();}
    if(ImeTrace.Enabled)ImeTrace.Write("late commit adopted text="+TraceText(text)+" at="+at+" pending="+imeCommitPending+" focus="+MainWindow.FocusName());
    return true;
}
internal string NormalizeCommittedNewlines(string value){
    if(String.IsNullOrEmpty(value)||(value.IndexOf('\n')<0&&value.IndexOf('\r')<0))return value;
    string newline=DocumentNewline();
    return value.Replace("\r\n","\n").Replace('\r','\n').Replace("\n",newline);
}
internal string DocumentNewline(){
    string delimiter=FirstDocumentDelimiter(Document);
    if(delimiter!=null)return delimiter;
    var owner=Window.GetWindow(this) as MainWindow;
    return (owner==null?null:owner.SelectedNewlineForIme(this))??Environment.NewLine;
}
internal static string FirstDocumentDelimiter(TextDocument document){
    if(document!=null){
        int limit=Math.Min(document.LineCount,16);
        for(int lineNumber=1;lineNumber<=limit;lineNumber++){
            var line=document.GetLineByNumber(lineNumber);
            string delimiter=NewlineConverter.DelimiterAt(document,line.EndOffset,line.DelimiterLength);
            if(delimiter!=null)return delimiter;
        }
    }
    return null;
}
void ClearCommitPending(){
    imeCommitPending=0;imeCapturedRawText=null;imeCapturedRawConsumed=0;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();
    imeSelectionResult=null;imeSelectionRejected=false;
}
internal void RefreshCompositionState(string reason){ExpireComposition(reason,false);}
internal void ExpireLostCommitResult(string reason){if(imeCommitPending>0)ExpireComposition(reason,false);}
void ExpireComposition(string reason,bool deferUiRelease){
    bool timeout=reason=="timeout";
    if(imeCommitPending>0&&(timeout||unchecked(Environment.TickCount-imeCommitPendingTick)>500)){
        FlushExpiredImeGapResult();FlushExpiredImeSelection();ClearCommitPending();
        if(ImeTrace.Enabled)ImeTrace.Write("pending result expired reason="+reason);
    }
    if(imeComposing&&imeCommitPending==0){
        if(NativeEditorCompositionActive()){
            if(!timeout||imeParked==null){if(timeout)ArmImeTimeout();return;}
            CommitCompositionText("timeout");
            if(imeCommitPending>0||NativeEditorCompositionActive()){ArmImeTimeout();return;}
        }
        EndCompositionInline(!deferUiRelease,IntPtr.Zero,false);
        if(deferUiRelease)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{if(!imeComposing)ReleaseImeUiState();}));
        if(ImeTrace.Enabled)ImeTrace.Write("composing cleared reason="+reason+" active=False pending=0");
    }
    if(!imeComposing&&imeCommitPending<=0&&imeDeferredTextSelection&&!imeCapturing){ClearCommitPending();CancelCompositionSession();}
    if(imeCommitPending<=0)NotifyCompositionSettledIfIdle();
}
// The Korean IME can send WM_IME_ENDCOMPOSITION before delivering the final result.
internal void ClearEndedComposition(){
    if(imeComposing&&(imeCompositionEnded||imeResultDelivered))ExpireComposition("ended composition",false);
}
void EndCompositionInline(bool releaseUi,IntPtr hwnd,bool keepFocus){
    SetImeInline(null);imeComposing=false;
    if(releaseUi)ReleaseImeUiState(hwnd,keepFocus);
}
internal void AbandonComposition(string reason){
    if(ImeTrace.Enabled)ImeTrace.Write("composition abandoned reason="+reason+" "+CompositionState());
    StopPressWatch();DisarmButtonCaret();ClearImeGapResult();ClearDeferredImeSelection();
    EndCompositionInline(false,IntPtr.Zero,false);imeCompositionEnded=false;imeResultDelivered=false;ClearCommitPending();imeRectangleRefused=false;
    NotifyCompositionSettledIfIdle();
}
internal string CompositionState(){return "busy="+ImeBusy+" composing="+imeComposing+" pending="+imeCommitPending+" active="+ImeCompositionActive();}
internal bool ImeCompositionActive(){return WindowCompositionActive(TextArea);}
internal bool NativeEditorCompositionActive() {
#if PROBES
    if (NativeCompositionOverride != null) return NativeCompositionOverride();
#endif
    return TextArea.IsKeyboardFocusWithin && ImeCompositionActive();
}
internal bool OwnsActiveComposition { get { return ImeBusy || NativeEditorCompositionActive(); } }
internal bool CanReleaseParkedComposition() { return !imeComposing && imeCommitPending <= 0 && !NativeEditorCompositionActive(); }
internal bool PendingCommitOnly { get { return !imeComposing && !NativeEditorCompositionActive() && imeCommitPending > 0; } }
internal event Action CompositionSettled;
internal event Action<bool> CompositionStateUpdated;
void NotifyCompositionState(){var updated=CompositionStateUpdated;if(updated!=null)updated(imeComposing);}
internal static bool WindowCompositionActive(Visual owner){var window=PresentationSource.FromVisual(owner) as System.Windows.Interop.HwndSource;if(window==null)return false;IntPtr context=ImmGetContext(window.Handle);if(context==IntPtr.Zero)return false;try{return !String.IsNullOrEmpty(ReadNormalizedImeString(context,0x0008,true));}finally{ImmReleaseContext(window.Handle,context);}}
[System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern int ImmGetCompositionStringW(IntPtr hIMC,int index,IntPtr buffer,int length);
[System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern bool ImmSetCompositionFontW(IntPtr hIMC,ref ImeFont font);
[System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern bool ImmGetCompositionFontW(IntPtr hIMC,out ImeFont font);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]struct ImeFont{public int lfHeight,lfWidth,lfEscapement,lfOrientation,lfWeight;public byte lfItalic,lfUnderline,lfStrikeOut,lfCharSet,lfOutPrecision,lfClipPrecision,lfQuality,lfPitchAndFamily;[System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr,SizeConst=32)]public string lfFaceName;}
bool imeComposing,imeCompositionEnded;int imeCommitPending;int imeCommitPendingTick;string imeCapturedText;int imeCapturedTick;
int imeCapturedConsumed,imeCapturedRawConsumed;string imeCapturedRawText;
void ClearCapturedImeResult(){imeCapturedText=null;imeCapturedConsumed=0;imeCapturedRawText=null;imeCapturedRawConsumed=0;}
bool CapturedImeResultCurrent(){
    if(imeCapturedText==null)return false;
    if(RecentTick(true,imeCapturedTick,Environment.TickCount,5000))return true;
    ClearCapturedImeResult();return false;
}
sealed class ParkedAction {internal TextDocument Doc;internal Action Action,OnDropped;}
Queue<ParkedAction> imeParked;bool imeParkedPosted,imeParkedExecuting;System.Windows.Threading.DispatcherTimer imeTimer;System.Windows.Interop.HwndSource imeSource;bool imeFontScheduled;
bool imeResultDelivered;
bool imeClickPlacing;
internal Func<System.Windows.Input.MouseButtonEventArgs,bool> PressHandledElsewhere;
internal delegate bool PointOffset(Point point,out int offset);
internal PointOffset TableOffsetAt;
internal bool ImeComposing { get { return imeComposing; } }
internal bool ImeBusy { get { if (imeCommitPending > 0) ExpireComposition("ime-busy",true); return imeComposing || imeCommitPending > 0; } }
int imeCommitTarget=-1,imeCommitTargetTick;TextDocument imeCommitTargetDocument;
bool imeCommitTypingRemembered,imeCommitTypingBroken;
ICSharpCode.AvalonEdit.Editing.Selection imeDeferredSelection,imeCommitDeferredSelection;
ITextSourceVersion imeDeferredVersion,imeCommitSelectionVersion;
ISegment imeCommitSelection;
System.Text.StringBuilder imeSelectionResult;
bool imeSelectionRejected,imeDeferredTextSelection;
int imeDeferredCaret;
internal void DeferImeSelection(){imeDeferredSelection=TextArea.Selection;imeDeferredVersion=Document.Version;}
void ClearDeferredImeSelection(){imeDeferredSelection=null;imeDeferredVersion=null;imeDeferredTextSelection=false;}
void RememberCommitTypingState(){
    imeCommitTypingRemembered=true;imeCommitTypingBroken=typingBroken;
    if(imeDeferredSelection==null&&RectangleSelectionHelper.HasMultipleRows(TextArea.Selection as RectangleSelection)&&Document!=null)DeferImeSelection();
    bool validDeferred=imeDeferredSelection!=null&&(imeDeferredSelection is RectangleSelection||Object.ReferenceEquals(imeDeferredSelection,TextArea.Selection))&&
        Document!=null&&Object.ReferenceEquals(imeDeferredVersion,Document.Version)&&(!imeDeferredTextSelection||imeDeferredCaret==CaretOffset);
    imeSelectionRejected=(imeDeferredSelection is RectangleSelection||imeDeferredTextSelection)&&!validDeferred;
    imeCommitSelection=validDeferred?imeDeferredSelection.SurroundingSegment:null;
    imeCommitDeferredSelection=validDeferred?imeDeferredSelection:null;
    imeCommitSelectionVersion=imeCommitSelection==null?null:imeDeferredVersion;
}
void RestoreCommitTypingState(){if(!imeCommitTypingRemembered)return;imeCommitTypingRemembered=false;if(!DocumentHistory.Applying)typingBroken=imeCommitTypingBroken;}
void ForgetCommitTypingState(){imeCommitTypingRemembered=false;imeCommitSelection=null;imeCommitDeferredSelection=null;imeCommitSelectionVersion=null;}
int imeSessionId;TextDocument imeSessionDocument;TextAnchor imeSessionStart,imeSessionEnd;bool imeSessionOpen,imeCommitInserting;
internal int ImeSessionId{get{return imeSessionId;}}
internal Func<int,int> CellClamp;
internal delegate bool CommitInsertion(int at,string text,out int end);
internal CommitInsertion CommitTextInserter;
internal delegate MarkdownLivePreview.GuardOutcome ArmedTypingStyleHandler(int at, string text, out int placed);
internal ArmedTypingStyleHandler TryApplyArmedTypingStyle;
TextDocument imeGapDocument;
TextAnchor imeGapStart;
System.Text.StringBuilder imeGapResult;
void ClearImeGapResult(){imeGapDocument=null;imeGapStart=null;imeGapResult=null;}
void FlushExpiredImeGapResult(){
    if(imeGapResult==null)return;
    var document=imeGapDocument;var start=imeGapStart;string text=imeGapResult.ToString();
    ClearImeGapResult();
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{
        if(!Object.ReferenceEquals(Document,document)||start.IsDeleted)return;
        int landed;TryInsertCommittedText(start.Offset,text,out landed);
    }));
}
bool ShouldBatchImeGap(int at,string text){
    if(imeGapResult!=null){
        if(Object.ReferenceEquals(Document,imeGapDocument)&&!imeGapStart.IsDeleted)return true;
        ClearImeGapResult();
    }
    if(imeCommitPending<=0||CommitTextInserter==null)return false;
    var session=MarkdownLivePreview.SessionFor(this);
    return session!=null&&session.ImeCommitPreservesTableGap(at,text);
}
bool TryInsertImeResult(int at,string text,out int landed){
    var selection=imeCommitSelection;var deferred=imeCommitDeferredSelection;var version=imeCommitSelectionVersion;
    if(imeSelectionRejected||deferred is RectangleSelection||imeDeferredTextSelection||imeSelectionResult!=null){
        landed=at;
        if(imeSelectionRejected||selection==null||Document==null||!Object.ReferenceEquals(Document.Version,version)){
            imeSelectionRejected=imeCommitPending>0;imeSelectionResult=null;return false;
        }
        if(imeSelectionResult==null)imeSelectionResult=new System.Text.StringBuilder();
        imeSelectionResult.Append(text);
        if(imeCommitPending>0)return false;
        text=imeSelectionResult.ToString();imeSelectionResult=null;
    }
    imeCommitSelection=null;imeCommitDeferredSelection=null;imeCommitSelectionVersion=null;
    if(selection!=null){
        landed=at;
        if(Document==null||!Object.ReferenceEquals(Document.Version,version))return false;
        bool applied=TryInsertCommittedText(at,text,out landed,selection,deferred,version);
        if(!applied&&deferred is RectangleSelection&&imeCommitPending>0)imeSelectionRejected=true;
        return applied;
    }
    if(ShouldBatchImeGap(at,text))return AppendImeGapResult(at,text,out landed);
    return TryInsertCommittedText(at,text,out landed);
}
void FlushExpiredImeSelection(){
    if(imeSelectionResult==null&&!imeSelectionRejected)return;
    var document=imeCommitTargetDocument;var version=imeCommitSelectionVersion;
    var selection=imeCommitSelection;var deferred=imeCommitDeferredSelection;
    int at=imeCommitTarget;
    if(imeSelectionResult!=null&&!imeSelectionRejected){
        string text=imeSelectionResult.ToString();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{
            if(document==null||Document!=document||document.Version!=version)return;
            int landed;TryInsertCommittedText(at,text,out landed,selection,deferred,version);
        }));
    }
    CancelCompositionSession();
}
bool AppendImeGapResult(int at,string text,out int landed){
    landed=at;
    if(imeGapResult==null){
        imeGapDocument=Document;imeGapStart=Document.CreateAnchor(at);
        imeGapStart.MovementType=AnchorMovementType.BeforeInsertion;
        imeGapResult=new System.Text.StringBuilder();
    }
    imeGapResult.Append(text);
    if(imeCommitPending>0)return false;
    at=imeGapStart.Offset;text=imeGapResult.ToString();
    ClearImeGapResult();
    return TryInsertCommittedText(at,text,out landed);
}
internal bool TryInsertCommittedText(int at,string text,out int landed,ISegment replaceSelection=null,ICSharpCode.AvalonEdit.Editing.Selection deferredSelection=null,ITextSourceVersion deferredVersion=null){
    landed=at;
    if(IsReadOnly||Document==null||RefusesRectangleEdit())return false;
    var document=Document;
    if(replaceSelection!=null&&deferredSelection!=null&&!Object.ReferenceEquals(deferredVersion??imeDeferredVersion,document.Version))return false;
    bool wasRectangle=false;
    at=Math.Max(0,Math.Min(at,document.TextLength));
    int caret=CaretOffset;
    TextAnchor keepCaret=caret==at?null:document.CreateAnchor(caret);
    if(keepCaret!=null){keepCaret.MovementType=AnchorMovementType.AfterInsertion;keepCaret.SurviveDeletion=true;}
    text=NormalizeCommittedNewlines(text);
    RestoreCommitTypingState();
    MarkImeCommitText();
    imeCommitInserting=true;
    try{using(document.RunUpdate()){
        if(replaceSelection!=null){
            var session=MarkdownLivePreview.SessionFor(this);
            var previousSelection=TextArea.Selection;
            var restoredSelection=deferredSelection!=null?deferredSelection:
                ICSharpCode.AvalonEdit.Editing.Selection.Create(TextArea,Math.Max(0,Math.Min(replaceSelection.Offset,document.TextLength)),Math.Max(0,Math.Min(replaceSelection.EndOffset,document.TextLength)));
            if(!Object.ReferenceEquals(TextArea.Selection,restoredSelection))TextArea.Selection=restoredSelection;
            if(restoredSelection is RectangleSelection&&!RectangleSelectionHelper.HasMultipleRows((RectangleSelection)restoredSelection)){
                RectangleSelectionHelper.LinearizeSingleRow(TextArea);restoredSelection=TextArea.Selection;
            }
            wasRectangle=restoredSelection is ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            if(session!=null){
                if(!session.ReplaceDeferredImeSelection(replaceSelection,text,out landed)){
                    TextArea.Selection=previousSelection;CaretOffset=caret;
                    return false;
                }
            }else if(restoredSelection is ICSharpCode.AvalonEdit.Editing.RectangleSelection){
                if(!RectangleSelectionHelper.ApplyTextEdit(this,(ICSharpCode.AvalonEdit.Editing.RectangleSelection)restoredSelection,text,false,false,selectionOnly:false)){
                    TextArea.Selection=previousSelection;CaretOffset=caret;
                    ShowRectangleRefusal();
                    return false;
                }
                landed=CaretOffset;
            }else{
                TextArea.Selection.ReplaceSelectionWithText(text);
                landed=CaretOffset;
            }
        }else if(CommitTextInserter!=null){if(!CommitTextInserter(at,text,out landed))return false;}
        else{
            var armed=TryApplyArmedTypingStyle==null?MarkdownLivePreview.GuardOutcome.PassThrough:TryApplyArmedTypingStyle(at,text,out landed);
            if(armed==MarkdownLivePreview.GuardOutcome.Refused)return false;
            if(armed==MarkdownLivePreview.GuardOutcome.PassThrough){document.Insert(at,text);landed=at+text.Length;}
        }
        if(imeSessionOpen&&Object.ReferenceEquals(document,imeSessionDocument)&&imeSessionEnd!=null&&
            !imeSessionEnd.IsDeleted&&imeSessionEnd.Offset!=landed){
            imeSessionEnd=document.CreateAnchor(landed);imeSessionEnd.MovementType=AnchorMovementType.AfterInsertion;imeSessionEnd.SurviveDeletion=true;
        }
        int targetCaret=replaceSelection!=null&&wasRectangle||keepCaret==null?landed:keepCaret.Offset;
        if(replaceSelection!=null&&!wasRectangle&&!TextArea.Selection.IsEmpty)TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(TextArea,targetCaret,targetCaret);
        if(CaretOffset!=targetCaret)CaretOffset=targetCaret;
    }}finally{imeCommitInserting=false;}
    return true;
}
internal Action CaretGuardChangedForTable;
void BeginImeSession(){
    ClearImeSession();
    if(Document==null)return;
    int at=Math.Max(0,Math.Min(CaretOffset,Document.TextLength));
    imeSessionStart=Document.CreateAnchor(at);imeSessionStart.MovementType=AnchorMovementType.BeforeInsertion;imeSessionStart.SurviveDeletion=true;
    imeSessionEnd=Document.CreateAnchor(at);imeSessionEnd.MovementType=AnchorMovementType.AfterInsertion;imeSessionEnd.SurviveDeletion=true;
    imeSessionDocument=Document;imeSessionOpen=true;imeSessionId++;
}
void ClearImeSession(){
    imeSessionOpen=false;imeSessionStart=null;imeSessionEnd=null;imeSessionDocument=null;ClearImeGapResult();
}
internal void CancelCompositionSession(){imeSelectionResult=null;imeSelectionRejected=false;EndRectangleIme();imeSessionId++;ClearImeSession();ClearDeferredImeSelection();}
bool ImeSessionPoint(out int at){
    at=-1;
    if(!imeSessionOpen||imeSessionStart==null||imeSessionEnd==null)return false;
    if(!Object.ReferenceEquals(Document,imeSessionDocument)){ClearImeSession();return false;}
    if(imeSessionStart.IsDeleted||imeSessionEnd.IsDeleted){ClearImeSession();return false;}
    at=Math.Max(0,Math.Min(imeSessionEnd.Offset,Document.TextLength));
    return true;
}
#if PROBES
internal int CompositionRequests;internal int CompositionRequestCaret=-1;
internal void SimulateImeComposition(){imeComposing=true;imeCompositionEnded=false;BeginImeSession();}
internal void ResetCompositionSimulation(){EndCompositionInline(false,IntPtr.Zero,false);imeCompositionEnded=false;imeResultDelivered=false;ClearCommitPending();CancelCompositionSession();}
internal void SimulateCapturedImeResult(string text){ClearCapturedImeResult();imeCapturedText=NormalizeCommittedNewlines(text);imeCapturedTick=Environment.TickCount;EndCompositionInline(false,IntPtr.Zero,false);}
internal void SimulateTypedKey(){ArmTypedInput();}
internal Func<bool> NativeCompositionOverride;
internal void SimulateImeTimeout(){ExpireComposition("timeout",false);}
internal bool HasParkedCommand{get{return imeParked!=null;}}
#endif
internal bool HasQueuedCompositionActions{get{return !imeParkedExecuting&&(imeParked!=null||imeParkedPosted);}}
internal void RunAfterComposition(Action action,bool captureCommitTarget=true,Action onDropped=null){
    bool first=imeParked==null;
    if(CanReleaseParkedComposition()&&(imeParkedExecuting||(first&&!imeParkedPosted))){action();return;}
    if(first)imeParked=new Queue<ParkedAction>();
    imeParked.Enqueue(new ParkedAction{Doc=Document,Action=action,OnDropped=onDropped});
    if(captureCommitTarget&&imeCommitTarget<0&&OwnsActiveComposition)BeginCompositionCommit();
    else if(!captureCommitTarget&&first&&imeCommitTarget<0&&(imeComposing||NativeEditorCompositionActive()))CompleteComposition();
    ArmImeTimeout();
    if(CanReleaseParkedComposition())RunParked();
}
void ArmImeTimeout(){
    if(imeTimer==null){imeTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(500)};imeTimer.Tick+=delegate{imeTimer.Stop();ExpireComposition("timeout",false);};}
    imeTimer.Stop();imeTimer.Start();
}
void NotifyCompositionSettledIfIdle(){
    NotifyCompositionState();
    if(!CanReleaseParkedComposition()){ArmImeTimeout();return;}
    RunParked();
    var settled=CompositionSettled;if(settled!=null)settled();
}
void RunParked(){
    if(imeTimer!=null)imeTimer.Stop();
    if(imeParked==null||imeParkedPosted||imeParkedExecuting)return;
    imeParkedPosted=true;
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{
        imeParkedPosted=false;
        imeParkedExecuting=true;
        try{
            if(imeParked==null||!CanReleaseParkedComposition())return;
            var next=imeParked.Dequeue();
            if(imeParked.Count==0)imeParked=null;
            if(Object.ReferenceEquals(Document,next.Doc))next.Action();
            else if(next.OnDropped!=null)next.OnDropped();
        }finally{
            imeParkedExecuting=false;
            if(imeParked!=null){
                if(CanReleaseParkedComposition())RunParked();else ArmImeTimeout();
            }
        }
    }));
}
#if PROBES
internal void SimulateImeCommit(int length){EndCompositionInline(false,IntPtr.Zero,false);imeCommitPending=length;imeCommitPendingTick=Environment.TickCount;imeResultDelivered=false;}
#endif
internal bool IsImeCommitInput{get{return imeCapturing||imeResultEntering;}}
bool imeResultEntering;
bool ConsumeCapturedImeResult(string text,out int consumedPending){
    consumedPending=text.Length;
    if(imeCapturedRawText!=null){
        int p=imeCapturedRawConsumed,q=0;
        bool matched=true;
        while(q<text.Length){
            if(p>=imeCapturedRawText.Length){matched=false;break;}
            char c=text[q],r=imeCapturedRawText[p];
            if(c==r){p++;q++;continue;}
            if(c=='\n'&&r=='\r'&&p+1<imeCapturedRawText.Length&&imeCapturedRawText[p+1]=='\n'){p+=2;q++;continue;}
            if(c=='\r'&&r=='\n'){p++;q++;continue;}
            matched=false;break;
        }
        if(matched){
            consumedPending=p-imeCapturedRawConsumed;
            imeCapturedRawConsumed=p;
            if(imeCapturedRawConsumed>=imeCapturedRawText.Length){imeCapturedRawText=null;imeCapturedRawConsumed=0;}
            return true;
        }
        imeCapturedRawText=null;imeCapturedRawConsumed=0;
        return false;
    }
    if(imeComposing)return false;
    if(!CapturedImeResultCurrent())return false;
    string normalized=NormalizeCommittedNewlines(text);
    bool matches=normalized.Length<=imeCapturedText.Length-imeCapturedConsumed&&
        String.CompareOrdinal(imeCapturedText,imeCapturedConsumed,normalized,0,normalized.Length)==0;
    if(matches)imeCapturedConsumed+=normalized.Length;
    if(!matches||imeCapturedConsumed>=imeCapturedText.Length)ClearCapturedImeResult();
    return matches;
}
void ImeResultEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){
    imeResultEntering=imeCommitPending>0;
    if(!imeResultEntering||e.Text==null||e.Text.Length==0)return;
    int consumedPending;
    if(ConsumeCapturedImeResult(e.Text,out consumedPending)){
        imeCommitPending=Math.Max(0,imeCommitPending-consumedPending);
        imeResultDelivered=imeCommitPending<=0;
        e.Handled=true;
        if(imeResultDelivered){
            if(imeComposing){imeCommitPending=0;imeCapturedRawText=null;imeCapturedRawConsumed=0;}
            else{ClearCommitPending();CancelCompositionSession();}
        }
        if(ImeTrace.Enabled)ImeTrace.Write("duplicate result dropped text="+TraceText(e.Text)+" pending="+imeCommitPending);
        NotifyCompositionSettledIfIdle();
        return;
    }
    imeCommitPending=Math.Max(0,imeCommitPending-e.Text.Length);
    if(imeCommitPending>0)return;
    imeCapturedRawText=null;imeCapturedRawConsumed=0;
    imeResultDelivered=true;
    NotifyCompositionSettledIfIdle();
}
void ImeSourceChanged(object sender,SourceChangedEventArgs e){HookIme();}
bool imeRebindPending;Window imeActivationWindow;
int imeRebindTick;
internal void NoteInactiveImeFocus(){var window=HookImeActivation();imeRebindPending=window!=null&&!window.IsActive;if(imeRebindPending)imeRebindTick=Environment.TickCount;}
Window HookImeActivation(){var window=Window.GetWindow(this);if(window==null||Object.ReferenceEquals(window,imeActivationWindow))return window;if(imeActivationWindow!=null){imeActivationWindow.Activated-=ImeWindowActivated;imeActivationWindow.Deactivated-=ImeWindowDeactivated;}imeActivationWindow=window;window.Activated+=ImeWindowActivated;window.Deactivated+=ImeWindowDeactivated;return window;}
void ImeWindowDeactivated(object sender,EventArgs e){}
void ImeWindowActivated(object sender,EventArgs e){if(imeRebindPending&&unchecked(Environment.TickCount-imeRebindTick)>30000)imeRebindPending=false;if(imeRebindPending)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(RebindImeAfterActivation));}
void RebindImeAfterActivation(){if(!imeRebindPending)return;imeRebindPending=false;if(!TextArea.IsKeyboardFocused||!Options.EnableImeSupport||imeActivationWindow==null||!imeActivationWindow.IsActive)return;
/* Use a real focus round trip: toggling EnableImeSupport on the focused editor can leave the Korean TSF IME stuck in English. */
System.Windows.Input.Keyboard.Focus(this);if(!TextArea.IsKeyboardFocused)TextArea.Focus();}
void HookIme(){if(!imeFocusHooked){imeFocusHooked=true;/* AvalonEdit rebinds a startup IME context on WM_NCACTIVATE; a second rebind can leave the Korean IME stuck in English. */
TextArea.GotKeyboardFocus+=delegate{ScheduleImeUi();};Loaded+=delegate{HookImeActivation();};TextArea.LostKeyboardFocus+=delegate{imeRectangleRefused=false;SetImeInline(null);ScheduleImeUi();if(!imeComposing||FocusInOtherTextInput(TextArea))ReleaseImeUiState(true);};TextArea.PreviewKeyDown+=ImeHanjaKeyDown;}var window=PresentationSource.FromVisual(TextArea) as System.Windows.Interop.HwndSource;if(Object.ReferenceEquals(window,imeSource))return;if(imeSource!=null){try{imeSource.RemoveHook(ImeProc);}catch(Exception){}}imeSource=window;if(window!=null)window.AddHook(ImeProc);}
void UnhookIme(){imeRectangleRefused=false;SetImeInline(null);ReleaseImeUiState(true);if(imeActivationWindow!=null){imeActivationWindow.Activated-=ImeWindowActivated;imeActivationWindow.Deactivated-=ImeWindowDeactivated;imeActivationWindow=null;}imeRebindPending=false;if(Object.ReferenceEquals(imeHanjaOwner,this))imeHanjaOwner=null;if(imeSource==null)return;try{imeSource.RemoveHook(ImeProc);}catch(Exception){}imeSource=null;}
// WPF cannot focus the TextArea until the editor template connects it to a presentation source.
protected override void OnGotKeyboardFocus(System.Windows.Input.KeyboardFocusChangedEventArgs e){
    base.OnGotKeyboardFocus(e);
    if(e.NewFocus!=this||TextArea.IsKeyboardFocusWithin)return;
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{if(IsKeyboardFocusWithin&&!TextArea.IsKeyboardFocusWithin)TextArea.Focus();}));
}
void ImePreviewLostKeyboardFocus(object sender,System.Windows.Input.KeyboardFocusChangedEventArgs e){
    if(e.OldFocus!=TextArea||!TextArea.IsKeyboardFocusWithin)return;
    if(ImeTrace.Enabled)ImeTrace.Write("source PreviewLostKeyboardFocus new="+(e.NewFocus==null?"null":e.NewFocus.GetType().Name)+" handled="+e.Handled+" "+CompositionState());
    if(Program.IsSelfTest||!OwnsActiveComposition)return;
    CommitCompositionText("preview lost keyboard focus");
}
void ImeMouseDown(object sender,System.Windows.Input.MouseButtonEventArgs e){
    if(e.ChangedButton!=System.Windows.Input.MouseButton.Left)return;
    imeLastWpfPressTick=Environment.TickCount;imeHasWpfPress=true;
    DisarmButtonCaret();
    if(imeComposing)CompleteComposition();
}
bool OffsetAtPoint(Point point,out int offset){
    offset=0;
    var view=TextArea.TextView;var document=Document;
    if(document==null||view==null)return false;
    if(point.X<0||point.Y<0||point.X>view.ActualWidth||point.Y>=view.ActualHeight)return false;
    // AvalonEdit's GetPosition returns null below the last visual line even when the click is inside the editor.
    Point local=point+view.ScrollOffset;
    double height=view.DocumentHeight;
    if(height>0&&local.Y>=height)local.Y=Math.Max(0,height-0.001);
    TextViewPosition? hit=view.GetPosition(local);
    if(!hit.HasValue)hit=view.GetPositionFloor(local);
    if(!hit.HasValue)return false;
    DocumentLine line=document.GetLineByNumber(Math.Max(1,Math.Min(hit.Value.Line,document.LineCount)));
    VisualLine visual=view.GetOrConstructVisualLine(line);
    if(visual==null)return false;
    offset=visual.FirstDocumentLine.Offset+visual.GetRelativeOffset(Math.Max(0,hit.Value.VisualColumn));
    offset=Math.Max(0,Math.Min(offset,document.TextLength));
    if(ImeTrace.Enabled)ImeTrace.Write("ime caret place y="+local.Y+"/"+height+" line="+hit.Value.Line+" column="+hit.Value.VisualColumn+" offset="+offset+" old="+CaretOffset);
    return true;
}
// An IMM32/TSF IME can consume the click that commits composition before WPF raises PreviewMouseDown.
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]internal struct ImeScreenPoint{public int X;public int Y;}
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool GetCursorPos(out ImeScreenPoint point);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr WindowFromPoint(ImeScreenPoint point);
bool imeBtnPending;int imeBtnArmTick,imeBtnRaw,imeBtnLength,imeBtnSessionId;bool imeBtnShift;TextAnchor imeBtnOld,imeBtnTarget;TextDocument imeBtnDocument;
bool imePressWatching,imePressDown;int imeBtnStableLength=-1,imeBtnStableTick;int imeLastWpfPressTick;bool imeHasWpfPress;
int imePressWatchStart;
int imeCompositionFreeTick;bool imeHasCompositionFree;
internal static bool RecentTick(bool recorded,int tick,int now,int window){if(!recorded)return false;int elapsed=unchecked(now-tick);return elapsed>=0&&elapsed<window;}
System.Windows.Threading.DispatcherTimer imeBtnTimer;System.Windows.Window imeBtnWindow;
void ImeBtnKeyDown(object sender,System.Windows.Input.KeyEventArgs e){if(imeBtnPending)TryPlacePressCaret(true);}
void ImeHanjaKeyDown(object sender,System.Windows.Input.KeyEventArgs e){
var key=e.Key==System.Windows.Input.Key.ImeProcessed?e.ImeProcessedKey:e.Key;
if(key==System.Windows.Input.Key.HanjaMode&&KoreanLayout()&&(imeComposing||IsParkedOnThisWindow())){if(imeComposing)imeHanjaAtCaret=true;RestoreParkedForm();if(ImeTrace.Enabled)ImeTrace.Write("ime hanja key");}}
void ImeBtnMouseDown(object sender,System.Windows.Input.MouseButtonEventArgs e){imeLastWpfPressTick=Environment.TickCount;imeHasWpfPress=true;DisarmButtonCaret();}
void DisarmButtonCaret(){
    imeBtnPending=false;imeBtnOld=null;imeBtnTarget=null;imeBtnDocument=null;imeBtnStableTick=0;
    TextArea.PreviewKeyDown-=ImeBtnKeyDown;
    if(imeBtnWindow!=null){imeBtnWindow.PreviewMouseDown-=ImeBtnMouseDown;imeBtnWindow=null;}
    if(!imePressWatching&&imeBtnTimer!=null)imeBtnTimer.Stop();
}
void StartPressWatch(){
    if(Program.IsSelfTest)return;
    if(imePressWatching&&imeBtnTimer!=null)return;
    imePressWatching=true;
    imePressWatchStart=Environment.TickCount;
    imePressDown=(GetAsyncKeyState(0x01)&0x8000)!=0;imePressQueued=false;
    if(ImeTrace.Enabled)ImeTrace.Write("ime press watch start down="+imePressDown);
    EnsurePressTimer();
}
void StopPressWatch(){if(ImeTrace.Enabled&&imePressWatching)ImeTrace.Write("ime press watch stop pending="+imeBtnPending);imePressWatching=false;if(!imeBtnPending&&imeBtnTimer!=null)imeBtnTimer.Stop();}
void EnsurePressTimer(){
    if(imeBtnTimer==null){imeBtnTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(15)};imeBtnTimer.Tick+=delegate{PressWatchTick();};}
    imeBtnTimer.Stop();imeBtnTimer.Start();
}
bool imePressQueued;
void NoteMouseCommit(){
    if(imeBtnPending)return;
    short state=GetAsyncKeyState(0x01);
    // Reading GetAsyncKeyState can consume the press bit before the poll sees a click whose button is already up.
    if((state&0x0001)!=0)imePressQueued=true;
    if((state&0x8000)==0)return;
    NotePressCaret();
}
void NotePressCaret(){
    if(Program.IsSelfTest)return;
    try{
        if(RecentTick(imeHasWpfPress,imeLastWpfPressTick,Environment.TickCount,200))return;
        var window=System.Windows.Window.GetWindow(this);
        if(window==null||!window.IsActive||!TextArea.IsKeyboardFocusWithin)return;
        if((System.Windows.Input.Keyboard.Modifiers&(System.Windows.Input.ModifierKeys.Shift|System.Windows.Input.ModifierKeys.Control|System.Windows.Input.ModifierKeys.Alt))!=0)return;
        var view=TextArea.TextView;var document=Document;
        if(view==null||document==null||imeSource==null||PresentationSource.FromVisual(view)==null)return;
        ImeScreenPoint cursor;
        if(!GetCursorPos(out cursor))return;
        if(WindowFromPoint(cursor)!=imeSource.Handle)return;
        Point local=view.PointFromScreen(new Point(cursor.X,cursor.Y));
        int offset;
        if(!PressOffsetAt(local,out offset))return;
        ArmPressCaret(offset,document);
    }catch(Exception){DisarmButtonCaret();}
}
bool PressOffsetAt(Point local,out int offset){
    offset=0;
    var view=TextArea.TextView;var document=Document;
    if(view==null||document==null)return false;
    if(local.X<0||local.Y<0||local.X>view.ActualWidth||local.Y>=view.ActualHeight)return false;
    if(PressHandledElsewhere!=null){
        var args=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left);
        args.RoutedEvent=UIElement.PreviewMouseDownEvent;args.Source=TextArea;
        if(PressHandledElsewhere(args))return false;
    }
    return BodyOffsetAt(local,out offset);
}
internal bool BodyOffsetAt(Point local,out int offset){
    offset=0;
    var view=TextArea.TextView;var document=Document;
    if(view==null||document==null)return false;
    if(local.X<0||local.Y<0||local.X>view.ActualWidth||local.Y>=view.ActualHeight)return false;
    bool placed=false;
    if(TableOffsetAt!=null){
        try{placed=TableOffsetAt(local,out offset);}
        catch(Exception){placed=false;}
    }
    if(!placed){if(!OffsetAtPoint(local,out offset))return false;}
    return true;
}
void ArmPressCaret(int rawOffset,TextDocument document){
    int start=Math.Max(0,Math.Min(CaretOffset,document.TextLength)),end=start;
    if(imeSessionOpen&&imeSessionStart!=null&&imeSessionEnd!=null&&Object.ReferenceEquals(document,imeSessionDocument)&&!imeSessionStart.IsDeleted&&!imeSessionEnd.IsDeleted){start=imeSessionStart.Offset;end=imeSessionEnd.Offset;}
    if(rawOffset>=start&&rawOffset<=end)rawOffset=end;
    imeBtnTarget=document.CreateAnchor(rawOffset);imeBtnTarget.MovementType=AnchorMovementType.AfterInsertion;
    imeBtnOld=document.CreateAnchor(Math.Max(0,Math.Min(CaretOffset,document.TextLength)));imeBtnOld.MovementType=AnchorMovementType.AfterInsertion;
    imeBtnDocument=document;imeBtnArmTick=Environment.TickCount;imeBtnPending=true;
    imeBtnRaw=rawOffset;imeBtnLength=document.TextLength;imeBtnShift=rawOffset>=end;imeBtnSessionId=imeSessionId;
    imeBtnStableLength=imeBtnLength;imeBtnStableTick=0;
    if(ImeTrace.Enabled)ImeTrace.Write("ime press armed raw="+rawOffset+" point="+end+" start="+start+" len="+imeBtnLength+" caret="+CaretOffset);
    TextArea.PreviewKeyDown-=ImeBtnKeyDown;TextArea.PreviewKeyDown+=ImeBtnKeyDown;
    var window=System.Windows.Window.GetWindow(this);
    if(imeBtnWindow!=null&&!Object.ReferenceEquals(imeBtnWindow,window)){imeBtnWindow.PreviewMouseDown-=ImeBtnMouseDown;imeBtnWindow=null;}
    if(window!=null){imeBtnWindow=window;window.PreviewMouseDown-=ImeBtnMouseDown;window.PreviewMouseDown+=ImeBtnMouseDown;}
    EnsurePressTimer();
}
void PressWatchTick(){
    int nowTick=Environment.TickCount;
    if(imePressWatching&&unchecked(nowTick-imePressWatchStart)>60000)StopPressWatch();
    if(!imePressWatching&&!imeBtnPending){if(imeBtnTimer!=null)imeBtnTimer.Stop();return;}
    if(imePressWatching)SampleImePress();
    if(imeBtnPending){
        if(unchecked(nowTick-imeBtnArmTick)>800){
            if(ImeTrace.Enabled)ImeTrace.Write("ime press caret gave up raw="+imeBtnRaw+" composing="+imeComposing+" pending="+imeCommitPending+" session="+imeSessionId+"/"+imeBtnSessionId+" "+CompositionState());
            DisarmButtonCaret();return;
        }
        TryPlacePressCaret(false);
    }
    if(imePressWatching&&!imeBtnPending&&!imeComposing&&imeCommitPending<=0)StopPressWatch();
}
void SampleImePress(){
    short state=GetAsyncKeyState(0x01);
    bool down=(state&0x8000)!=0;
    bool edge=(down||(state&0x0001)!=0||imePressQueued)&&!imePressDown;imePressQueued=false;
    imePressDown=down;
    if(!edge||imeBtnPending)return;
    NotePressCaret();
}
bool PressStoreFree(int now){
    if(imeCommitPending>0)return false;
    if(imeSessionOpen&&imeSessionId==imeBtnSessionId){
        // Moving the caret while IMM still holds the composition can redirect the eventual commit to the clicked position.
        if(NativeEditorCompositionActive()||imeComposing)return false;
    }
    return true;
}
void TryPlacePressCaret(bool immediate){
    if(!imeBtnPending)return;
    int now=Environment.TickCount;
    if(!PressStoreFree(now))return;
    if(!immediate){
        int length=Document==null?-1:Document.TextLength;
        if(length==imeBtnLength){
            if(unchecked(now-imeBtnArmTick)<60||RecentTick(imeHasCompositionFree,imeCompositionFreeTick,now,100))return;
        }
        if(length!=imeBtnStableLength){imeBtnStableLength=length;imeBtnStableTick=now;return;}
        if(imeBtnStableTick==0){imeBtnStableTick=now;return;}
        if(unchecked(now-imeBtnStableTick)<40)return;
    }
    PlacePressCaret();
}
void PlacePressCaret(){
    var old=imeBtnOld;var target=imeBtnTarget;var document=imeBtnDocument;int raw=imeBtnRaw,armLength=imeBtnLength;bool shift=imeBtnShift;
    DisarmButtonCaret();
    try{
        if(!TextArea.IsKeyboardFocusWithin)return;
        if(old==null||target==null||old.IsDeleted||target.IsDeleted||!Object.ReferenceEquals(Document,document))return;
        if(SelectionLength!=0||CaretOffset!=old.Offset)return;
        int anchorOffset=Math.Max(0,Math.Min(target.Offset,Document.TextLength));
        int delta=Document.TextLength-armLength;
        int offset=Math.Max(0,Math.Min(shift?raw+delta:raw,Document.TextLength));
        if(ImeTrace.Enabled)ImeTrace.Write("ime press caret raw="+raw+" delta="+delta+" shift="+shift+" anchor="+anchorOffset+" chosen="+offset+" caret="+CaretOffset);
        if(offset==CaretOffset)return;
        if(ImeTrace.Enabled)ImeTrace.Write("ime press caret placed at offset "+offset);
        imeClickPlacing=true;
        try{
            Select(offset,0);
            int placed=CaretOffset;var location=Document.GetLocation(placed);
            ScrollTo(location.Line,location.Column);MarkdownLivePreview.Session.SafeBringCaretToView(TextArea);
        }finally{imeClickPlacing=false;}
    }catch(Exception){}
}
internal void BeginCompositionCommit(){
if(imeCommitTarget>=0&&Object.ReferenceEquals(Document,imeCommitTargetDocument)&&PendingCommitOnly)return;
#if PROBES
CompositionRequests++;CompositionRequestCaret=CaretOffset;
#endif
if(!ImeBusy&&!TextArea.IsKeyboardFocusWithin&&FocusInOtherTextInput(TextArea))return;
if(imeCommitTarget<0)RememberCommitTypingState();imeCommitTarget=CaretOffset;imeCommitTargetTick=Environment.TickCount;imeCommitTargetDocument=Document;if(CommitCompositionText("mouse down"))return;if(TextArea.IsKeyboardFocusWithin)CompleteWindowComposition(TextArea);}
void CompositionCommitEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){
if(e.Handled||String.IsNullOrEmpty(e.Text))return;
if(imeCommitTarget>=0&&(!Object.ReferenceEquals(Document,imeCommitTargetDocument)||(!imeResultEntering&&!ImeBusy&&unchecked(Environment.TickCount-imeCommitTargetTick)>250)))ClearCommitPending();
if(imeCommitTarget<0&&(imeDeferredTextSelection||DeferredRectangleIme())&&(imeResultEntering||imeCapturing||imeComposing)){
    RememberCommitTypingState();
    imeCommitTarget=imeDeferredTextSelection?imeDeferredCaret:CaretOffset;imeCommitTargetDocument=Document;
}
int landed;
if(imeCommitTarget<0){
    int caret=CaretOffset;
    if(imeResultEntering&&(imeGapResult!=null||TextArea.Selection.IsEmpty)&&ShouldBatchImeGap(caret,e.Text)){
        e.Handled=true;
        AppendImeGapResult(caret,e.Text,out landed);
    }
    return;
}
int at;
if(!ImeSessionPoint(out at))at=imeCommitTarget;
if(ImeTrace.Enabled)ImeTrace.Write("commit enter at="+at+" caret="+CaretOffset+" text="+TraceText(e.Text)+" session="+imeSessionId);
e.Handled=true;
if(TryInsertImeResult(at,e.Text,out landed))imeCommitTarget=landed;
imeCommitTargetTick=Environment.TickCount;imeCommitTargetDocument=Document;
if(imeCommitPending<=0){
    bool continuing=imeComposing&&rectangleIme!=null&&rectangleIme.Active&&DeferredRectangleIme()&&Object.ReferenceEquals(imeDeferredSelection,TextArea.Selection);
    ClearCommitPending();
    if(!continuing)CancelCompositionSession();
}
}
bool DeferredRectangleIme(){return RectangleSelectionHelper.HasMultipleRows(imeDeferredSelection as RectangleSelection);}
void CaretPositionChangedForCommit(object sender,EventArgs e){
if(imeCommitInserting==true)return;
if(ImeBusy)return;
if(CaretGuardChangedForTable!=null)CaretGuardChangedForTable();
if(!imeClickPlacing){
if(imeCommitTarget>=0)ClearCommitPending();
if(imeSessionOpen)CancelCompositionSession();
}
}
bool imeWindowSizing;ImeRect imeCompositionWindowRect;
bool ImeWindowMovedSinceComposition(IntPtr hwnd){ImeRect now;if(!GetWindowRect(hwnd,out now))return false;return now.Left!=imeCompositionWindowRect.Left||now.Top!=imeCompositionWindowRect.Top||now.Right!=imeCompositionWindowRect.Right||now.Bottom!=imeCompositionWindowRect.Bottom;}
internal Func<int,int,MarkdownLivePreview.GuardOutcome> GuardedSelectionClear;
bool tableRectangleGuard=true;
internal bool TableRectangleGuard{
    get{return tableRectangleGuard;}
    set{if(value!=tableRectangleGuard)EndRectangleIme();tableRectangleGuard=value;}
}
MarkdownLivePreview.Session rectangleEditSession;
internal MarkdownLivePreview.Session RectangleEditSession{
    get{return rectangleEditSession;}
    set{if(!Object.ReferenceEquals(value,rectangleEditSession))EndRectangleIme();rectangleEditSession=value;}
}
internal bool RefusesRectangleEdit(){
    return (RectangleEditSession!=null||TableRectangleGuard)&&MarkdownLivePreview.Session.RectangleRowsProtected(TextArea,RectangleEditSession);
}
MarkdownLivePreview.GuardOutcome PrepareImeSelection(bool deferTextSelection){
    var selection=TextArea.Selection;
    if(!deferTextSelection||Document==null||selection.IsEmpty||RectangleSelectionHelper.HasMultipleRows(selection as RectangleSelection))return ClearSelectionForImeComposition();
    ClearDeferredImeSelection();
    var segment=selection.SurroundingSegment;
    var session=RectangleEditSession;
    if(segment==null||segment.Length<=0||session!=null&&!session.CanReplaceSelectionForIme(segment.Offset,segment.Length))
        return MarkdownLivePreview.GuardOutcome.Refused;
    DeferImeSelection();
    imeDeferredCaret=CaretOffset;imeDeferredTextSelection=true;
    return MarkdownLivePreview.GuardOutcome.Applied;
}
internal MarkdownLivePreview.GuardOutcome ClearSelectionForImeComposition(){
ClearDeferredImeSelection();
if(IsReadOnly||Document==null)return MarkdownLivePreview.GuardOutcome.PassThrough;
var selection=TextArea.Selection;
if(RefusesRectangleEdit()){
    if(RectangleEditSession==null)TextArea.ClearSelection();
    return MarkdownLivePreview.GuardOutcome.Refused;
}
if(selection.IsEmpty){
    if(RectangleSelectionHelper.HasMultipleRows(selection as RectangleSelection)){DeferImeSelection();return MarkdownLivePreview.GuardOutcome.Applied;}
    return MarkdownLivePreview.GuardOutcome.PassThrough;
}
if(GuardedSelectionClear!=null){
var segment=TextArea.Selection.SurroundingSegment;
if(segment!=null&&segment.Length>0){
var outcome=GuardedSelectionClear(segment.Offset,segment.Length);
if(outcome!=MarkdownLivePreview.GuardOutcome.PassThrough)return outcome;
}
}
if(RectangleSelectionHelper.HasMultipleRows(selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection)){
DeferImeSelection();
return MarkdownLivePreview.GuardOutcome.Applied;
}
System.Windows.Documents.EditingCommands.Delete.Execute(null,TextArea);
return MarkdownLivePreview.GuardOutcome.Applied;
}
bool RectanglePreClearRefused(){
    var rectangle=TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
    if(rectangle==null||!RectangleSelectionHelper.HasMultipleRows(rectangle)||!CjkLayout())return false;
    return ClearSelectionForImeComposition()==MarkdownLivePreview.GuardOutcome.Refused;
}
bool imeRectangleRefused,imeRectangleCancelling;
internal bool RefuseRectangleImeStart(IntPtr hwnd){
    EndRectangleIme();
    if(!RefusesRectangleEdit()&&!RectanglePreClearRefused()){
        var box=TextArea.Selection as RectangleSelection;
        if(Document!=null&&RectangleSelectionHelper.HasMultipleRows(box))BeginRectangleIme(box,true);
        return false;
    }
    imeRectangleRefused=true;
    IntPtr context=hwnd==IntPtr.Zero?IntPtr.Zero:ImmGetContext(hwnd);
    if(context!=IntPtr.Zero){imeRectangleCancelling=true;try{ImmNotifyIME(context,0x15,0x4,0);}finally{imeRectangleCancelling=false;ImmReleaseContext(hwnd,context);}}
    var owner=Window.GetWindow(this) as MainWindow;
    if(owner!=null)owner.ShowRectangleRefusalNotice();
    return true;
}
IntPtr ImeProc(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled){
    if(msg==0x010D)ClearCapturedImeResult();
    bool deferSelectionStart=msg==0x010D&&!KoreanLayout()&&CjkLayout();
    IntPtr response=ProcessImeMessage(hwnd,msg,wParam,lParam,ref handled,deferSelectionStart);
    if(msg==0x010D||msg==0x010F||msg==0x010E)NotifyCompositionState();
    return response;
}
IntPtr ProcessImeMessage(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled,bool deferSelectionStart){
if(msg==0x010D&&!imeRectangleCancelling){imeRectangleRefused=false;if(TextArea.IsKeyboardFocused&&!IsReadOnly){
if(RefuseRectangleImeStart(hwnd)){EndCompositionInline(false,IntPtr.Zero,false);handled=true;return IntPtr.Zero;}
if((deferSelectionStart||CjkLayout())&&!(imeDeferredSelection!=null&&Object.ReferenceEquals(imeDeferredSelection,TextArea.Selection)&&Document!=null&&Object.ReferenceEquals(imeDeferredVersion,Document.Version))){
if(PrepareImeSelection(deferSelectionStart)==MarkdownLivePreview.GuardOutcome.Refused){
EndRectangleIme();
imeRectangleRefused=true;
IntPtr refusedContext=hwnd==IntPtr.Zero?IntPtr.Zero:ImmGetContext(hwnd);
if(refusedContext!=IntPtr.Zero){imeRectangleCancelling=true;try{ImmNotifyIME(refusedContext,0x15,0x4,0);}finally{imeRectangleCancelling=false;ImmReleaseContext(hwnd,refusedContext);}}
EndCompositionInline(false,IntPtr.Zero,false);handled=true;return IntPtr.Zero;
}
}
}}
if(imeRectangleRefused&&(msg==0x010F||msg==0x010E)){if(!TextArea.IsKeyboardFocusWithin)imeRectangleRefused=false;else{if(msg==0x010E&&!imeRectangleCancelling)imeRectangleRefused=false;handled=true;return IntPtr.Zero;}}
if(msg==0x0231)imeWindowSizing=true;else if(msg==0x0232)imeWindowSizing=false;
if(ImeTrace.Enabled&&(msg==0x0006||msg==0x001C||msg==0x0007||msg==0x0008||msg==0x0086||msg==0x0281||msg==0x0051))ImeTrace.Write("ime wnd msg=0x"+msg.ToString("X")+" wParam=0x"+wParam.ToInt64().ToString("X")+" lParam=0x"+lParam.ToInt64().ToString("X")+" foreground="+(GetForegroundWindow()==hwnd)+" focused="+TextArea.IsKeyboardFocused);
if(ImeTrace.Enabled){if(msg==0x010D||msg==0x010E||msg==0x010F)ImeTrace.Write("ime msg=0x"+msg.ToString("X")+" lParam=0x"+lParam.ToInt64().ToString("X")+" composing="+imeComposing+" pending="+imeCommitPending);else if(msg==0x0286)ImeTrace.Write("ime WM_IME_CHAR char="+(char)(wParam.ToInt64()&0xFFFF)+" composing="+imeComposing);}
if(msg==0x010D&&FocusInOtherTextInput(TextArea))ReleaseImeUiState(hwnd,false,true);
if(msg==0x010D&&(IsReadOnly||!TextArea.IsKeyboardFocusWithin)){EndCompositionInline(false,IntPtr.Zero,false);return IntPtr.Zero;}
if(msg==0x010F&&!imeComposing&&(IsReadOnly||!TextArea.IsKeyboardFocusWithin))return IntPtr.Zero;
if(msg==0x010F&&!TextArea.IsKeyboardFocusWithin&&(FocusInOtherTextInput(TextArea)||!imeComposing))return IntPtr.Zero;
if(msg==0x010D||msg==0x010F){imeLastCompositionTick=Environment.TickCount;GetWindowRect(hwnd,out imeCompositionWindowRect);}
if(msg==0x010D&&TextArea.IsKeyboardFocused&&!KoreanLayout())UnparkImeForm(hwnd,true);
if(msg==0x010D){imeBoxMoved=IntPtr.Zero;imeBoxUnmovable=IntPtr.Zero;}
// The Korean IME can paint its syllable box before the WinEvent hook hides it; park the form only when inline rendering supplies the text.
if(msg==0x010D&&TextArea.IsKeyboardFocused&&KoreanLayout()){bool native=NativeCompositionHere();imeKoreanBoxes=!native;imeHanjaAtCaret=false;imeHanjaOwner=this;WatchHanjaKey();WatchImeBoxes();if(native)ReleaseImeUiState(hwnd,true,true);else ParkImeForm(hwnd);}
if(msg==0x010D){bool hideBoxes=TextArea.IsKeyboardFocused&&!KoreanLayout()&&CjkLayout();if(hideBoxes)imeCompOwner=this;if(hideBoxes||Object.ReferenceEquals(imeCompOwner,this))HideCompositionBoxes(hideBoxes);}
if(msg==0x010D){imeComposing=true;imeCompositionEnded=false;imeResultDelivered=false;ForgetCommitTypingState();BeginImeSession();StartPressWatch();ApplyCompositionFont(hwnd);QueueCompositionFont(hwnd);}
else if(msg==0x010F){imePressWatchStart=Environment.TickCount;long flags=lParam.ToInt64();string result=null;int compositionLength=-1;if(flags==0){compositionLength=0;SetImeInline(null);}
else if((flags&0x0800)!=0||(flags&0x0008)!=0||(flags&0x0001)!=0){string compositionText=null;IntPtr context=ImmGetContext(hwnd);if(context!=IntPtr.Zero){try{if((flags&0x0800)!=0)result=ReadNormalizedImeString(context,0x0800,false);compositionText=ReadNormalizedImeString(context,0x0008,true);compositionLength=compositionText==null?0:compositionText.Length;imeAttrs=null;imeCursor=-1;if(compositionLength>0&&!KoreanLayout()&&CjkLayout()){imeAttrs=ReadImeAttr(context);imeCursor=ImmGetCompositionStringW(context,0x0080,IntPtr.Zero,0);}}finally{ImmReleaseContext(hwnd,context);}}
if(compositionLength>=0)SetImeInline(compositionLength>0&&CjkLayout()?compositionText:null,imeAttrs,imeCursor);}
else if((flags&0x0010)!=0||(flags&0x0080)!=0){string attrText=null;IntPtr attrContext=ImmGetContext(hwnd);if(attrContext!=IntPtr.Zero){try{attrText=ReadNormalizedImeString(attrContext,0x0008,true);compositionLength=attrText==null?0:attrText.Length;if(compositionLength>0){imeAttrs=null;imeCursor=-1;if(!KoreanLayout()&&CjkLayout()){imeAttrs=ReadImeAttr(attrContext);imeCursor=ImmGetCompositionStringW(attrContext,0x0080,IntPtr.Zero,0);}}}finally{ImmReleaseContext(hwnd,attrContext);}}
if(compositionLength>0)SetImeInline(CjkLayout()?attrText:null,imeAttrs,imeCursor);else compositionLength=-1;}
NoteImeComposition(flags,result,compositionLength);if((flags&0x0800)!=0&&result!=null)NoteMouseCommit();ApplyCompositionFont(hwnd);QueueCompositionFont(hwnd);}
else if(msg==0x010E){
    imeCompositionEnded=true;
    if(!NativeEditorCompositionActive()){
        FinishImeComposition();
        ReleaseImeUiState(hwnd,TextArea.IsKeyboardFocused);
    }else ArmImeTimeout();
}
else if(msg==0x0281&&wParam!=IntPtr.Zero){QueueCompositionFont(hwnd);
long contextFlags=lParam.ToInt64();if((contextFlags&0x80000000L)!=0&&TextArea.IsKeyboardFocused&&CjkLayout()){handled=true;return DefWindowProcW(hwnd,msg,wParam,new IntPtr(unchecked((int)(contextFlags&0x7FFFFFFFL))));}}
else if(msg==0x0051){ScheduleImeUi();if(!KoreanLayout())ReleaseImeUiState(true);}
else if(msg==0x0282){long notify=wParam.ToInt64()&0xFFFF;if(notify==0x000A||notify==0x000B)ScheduleCompositionFont();
if(notify==0x000B&&imeKoreanBoxes&&SuppressCompositionFormWrite()&&ParkImeForm(hwnd)){handled=true;return IntPtr.Zero;}
if(notify==0x000B&&imeComposing&&!imeCandidateQueued&&TextArea.IsKeyboardFocused&&CjkLayout()&&(!KoreanLayout()||imeHanjaAtCaret||NativeCompositionHere())&&imeInline!=null&&imeInline.Text!=null){imeCandidateQueued=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(PlaceImeCandidate));}}
if(msg==0x0288){long request=wParam.ToInt64();if(ImeTrace.Enabled)ImeTrace.Write("ime request 0x"+request.ToString("X")+" composing="+imeComposing+" focused="+TextArea.IsKeyboardFocused);
// Window moves and resizes can also issue IMR_QUERYCHARPOSITION without a preceding composition update.
if(request==0x0006&&TextArea.IsKeyboardFocused&&KoreanLayout()&&unchecked(Environment.TickCount-imeLastCompositionTick)>100&&!imeWindowSizing&&!ImeWindowMovedSinceComposition(hwnd)&&!RecentTick(imeHasScroll,imeLastScrollTick,Environment.TickCount,100)&&((imeComposing&&!imeHanjaAtCaret)||(!imeComposing&&imeParkedWindow==hwnd))){if(imeComposing)imeHanjaAtCaret=true;RestoreParkedForm();if(ImeTrace.Enabled)ImeTrace.Write("ime hanja (lone request)");}
if(request==0x0006&&lParam!=IntPtr.Zero&&TextArea.IsKeyboardFocused&&(KoreanLayout()||AnswersCharPositionForCjk())&&AnswerCharPosition(hwnd,lParam)){handled=true;return new IntPtr(1);}}
return IntPtr.Zero;}
bool AnswersCharPositionForCjk(){
    if(!CjkLayout()||KoreanLayout())return false;
    return true;
}
bool KeepCjkCompositionWindow(){
    if(SuppressCompositionFormWrite())return true;
    bool keep=imeComposing&&imeInline!=null&&imeInline.Text!=null&&TextArea.IsKeyboardFocused&&!KoreanLayout()&&CjkLayout();
    if(keep&&!imeCandidateQueued){imeCandidateQueued=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(PlaceImeCandidate));}
    return keep;
}
bool InTableRow(){
    if(NativeCompositionHere())return true;
    var document=Document;var view=TextArea.TextView;
    if(document==null||view==null||view.Document!=document||document.IsInUpdate)return false;
    int offset=Math.Max(0,Math.Min(CaretOffset,document.TextLength));
    DocumentLine docLine=document.GetLineByOffset(offset);
    VisualLine visual=view.VisualLinesValid?view.GetVisualLine(docLine.LineNumber):null;
    if(visual==null){
        try{visual=view.GetOrConstructVisualLine(docLine);}
        catch(InvalidOperationException){return false;}
        catch(ArgumentException){return false;}
        catch(NullReferenceException){return false;}
    }
    if(visual==null||visual.IsDisposed||visual.Elements==null)return false;
    for(int i=0;i<visual.Elements.Count;i++)if(visual.Elements[i] is MarkdownLivePreview.TableRowElement)return true;
    return false;
}
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeCharPosition{public int dwSize;public int dwCharPos;public ImeScreenPoint pt;public int cLineHeight;public ImeRect rcDocument;}
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr hwnd,ref ImeScreenPoint point);
bool AnswerCharPosition(IntPtr hwnd,IntPtr lParam){
    try{return AnswerCharPositionCore(hwnd,lParam);}catch(InvalidOperationException){return false;}catch(ArgumentException){return false;}catch(NullReferenceException){return false;}
}
bool AnswerCharPositionCore(IntPtr hwnd,IntPtr lParam){
    var info=(ImeCharPosition)System.Runtime.InteropServices.Marshal.PtrToStructure(lParam,typeof(ImeCharPosition));
    if(info.dwSize<System.Runtime.InteropServices.Marshal.SizeOf(typeof(ImeCharPosition)))return false;
    var source=System.Windows.Interop.HwndSource.FromHwnd(hwnd);
    if(source==null||source.IsDisposed||source.RootVisual==null||source.CompositionTarget==null)return false;
    ImeScreenPoint at,docTop,docBottom;int height;bool saved;string path;
    if(!ImeCharPositionClientCore(source,info.dwCharPos,out at,out height,out docTop,out docBottom,out saved,out path))return false;
    ClientToScreen(hwnd,ref at);ClientToScreen(hwnd,ref docTop);ClientToScreen(hwnd,ref docBottom);
    if(!KoreanLayout()&&CjkLayout()){
        string fontKey;ImeFont compFont;bool hasFormTop;int formTop;
        if(!ReadCjkCompositionState(hwnd,out fontKey,out compFont,out hasFormTop,out formTop))fontKey=null;
        imeLastAnswerTop=at.Y;imeLastAnswerFont=fontKey;int bottom;
        if(fontKey!=null&&imeCompBoxBottoms.TryGetValue(fontKey,out bottom)){
            if(bottom>0&&Math.Abs(bottom-height)<=height/2)height=bottom;
        }else if(fontKey!=null&&hasFormTop){
            int gap=formTop-at.Y;
            if(gap>=0&&gap<=height/4){
                int box=EstimateGdiBoxHeight(hwnd,fontKey,ref compFont);
                int predicted=gap+box;
                if(box>0&&predicted>0&&predicted<height&&Math.Abs(predicted-height)<=height/2)height=predicted;
            }
        }
    }
    info.pt=at;info.cLineHeight=height;info.rcDocument.Left=docTop.X;info.rcDocument.Top=docTop.Y;info.rcDocument.Right=docBottom.X;info.rcDocument.Bottom=docBottom.Y;
    System.Runtime.InteropServices.Marshal.StructureToPtr(info,lParam,false);
    if(ImeTrace.Enabled)ImeTrace.Write("ime charposition pos="+info.dwCharPos+" at="+at.X+","+at.Y+" height="+height+" saved="+saved+" path="+path);
    return true;
}
internal bool ImeCharPositionClient(System.Windows.Interop.HwndSource source,int charPos,out ImeScreenPoint at,out int height,out ImeScreenPoint docTop,out ImeScreenPoint docBottom,out bool saved){
    string path;
    return ImeCharPositionClientCore(source,charPos,out at,out height,out docTop,out docBottom,out saved,out path);
}
bool ImeCharPositionClientCore(System.Windows.Interop.HwndSource source,int charPos,out ImeScreenPoint at,out int height,out ImeScreenPoint docTop,out ImeScreenPoint docBottom,out bool saved,out string path){
    at=new ImeScreenPoint();docTop=new ImeScreenPoint();docBottom=new ImeScreenPoint();height=0;saved=false;path="none";
    if(source==null||source.IsDisposed||source.RootVisual==null||source.CompositionTarget==null)return false;
    if(!source.RootVisual.IsAncestorOf(this))return false;
    var toRoot=TransformToAncestor(source.RootVisual);var toDevice=source.CompositionTarget.TransformToDevice;
    Rect projected;
    if(rectangleIme!=null&&rectangleIme.Active){
        if(!rectangleIme.CharacterRect(charPos,out projected))return false;
        Point point=toDevice.Transform(toRoot.Transform(TextArea.TextView.TranslatePoint(projected.TopLeft,this)));
        at.X=(int)point.X;at.Y=(int)point.Y;height=Math.Max(1,(int)Math.Round(projected.Height*toDevice.M22));path="rectangle";
        Point start=toDevice.Transform(toRoot.Transform(new Point(0,0))),end=toDevice.Transform(toRoot.Transform(new Point(ActualWidth,ActualHeight)));
        docTop.X=(int)start.X;docTop.Y=(int)start.Y;docBottom.X=(int)end.X;docBottom.Y=(int)end.Y;
        return true;
    }
    bool korean=KoreanLayout();bool inTable=!korean&&InTableRow();
    if(inTable&&CjkLayout()){
        var session=charPos>0||!TextArea.TextView.VisualLinesValid?MarkdownLivePreview.SessionFor(this):null;
        Rect character;Point cellPoint;double cellHeight;
        if(session!=null&&session.CompositionCharacterRect(charPos,out character,true)){
            cellPoint=character.TopLeft;cellHeight=character.Height;
        }else{
            double cellSize;Typeface cellFace;
            cellPoint=LiveCompositionGeometry.Position(this,out cellSize,out cellFace);
            if(Double.IsNaN(cellPoint.X)||Double.IsNaN(cellPoint.Y))return false;
            cellHeight=LiveCompositionGeometry.Metric(cellFace,cellSize).Height;
        }
        Point cellDevice=LiveCompositionGeometry.ToDevice(this,source,cellPoint);
        at.X=(int)cellDevice.X;at.Y=(int)cellDevice.Y;height=Math.Max(1,(int)Math.Round(cellHeight*toDevice.M22));path="cell";
        Point cellA=toDevice.Transform(toRoot.Transform(new Point(0,0))),cellB=toDevice.Transform(toRoot.Transform(new Point(ActualWidth,ActualHeight)));
        docTop.X=(int)cellA.X;docTop.Y=(int)cellA.Y;docBottom.X=(int)cellB.X;docBottom.Y=(int)cellB.Y;
        return true;
    }
    bool legacyPath=korean||inTable;
    Rect caret=RectFromCharacterIndex(CaretOffset,false,true);
    ImeInlineElement drawn=caret.IsEmpty?null:ImeDrawnElement();
    if(drawn!=null){
        Point top=toDevice.Transform(toRoot.Transform(caret.TopLeft));Point bottom=toDevice.Transform(toRoot.Transform(caret.BottomLeft));
        height=Math.Max(1,(int)Math.Round(bottom.Y-top.Y));
        at.X=(int)(top.X+ImeCharOffset(drawn.DrawnLine,drawn.Text==null?0:drawn.Text.Length,charPos,toDevice.M11));at.Y=(int)top.Y;
        if(legacyPath)RememberImeStart(top,bottom.Y-top.Y,drawn);
        path="drawn";
    }
    else if(legacyPath&&ImeStartRecent()){at.X=(int)(imeStartClient.X+ImeCharOffset(imeStartDrawn,imeStartLength,charPos,toDevice.M11));at.Y=(int)imeStartClient.Y;height=Math.Max(1,(int)Math.Round(imeStartHeight));path="remembered";}
    else if(!caret.IsEmpty){Point top=toDevice.Transform(toRoot.Transform(caret.TopLeft));Point bottom=toDevice.Transform(toRoot.Transform(caret.BottomLeft));at.X=(int)top.X;at.Y=(int)top.Y;height=Math.Max(1,(int)Math.Round(bottom.Y-top.Y));path="caret";}
    else{
        Rect constructed;ImeInlineElement constructedDrawn;
        if(ConstructCaretCharRect(out constructed,out constructedDrawn)){
            Point top=toDevice.Transform(toRoot.Transform(constructed.TopLeft));Point bottom=toDevice.Transform(toRoot.Transform(constructed.BottomLeft));
            height=Math.Max(1,(int)Math.Round(bottom.Y-top.Y));
            double charOffset=constructedDrawn!=null?ImeCharOffset(constructedDrawn.DrawnLine,constructedDrawn.Text==null?0:constructedDrawn.Text.Length,charPos,toDevice.M11):0;
            at.X=(int)(top.X+charOffset);at.Y=(int)top.Y;
            if(legacyPath&&at.X==-32000)at.X=-31999;
            path="constructed";
        }
        else if(legacyPath&&imeCaretFormSaved){saved=true;at=imeCaretForm.ptCurrentPos;height=Math.Max(1,(int)Math.Round(TextArea.TextView.DefaultLineHeight*toDevice.M22));path="saved";}
        else return false;
    }
    Point a=toDevice.Transform(toRoot.Transform(new Point(0,0))),b=toDevice.Transform(toRoot.Transform(new Point(ActualWidth,ActualHeight)));
    docTop.X=(int)a.X;docTop.Y=(int)a.Y;docBottom.X=(int)b.X;docBottom.Y=(int)b.Y;
    return true;
}
bool ConstructCaretCharRect(out Rect rect,out ImeInlineElement drawn){
    rect=Rect.Empty;drawn=null;
    var document=Document;var view=TextArea.TextView;
    if(document==null||view==null||view.Document!=document||document.IsInUpdate||!IsAncestorOf(view))return false;
    int offset=Math.Max(0,Math.Min(CaretOffset,document.TextLength));
    DocumentLine docLine=document.GetLineByOffset(offset);
    VisualLine visual=null;
    try{visual=view.GetOrConstructVisualLine(docLine);}
    catch(InvalidOperationException){return false;}
    catch(ArgumentException){return false;}
    catch(NullReferenceException){return false;}
    if(visual==null||visual.IsDisposed||visual.TextLines==null||visual.TextLines.Count==0)return false;
    var gen=imeInline;
    if(gen!=null&&gen.Text!=null&&visual.Elements!=null){
        for(int i=0;i<visual.Elements.Count;i++){
            var ime=visual.Elements[i] as ImeInlineElement;
            if(ime!=null&&ime.BuiltOffset==offset){drawn=ime;break;}
        }
    }
    int column;
    if(drawn!=null){
        column=drawn.VisualColumn;
    }else{
        int relative=offset-visual.FirstDocumentLine.Offset;
        if(relative<0)relative=0;
        column=visual.GetVisualColumn(relative);
    }
    if(column<0||column>visual.VisualLength)return false;
    System.Windows.Media.TextFormatting.TextLine textLine=visual.GetTextLine(column,false);
    if(textLine==null)return false;
    double x=visual.GetTextLineVisualXPosition(textLine,column);
    double yTop=visual.GetTextLineVisualYPosition(textLine,VisualYPosition.LineTop);
    double yBottom=visual.GetTextLineVisualYPosition(textLine,VisualYPosition.LineBottom);
    if(Double.IsNaN(x)||Double.IsNaN(yTop)||Double.IsNaN(yBottom))return false;
    Point top=view.TranslatePoint(new Point(x,yTop)-view.ScrollOffset,this);
    Point bottom=view.TranslatePoint(new Point(x,yBottom)-view.ScrollOffset,this);
    rect=new Rect(top.X,top.Y,0,Math.Max(1,bottom.Y-top.Y));
    return !rect.IsEmpty;
}
void NoteImeComposition(long flags,string resultText,int compositionLength){
    int resultLength=NormalizedImeLength(resultText);
    if(resultText!=null&&CapturedImeResultCurrent()){
        bool duplicate=String.Equals(NormalizeCommittedNewlines(resultText),imeCapturedText,StringComparison.Ordinal);
        ClearCapturedImeResult();
        if(duplicate&&resultLength>0){imeCapturedRawText=resultText.Substring(0,resultLength);imeCapturedRawConsumed=0;}
    }
    if(resultLength>0){imeCommitPending+=resultLength;imeCommitPendingTick=Environment.TickCount;imeResultDelivered=false;ArmImeTimeout();}
    if(compositionLength>0){imeComposing=true;imeCompositionEnded=false;imeResultDelivered=false;if(!imeSessionOpen)BeginImeSession();StartPressWatch();return;}
    if(compositionLength==0){
        if(!imeDeferredTextSelection||imeCommitPending>0||imeResultDelivered)FinishImeComposition();
        return;
    }
    imeComposing=true;if(!imeSessionOpen)BeginImeSession();
}
void FinishImeComposition(){
    EndCompositionInline(false,IntPtr.Zero,false);imeCompositionEnded=true;imeCompositionFreeTick=Environment.TickCount;imeHasCompositionFree=true;
    if(imeCommitPending==0){
        if(imeDeferredTextSelection){if(imeCapturing)return;ClearCommitPending();}
        CancelCompositionSession();NotifyCompositionSettledIfIdle();
    }
}
static int NormalizedImeLength(string text){
    if(String.IsNullOrEmpty(text))return 0;
    int length=text.Length;
    while(length>0&&text[length-1]=='\0')length--;
    return length;
}
internal static string ReadNormalizedImeString(IntPtr context, int kind, bool allowReadingFallback){
    int index,bytes;
    return ReadNormalizedImeStringCore(context,kind,allowReadingFallback,out index,out bytes);
}
static string ReadNormalizedImeStringCore(IntPtr context,int kind,bool allowReadingFallback,out int index,out int bytes){
    index=kind;
    bytes=ImmGetCompositionStringW(context,index,IntPtr.Zero,0);
    if(bytes<=0&&allowReadingFallback&&kind==0x0008){
        index=0x0001;
        bytes=ImmGetCompositionStringW(context,index,IntPtr.Zero,0);
    }
    if(bytes<=0)return null;
    IntPtr buffer=System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes);
    try{
        int read=ImmGetCompositionStringW(context,index,buffer,bytes);
        if(read<=0||read>bytes)return null;
        string value=System.Runtime.InteropServices.Marshal.PtrToStringUni(buffer,read/2);
        int length=NormalizedImeLength(value);
        if(length==0)return null;
        return length==value.Length?value:value.Substring(0,length);
    }finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);}
}
void QueueCompositionFont(IntPtr hwnd){Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send,new Action(delegate{ApplyCompositionFont(hwnd);}));}
void ScheduleCompositionFont(){if(imeFontScheduled)return;imeFontScheduled=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{imeFontScheduled=false;var window=imeSource;if(window!=null)EnsureCompositionFont(window.Handle);}));}
void EnsureCompositionFont(IntPtr hwnd){if(!TextArea.IsKeyboardFocused)return;if(!TextArea.TextView.VisualLinesValid&&!KoreanLayout()&&CjkLayout())return;var font=CompositionFont();IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;try{ImeFont current;if(ImmGetCompositionFontW(context,out current)&&current.lfHeight==font.lfHeight&&current.lfWeight==font.lfWeight&&current.lfQuality==font.lfQuality&&String.Equals(current.lfFaceName,font.lfFaceName))return;ImmSetCompositionFontW(context,ref font);}finally{ImmReleaseContext(hwnd,context);}}
void ApplyCompositionFont(IntPtr hwnd){if(!TextArea.IsKeyboardFocused)return;if(!TextArea.TextView.VisualLinesValid&&!KoreanLayout()&&CjkLayout())return;var font=CompositionFont();if(ImeTrace.Enabled)ImeTrace.Write("ime apply font "+font.lfFaceName+"/"+font.lfHeight+" linesValid="+TextArea.TextView.VisualLinesValid);IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;try{ImmSetCompositionFontW(context,ref font);}finally{ImmReleaseContext(hwnd,context);}}
internal static int ImeFontHeight(double size,double dpiScaleY){return -Math.Max(1,(int)Math.Round(size*dpiScaleY));}
ImeFont CompositionFont(){
    double size=FontSize;Typeface face=new Typeface(FontFamily,FontStyle,FontWeight,FontStretch);
    var view=TextArea.TextView;var line=view.VisualLinesValid?view.GetVisualLine(TextArea.Caret.Line):null;
    var drawn=line!=null?ImeDrawnElement():null;
    if(drawn!=null&&drawn.DrawnFace!=null){size=drawn.DrawnEm;face=drawn.DrawnFace;}
    else {
        VisualLineElement best=null;
        if(line!=null){
            int relative=Math.Max(0,TextArea.Caret.Offset-line.FirstDocumentLine.Offset);
            bool afterMarker;
            best=ImeInlineStyle.CaretRun(line,relative,out afterMarker);
        }
        System.Windows.Media.TextFormatting.TextRunProperties basis=best!=null&&best.TextRunProperties!=null?(System.Windows.Media.TextFormatting.TextRunProperties)best.TextRunProperties:new RectangleDefaults(this);
        var props=ImeInlineStyle.WithPending(this,basis);
        if(props!=null){size=props.FontRenderingEmSize;face=props.Typeface;}
    }
    var dpi=VisualTreeHelper.GetDpi(this);string name=face.FontFamily.Source;int comma=name.IndexOf(',');if(comma>0)name=name.Substring(0,comma).Trim();return new ImeFont{lfHeight=ImeFontHeight(size,dpi.DpiScaleY),lfWeight=face.Weight.ToOpenTypeWeight(),lfItalic=(byte)(face.Style==FontStyles.Normal?0:1),lfCharSet=1,lfQuality=4,lfFaceName=name.Length>31?name.Substring(0,31):name};
}
ImeInlineGenerator imeInline;bool imeFocusHooked;
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetKeyboardLayout(uint thread);
[System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="DefWindowProcW")]static extern IntPtr DefWindowProcW(IntPtr hWnd,int msg,IntPtr wParam,IntPtr lParam);
#if PROBES
internal static Func<bool> KoreanLayoutOverride;internal static int ProbeParkCalls;
#endif
internal static bool KoreanLayout(){
#if PROBES
    var forced=KoreanLayoutOverride;if(forced!=null&&forced())return true;
#endif
    return (GetKeyboardLayout(0).ToInt64()&0x3FF)==0x12;
}
static bool NonKoreanCjkLayout(IntPtr layout){long lang=layout.ToInt64()&0x3FF;return lang==0x11||lang==0x04;}
static bool CjkLayout(){return KoreanLayout()||NonKoreanCjkLayout(GetKeyboardLayout(0));}
byte[] imeAttrs;int imeCursor=-1;bool imeCandidateQueued;
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeRect{public int Left;public int Top;public int Right;public int Bottom;}
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeCandForm{public int dwIndex;public int dwStyle;public ImeScreenPoint ptCurrentPos;public ImeRect rcArea;}
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmSetCandidateWindow(IntPtr hIMC,ref ImeCandForm form);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeCompForm{public int dwStyle;public ImeScreenPoint ptCurrentPos;public ImeRect rcArea;}
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmSetCompositionWindow(IntPtr hIMC,ref ImeCompForm form);
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmGetCompositionWindow(IntPtr hIMC,out ImeCompForm form);
static ImeCompForm imeCaretForm;static bool imeCaretFormSaved;
static bool ParkImeForm(IntPtr hwnd){
#if PROBES
ProbeParkCalls++;
#endif
IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return false;try{ImeCompForm form;bool read=ImmGetCompositionWindow(context,out form);if(read&&form.dwStyle==0x0020&&form.ptCurrentPos.X==-32000){imeParkedWindow=hwnd;return false;}if(read&&form.ptCurrentPos.X!=-32000){imeCaretForm=form;imeCaretFormSaved=true;}imeParkedWindow=hwnd;form=new ImeCompForm();form.dwStyle=0x0020;form.ptCurrentPos.X=-32000;form.ptCurrentPos.Y=-32000;form.rcArea.Left=-32000;form.rcArea.Top=-32000;form.rcArea.Right=-31999;form.rcArea.Bottom=-31999;ImmSetCompositionWindow(context,ref form);if(ImeTrace.Enabled)ImeTrace.Write("ime form parked");return true;}finally{ImmReleaseContext(hwnd,context);}}
delegate bool ThreadWindowProc(IntPtr hwnd,IntPtr lParam);
delegate void WinEventProc(IntPtr hook,int eventType,IntPtr hwnd,int idObject,int idChild,int thread,int time);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool EnumThreadWindows(int threadId,ThreadWindowProc proc,IntPtr lParam);
[System.Runtime.InteropServices.DllImport("kernel32.dll")]static extern int GetCurrentThreadId();
[System.Runtime.InteropServices.DllImport("kernel32.dll")]static extern int GetCurrentProcessId();
[System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern int GetClassNameW(IntPtr hwnd,System.Text.StringBuilder name,int max);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out ImeRect rect);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr SetWinEventHook(int eventMin,int eventMax,IntPtr module,WinEventProc proc,int processId,int threadId,int flags);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern int GetWindowLongW(IntPtr hwnd,int index);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern int SetWindowLongW(IntPtr hwnd,int index,int value);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetLayeredWindowAttributes(IntPtr hwnd,int key,byte alpha,int flags);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,int flags);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr hwnd,int flags);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool GetMonitorInfoW(IntPtr monitor,ref ImeMonitorInfo info);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeMonitorInfo{public int cbSize;public ImeRect rcMonitor;public ImeRect rcWork;public int dwFlags;}
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool IsWindow(IntPtr hwnd);
static WinEventProc imeBoxEvents;
static readonly System.Collections.Generic.Dictionary<IntPtr,int> imeBoxesHidden=new System.Collections.Generic.Dictionary<IntPtr,int>();
bool imeHanjaAtCaret;int imeLastCompositionTick;
static bool imeKoreanBoxes;
static IntPtr imeParkedWindow;
IntPtr imeFormWindow;
internal void NoteCompositionFormWritten(IntPtr hwnd){imeFormWindow=hwnd;}
static void ClearParkedWindowIfUnparked(IntPtr hwnd,IntPtr context){
    ImeCompForm form;
    if(imeParkedWindow==hwnd&&ImmGetCompositionWindow(context,out form)&&form.ptCurrentPos.X!=-32000)imeParkedWindow=IntPtr.Zero;
}
static void RestoreHiddenImeBoxes(){
    var hidden=new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<IntPtr,int>>(imeBoxesHidden);
    foreach(var box in hidden){
        if(!IsWindow(box.Key))continue;
        SetLayeredWindowAttributes(box.Key,0,255,2);
        if(box.Value!=0)SetWindowLongW(box.Key,-20,GetWindowLongW(box.Key,-20)&~box.Value);
    }
    imeBoxesHidden.Clear();
    imeKoreanBoxes=false;
}
bool IsParkedOnThisWindow(){return imeParkedWindow!=IntPtr.Zero&&imeSource!=null&&imeParkedWindow==imeSource.Handle;}
bool KeepKoreanImeParked(){return TextArea.IsKeyboardFocused&&KoreanLayout()&&!NativeCompositionHere()&&!imeHanjaAtCaret&&!IsReadOnly&&!FocusInOtherTextInput(TextArea);}
internal bool SuppressCompositionFormWrite(){return KeepKoreanImeParked()&&(imeComposing||(imeKoreanBoxes&&IsParkedOnThisWindow()));}
void ReleaseImeUiState(bool force=false){ReleaseImeUiState(imeParkedWindow,TextArea.IsKeyboardFocusWithin,force);}
void ReleaseImeUiState(IntPtr hwnd,bool editorStillFocused,bool force=false){
    if(!force&&KeepKoreanImeParked())return;
    imeKoreanBoxes=false;
    RestoreHiddenImeBoxes();
    if(imeCompOwner==null||Object.ReferenceEquals(imeCompOwner,this)){HideCompositionBoxes(false);imeCompOwner=null;}
    IntPtr target=hwnd!=IntPtr.Zero?hwnd:(imeParkedWindow!=IntPtr.Zero?imeParkedWindow:(imeFormWindow!=IntPtr.Zero?imeFormWindow:(imeSource!=null?imeSource.Handle:IntPtr.Zero)));
    if(target==IntPtr.Zero)return;
    if(!IsWindow(target)){if(imeParkedWindow==target)imeParkedWindow=IntPtr.Zero;if(imeFormWindow==target)imeFormWindow=IntPtr.Zero;return;}
    UnparkImeForm(target,editorStillFocused);
}
void RestoreParkedForm(){
    imeKoreanBoxes=false;
    RestoreHiddenImeBoxes();
    if(imeParkedWindow==IntPtr.Zero)return;
    IntPtr window=imeParkedWindow;IntPtr context=ImmGetContext(window);if(context==IntPtr.Zero)return;
    try{
        ImeCompForm form;if(!ImmGetCompositionWindow(context,out form))return;
        if(form.ptCurrentPos.X!=-32000){ClearParkedWindowIfUnparked(window,context);return;}
        ImeScreenPoint at,docTop,docBottom;int height;bool saved;bool measured=false;
        try{measured=ImeCharPositionClient(System.Windows.Interop.HwndSource.FromHwnd(window),0,out at,out height,out docTop,out docBottom,out saved);}
        catch(Exception){at=new ImeScreenPoint();docTop=new ImeScreenPoint();docBottom=new ImeScreenPoint();height=0;saved=true;}
        if(measured&&!saved){form=new ImeCompForm();form.dwStyle=0x0020;form.ptCurrentPos=at;form.rcArea.Left=docTop.X;form.rcArea.Top=docTop.Y;form.rcArea.Right=docBottom.X;form.rcArea.Bottom=docBottom.Y;}
        else if(imeCaretFormSaved)form=imeCaretForm;
        else return;
        ImmSetCompositionWindow(context,ref form);imeFormWindow=form.dwStyle!=0?window:IntPtr.Zero;ClearParkedWindowIfUnparked(window,context);if(ImeTrace.Enabled)ImeTrace.Write("ime form restored at="+form.ptCurrentPos.X+","+form.ptCurrentPos.Y+" measured="+(measured&&!saved));
    }
    finally{ImmReleaseContext(window,context);}
}
static void WatchImeBoxes(){
    WatchImeBoxEvents();
    EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr window,IntPtr unused){CheckImeBox(window);return true;},IntPtr.Zero);
}
// The thread keyboard hook must run before TSF handles the Hanja key because TSF can open the list without notifying WPF.
delegate IntPtr KeyHookProc(int code,IntPtr wParam,IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr SetWindowsHookExW(int idHook,KeyHookProc proc,IntPtr module,int threadId);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr wParam,IntPtr lParam);
static KeyHookProc imeHanjaHookProc;static IntPtr imeHanjaHook;static SourceEditor imeHanjaOwner;
static void WatchHanjaKey(){
    if(imeHanjaHookProc!=null)return;
    imeHanjaHookProc=OnHanjaKeyHook;imeHanjaHook=SetWindowsHookExW(2,imeHanjaHookProc,IntPtr.Zero,GetCurrentThreadId());
    if(ImeTrace.Enabled)ImeTrace.Write("ime hanja hook installed="+(imeHanjaHook!=IntPtr.Zero)+" error="+System.Runtime.InteropServices.Marshal.GetLastWin32Error());
}
static IntPtr OnHanjaKeyHook(int code,IntPtr wParam,IntPtr lParam){
    try{
        if(ImeTrace.Enabled&&code>=0)ImeTrace.Write("ime key hook vk=0x"+wParam.ToInt64().ToString("X")+" up="+((lParam.ToInt64()&0x80000000L)!=0));
        if(code>=0&&wParam.ToInt64()==0x19&&(lParam.ToInt64()&0x80000000L)==0){
            SourceEditor owner=imeHanjaOwner;
            if(owner!=null&&owner.TextArea.IsKeyboardFocused&&KoreanLayout()&&((owner.imeComposing&&!owner.imeHanjaAtCaret)||(!owner.imeComposing&&owner.IsParkedOnThisWindow()))){if(owner.imeComposing)owner.imeHanjaAtCaret=true;owner.RestoreParkedForm();if(ImeTrace.Enabled)ImeTrace.Write("ime hanja (key hook)");}
        }
    }catch(Exception){}
    return CallNextHookEx(imeHanjaHook,code,wParam,lParam);
}
static void WatchImeBoxEvents(){
    if(imeBoxEvents!=null)return;
    imeBoxEvents=OnImeBoxEvent;int pid=GetCurrentProcessId(),tid=GetCurrentThreadId();
    SetWinEventHook(0x8001,0x8002,IntPtr.Zero,imeBoxEvents,pid,tid,0);SetWinEventHook(0x800B,0x800B,IntPtr.Zero,imeBoxEvents,pid,tid,0);
}
// A managed exception escaping a native WinEvent callback ends the process, so the work is guarded here.
static void OnImeBoxEvent(IntPtr hook,int eventType,IntPtr hwnd,int idObject,int idChild,int thread,int time){try{ImeBoxEvent(eventType,hwnd,idObject,idChild);}catch(Exception){}}
static void ImeBoxEvent(int eventType,IntPtr hwnd,int idObject,int idChild){
    if(hwnd==IntPtr.Zero||idObject!=0||idChild!=0)return;
    if(hwnd==imeCompBoxNoted&&(eventType==0x8001||eventType==0x8002))imeCompBoxNoted=IntPtr.Zero;
    if(eventType==0x8001){imeBoxesHidden.Remove(hwnd);imeCompBoxesHidden.Remove(hwnd);if(hwnd==imeBoxUnmovable)imeBoxUnmovable=IntPtr.Zero;if(hwnd==imeBoxMoved)imeBoxMoved=IntPtr.Zero;return;}
    CheckImeBox(hwnd);
}
// The Japanese IME and MS Pinyin can ignore ISC_SHOWUICOMPOSITIONWINDOW and render text in a separate MSCTFIME Composition window.
static bool imeHideCompBoxes;static SourceEditor imeCompOwner;
static readonly System.Collections.Generic.Dictionary<IntPtr,int> imeCompBoxesHidden=new System.Collections.Generic.Dictionary<IntPtr,int>();
static void HideCompositionBoxes(bool hide){
    if(hide==imeHideCompBoxes&&(!hide||imeBoxEvents!=null))return;
    imeHideCompBoxes=hide;if(hide)WatchImeBoxEvents();else if(imeCompBoxesHidden.Count==0)return;
    EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr window,IntPtr unused){CheckCompositionBox(window,null);return true;},IntPtr.Zero);
}
static void CheckCompositionBox(IntPtr hwnd,string cls){
    if(cls==null){var name=new System.Text.StringBuilder(64);if(GetClassNameW(hwnd,name,name.Capacity)==0)return;cls=name.ToString();}
    if(cls!="MSCTFIME Composition")return;
    const int want=0x80000|0x20;
    bool hidden=imeCompBoxesHidden.ContainsKey(hwnd);int ex=GetWindowLongW(hwnd,-20);
    if(imeHideCompBoxes){
        NoteCompositionBoxBottom(hwnd);
        if(!hidden)imeCompBoxesHidden[hwnd]=want&~ex;
        if((ex&want)!=want)SetWindowLongW(hwnd,-20,ex|want);
        bool clear=SetLayeredWindowAttributes(hwnd,0,0,2);
        if(ImeTrace.Enabled)ImeTrace.Write("ime comp box hidden 0x"+hwnd.ToInt64().ToString("X")+" exstyle=0x"+ex.ToString("X")+" alpha="+clear);
    }else if(hidden){
        int added=imeCompBoxesHidden[hwnd];imeCompBoxesHidden.Remove(hwnd);SetLayeredWindowAttributes(hwnd,0,255,2);
        if(added!=0)SetWindowLongW(hwnd,-20,GetWindowLongW(hwnd,-20)&~added);
        if(ImeTrace.Enabled)ImeTrace.Write("ime comp box restored 0x"+hwnd.ToInt64().ToString("X"));
    }
}
static int imeLastAnswerTop=Int32.MinValue;static string imeLastAnswerFont;
static readonly System.Collections.Generic.Dictionary<string,int> imeCompBoxBottoms=new System.Collections.Generic.Dictionary<string,int>();
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
static IntPtr imeCompBoxNoted;
static void NoteCompositionBoxBottom(IntPtr hwnd){
    if(hwnd==imeCompBoxNoted||imeLastAnswerFont==null||imeLastAnswerTop==Int32.MinValue||!IsWindowVisible(hwnd))return;
    ImeRect r;if(!GetWindowRect(hwnd,out r)||r.Bottom-r.Top<4||r.Bottom-r.Top>200)return;
    imeCompBoxNoted=hwnd;
    if(Math.Abs(r.Top-imeLastAnswerTop)>2)return; 
    int offset=r.Bottom-imeLastAnswerTop,known;
    if(!imeCompBoxBottoms.TryGetValue(imeLastAnswerFont,out known)||known!=offset){
        if(imeCompBoxBottoms.Count>=16&&!imeCompBoxBottoms.ContainsKey(imeLastAnswerFont))imeCompBoxBottoms.Clear();
        imeCompBoxBottoms[imeLastAnswerFont]=offset;if(ImeTrace.Enabled)ImeTrace.Write("ime comp box bottom offset="+offset+" font="+imeLastAnswerFont);
    }
}
static bool ReadCjkCompositionState(IntPtr hwnd,out string fontKey,out ImeFont font,out bool hasFormTop,out int formTop){
    fontKey=null;font=new ImeFont();hasFormTop=false;formTop=0;
    IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return false;
    try{
        if(!ImmGetCompositionFontW(context,out font)||String.IsNullOrEmpty(font.lfFaceName)||font.lfHeight==0)return false;
        fontKey=font.lfFaceName+"/"+font.lfHeight+"/"+font.lfWeight;
        ImeCompForm form;
        if(ImmGetCompositionWindow(context,out form)&&form.dwStyle!=0&&form.ptCurrentPos.X!=-32000){
            ImeScreenPoint pt=form.ptCurrentPos;
            if(ClientToScreen(hwnd,ref pt)){hasFormTop=true;formTop=pt.Y;}
        }
        return true;
    }finally{ImmReleaseContext(hwnd,context);}
}
// The MSCTFIME box measures 2 device pixels taller than the GDI font metrics in the sampled fonts.
static readonly System.Collections.Generic.Dictionary<string,int> imeFontBoxHeights=new System.Collections.Generic.Dictionary<string,int>();
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
struct ImeTextMetric{public int tmHeight,tmAscent,tmDescent,tmInternalLeading,tmExternalLeading,tmAveCharWidth,tmMaxCharWidth,tmWeight,tmOverhang,tmDigitizedAspectX,tmDigitizedAspectY;public char tmFirstChar,tmLastChar,tmDefaultChar,tmBreakChar;public byte tmItalic,tmUnderlined,tmStruckOut,tmPitchAndFamily,tmCharSet;}
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr hwnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern int ReleaseDC(IntPtr hwnd,IntPtr hdc);
[System.Runtime.InteropServices.DllImport("gdi32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern IntPtr CreateFontIndirectW(ref ImeFont font);
[System.Runtime.InteropServices.DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr hdc,IntPtr obj);
[System.Runtime.InteropServices.DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
[System.Runtime.InteropServices.DllImport("gdi32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern bool GetTextMetricsW(IntPtr hdc,out ImeTextMetric metrics);
static int EstimateGdiBoxHeight(IntPtr hwnd,string fontKey,ref ImeFont font){
    int cached;
    if(imeFontBoxHeights.TryGetValue(fontKey,out cached))return cached;
    int box=0;
    IntPtr hFont=CreateFontIndirectW(ref font);
    if(hFont!=IntPtr.Zero){
        try{
            IntPtr hdc=GetDC(hwnd);
            if(hdc!=IntPtr.Zero){
                try{
                    IntPtr old=SelectObject(hdc,hFont);
                    if(old!=IntPtr.Zero){
                        try{
                            ImeTextMetric tm;
                            if(GetTextMetricsW(hdc,out tm)&&tm.tmHeight>0)box=tm.tmHeight+2;
                        }finally{SelectObject(hdc,old);}
                    }
                }finally{ReleaseDC(hwnd,hdc);}
            }
        }finally{DeleteObject(hFont);}
    }
    if(box>0){
        if(imeFontBoxHeights.Count>=16)imeFontBoxHeights.Clear();
        imeFontBoxHeights[fontKey]=box;
    }
    return box;
}
static IntPtr imeBoxMoved,imeBoxUnmovable;static int imeBoxMovedTick;
static void CheckImeBox(IntPtr hwnd){
    var name=new System.Text.StringBuilder(64);if(GetClassNameW(hwnd,name,name.Capacity)==0)return;
    string cls=name.ToString();if(cls=="MSCTFIME Composition"){CheckCompositionBox(hwnd,cls);return;}
    ImeRect r;if(!GetWindowRect(hwnd,out r))return;
    int width=r.Right-r.Left,height=r.Bottom-r.Top;bool small=width>0&&height>0&&width<=320&&height<=120;bool hidden=imeBoxesHidden.ContainsKey(hwnd);
    if((cls!="CiceroUIWndFrame"||!small)&&!hidden)return;
    bool syllableBox=imeKoreanBoxes&&cls=="CiceroUIWndFrame"&&width<=160&&height<=60;
    bool box=small&&(hidden||syllableBox||AtMonitorCorner(hwnd,r));
    if(box){
        int ex=GetWindowLongW(hwnd,-20);
        const int want=0x80000|0x20;
        if(!hidden)imeBoxesHidden[hwnd]=want&~ex;
        if((ex&want)!=want)SetWindowLongW(hwnd,-20,ex|want);
        bool clear=SetLayeredWindowAttributes(hwnd,0,0,2);
        // A window the IME draws with UpdateLayeredWindow refuses LWA_ALPHA: put it off-screen instead (no clamping for SetWindowPos).
        if(!clear){SetWindowLongW(hwnd,-20,(ex|want)&~imeBoxesHidden[hwnd]);imeBoxesHidden.Remove(hwnd);if((syllableBox||AtMonitorCorner(hwnd,r))&&hwnd!=imeBoxUnmovable){if(hwnd!=imeBoxMoved||unchecked(Environment.TickCount-imeBoxMovedTick)>500){imeBoxMoved=hwnd;imeBoxMovedTick=Environment.TickCount;SetWindowPos(hwnd,IntPtr.Zero,-32000,-32000,0,0,0x0015);}else imeBoxUnmovable=hwnd;}}
        if(ImeTrace.Enabled&&!hidden)ImeTrace.Write("ime box hidden rect="+r.Left+","+r.Top+","+r.Right+","+r.Bottom+" exstyle=0x"+ex.ToString("X")+" alpha="+clear);
    }else if(hidden&&width>0&&height>0){
        int added=imeBoxesHidden[hwnd];imeBoxesHidden.Remove(hwnd);SetLayeredWindowAttributes(hwnd,0,255,2);
        if(added!=0)SetWindowLongW(hwnd,-20,GetWindowLongW(hwnd,-20)&~added);
        if(ImeTrace.Enabled)ImeTrace.Write("ime box restored rect="+r.Left+","+r.Top+","+r.Right+","+r.Bottom);
    }
}
static bool AtMonitorCorner(IntPtr hwnd,ImeRect r){
    IntPtr monitor=MonitorFromWindow(hwnd,2);if(monitor==IntPtr.Zero)return false;
    var info=new ImeMonitorInfo();info.cbSize=System.Runtime.InteropServices.Marshal.SizeOf(typeof(ImeMonitorInfo));
    if(!GetMonitorInfoW(monitor,ref info))return false;
    return AtCorner(r,info.rcMonitor)||AtCorner(r,info.rcWork);
}
static bool AtCorner(ImeRect r,ImeRect area){return Math.Abs(r.Left-area.Left)<=1&&Math.Abs(r.Top-area.Top)<=1;}
void UnparkImeForm(IntPtr hwnd,bool useEditorCaret){
    var source=System.Windows.Interop.HwndSource.FromHwnd(hwnd);if(source==null||source.RootVisual==null||source.CompositionTarget==null)return;
    IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;
    try{
        ImeCompForm form;if(!ImmGetCompositionWindow(context,out form))return;
        bool formStale=form.ptCurrentPos.X==-32000||(imeFormWindow==hwnd&&form.dwStyle!=0);
        if(useEditorCaret?form.ptCurrentPos.X!=-32000:!formStale){ClearParkedWindowIfUnparked(hwnd,context);return;}
        Rect caret=Rect.Empty;
        if(useEditorCaret&&source.RootVisual.IsAncestorOf(this)){
            caret=GetRectFromCharacterIndex(CaretOffset);
            if(caret.IsEmpty){ImeInlineElement unused;ConstructCaretCharRect(out caret,out unused);}
            if(!caret.IsEmpty&&(caret.Bottom<0||caret.Top>ActualHeight||caret.Right<0||caret.Left>ActualWidth))caret=Rect.Empty;
        }
        bool saved=caret.IsEmpty;
        if(saved){
            if(useEditorCaret&&imeCaretFormSaved&&imeCaretForm.dwStyle!=0x0020)form=imeCaretForm;
            else{form=new ImeCompForm();form.dwStyle=0;form.ptCurrentPos.X=0;form.ptCurrentPos.Y=0;}
            ImmSetCompositionWindow(context,ref form);if(imeParkedWindow==hwnd)imeParkedWindow=IntPtr.Zero;imeCaretFormSaved=false;imeFormWindow=form.dwStyle!=0?hwnd:IntPtr.Zero;
            if(ImeTrace.Enabled)ImeTrace.Write("ime form released style="+form.dwStyle);
            return;
        }
        else{
            var toRoot=TransformToAncestor(source.RootVisual);var toDevice=source.CompositionTarget.TransformToDevice;
            Point at=toDevice.Transform(toRoot.Transform(caret.TopLeft));Rect area=new Rect(toDevice.Transform(toRoot.Transform(new Point(0,0))),toDevice.Transform(toRoot.Transform(new Point(ActualWidth,ActualHeight))));
            form=new ImeCompForm();form.dwStyle=0x0020;form.ptCurrentPos.X=(int)at.X;form.ptCurrentPos.Y=(int)at.Y;
            form.rcArea.Left=(int)area.Left;form.rcArea.Top=(int)area.Top;form.rcArea.Right=(int)area.Right;form.rcArea.Bottom=(int)area.Bottom;
        }
        ImmSetCompositionWindow(context,ref form);imeFormWindow=hwnd;ClearParkedWindowIfUnparked(hwnd,context);if(ImeTrace.Enabled)ImeTrace.Write("ime form unparked at="+form.ptCurrentPos.X+","+form.ptCurrentPos.Y+" saved="+saved);
    }finally{ImmReleaseContext(hwnd,context);}
}
byte[] ReadImeAttr(IntPtr context){
    int bytes=ImmGetCompositionStringW(context,0x0010,IntPtr.Zero,0);
    if(bytes<=0)return null;
    IntPtr buffer=System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes);
    try{
        int read=ImmGetCompositionStringW(context,0x0010,buffer,bytes);
        if(read<=0)return null;
        byte[] attrs=new byte[read];System.Runtime.InteropServices.Marshal.Copy(buffer,attrs,0,read);return attrs;
    }finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);}
}
static bool SameAttrs(byte[] a,byte[] b){
    if(Object.ReferenceEquals(a,b))return true;
    if(a==null||b==null||a.Length!=b.Length)return false;
    for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
    return true;
}
RectangleImeLayer rectangleIme;
internal bool TryRectangleCompositionOrigin(out Point viewportOrigin){
    viewportOrigin=new Point(Double.NaN,Double.NaN);
    if(rectangleIme==null||!rectangleIme.Active)return false;
    Rect projected;
    if(rectangleIme.CharacterRect(0,out projected))viewportOrigin=projected.TopLeft;
    return true;
}
void BeginRectangleIme(RectangleSelection box,bool allowed){
    if(imeInline!=null&&imeInline.Text!=null)SetImeInline(null);
    rectangleIme=new RectangleImeLayer(this,box,allowed);
}
void EndRectangleIme(){
    var layer=rectangleIme;
    if(layer==null)return;
    rectangleIme=null;
    layer.Dispose();
}
bool SetRectangleIme(string text,byte[] attrs,int cursor){
    if(rectangleIme!=null&&(!rectangleIme.Current||String.IsNullOrEmpty(text)))EndRectangleIme();
    if(String.IsNullOrEmpty(text))return false;
    var box=TextArea.Selection as RectangleSelection;
    if(!RectangleSelectionHelper.HasMultipleRows(box))return false;
    if(IsReadOnly||Document==null||imeRectangleRefused||imeComposing&&!TextArea.IsKeyboardFocusWithin)return true;
    if(rectangleIme==null)BeginRectangleIme(box,!RefusesRectangleEdit());
    rectangleIme.Update(text,attrs,cursor);
    return true;
}
internal Action ContinueRectangleIme(RectangleSelection box){
    if(rectangleIme==null||!rectangleIme.Active||!imeResultEntering||!imeComposing||!Object.ReferenceEquals(TextArea.Selection,box))return null;
    var current=imeInline;var document=Document;int session=imeSessionId;
    return delegate{
        if(imeComposing&&session==imeSessionId&&Object.ReferenceEquals(document,Document)&&RectangleSelectionHelper.HasMultipleRows(TextArea.Selection as RectangleSelection)){
            DeferImeSelection();SetImeInline(current.Text,current.Attrs,current.Cursor);
        }
    };
}
void SetImeInline(string text,byte[] attrs,int cursor){
    if((rectangleIme!=null||TextArea.Selection is RectangleSelection)&&SetRectangleIme(text,attrs,cursor))return;
    if(String.IsNullOrEmpty(text)){if(imeInline==null||imeInline.Text==null)return;imeInline.Text=null;imeInline.Attrs=null;imeStaleRedrawOffset=-1;imeRefusedOffset=-1;imeCaretSets=0;imeStaleRedraws=0;RaiseImeStringChanged();RedrawImeInline();return;}
    if(imeInline==null)imeInline=new ImeInlineGenerator(this);
    ReorderImeGenerator();
    if(String.Equals(imeInline.Text,text)&&SameAttrs(imeInline.Attrs,attrs)&&imeInline.Cursor==cursor){CaretAfterImeInline();return;}
    imeStaleRedrawOffset=-1;imeRefusedOffset=-1;imeCaretSets=0;imeStaleRedraws=0;imeInline.Text=text;imeInline.Attrs=attrs;imeInline.Cursor=cursor;RaiseImeStringChanged();RedrawImeInline();CaretAfterImeInline();
    if(!imeCandidateQueued){imeCandidateQueued=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(PlaceImeCandidate));}
}
void SetImeInline(string text){SetImeInline(text,null,-1);}
bool ReorderImeGenerator(){
    if(rectangleIme!=null&&rectangleIme.Active)return false;
    var gen=imeInline;if(gen==null)return false;
    var generators=TextArea.TextView.ElementGenerators;int slot=ImeGeneratorSlot(generators);
    if(generators.IndexOf(gen)==slot)return false;
    generators.Remove(gen);generators.Insert(Math.Min(slot,generators.Count),gen);return true;
}
bool imeSlotFixQueued;
internal void CheckImeSlot(){
    if(rectangleIme!=null&&rectangleIme.Active)return;
    var gen=imeInline;if(gen==null||gen.Text==null||imeSlotFixQueued)return;
    var generators=TextArea.TextView.ElementGenerators;if(generators.IndexOf(gen)==ImeGeneratorSlot(generators))return;
    imeSlotFixQueued=true;
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,new Action(delegate{imeSlotFixQueued=false;if(imeInline!=null&&imeInline.Text!=null)ReorderImeGenerator();}));
}
int ImeGeneratorSlot(System.Collections.Generic.IList<VisualLineElementGenerator> generators){
    int slot=0,position=0;
    for(int i=0;i<generators.Count;i++){var g=generators[i];if(Object.ReferenceEquals(g,imeInline))continue;position++;if(g is MarkdownLivePreview.StrutGenerator||g is MarkdownLivePreview.LazyQuoteGenerator||g is LongLineWindow.StrutGenerator||g is LongLineWindow.WindowGenerator)slot=position;}
    return slot;
}
internal Func<bool> NativeComposition;
bool NativeCompositionHere(){var ask=NativeComposition;if(ask==null)return false;try{return ask();}catch(Exception){return false;}}
internal Func<ImePendingStyle> PendingImeStyle;
internal Func<int,int,Brush> ImeSpanBackground;
internal Func<int,int> ImeStyleOffset;
internal double PendingImeSize(){var ask=PendingImeStyle;if(ask==null)return 0;try{var style=ask();return style==null?0:style.Size>0?style.Size:style.NoSize&&style.PlainSize>0?style.PlainSize:0;}catch(Exception){return 0;}}
internal int ImeStyleAt(int offset){var map=ImeStyleOffset;if(map==null)return offset;try{var mapped=map(offset);return mapped>=0?mapped:offset;}catch(Exception){return offset;}}
internal string ImeCompositionText{get{var gen=imeInline;return gen==null?null:gen.Text;}}
internal byte[] ImeCompositionAttrs{get{var gen=imeInline;return gen==null?null:gen.Attrs;}}
internal Action ImeStringChanged;
void RaiseImeStringChanged(){var h=ImeStringChanged;if(h==null)return;try{h();}catch(Exception){}}
internal delegate bool ImeCellSpanProvider(out Rect span,out double target);
internal ImeCellSpanProvider ImeCellSpan;
internal bool ImeDrawnAt(int offset){var gen=imeInline;return (rectangleIme==null||!rectangleIme.Active)&&gen!=null&&gen.Text!=null&&Document!=null&&CaretOffset==offset;}
internal int ImeStartColumn(){var ime=ImeDrawnElement();return ime==null?-1:ime.VisualColumn;}
internal ImeInlineElement ImeDrawnElement(){
    var gen=imeInline;var document=Document;var view=TextArea.TextView;
    if(gen==null||gen.Text==null||document==null||!view.VisualLinesValid)return null;
    int offset=Math.Max(0,Math.Min(CaretOffset,document.TextLength));
    VisualLine visual=view.GetVisualLine(document.GetLineByOffset(offset).LineNumber);
    if(visual==null||visual.IsDisposed||visual.Elements==null)return null;
    foreach(var element in visual.Elements){var ime=element as ImeInlineElement;if(ime!=null&&ime.BuiltOffset==offset)return ime;}
    return null;
}
bool imeHasScroll;int imeLastScrollTick;double imeLastScrollX,imeLastScrollY;
void OnViewScrollOffsetChanged(object sender,EventArgs e){
    var view=TextArea.TextView;
    double x=view.HorizontalOffset,y=view.VerticalOffset;
    if(x==imeLastScrollX&&y==imeLastScrollY)return;
    imeLastScrollX=x;imeLastScrollY=y;imeLastScrollTick=Environment.TickCount;imeHasScroll=true;imeStartKnown=false;
}
Point imeStartClient;double imeStartHeight;bool imeStartKnown;int imeStartTick,imeStartLine,imeStartLength;System.Windows.Media.TextFormatting.TextLine imeStartDrawn;
void RememberImeStart(Point start,double height,ImeInlineElement element){
    var document=Document;if(document==null)return;
    imeStartClient=start;imeStartHeight=height;imeStartKnown=true;imeStartTick=Environment.TickCount;
    imeStartLine=document.GetLineByOffset(Math.Max(0,Math.Min(CaretOffset,document.TextLength))).LineNumber;
    imeStartDrawn=element==null?null:element.DrawnLine;imeStartLength=element==null||element.Text==null?0:element.Text.Length;
}
bool ImeStartRecent(){
    var document=Document;if(!imeStartKnown||document==null||unchecked(Environment.TickCount-imeStartTick)>1500)return false;
    return document.GetLineByOffset(Math.Max(0,Math.Min(CaretOffset,document.TextLength))).LineNumber==imeStartLine;
}
static double ImeCharOffset(System.Windows.Media.TextFormatting.TextLine line,int length,int charPos,double scale){
    if(line==null||charPos<=0)return 0;
    try{return line.GetDistanceFromCharacterHit(new System.Windows.Media.TextFormatting.CharacterHit(Math.Min(charPos,length),0))*scale;}catch(Exception){return 0;}
}
TextViewPosition ImePosition(int offset){
    var location=Document.GetLocation(offset);int start=ImeStartColumn();
    return start>=0&&offset==CaretOffset?new TextViewPosition(location.Line,location.Column,start):new TextViewPosition(location);
}
void PlaceImeCandidate(){
    imeCandidateQueued=false;
    var window=imeSource;var gen=imeInline;
    if(window==null||gen==null||gen.Text==null||!TextArea.IsKeyboardFocused)return;
    try{
        Point anchor;Rect exclude;if(!ImeCandidateGeometry(window,out anchor,out exclude))return;
        RememberImeStart(new Point(exclude.Left,exclude.Top),exclude.Height,ImeDrawnElement());
        if(!KoreanLayout()||imeHanjaAtCaret||NativeCompositionHere())LiveCompositionGeometry.Apply(this,window);
        if(ImeTrace.Enabled){TraceImeGeometry(anchor,exclude);TraceImeForm(window.Handle);}
        ImeCandForm form=new ImeCandForm();
        form.dwIndex=0;form.dwStyle=0x0080;
        form.ptCurrentPos.X=(int)anchor.X;form.ptCurrentPos.Y=(int)anchor.Y;
        form.rcArea.Left=(int)exclude.Left;form.rcArea.Top=(int)exclude.Top;form.rcArea.Right=(int)exclude.Right;form.rcArea.Bottom=(int)exclude.Bottom;
        IntPtr context=ImmGetContext(window.Handle);if(context==IntPtr.Zero)return;
        try{ImmSetCandidateWindow(context,ref form);}finally{ImmReleaseContext(window.Handle,context);}
    }catch(Exception){}
}
void TraceImeForm(IntPtr hwnd){
    try{IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;try{ImeCompForm form;if(ImmGetCompositionWindow(context,out form))ImeTrace.Write("ime form at start style=0x"+form.dwStyle.ToString("X")+" pt="+form.ptCurrentPos.X+","+form.ptCurrentPos.Y);}finally{ImmReleaseContext(hwnd,context);}}catch(Exception){}
}
void TraceImeGeometry(Point anchor,Rect exclude){
    try{
        var names=new System.Text.StringBuilder();var generators=TextArea.TextView.ElementGenerators;
        for(int i=0;i<generators.Count;i++){if(i>0)names.Append(',');names.Append(generators[i].GetType().Name);}
        var view=TextArea.TextView;var document=Document;var elements=new System.Text.StringBuilder();
        VisualLine visual=view.VisualLinesValid?view.GetVisualLine(document.GetLineByOffset(Math.Max(0,Math.Min(CaretOffset,document.TextLength))).LineNumber):null;
        if(visual!=null&&!visual.IsDisposed&&visual.Elements!=null)for(int i=0;i<visual.Elements.Count&&i<10;i++){var element=visual.Elements[i];if(i>0)elements.Append(' ');elements.Append(element.GetType().Name).Append('@').Append(element.VisualColumn);}
        ImeTrace.Write("ime geometry generators=["+names+"] elements=["+elements+"] startColumn="+ImeStartColumn()+" anchor="+(int)anchor.X+","+(int)anchor.Y+" exclude="+(int)exclude.Left+","+(int)exclude.Top+","+(int)exclude.Right+","+(int)exclude.Bottom);
    }catch(Exception){}
}
internal bool ImeCandidateGeometry(System.Windows.Interop.HwndSource window,out Point anchor,out Rect exclude){
    anchor=new Point();exclude=Rect.Empty;
    var gen=imeInline;var view=TextArea.TextView;var document=Document;
    if(window==null||gen==null||gen.Text==null||document==null||window.CompositionTarget==null)return false;
    var root=window.RootVisual as UIElement;if(root==null)return false;
    Point top,bottom;double targetX,stringWidth;
    var cellSpan=ImeCellSpan;Rect span=Rect.Empty;double cellTarget=0;
    bool rectangle=rectangleIme!=null&&rectangleIme.Active;
    if(cellSpan!=null&&(rectangle||ImeStartColumn()<0)){
        try{if(!cellSpan(out span,out cellTarget))span=Rect.Empty;}catch(Exception){span=Rect.Empty;}
    }
    if(!span.IsEmpty){
        top=span.TopLeft;bottom=span.BottomLeft;targetX=cellTarget;stringWidth=span.Width;
    }else{
        if(rectangle)return false;
        var pos=ImePosition(Math.Max(0,Math.Min(CaretOffset,document.TextLength)));
        top=view.GetVisualPosition(pos,VisualYPosition.LineTop)-view.ScrollOffset;
        bottom=view.GetVisualPosition(pos,VisualYPosition.LineBottom)-view.ScrollOffset;
        targetX=gen.TargetX;stringWidth=gen.Width;
    }
    var toDevice=window.CompositionTarget.TransformToDevice;
    anchor=toDevice.Transform(view.TranslatePoint(new Point(top.X+targetX,bottom.Y),root));
    Point left=toDevice.Transform(view.TranslatePoint(new Point(top.X,top.Y),root));
    Point right=toDevice.Transform(view.TranslatePoint(new Point(top.X+stringWidth,bottom.Y),root));
    exclude=new Rect(left,new Point(Math.Max(right.X,left.X+1),right.Y));
    return true;
}
// AvalonEdit maps both sides of a zero-document-length composition run to the same document offset.
bool imeCaretHooked,imeCaretPlacing;int imeStaleRedrawOffset=-1,imeRefusedOffset=-1,imeRefusedColumn=-1;
int imeDrawnOffset=-1;readonly System.Collections.Generic.List<int> imeOrphanOffsets=new System.Collections.Generic.List<int>();
int imeCaretSets,imeStaleRedraws,imeRetryWindowTick;const int ImeRetryLimit=8;
bool ImeRetryWindowOpen(){if(unchecked(Environment.TickCount-imeRetryWindowTick)>500){imeRetryWindowTick=Environment.TickCount;imeCaretSets=0;imeStaleRedraws=0;}return true;}
internal void NoteImeDrawn(int offset){if(imeDrawnOffset>=0&&imeDrawnOffset!=offset&&imeOrphanOffsets.Count<16&&!imeOrphanOffsets.Contains(imeDrawnOffset))imeOrphanOffsets.Add(imeDrawnOffset);imeDrawnOffset=offset;}
void RedrawOrphans(DocumentLine caretLine){for(int i=imeOrphanOffsets.Count-1;i>=0;i--)if(RedrawLeftLine(imeOrphanOffsets[i],caretLine)<0)imeOrphanOffsets.RemoveAt(i);}
int RedrawLeftLine(int offset,DocumentLine caretLine){
    var document=Document;if(offset<0||document==null||offset>document.TextLength)return -1;
    DocumentLine left=document.GetLineByOffset(offset);if(left==caretLine)return offset;
    TextArea.TextView.Redraw(left);return -1;
}
void CaretAfterImeInline(){
    if(rectangleIme!=null&&rectangleIme.Active)return;
    var gen=imeInline;var document=Document;if(gen==null||gen.Text==null||document==null||!TextArea.IsKeyboardFocused||imeCaretPlacing)return;
    imeCaretPlacing=true;try{CaretAfterImeInlineCore(gen,document);}finally{imeCaretPlacing=false;}
}
void CaretAfterImeInlineCore(ImeInlineGenerator gen,TextDocument document){
    if(!imeCaretHooked){imeCaretHooked=true;
        TextArea.Caret.PositionChanged+=delegate{if(imeInline!=null&&imeInline.Text!=null)CaretAfterImeInline();};
        TextArea.TextView.VisualLinesChanged+=delegate{if(imeInline!=null&&imeInline.Text!=null){imeRefusedOffset=-1;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,new Action(CaretAfterImeInline));}};}
    try{
        var caret=TextArea.Caret;var line=TextArea.TextView.GetOrConstructVisualLine(document.GetLineByNumber(caret.Line));
        ImeRetryWindowOpen();
        if(imeOrphanOffsets.Count>0)RedrawOrphans(document.GetLineByNumber(caret.Line));
        bool drawnHere=false;foreach(var element in line.Elements)if(element is ImeInlineElement||element is MarkdownLivePreview.TableRowElement){drawnHere=true;break;}
        if(!drawnHere&&imeStaleRedrawOffset!=caret.Offset&&imeStaleRedraws<ImeRetryLimit){imeStaleRedrawOffset=caret.Offset;imeStaleRedraws++;RedrawImeInline();}
        foreach(var element in line.Elements){if(!(element is ImeInlineElement))continue;int after=element.VisualColumn+element.VisualLength;int at=caret.Offset;
            if(((ImeInlineElement)element).BuiltOffset!=at){if(imeStaleRedrawOffset!=at&&imeStaleRedraws<ImeRetryLimit){imeStaleRedrawOffset=at;imeStaleRedraws++;RedrawImeInline();}if(ImeTrace.Enabled)ImeTrace.Write("ime caret after skipped: stale element vc="+after+" caret="+at);break;}
            if(imeRefusedOffset==at&&imeRefusedColumn==after)break;
            if(caret.VisualColumn!=after&&imeCaretSets<ImeRetryLimit){imeCaretSets++;caret.Position=new TextViewPosition(caret.Line,caret.Column,after);if(caret.VisualColumn!=after){imeRefusedOffset=at;imeRefusedColumn=after;}if(ImeTrace.Enabled)ImeTrace.Write("ime caret after vc="+after+" now="+caret.VisualColumn);}break;}
    }catch(Exception ex){if(ImeTrace.Enabled)ImeTrace.Write("ime caret after failed "+ex.GetType().Name+": "+ex.Message);}
}
void RedrawImeInline(){
    var document=Document;if(document==null)return;
    System.Collections.Generic.List<VisualLine> ended=null;
    if(imeInline==null||imeInline.Text==null){var view=TextArea.TextView;if(view.VisualLinesValid){ended=new System.Collections.Generic.List<VisualLine>();foreach(var visual in view.VisualLines){foreach(var element in visual.Elements)if(element is ImeInlineElement){ended.Add(visual);break;}}}}
    DocumentLine line=document.GetLineByOffset(Math.Max(0,Math.Min(CaretOffset,document.TextLength)));
    TextArea.TextView.Redraw(line);
    imeDrawnOffset=RedrawLeftLine(imeDrawnOffset,line);RedrawOrphans(line);
    if(imeInline==null||imeInline.Text==null){imeDrawnOffset=-1;imeOrphanOffsets.Clear();
        if(ended!=null)foreach(var visual in ended)TextArea.TextView.Redraw(visual);}
}
void ApplyImeUi(){
    bool hide=TextArea.IsKeyboardFocused&&CjkLayout();
    if((!hide||KoreanLayout())&&(hide||imeCompOwner==null||Object.ReferenceEquals(imeCompOwner,this))){HideCompositionBoxes(false);imeCompOwner=null;}
    if(!hide)SetImeInline(null);
    var window=imeSource;if(window==null)return;
    DefWindowProcW(window.Handle,0x0281,new IntPtr(1),new IntPtr(unchecked(hide?(int)0x4000000F:(int)0xC000000F)));
}
void ScheduleImeUi(){Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(ApplyImeUi));}
internal Brush CaretBrush {get{return TextArea.Caret.CaretBrush;}set{TextArea.Caret.CaretBrush=value;}}
internal int CaretIndex {get{return CaretOffset;}set{CaretOffset=Math.Max(0,Math.Min(value,Document.TextLength));}}
internal TextWrapping TextWrapping {get{return WordWrap?TextWrapping.Wrap:TextWrapping.NoWrap;}set{WordWrap=value!=TextWrapping.NoWrap;}}






internal int ExternalScrollVersion;
internal new void ScrollToLine(int line){if(MainWindow.NotifyExternalScroll(this))ExternalScrollVersion++;base.ScrollToLine(line+1);}
public new void ScrollTo(int line,int column){if(MainWindow.NotifyExternalScroll(this))ExternalScrollVersion++;base.ScrollTo(line,column);}
public new void ScrollToHome(){if(MainWindow.NotifyExternalScroll(this))ExternalScrollVersion++;base.ScrollToHome();}
public new void ScrollToEnd(){if(MainWindow.NotifyExternalScroll(this))ExternalScrollVersion++;base.ScrollToEnd();}
public new void ScrollToVerticalOffset(double offset){if(MainWindow.NotifyExternalScroll(this))ExternalScrollVersion++;base.ScrollToVerticalOffset(offset);}
public new void ScrollToHorizontalOffset(double offset){if(MainWindow.NotifyExternalScroll(this))ExternalScrollVersion++;base.ScrollToHorizontalOffset(offset);}
internal void ScrollToVerticalOffsetInternal(double offset){base.ScrollToVerticalOffset(offset);}
internal void ScrollToHorizontalOffsetInternal(double offset){base.ScrollToHorizontalOffset(offset);}
internal int GetLineIndexFromCharacterIndex(int index){return Document.GetLineByOffset(Math.Max(0,Math.Min(index,Document.TextLength))).LineNumber-1;}
internal int GetCharacterIndexFromLineIndex(int line){return Document.GetLineByNumber(Math.Max(1,Math.Min(line+1,Document.LineCount))).Offset;}
internal int GetFirstVisibleLineIndex(){var view=TextArea.TextView;view.EnsureVisualLines();return view.VisualLines.Count==0?0:view.VisualLines[0].FirstDocumentLine.LineNumber-1;}
internal int GetCharacterIndexFromPoint(Point point,bool snap){var view=TextArea.TextView;view.EnsureVisualLines();Point local=TranslatePoint(point,view);var pos=view.GetPositionFloor(local+view.ScrollOffset);return pos.HasValue?Document.GetOffset(pos.Value.Location):-1;}
internal Rect GetRectFromCharacterIndex(int index){return GetRectFromCharacterIndex(index,false);}
internal Rect GetRectFromCharacterIndex(int index,bool trailing){return RectFromCharacterIndex(index,trailing,false);}
Rect RectFromCharacterIndex(int index,bool trailing,bool atImeStart){var view=TextArea.TextView;if(!view.VisualLinesValid)return Rect.Empty;index=Math.Max(0,Math.Min(index,Document.TextLength));if(trailing&&index<Document.TextLength)index++;var loc=Document.GetLocation(index);var line=view.GetVisualLine(loc.Line);if(line==null)return Rect.Empty;var pos=atImeStart?ImePosition(index):new TextViewPosition(loc);Point top=view.GetVisualPosition(pos,VisualYPosition.LineTop)-view.ScrollOffset;Point bottom=view.GetVisualPosition(pos,VisualYPosition.LineBottom)-view.ScrollOffset;top=view.TranslatePoint(top,this);bottom=view.TranslatePoint(bottom,this);return new Rect(top.X,top.Y,0,Math.Max(1,bottom.Y-top.Y));}

sealed class RectangleImeLayer:FrameworkElement,IDisposable{
    readonly SourceEditor owner;
    readonly TextView view;
    readonly RectangleSelection box;
    readonly IList<SelectionSegment> slices;
    readonly ITextSourceVersion version;
    readonly MarkdownLivePreview.Session session;
    readonly bool hidden,allowed;
    readonly int first,last;
    List<RectangleSelectionHelper.BoxRow> rows;
    ImeInlineGenerator previous;
    ImeCellSpanProvider previousSpan;
    Rect[] characters;
    int target;
    internal bool Active{get;private set;}
    internal bool Current{
        get{return Object.ReferenceEquals(owner.TextArea.Selection,box)&&owner.Document!=null&&
            Object.ReferenceEquals(owner.Document.Version,version)&&Object.ReferenceEquals(owner.RectangleEditSession,session)&&
            !owner.IsReadOnly&&!owner.imeRectangleRefused&&
            (session==null||!session.IsDisposed&&session.Document==owner.Document&&!session.Options.ReadOnly&&session.Options.HideMarkers==hidden);}
    }
    internal RectangleImeLayer(SourceEditor owner,RectangleSelection box,bool allowed){
        this.owner=owner;this.box=box;this.allowed=allowed;
        view=owner.TextArea.TextView;version=owner.Document.Version;
        session=owner.RectangleEditSession;
        hidden=session!=null&&session.Options.HideMarkers;
        first=Math.Min(box.StartPosition.Line,box.EndPosition.Line);
        last=Math.Max(box.StartPosition.Line,box.EndPosition.Line);
        slices=(IList<SelectionSegment>)box.Segments;
        IsHitTestVisible=false;Focusable=false;ClipToBounds=true;
        owner.TextArea.SelectionChanged+=Changed;
        owner.DocumentChanged+=Changed;
        owner.ContentDelta+=DocumentDelta;
        owner.IsVisibleChanged+=VisibilityChanged;
    }
    internal void Update(string text,byte[] attrs,int cursor){
        if(!allowed||!Current)return;
        if(!Active){
            rows=RectangleSelectionHelper.StateOf(owner.TextArea,box).Rows;
            previous=owner.imeInline;previousSpan=owner.ImeCellSpan;
            // Keep the registered generator dormant; native IME queries still need the current preedit.
            owner.imeInline=new ImeInlineGenerator(owner);
            owner.imeStartKnown=false;
            owner.ImeCellSpan=CandidateSpan;
            Active=true;
            view.VisualLinesChanged+=Changed;
            view.ScrollOffsetChanged+=Changed;
            view.InsertLayer(this,KnownLayer.Caret,LayerInsertionPosition.Above);
        }
        var current=owner.imeInline;
        if(String.Equals(current.Text,text)&&SameAttrs(current.Attrs,attrs)&&current.Cursor==cursor)return;
        current.Text=text;current.Attrs=attrs;current.Cursor=cursor;
        target=0;
        if(attrs!=null)for(int i=0;i<text.Length&&i<attrs.Length;i++)if(attrs[i]==1||attrs[i]==3){target=i;break;}
        InvalidateProjection();
    }
    void Expire(){if(Object.ReferenceEquals(owner.rectangleIme,this))owner.EndRectangleIme();}
    void DocumentDelta(object sender,DocumentChangeEventArgs e){Expire();}
    void VisibilityChanged(object sender,DependencyPropertyChangedEventArgs e){if(!owner.IsVisible)Expire();}
    void Changed(object sender,EventArgs e){
        if(!Current){Expire();return;}
        if(Active)InvalidateProjection();
    }
    void InvalidateProjection(){
        characters=null;
        InvalidateVisual();
    }
    public void Dispose(){
        owner.TextArea.SelectionChanged-=Changed;
        owner.DocumentChanged-=Changed;
        owner.ContentDelta-=DocumentDelta;
        owner.IsVisibleChanged-=VisibilityChanged;
        if(!Active)return;
        Active=false;characters=null;
        view.VisualLinesChanged-=Changed;
        view.ScrollOffsetChanged-=Changed;
        owner.imeInline=previous;
        owner.imeStartKnown=false;
        if(owner.ImeCellSpan==(ImeCellSpanProvider)CandidateSpan)owner.ImeCellSpan=previousSpan;
        view.Layers.Remove(this);
    }
    internal bool CharacterRect(int index,out Rect rect){
        rect=Rect.Empty;
        if(characters==null||!Current)return false;
        rect=characters[Math.Max(0,Math.Min(characters.Length-1,index))];
        return rect.Height>0;
    }
    bool CandidateSpan(out Rect span,out double x){
        x=0;
        if(!CharacterRect(target,out span))return false;
        double left=span.Left,right=left;
        foreach(var rect in characters)if(rect.Height>0&&rect.Top==span.Top){left=Math.Min(left,rect.Left);right=Math.Max(right,rect.Left);}
        x=span.Left-left;span=new Rect(left,span.Top,right-left,span.Height);
        return true;
    }
    int SliceAt(DocumentLine line){
        int number=line.LineNumber;
        if(number<first||number>last)return -1;
        int low=0,high=slices.Count;
        while(low<high){
            int mid=low+(high-low)/2;
            if(slices[mid].StartOffset<line.Offset)low=mid+1;else high=mid;
        }
        return low<slices.Count&&slices[low].StartOffset<=line.EndOffset?low:-1;
    }
    Brush Paper(){
        for(DependencyObject node=owner;node!=null;node=TextInputParent(node)){
            Brush background=node is Control?((Control)node).Background:node is Panel?((Panel)node).Background:node is Border?((Border)node).Background:null;
            var solid=background as SolidColorBrush;
            if(solid!=null&&solid.Color.A==255&&solid.Opacity==1)return solid;
        }
        return SystemColors.WindowBrush;
    }
    void PaintBand(DrawingContext dc,Brush paper,VisualLine visual,double top,double height){
        var band=new Rect(0,top,view.ActualWidth,height);
        dc.DrawRectangle(paper,null,band);
        if(session==null)return;
        var info=session.Info(visual.FirstDocumentLine);
        if(info.Code)dc.DrawRectangle(session.Colors.Code,null,band);
        else if(info.FrontMatter){dc.PushOpacity(.6);dc.DrawRectangle(session.Colors.Code,null,band);dc.Pop();}
    }
    protected override void OnRender(DrawingContext dc){
        base.OnRender(dc);
        characters=null;
        if(!Active||!Current||!view.VisualLinesValid||view.Document!=owner.Document||view.ActualWidth<=0)return;
        var current=owner.imeInline;
        if(String.IsNullOrEmpty(current.Text))return;
        var defaults=new RectangleDefaults(owner);
        var paragraph=new RectangleParagraph(owner,defaults);
        Brush paper=Paper();
        double shift=0,bottom=0;
        using(var formatter=Tf.TextFormatter.Create(TextOptions.GetTextFormattingMode(view))){
            foreach(var visual in view.VisualLines){
                if(visual.IsDisposed||visual.TextLines.Count==0)continue;
                double y=visual.VisualTop-view.VerticalOffset+shift;
                if(y>=view.ActualHeight)break;
                int index=SliceAt(visual.FirstDocumentLine);
                int tail=visual.FirstDocumentLine==visual.LastDocumentLine?-1:SliceAt(visual.LastDocumentLine);
                if(index<0)index=tail;
                if(index<0){
                    if(shift==0)continue;
                    PaintBand(dc,paper,visual,y,visual.Height);
                    foreach(var existing in visual.TextLines){
                        existing.Draw(dc,new Point(-view.HorizontalOffset,y),Tf.InvertAxes.None);
                        y+=existing.Height;
                    }
                }else{
                    var row=new RectangleRow(owner,visual,slices,index,tail,rows,defaults);
                    int caretLine=owner.TextArea.Caret.Line;
                    bool active=visual.FirstDocumentLine.LineNumber==caretLine||visual.LastDocumentLine.LineNumber==caretLine;
                    if(active)characters=new Rect[current.Text.Length+1];
                    double height=DrawRow(dc,formatter,paragraph,visual,row,paper,y,active,shift==0);
                    y+=height;shift+=height-visual.Height;
                }
                bottom=y;
            }
        }
        if(shift<0&&bottom<view.ActualHeight)dc.DrawRectangle(paper,null,new Rect(0,bottom,view.ActualWidth,view.ActualHeight-bottom));
        if(characters==null)return;
        Rect caret;
        if(owner.TextArea.IsKeyboardFocused&&CharacterRect(current.Cursor<0?current.Text.Length:current.Cursor,out caret)){
            caret.Width=1/VisualTreeHelper.GetDpi(view).DpiScaleX;
            dc.DrawRectangle(owner.CaretBrush??owner.Foreground,null,caret);
        }
        if(!owner.imeCandidateQueued){
            owner.imeCandidateQueued=true;
            owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(owner.PlaceImeCandidate));
        }
    }
    double DrawRow(DrawingContext dc,Tf.TextFormatter formatter,RectangleParagraph paragraph,VisualLine visual,RectangleRow row,Brush paper,double top,bool active,bool stationary){
        int start=0,number=0,oldStart=0;
        double y=top,oldY=top;
        Tf.TextLineBreak previousBreak=null;
        try{
            do{
                var old=number<visual.TextLines.Count?visual.TextLines[number]:null;
                paragraph.Continuation=number>0;
                paragraph.Left=old!=null?old.Start:visual.TextLines[visual.TextLines.Count-1].Start;
                using(var line=formatter.FormatLine(row,start,view.ActualWidth,paragraph,previousBreak)){
                    if(previousBreak!=null){previousBreak.Dispose();previousBreak=null;}
                    int end=start+line.Length;
                    double baseline=old==null?line.Baseline:Math.Max(old.Baseline,line.Baseline);
                    double height=baseline+Math.Max(line.Height-line.Baseline,old==null?0:old.Height-old.Baseline);
                    bool aligned=stationary&&!row.Multiple&&old!=null&&old.Height==height&&oldStart==start&&oldY==y;
                    bool unchanged=aligned&&old.Length==line.Length&&end<=row.Column;
                    bool cut=aligned&&row.Begin>=start&&row.Begin<end&&row.Column>=oldStart&&row.Column<=oldStart+old.Length;
                    if(cut){
                        double original=visual.GetTextLineVisualXPosition(old,row.Column);
                        double left=Math.Min(original,line.GetDistanceFromCharacterHit(new Tf.CharacterHit(row.Begin,0)))-view.HorizontalOffset;
                        if(active)left-=1/VisualTreeHelper.GetDpi(view).DpiScaleX;
                        dc.PushClip(new RectangleGeometry(new Rect(left,y,Math.Max(0,view.ActualWidth-left),height)));
                    }
                    if(!unchanged){
                        PaintBand(dc,paper,visual,y,height);
                        line.Draw(dc,new Point(-view.HorizontalOffset,y+baseline-line.Baseline),Tf.InvertAxes.None);
                    }
                    if(cut)dc.Pop();
                    if(active){
                        for(int p=Math.Max(start,row.Begin);p<=row.End&&(p<end||p==end&&p==row.End);p++){
                            var hit=p==end?new Tf.CharacterHit(p-1,1):new Tf.CharacterHit(p,0);
                            double x=line.GetDistanceFromCharacterHit(hit)-view.HorizontalOffset;
                            characters[p-row.Begin]=new Rect(x,y,0,height);
                        }
                    }
                    if(old!=null){oldStart+=old.Length;oldY+=old.Height;}
                    y+=height;number++;
                    if(end<=start||end>=row.Length)break;
                    start=end;
                    previousBreak=line.GetTextLineBreak();
                }
            }while(y<view.ActualHeight);
        }finally{if(previousBreak!=null)previousBreak.Dispose();}
        return y-top;
    }
}

sealed class RectangleDefaults:Tf.TextRunProperties{
    readonly SourceEditor editor;readonly Typeface face;
    internal RectangleDefaults(SourceEditor editor){
        this.editor=editor;face=new Typeface(editor.FontFamily,editor.FontStyle,editor.FontWeight,editor.FontStretch);
    }
    public override Typeface Typeface{get{return face;}}
    public override double FontRenderingEmSize{get{return editor.FontSize;}}
    public override double FontHintingEmSize{get{return editor.FontSize;}}
    public override TextDecorationCollection TextDecorations{get{return null;}}
    public override Brush ForegroundBrush{get{return editor.Foreground??SystemColors.WindowTextBrush;}}
    public override Brush BackgroundBrush{get{return null;}}
    public override System.Globalization.CultureInfo CultureInfo{get{return System.Globalization.CultureInfo.CurrentCulture;}}
    public override TextEffectCollection TextEffects{get{return null;}}
}
sealed class RectangleParagraph:Tf.TextParagraphProperties{
    readonly SourceEditor editor;readonly Tf.TextRunProperties defaults;
    internal bool Continuation;
    internal double Left;
    internal RectangleParagraph(SourceEditor editor,Tf.TextRunProperties defaults){this.editor=editor;this.defaults=defaults;}
    public override FlowDirection FlowDirection{get{return editor.FlowDirection;}}
    public override TextAlignment TextAlignment{get{return TextAlignment.Left;}}
    public override double LineHeight{get{return editor.TextArea.TextView.LineHeight;}}
    public override bool FirstLineInParagraph{get{return !Continuation;}}
    public override Tf.TextRunProperties DefaultTextRunProperties{get{return defaults;}}
    public override TextWrapping TextWrapping{get{return editor.TextWrapping;}}
    public override Tf.TextMarkerProperties TextMarkerProperties{get{return null;}}
    public override double Indent{get{return Left;}}
    public override double DefaultIncrementalTab{get{return editor.TextArea.TextView.WideSpaceWidth*editor.Options.IndentationSize;}}
}

sealed class RectangleRow:Tf.TextSource{
    struct Part{
        internal int End;
        internal Tf.TextRun Run;
        internal Tf.TextRunProperties Props;
    }
    readonly List<Part> parts=new List<Part>();
    readonly System.Text.StringBuilder buffer=new System.Text.StringBuilder();
    readonly string text;
    readonly SourceEditor owner;
    readonly VisualLine visual;
    readonly IList<SelectionSegment> slices;
    readonly int firstSlice;
    readonly Tf.TextRunProperties defaults;
    int elementIndex;
    internal int Column,Begin,End;
    internal bool Multiple;
    internal int Length{get{return text.Length;}}
    internal RectangleRow(SourceEditor owner,VisualLine visual,IList<SelectionSegment> slices,int index,int tail,List<RectangleSelectionHelper.BoxRow> rows,Tf.TextRunProperties defaults){
        this.owner=owner;this.visual=visual;this.slices=slices;this.firstSlice=index;this.defaults=defaults;
        var slice=slices[index];
        int content=RectangleSelectionHelper.ContentVisualLength(visual);
        int from=Position(slice.StartOffset,slice.StartVisualColumn,content);
        int to=slice.Length==0?from:Math.Max(from,Position(slice.EndOffset,slice.EndVisualColumn,content));
        int column=0,skip=0;
        bool inserted=false;
        foreach(var line in visual.TextLines){
            foreach(var span in line.GetTextRunSpans()){
                int end=Math.Min(content,column+span.Length);
                int at=Math.Max(column,skip);
                while(!inserted&&from<=end){
                    Copy(span.Value,at,from);
                    Insert(slice,from,rows[index].Left.Pad);
                    at=skip=to;inserted=true;
                    if(index+1<slices.Count&&slices[index+1].StartOffset<=visual.FirstDocumentLine.EndOffset)index++;
                    else if(tail>index)index=tail;
                    else break;
                    slice=slices[index];
                    from=Position(slice.StartOffset,slice.StartVisualColumn,content);
                    to=slice.Length==0?from:Math.Max(from,Position(slice.EndOffset,slice.EndVisualColumn,content));
                    inserted=false;
                }
                Copy(span.Value,at,end);
                column=end;
                if(column>=content)break;
            }
            if(column>=content)break;
        }
        if(!inserted)Insert(slice,from,rows[index].Left.Pad);
        text=buffer.ToString();
    }
    int Position(int offset,int suggested,int content){
        if(offset==visual.LastDocumentLine.EndOffset)return content;
        int relative=offset-visual.FirstDocumentLine.Offset;
        if(suggested>=0&&suggested<=content&&visual.GetRelativeOffset(suggested)==relative)return suggested;
        return Math.Min(content,visual.GetVisualColumn(relative));
    }
    void Insert(SelectionSegment slice,int column,int pad){
        var gen=owner.imeInline;
        int styleOffset=owner.ImeStyleAt(slice.StartOffset);
        bool marker;
        var element=ImeInlineStyle.CaretRun(visual,styleOffset-visual.FirstDocumentLine.Offset,out marker);
        Tf.TextRunProperties basis=element==null?defaults:element.TextRunProperties;
        if(basis==null||basis.Typeface==null||basis.FontRenderingEmSize<4)basis=defaults;
        basis=ImeInlineStyle.UnselectedForegroundProps(owner,visual,slices,element,basis,defaults,firstSlice);
        basis=ImeInlineStyle.VisibleForeground(basis,defaults);
        if(slice.Length==0&&pad>0)Append(new string(' ',pad),basis);
        var props=ImeInlineStyle.WithPending(owner,ImeInlineStyle.WithSpanBackground(owner,styleOffset,slice.StartOffset,basis));
        var ime=new ImeInlineSource(gen.Text,gen.Attrs,props);
        if(Begin!=End)Multiple=true;
        if(Begin==End||owner.CaretOffset==slice.StartOffset||owner.CaretOffset==slice.EndOffset){
            Column=column;Begin=buffer.Length;End=Begin+gen.Text.Length;
        }
        for(int at=0;at<gen.Text.Length;){
            var run=ime.GetTextRun(at);
            Append(gen.Text.Substring(at,run.Length),run.Properties);
            at+=run.Length;
        }
    }
    void Copy(Tf.TextRun run,int start,int end){
        if(start>=end||run is MarkdownLivePreview.FillRun)return;
        if(run is MarkdownLivePreview.StrutRun)run=new MarkdownLivePreview.InvisibleRun(run.Properties,0);
        var elements=visual.Elements;
        while(start<end){
            while(elementIndex<elements.Count&&elements[elementIndex].VisualColumn+elements[elementIndex].VisualLength<=start)elementIndex++;
            if(elementIndex>=elements.Count)return;
            var element=elements[elementIndex];
            int count=Math.Min(end,element.VisualColumn+element.VisualLength)-start;
            if(run is Tf.TextCharacters&&element.VisualLength==element.DocumentLength){
                int offset=visual.FirstDocumentLine.Offset+element.RelativeTextOffset+start-element.VisualColumn;
                Tf.TextRunProperties props=run.Properties;
                var shade=element.BackgroundBrush;
                if(shade==null&&owner.RectangleEditSession!=null)shade=owner.RectangleEditSession.InlineShadeAt(offset);
                if(shade!=null)props=new ImeSpanProps(props,shade);
                Append(owner.Document.GetText(offset,count),props);
            }else{
                parts.Add(new Part{End=buffer.Length+count,Run=run});
                buffer.Append('\uFFFC',count);
            }
            start+=count;
        }
    }
    void Append(string value,Tf.TextRunProperties props){
        parts.Add(new Part{End=buffer.Length+value.Length,Props=props});
        buffer.Append(value);
    }
    public override Tf.TextRun GetTextRun(int index){
        if(index>=text.Length)return new Tf.TextEndOfParagraph(1);
        int low=0,high=parts.Count-1;
        while(low<high){int mid=(low+high)/2;if(parts[mid].End<=index)low=mid+1;else high=mid;}
        var part=parts[low];
        return part.Run??new Tf.TextCharacters(text,index,part.End-index,part.Props);
    }
    public override Tf.TextSpan<Tf.CultureSpecificCharacterBufferRange> GetPrecedingText(int limit){
        int length=Math.Min(limit,text.Length);
        return new Tf.TextSpan<Tf.CultureSpecificCharacterBufferRange>(length,new Tf.CultureSpecificCharacterBufferRange(defaults.CultureInfo,new Tf.CharacterBufferRange(text,0,length)));
    }
    public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index){return index;}
}
}
internal sealed class ImeInlineGenerator:VisualLineElementGenerator{
    readonly SourceEditor owner;internal string Text;internal byte[] Attrs;internal int Cursor=-1;
    internal SourceEditor Owner{get{return owner;}}
    internal double Width;internal double TargetX;
    internal ImeInlineGenerator(SourceEditor owner){this.owner=owner;}
    public override void StartGeneration(ITextRunConstructionContext context){base.StartGeneration(context);owner.CheckImeSlot();}
    public override int GetFirstInterestedOffset(int startOffset){
        if(String.IsNullOrEmpty(Text))return -1;
        var line=CurrentContext.VisualLine;int caret=owner.CaretOffset;
        if(caret<line.FirstDocumentLine.Offset||caret>line.LastDocumentLine.EndOffset)return -1;
        if(line.Elements!=null)for(int i=0;i<line.Elements.Count;i++)if(line.Elements[i] is MarkdownLivePreview.TableRowElement)return -1;
        var session=MarkdownLivePreview.SessionFor(owner);
        if(session!=null&&session.TableRowOwnsComposition(line.FirstDocumentLine))return -1;
        return caret>=startOffset?caret:-1;
    }
    public override VisualLineElement ConstructElement(int offset){
        var context=CurrentContext;string text=Text;byte[] attrs=Attrs;
        int styleOffset=owner.ImeStyleAt(offset);
        var props=ImeInlineStyle.WithPending(owner,ImeInlineStyle.WithSpanBackground(owner,styleOffset,offset,context.GlobalTextRunProperties));
        Brush shade=props.BackgroundBrush;
        if(shade!=null)props=new ImeNoBackgroundProps(props);
        var line=FormatLine(context.TextView,text,attrs,props);
        owner.NoteImeDrawn(offset);
        var element=new ImeInlineElement(line,offset,this,text,attrs,props);
        element.ShadeBrush=shade;
        return element;
    }
    [ThreadStatic] static System.Windows.Media.TextFormatting.TextFormatter idealFormatter,displayFormatter;
    static System.Windows.Media.TextFormatting.TextFormatter FormatterFor(System.Windows.Media.TextFormattingMode mode){
        if(mode==System.Windows.Media.TextFormattingMode.Display)return displayFormatter??(displayFormatter=System.Windows.Media.TextFormatting.TextFormatter.Create(mode));
        return idealFormatter??(idealFormatter=System.Windows.Media.TextFormatting.TextFormatter.Create(mode));
    }
    internal System.Windows.Media.TextFormatting.TextLine FormatLine(System.Windows.DependencyObject view,string text,byte[] attrs,System.Windows.Media.TextFormatting.TextRunProperties props){
        var formatter=FormatterFor(System.Windows.Media.TextOptions.GetTextFormattingMode(view));
        var line=formatter.FormatLine(new ImeInlineSource(text,attrs,props),0,32000,new ImeInlineParagraph(props),null);
        Width=line.WidthIncludingTrailingWhitespace;
        int target=-1;if(attrs!=null)for(int i=0;i<attrs.Length&&i<text.Length;i++)if(attrs[i]==1||attrs[i]==3){target=i;break;}
        TargetX=target<=0?0:line.GetDistanceFromCharacterHit(new System.Windows.Media.TextFormatting.CharacterHit(target,0));
        return line;
    }
}
internal sealed class ImeInlineProps:System.Windows.Media.TextFormatting.TextRunProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties baseProps;readonly TextDecorationCollection decorations;readonly Brush background;
    internal ImeInlineProps(System.Windows.Media.TextFormatting.TextRunProperties baseProps,bool target){
        this.baseProps=baseProps;
        Brush foreground=baseProps.ForegroundBrush??Brushes.Black;
        decorations=new TextDecorationCollection();
        bool korean=SourceEditor.KoreanLayout();
        if(baseProps.TextDecorations!=null)foreach(var d in baseProps.TextDecorations)if(korean||d.Location!=TextDecorationLocation.Underline)decorations.Add(d);
        if(!korean)decorations.Add(new TextDecoration(TextDecorationLocation.Underline,new Pen(foreground,target?2:1),0,TextDecorationUnit.FontRecommended,TextDecorationUnit.Pixel));
        decorations.Freeze();
        if(target){var c=SystemColors.HighlightColor;var b=new SolidColorBrush(Color.FromArgb(70,c.R,c.G,c.B));b.Freeze();background=b;}
        else background=baseProps.BackgroundBrush;
    }
    public override Typeface Typeface{get{return baseProps.Typeface;}}
    public override double FontRenderingEmSize{get{return baseProps.FontRenderingEmSize;}}
    public override double FontHintingEmSize{get{return baseProps.FontHintingEmSize;}}
    public override TextDecorationCollection TextDecorations{get{return decorations;}}
    public override Brush ForegroundBrush{get{return baseProps.ForegroundBrush;}}
    public override Brush BackgroundBrush{get{return background;}}
    public override System.Globalization.CultureInfo CultureInfo{get{return baseProps.CultureInfo;}}
    public override TextEffectCollection TextEffects{get{return baseProps.TextEffects;}}
}
internal sealed class ImeInlineSource:System.Windows.Media.TextFormatting.TextSource{
    readonly string text;readonly byte[] attrs;readonly System.Windows.Media.TextFormatting.TextRunProperties normal,target;
    internal ImeInlineSource(string text,byte[] attrs,System.Windows.Media.TextFormatting.TextRunProperties baseProps){this.text=text;this.attrs=attrs;normal=new ImeInlineProps(baseProps,false);target=new ImeInlineProps(baseProps,true);}
    bool IsTarget(int i){if(attrs==null||i>=attrs.Length)return false;return attrs[i]==1||attrs[i]==3;}
    public override System.Windows.Media.TextFormatting.TextRun GetTextRun(int index){
        if(index>=text.Length)return new System.Windows.Media.TextFormatting.TextEndOfParagraph(1);
        bool t=IsTarget(index);int end=index+1;while(end<text.Length&&IsTarget(end)==t)end++;
        return new System.Windows.Media.TextFormatting.TextCharacters(text,index,end-index,t?target:normal);
    }
    public override System.Windows.Media.TextFormatting.TextSpan<System.Windows.Media.TextFormatting.CultureSpecificCharacterBufferRange> GetPrecedingText(int limit){throw new NotImplementedException();}
    public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index){throw new NotImplementedException();}
}
internal sealed class ImeInlineParagraph:System.Windows.Media.TextFormatting.TextParagraphProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties props;
    internal ImeInlineParagraph(System.Windows.Media.TextFormatting.TextRunProperties props){this.props=props;}
    public override FlowDirection FlowDirection{get{return FlowDirection.LeftToRight;}}
    public override TextAlignment TextAlignment{get{return TextAlignment.Left;}}
    public override double LineHeight{get{return double.NaN;}}
    public override bool FirstLineInParagraph{get{return false;}}
    public override System.Windows.Media.TextFormatting.TextRunProperties DefaultTextRunProperties{get{return props;}}
    public override TextWrapping TextWrapping{get{return TextWrapping.NoWrap;}}
    public override System.Windows.Media.TextFormatting.TextMarkerProperties TextMarkerProperties{get{return null;}}
    public override double Indent{get{return 0;}}
}
internal sealed class ImeInlineElement:FormattedTextElement{
    internal readonly int BuiltOffset;
    internal Brush ShadeBrush;
    readonly ImeInlineGenerator generator;readonly string text;readonly byte[] attrs;
    System.Windows.Media.TextFormatting.TextLine current;Typeface curFace;double curEm;Brush curBrush;TextDecorationCollection curDeco;Brush curBack;
    internal string Text{get{return text;}}
    internal System.Windows.Media.TextFormatting.TextLine DrawnLine{get{return current;}}
    internal Typeface DrawnFace{get{return curFace;}}
    internal double DrawnEm{get{return curEm;}}
    internal Brush DrawnBackground{get{return BackgroundBrush??ShadeBrush??curBack;}}
    internal ImeInlineElement(System.Windows.Media.TextFormatting.TextLine line,int builtOffset,ImeInlineGenerator generator,string text,byte[] attrs,System.Windows.Media.TextFormatting.TextRunProperties baseProps):base(line,0){
        BuiltOffset=builtOffset;this.generator=generator;this.text=text;this.attrs=attrs;current=line;curFace=baseProps.Typeface;curEm=baseProps.FontRenderingEmSize;curBrush=baseProps.ForegroundBrush;curDeco=baseProps.TextDecorations;curBack=baseProps.BackgroundBrush;
    }
    public override System.Windows.Media.TextFormatting.TextRun CreateTextRun(int startVisualColumn,ITextRunConstructionContext context){
        int styleOffset=generator.Owner.ImeStyleAt(BuiltOffset);
        var picked=ImeInlineStyle.Pick(this,context,styleOffset);
        var withSpan=ImeInlineStyle.WithSpanBackground(generator.Owner,styleOffset,BuiltOffset,picked);
        var chosen=ImeInlineStyle.WithPending(generator.Owner,withSpan);
        Brush shade=chosen.BackgroundBrush;
        ShadeBrush=shade;
        if(shade!=null)chosen=new ImeNoBackgroundProps(chosen);
        if(!ImeInlineStyle.Same(chosen,curFace,curEm,curBrush)||!Object.ReferenceEquals(chosen.TextDecorations,curDeco)||!Object.ReferenceEquals(chosen.BackgroundBrush,curBack)){
            current=generator.FormatLine(context.TextView,text,attrs,chosen);curFace=chosen.Typeface;curEm=chosen.FontRenderingEmSize;curBrush=chosen.ForegroundBrush;curDeco=chosen.TextDecorations;curBack=chosen.BackgroundBrush;
        }
        return new ImeInlineRun(this,current,TextRunProperties);
    }
    public override int GetNextCaretPosition(int visualColumn,System.Windows.Documents.LogicalDirection direction,CaretPositioningMode mode){return -1;}
}
internal sealed class ImePendingStyle{internal bool Bold,Italic,Strike,Underline,Highlight,Code;internal Brush Color;internal double Size;internal FontFamily CodeFamily;internal Brush CodeBackground;internal Brush HighlightBackground;
    internal bool NoBold,NoItalic,NoStrike,NoUnderline,NoHighlight,NoCode,NoColor,NoSize;
    internal FontFamily PlainFamily;internal Brush PlainForeground;internal double PlainSize;}
internal sealed class ImePendingProps:System.Windows.Media.TextFormatting.TextRunProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties baseProps;readonly ImePendingStyle style;readonly Typeface face;readonly TextDecorationCollection decorations;
    internal ImePendingProps(System.Windows.Media.TextFormatting.TextRunProperties baseProps,ImePendingStyle style,TextDecorationCollection strike){
        this.baseProps=baseProps;this.style=style;var old=baseProps.Typeface;
        face=new Typeface(style.Code&&style.CodeFamily!=null?style.CodeFamily:(style.NoCode&&style.PlainFamily!=null?style.PlainFamily:old.FontFamily),style.Italic?FontStyles.Italic:(style.NoItalic?FontStyles.Normal:old.Style),style.Bold?FontWeights.Bold:(style.NoBold?FontWeights.Normal:old.Weight),old.Stretch);
        decorations=ComposeDecorations(baseProps.TextDecorations,style,strike);
    }
    static readonly TextDecorationCollection underlineOnly=System.Windows.TextDecorations.Underline;
    static readonly TextDecorationCollection underlineStrike=MakeUnderlineStrike();
    static TextDecorationCollection MakeUnderlineStrike(){
        var result=new TextDecorationCollection(underlineOnly);
        foreach(var d in System.Windows.TextDecorations.Strikethrough)result.Add(d);
        result.Freeze();return result;
    }
    static TextDecorationCollection ComposeDecorations(TextDecorationCollection original,ImePendingStyle style,TextDecorationCollection strike){
        bool changeStrike=style.Strike||style.NoStrike,changeUnderline=style.Underline||style.NoUnderline;
        if(!changeStrike&&!changeUnderline)return original;
        TextDecorationCollection kept=null;
        if(original!=null)foreach(var d in original){
            if((changeStrike&&d.Location==TextDecorationLocation.Strikethrough)||(changeUnderline&&d.Location==TextDecorationLocation.Underline))continue;
            if(kept==null)kept=new TextDecorationCollection();
            kept.Add(d);
        }
        if(kept==null)return style.Underline?(style.Strike?underlineStrike:underlineOnly):(style.Strike?strike:null);
        if(style.Underline)foreach(var d in underlineOnly)kept.Add(d);
        if(style.Strike)foreach(var d in strike)kept.Add(d);
        kept.Freeze();return kept;
    }
    public override Typeface Typeface{get{return face;}}
    public override double FontRenderingEmSize{get{return style.Size>0?style.Size:(style.NoSize&&style.PlainSize>0?style.PlainSize:baseProps.FontRenderingEmSize);}}
    public override double FontHintingEmSize{get{return style.Size>0?style.Size:(style.NoSize&&style.PlainSize>0?style.PlainSize:baseProps.FontHintingEmSize);}}
    public override TextDecorationCollection TextDecorations{get{return decorations;}}
    public override Brush ForegroundBrush{get{return style.Color??(style.NoColor?style.PlainForeground:null)??baseProps.ForegroundBrush;}}
    public override Brush BackgroundBrush{get{
        if(style.Code&&style.CodeBackground!=null)return style.CodeBackground;
        if(style.Highlight&&style.HighlightBackground!=null)return style.HighlightBackground;
        if(style.NoHighlight&&style.NoCode)return null;
        if(style.NoCode)return style.HighlightBackground;
        if(style.NoHighlight)return style.CodeBackground;
        return baseProps.BackgroundBrush;
    }}
    public override System.Globalization.CultureInfo CultureInfo{get{return baseProps.CultureInfo;}}
    public override TextEffectCollection TextEffects{get{return baseProps.TextEffects;}}
}
internal sealed class ImeForegroundProps:System.Windows.Media.TextFormatting.TextRunProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties baseProps;readonly Brush foreground;
    internal ImeForegroundProps(System.Windows.Media.TextFormatting.TextRunProperties baseProps,Brush foreground){this.baseProps=baseProps;this.foreground=foreground;}
    public override Typeface Typeface{get{return baseProps.Typeface;}}
    public override double FontRenderingEmSize{get{return baseProps.FontRenderingEmSize;}}
    public override double FontHintingEmSize{get{return baseProps.FontHintingEmSize;}}
    public override TextDecorationCollection TextDecorations{get{return baseProps.TextDecorations;}}
    public override Brush ForegroundBrush{get{return foreground??baseProps.ForegroundBrush;}}
    public override Brush BackgroundBrush{get{return baseProps.BackgroundBrush;}}
    public override System.Globalization.CultureInfo CultureInfo{get{return baseProps.CultureInfo;}}
    public override TextEffectCollection TextEffects{get{return baseProps.TextEffects;}}
}
internal sealed class ImeSpanProps:System.Windows.Media.TextFormatting.TextRunProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties baseProps;readonly Brush background;
    internal ImeSpanProps(System.Windows.Media.TextFormatting.TextRunProperties baseProps,Brush background){this.baseProps=baseProps;this.background=background;}
    public override Typeface Typeface{get{return baseProps.Typeface;}}
    public override double FontRenderingEmSize{get{return baseProps.FontRenderingEmSize;}}
    public override double FontHintingEmSize{get{return baseProps.FontHintingEmSize;}}
    public override TextDecorationCollection TextDecorations{get{return baseProps.TextDecorations;}}
    public override Brush ForegroundBrush{get{return baseProps.ForegroundBrush;}}
    public override Brush BackgroundBrush{get{return baseProps.BackgroundBrush??background;}}
    public override System.Globalization.CultureInfo CultureInfo{get{return baseProps.CultureInfo;}}
    public override TextEffectCollection TextEffects{get{return baseProps.TextEffects;}}
}
internal sealed class ImeNoBackgroundProps:System.Windows.Media.TextFormatting.TextRunProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties baseProps;
    internal ImeNoBackgroundProps(System.Windows.Media.TextFormatting.TextRunProperties baseProps){this.baseProps=baseProps;}
    public override Typeface Typeface{get{return baseProps.Typeface;}}
    public override double FontRenderingEmSize{get{return baseProps.FontRenderingEmSize;}}
    public override double FontHintingEmSize{get{return baseProps.FontHintingEmSize;}}
    public override TextDecorationCollection TextDecorations{get{return baseProps.TextDecorations;}}
    public override Brush ForegroundBrush{get{return baseProps.ForegroundBrush;}}
    public override Brush BackgroundBrush{get{return null;}}
    public override System.Globalization.CultureInfo CultureInfo{get{return baseProps.CultureInfo;}}
    public override TextEffectCollection TextEffects{get{return baseProps.TextEffects;}}
}
internal static class ImeInlineStyle{
    static readonly TextDecorationCollection strikeOnly=System.Windows.TextDecorations.Strikethrough;
    internal static System.Windows.Media.TextFormatting.TextRunProperties UnselectedForegroundProps(SourceEditor owner,VisualLine visual,System.Collections.Generic.IList<SelectionSegment> slices,VisualLineElement chosen,System.Windows.Media.TextFormatting.TextRunProperties basis,System.Windows.Media.TextFormatting.TextRunProperties defaults,int startSlice=0){
        if(owner==null||owner.TextArea.SelectionForeground==null||visual==null||visual.FirstDocumentLine==null||slices==null||chosen==null||chosen.DocumentLength<=0||basis==null)return basis;
        int lineOffset=visual.FirstDocumentLine.Offset;
        if(!OverlapsSelectedSlice(lineOffset,chosen,slices,startSlice))return basis;
        Brush fallback=defaults==null?null:defaults.ForegroundBrush;
        if(fallback==null||IsTransparentBrush(fallback))fallback=owner.Foreground;
        if(IsTransparentBrush(fallback))fallback=Brushes.Black;
        var elements=visual.Elements;
        if(elements!=null){
            int index=-1;
            for(int i=0;i<elements.Count;i++)if(Object.ReferenceEquals(elements[i],chosen)){index=i;break;}
            if(index>=0){
                for(int i=index-1;i>=0;i--){
                    if(OverlapsSelectedSlice(lineOffset,elements[i],slices,startSlice))continue;
                    var p=TextProps(elements[i]);
                    if(p!=null&&p.ForegroundBrush!=null)return new ImeForegroundProps(basis,p.ForegroundBrush);
                }
                for(int i=index+1;i<elements.Count;i++){
                    if(OverlapsSelectedSlice(lineOffset,elements[i],slices,startSlice))continue;
                    var p=TextProps(elements[i]);
                    if(p!=null&&p.ForegroundBrush!=null)return new ImeForegroundProps(basis,p.ForegroundBrush);
                }
            }
        }
        return fallback==null?basis:new ImeForegroundProps(basis,fallback);
    }
    static bool OverlapsSelectedSlice(int lineOffset,VisualLineElement element,System.Collections.Generic.IList<SelectionSegment> slices,int startSlice){
        if(element==null||element.DocumentLength<=0)return false;
        int start=lineOffset+element.RelativeTextOffset,end=start+element.DocumentLength;
        for(int i=startSlice<0?0:startSlice;i<slices.Count;i++){
            var slice=slices[i];
            if(slice.StartOffset>=end)break;
            if(slice.Length>0&&start<slice.EndOffset)return true;
        }
        return false;
    }
    internal static System.Windows.Media.TextFormatting.TextRunProperties WithSpanBackground(SourceEditor owner,int styleOffset,int caretOffset,System.Windows.Media.TextFormatting.TextRunProperties p){
        if(owner==null||p==null||p.BackgroundBrush!=null)return p;
        var source=owner.ImeSpanBackground;if(source==null)return p;
        Brush brush;try{brush=source(styleOffset,caretOffset);}catch(Exception){return p;}
        return brush==null?p:new ImeSpanProps(p,brush);
    }
    internal static System.Windows.Media.TextFormatting.TextRunProperties WithPending(SourceEditor owner,System.Windows.Media.TextFormatting.TextRunProperties p){
        if(owner==null||p==null)return p;var source=owner.PendingImeStyle;if(source==null)return p;
        ImePendingStyle style;try{style=source();}catch(Exception){return p;}
        if(style==null)return p;
        return new ImePendingProps(p,style,strikeOnly);
    }
    internal static System.Windows.Media.TextFormatting.TextRunProperties Pick(ImeInlineElement self,ITextRunConstructionContext context,int styleOffset){
        var global=context.GlobalTextRunProperties;
        var line=context.VisualLine;var elements=line==null?null:line.Elements;
        if(elements!=null&&styleOffset!=self.BuiltOffset&&line.FirstDocumentLine!=null){
            int relative=styleOffset-line.FirstDocumentLine.Offset;
            VisualLineElement inside=null;
            if(relative>0)for(int i=0;i<elements.Count;i++){var element=elements[i];if(!(element is VisualLineText)||element.DocumentLength<=0)continue;
                if(element.RelativeTextOffset>=relative||element.RelativeTextOffset+element.DocumentLength<relative)continue;
                if(inside==null||element.RelativeTextOffset>inside.RelativeTextOffset)inside=element;}
            System.Windows.Media.TextFormatting.TextRunProperties mapped=inside==null?null:inside.TextRunProperties;
            if(mapped!=null&&Usable(mapped))return VisibleForeground(mapped,global);
        }
        System.Windows.Media.TextFormatting.TextRunProperties own=self.TextRunProperties;
        if(own!=null&&Usable(own)&&!Same(own,global.Typeface,global.FontRenderingEmSize,global.ForegroundBrush))return VisibleForeground(own,global);
        if(elements!=null){
            int index=-1;for(int i=0;i<elements.Count;i++)if(Object.ReferenceEquals(elements[i],self)){index=i;break;}
            if(index>=0){
                if(styleOffset==self.BuiltOffset){
                    int before=index-1,after=index+1;
                    while(before>=0&&elements[before].DocumentLength==0)before--;
                    while(after<elements.Count&&elements[after].DocumentLength==0)after++;
                    int relative=styleOffset-line.FirstDocumentLine.Offset;
                    if(before>=0&&after<elements.Count&&IsVisibleAfterMarker(elements[before],elements[after],relative))
                        return VisibleForeground(elements[after].TextRunProperties,global);
                }
                for(int i=index-1;i>=0;i--){var found=TextProps(elements[i]);if(found!=null)return found;}
                for(int i=index+1;i<elements.Count;i++){var found=TextProps(elements[i]);if(found!=null)return found;}
                for(int i=index-1;i>=0;i--){var p=elements[i].TextRunProperties;if(p!=null&&Usable(p)&&!IsTransparentBrush(p.ForegroundBrush))return p;}
            }
        }
        return VisibleForeground(global,global);
    }
    internal static VisualLineElement CaretRun(VisualLine line,int relative,out bool afterMarker){
        VisualLineElement best=null;afterMarker=false;
        foreach(var element in line.Elements){
            if(element.DocumentLength==0)continue;
            if(best==null||element.RelativeTextOffset<relative){best=element;continue;}
            if(IsVisibleAfterMarker(best,element,relative)){best=element;afterMarker=true;}
            break;
        }
        return best;
    }
    static bool IsVisibleAfterMarker(VisualLineElement previous,VisualLineElement next,int relative){
        return previous is MarkdownLivePreview.InvisibleElement&&previous.RelativeTextOffset+previous.DocumentLength==relative&&
            next.RelativeTextOffset==relative&&next.VisualLength>0&&!(next is MarkdownLivePreview.InvisibleElement)&&
            next.TextRunProperties!=null&&Usable(next.TextRunProperties);
    }
    static System.Windows.Media.TextFormatting.TextRunProperties TextProps(VisualLineElement element){
        if(!(element is VisualLineText)||element.DocumentLength<=0)return null;
        System.Windows.Media.TextFormatting.TextRunProperties p=element.TextRunProperties;
        return p!=null&&Usable(p)&&!IsTransparentBrush(p.ForegroundBrush)?p:null;
    }
    static bool IsTransparentBrush(Brush brush){
        var solid=brush as SolidColorBrush;
        return solid!=null&&solid.Color.A==0;
    }
    internal static System.Windows.Media.TextFormatting.TextRunProperties VisibleForeground(System.Windows.Media.TextFormatting.TextRunProperties p,System.Windows.Media.TextFormatting.TextRunProperties global){
        if(p==null)return global;
        if(!IsTransparentBrush(p.ForegroundBrush))return p;
        Brush fallback=global!=null&&!IsTransparentBrush(global.ForegroundBrush)?global.ForegroundBrush:Brushes.Black;
        return new ImeForegroundProps(p,fallback);
    }
    static bool Usable(System.Windows.Media.TextFormatting.TextRunProperties p){return p.Typeface!=null&&p.FontRenderingEmSize>=4;}
    internal static bool Same(System.Windows.Media.TextFormatting.TextRunProperties p,Typeface face,double em,Brush brush){
        return p.FontRenderingEmSize==em&&Object.ReferenceEquals(p.ForegroundBrush,brush)&&p.Typeface.Equals(face);
    }
}
internal sealed class ImeInlineRun:System.Windows.Media.TextFormatting.TextEmbeddedObject{
    readonly ImeInlineElement element;readonly System.Windows.Media.TextFormatting.TextLine line;readonly System.Windows.Media.TextFormatting.TextRunProperties properties;
    internal ImeInlineRun(ImeInlineElement element,System.Windows.Media.TextFormatting.TextLine line,System.Windows.Media.TextFormatting.TextRunProperties properties){this.element=element;this.line=line;this.properties=properties;}
    public override System.Windows.LineBreakCondition BreakBefore{get{return element.BreakBefore;}}
    public override System.Windows.LineBreakCondition BreakAfter{get{return element.BreakAfter;}}
    public override bool HasFixedSize{get{return true;}}
    public override System.Windows.Media.TextFormatting.CharacterBufferReference CharacterBufferReference{get{return new System.Windows.Media.TextFormatting.CharacterBufferReference();}}
    public override int Length{get{return element.VisualLength;}}
    public override System.Windows.Media.TextFormatting.TextRunProperties Properties{get{return properties;}}
    public override System.Windows.Media.TextFormatting.TextEmbeddedObjectMetrics Format(double remainingParagraphWidth){return new System.Windows.Media.TextFormatting.TextEmbeddedObjectMetrics(line.WidthIncludingTrailingWhitespace,line.Height,line.Baseline);}
    public override Rect ComputeBoundingBox(bool rightToLeft,bool sideways){return new Rect(0,0,line.WidthIncludingTrailingWhitespace,line.Height);}
    public override void Draw(DrawingContext drawingContext,Point origin,bool rightToLeft,bool sideways){origin.Y-=line.Baseline;line.Draw(drawingContext,origin,System.Windows.Media.TextFormatting.InvertAxes.None);}
}
}
