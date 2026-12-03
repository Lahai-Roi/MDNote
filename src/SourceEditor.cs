using System;using System.Windows;using System.Windows.Controls;using System.Windows.Media;using ICSharpCode.AvalonEdit;using ICSharpCode.AvalonEdit.Document;using ICSharpCode.AvalonEdit.Rendering;
namespace MDNote {
// Compatibility surface keeps editor commands independent of the text engine.
// AvalonEdit lays out only visible lines and maintains its line tree incrementally.
internal sealed class SourceEditor:TextEditor {
// 2.2.0: on some Windows 10 machines (appinn #18, Win10 IoT LTSC 21H2) loading AvalonEdit's
// TextAreaAutomationPeer throws TypeLoadException ("GetSelection has no implementation") the first
// time the editor takes focus while a UI Automation client listens, which closed the app at start.
// Keep the app alive there with a plain element peer; everywhere else the full text peer is used.
// The base call sits in its own non-inlined method: inlined, the peer type would be loaded while this
// override is JIT-compiled, before its try block exists (web Argon review 2026-11-06).
sealed class SafeAutomationTextArea:ICSharpCode.AvalonEdit.Editing.TextArea {static bool textPeerBroken;protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer(){if(!textPeerBroken){try{return CreateTextPeer();}catch(Exception){textPeerBroken=true;}}return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);}
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]System.Windows.Automation.Peers.AutomationPeer CreateTextPeer(){return base.OnCreateAutomationPeer();}}
// Ctrl+A and 편집 > 모두 선택 both run ApplicationCommands.SelectAll on the TextArea; this binding sits in
// front of AvalonEdit's own (CaretNavigationCommandHandler.OnSelectAll). Inside a fenced code block of a
// Markdown document (user 11-29) the first press selects the block's content and the next press, with
// that content already selected, the whole document. Anywhere else, and in TXT, the whole document.
void SelectAllExecuted(object sender,System.Windows.Input.ExecutedRoutedEventArgs e){e.Handled=true;TextDocument document=Document;if(document==null)return;int start,end;var owner=Window.GetWindow(this) as MainWindow;if(owner!=null&&owner.SelectAllUsesCodeBlocks&&MarkdownLivePreview.FencedBlockContent(document,document.GetLineByOffset(Math.Min(CaretOffset,document.TextLength)),out start,out end)&&end>start&&!(SelectionStart<=start&&SelectionStart+SelectionLength>=end)){TextArea.Caret.Offset=end;TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(TextArea,start,end);return;}TextArea.Caret.Offset=document.TextLength;TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(TextArea,0,document.TextLength);}
internal double MeasureMilliseconds;internal int MeasureCalls;protected override Size MeasureOverride(Size available){var watch=System.Diagnostics.Stopwatch.StartNew();try{return base.MeasureOverride(available);}finally{MeasureCalls++;MeasureMilliseconds+=watch.Elapsed.TotalMilliseconds;}}
internal event EventHandler SelectionChanged;internal event EventHandler<DocumentChangeEventArgs> ContentDelta;TextDocument trackedDocument;void TrackDocument(){if(trackedDocument!=null){trackedDocument.Changed-=DocumentDelta;trackedDocument.Changing-=DocumentChanging;trackedDocument.UpdateStarted-=DocumentUpdateStarted;trackedDocument.UpdateFinished-=DocumentUpdateFinished;}trackedDocument=Document;if(trackedDocument!=null){trackedDocument.UndoStack.SizeLimit=0;trackedDocument.Changed+=DocumentDelta;trackedDocument.Changing+=DocumentChanging;trackedDocument.UpdateStarted+=DocumentUpdateStarted;trackedDocument.UpdateFinished+=DocumentUpdateFinished;}lastSelectionStart=-2;lastSelectionLength=lastCaret=-1;typingCaret=-1;typingBroken=false;typedKeyArmed=false;typing=false;}void DocumentDelta(object sender,DocumentChangeEventArgs args){if(ContentDelta!=null)ContentDelta(this,args);}
// The app history groups one user action into one undo step. TextDocument.RunUpdate is exactly
// that action (a selection replace, a newline plus its indentation, a structural edit), so hand
// the update to DocumentHistory with the caret/selection it started and ended with. AvalonEdit's
// own undo stack, which groups the same way, is disabled here (SizeLimit=0).
void DocumentChanging(object sender,DocumentChangeEventArgs args){DocumentHistory.BeforeDocumentChange((TextDocument)sender,args.Offset,args.RemovalLength,args.InsertionLength);}
// The history entry is decided while `typing`/`typedKeyArmed` still describes the update: a caret
// the user moved (or a focus loss) since the last input starts a new undo step, even when it came
// back to the same spot.
void DocumentUpdateStarted(object sender,EventArgs e){DocumentHistory.BeginEditGroup((TextDocument)sender,SelectionStart,HistorySelectionLength(),typing||typedKeyArmed,typingBroken,typedBackspaceArmed);}
void DocumentUpdateFinished(object sender,EventArgs e){DocumentHistory.EndEditGroup(SelectionStart,HistorySelectionLength());typingCaret=SelectionStart;typingBroken=false;typedKeyArmed=false;typedBackspaceArmed=false;typing=false;}
// Sol r9 #2: history restores a selection with Select(), a continuous span. A multi-row rectangle's
// SelectionStart/SelectionLength is the span between its corners, text it never selected included,
// so an undo/redo of a rectangle edit puts back its top-left caret instead of selecting that span.
int HistorySelectionLength(){var rectangle=TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;if(rectangle!=null&&rectangle.StartPosition.Line!=rectangle.EndPosition.Line)return 0;return SelectionLength;}
// Typing merges into one undo step until the caret moves, Delete, a paste/cut/drop, a command or
// a focus loss; a run whose first character replaced a selection keeps merging after it (a whole
// TextInput, IME commit included). A newline typed into the document starts a new entry.
bool typing;void TypingEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){typing=true;}void TypingEntered(object sender,System.Windows.Input.TextCompositionEventArgs e){typing=false;}
// The caret the last update left. Any caret change outside an input (an arrow, a click, Home/End)
// ends the typing run, so the next input is its own undo step even when it lands on the same
// offset again. `typing` spans TextEntering..UpdateFinished, so the caret moves the input itself
// makes are never counted here (a real-IME click commit commits, then places the caret).
int typingCaret=-1;bool typingBroken;
// Paths that insert without raising TextEntering (a Backspace command, a late IME commit) arm
// this marker for the update they are about to open. UpdateFinished clears it, and a posted
// callback clears it when no update followed (a Backspace the preview swallowed).
bool typedKeyArmed;
// The same arm for the Backspace command, which the history reads to keep the key's replacement
// (a hidden marker run re-spaced around a closing-edge space) from folding into the typing run it
// stands after. It joins the run only by taking back the run's own characters.
bool typedBackspaceArmed;
// The layout seam is kept for the probes that describe the IME they simulate. The product rule
// no longer differs by language: every IME commit is typing.
internal Func<bool> NonKoreanImeLayout;
void MarkImeCommitText(){ArmTypedInput();}
// A handler that consumes the input (the newline normalizer) sets Handled after TypingEntering ran,
// so TextEntered never fires; clear the run marker or the next non-text edit is recorded as typing.
internal void EndTypingRun(){typing=false;typedKeyArmed=false;typedBackspaceArmed=false;}
// A key or command that ends the run even when it changes nothing (Delete, Undo/Redo).
internal void BreakTypingRun(){typing=false;typedKeyArmed=false;typedBackspaceArmed=false;typingBroken=true;}
// The typed marker for an update that has no TextEntering of its own. The posted clear covers a
// command the preview swallowed before it opened an update; a real update clears it in
// UpdateFinished.
void ArmTypedInput(){typedKeyArmed=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{typedKeyArmed=false;}));}
// A Backspace is typing like ArmTypedInput says, but its marker move is a separate history entry;
// the same posted clear covers a key the preview swallowed without opening an update.
void ArmTypedBackspace(){ArmTypedInput();typedBackspaceArmed=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{typedBackspaceArmed=false;}));}
// A Backspace is part of the typing step it continues; Delete, paste and cut end the step. The
// command is seen here even when the surface handles it (a table cell or a hidden marker), and
// before any of its document changes run.
void TypingCommandExecuting(object sender,System.Windows.Input.ExecutedRoutedEventArgs e){
    if(e.Command==System.Windows.Documents.EditingCommands.Backspace){ArmTypedBackspace();return;}
    if(e.Command==System.Windows.Documents.EditingCommands.Delete||e.Command==System.Windows.Input.ApplicationCommands.Delete||e.Command==System.Windows.Input.ApplicationCommands.Cut||e.Command==System.Windows.Input.ApplicationCommands.Paste)BreakTypingRun();
}
// Keyboard focus leaving the editor (another control, a menu, another window) ends the step, the
// same break a caret move makes. Focus moving inside the editor (TextArea <-> TextEditor) keeps
// IsKeyboardFocusWithin true and is not a leave.
void TypingFocusLost(object sender,System.Windows.Input.KeyboardFocusChangedEventArgs e){
    if(IsKeyboardFocusWithin)return;
    StopPressWatch();DisarmButtonCaret();
    BreakTypingRun();
}
// The routed TextInput event ends after TextArea.OnTextInput ran PerformTextInput. A handler that
// consumed the input (the live preview keeps text out of a delimiter row) raises no TextEntered,
// so this is where the run marker is cleared; handledEventsToo covers exactly that case.
void TypingInputEnded(object sender,System.Windows.Input.TextCompositionEventArgs e){typing=false;}
// A drag that starts in this editor moves text: AvalonEdit records the drop insert while the
// drag runs and removes the source selection after it returns, i.e. two document changes. The
// start marker (and the token it puts on the drag data) lets the drop handler perform both edits
// as one action instead. The token keeps a later unrelated or other-window drop from being read
// as this drag.
internal const string DragTokenFormat="MDNoteDragSourceToken";
internal int DragSourceStart=-1,DragSourceLength;internal TextDocument DragSourceDocument;internal string DragSourceToken;int dragSourceTick;
internal void NoteDragSource(){DragSourceStart=SelectionStart;DragSourceLength=SelectionLength;DragSourceDocument=Document;DragSourceToken=Guid.NewGuid().ToString("N");dragSourceTick=Environment.TickCount;}
internal void ClearDragSource(){DragSourceStart=-1;DragSourceLength=0;DragSourceDocument=null;DragSourceToken=null;}
internal bool DragSourceActive(){return DragSourceStart>=0&&DragSourceLength>0&&Object.ReferenceEquals(DragSourceDocument,Document)&&unchecked(Environment.TickCount-dragSourceTick)<60000&&DragSourceStart+DragSourceLength<=Document.TextLength;}
void DragCopying(object sender,System.Windows.DataObjectCopyingEventArgs e){
    if(!e.IsDragDrop){ClearDragSource();return;}
    NoteDragSource();
    try{e.DataObject.SetData(DragTokenFormat,DragSourceToken);}catch(Exception){}
}
// Select() moves the selection and the caret, and both raise an event; the window reacts once
// per logical change, not twice for the same state.
int lastSelectionStart=-2,lastSelectionLength=-1,lastCaret=-1;
void NotifySelectionChanged(){int start=SelectionStart,length=SelectionLength,caret=CaretIndex;if(start==lastSelectionStart&&length==lastSelectionLength&&caret==lastCaret)return;lastSelectionStart=start;lastSelectionLength=length;lastCaret=caret;if(!typing&&typingCaret>=0&&caret!=typingCaret)typingBroken=true;if(SelectionChanged!=null)SelectionChanged(this,EventArgs.Empty);}
/* The live session's toolbar answer changed without the caret or selection moving (the pending closing-edge space): ask the toolbar to read the caret again. */
internal void NotifyToolsChanged(){if(SelectionChanged!=null)SelectionChanged(this,EventArgs.Empty);}
internal SourceEditor():base(new SafeAutomationTextArea()){TextArea.CommandBindings.Insert(0,new System.Windows.Input.CommandBinding(System.Windows.Input.ApplicationCommands.SelectAll,SelectAllExecuted));TextArea.KeepImeCompositionWindow=KeepCjkCompositionWindow;DocumentChanged+=delegate{TrackDocument();};TrackDocument();Options.EnableHyperlinks=false;Options.EnableEmailHyperlinks=false;Options.AllowScrollBelowDocument=false;Options.ConvertTabsToSpaces=false;TextArea.SelectionChanged+=delegate{NotifySelectionChanged();};TextArea.Caret.PositionChanged+=delegate{NotifySelectionChanged();ScheduleCompositionFont();CaretPositionChangedForCommit(null,EventArgs.Empty);};TextArea.TextView.VisualLinesChanged+=delegate{ScheduleCompositionFont();};TextArea.TextEntering+=ImeResultEntering;TextArea.TextEntering+=TypingEntering;TextArea.TextEntered+=TypingEntered;TextArea.TextEntering+=CompositionCommitEntering;TextArea.AddHandler(System.Windows.Input.TextCompositionManager.TextInputEvent,new System.Windows.Input.TextCompositionEventHandler(TypingInputEnded),true);System.Windows.Input.CommandManager.AddPreviewExecutedHandler(TextArea,TypingCommandExecuting);TextArea.PreviewLostKeyboardFocus+=ImePreviewLostKeyboardFocus;TextArea.LostKeyboardFocus+=TypingFocusLost;TextArea.LostKeyboardFocus+=delegate{Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{RefreshCompositionState("lost focus");}));};System.Windows.DataObject.AddCopyingHandler(TextArea,DragCopying);TextArea.GotKeyboardFocus+=delegate{HookIme();if(imeSource!=null)QueueCompositionFont(imeSource.Handle);ScheduleCompositionFont();};TextArea.PreviewMouseDown+=ImeMouseDown;/* A surface that leaves the tree (tab switch or close) must keep no window-wide mouse handler and no dispatcher timer: both hold this editor, and the window outlives its tabs. The tab is reused, so Loaded re-hooks the IME and re-arms the composition timeout. */Loaded+=delegate{HookIme();if(imeParked!=null)ArmImeTimeout();};Unloaded+=delegate{StopPressWatch();DisarmButtonCaret();if(imeTimer!=null)imeTimer.Stop();TextArea.Caret.Hide();UnhookIme();};PresentationSource.AddSourceChangedHandler(this,ImeSourceChanged);if(ImeTrace.Enabled)TraceCompositionEvents();}
// MDNOTE_IME_TRACE: this surface composes in the IMM32 window (WPF's input method is suspended),
// so WPF raises no TextInputStart/Update and TextInput only when a commit reaches the TextArea.
// Attach on the focused element itself, again for already-handled events, and log the
// AvalonEdit TextEntering/TextEntered pair to prove which handler the commit really reaches.
void TraceCompositionEvents(){
    TraceRoutedComposition(TextArea,"source TextInput",System.Windows.Input.TextCompositionManager.PreviewTextInputEvent);
    TraceRoutedComposition(TextArea,"source TextInputStart",System.Windows.Input.TextCompositionManager.PreviewTextInputStartEvent);
    TraceRoutedComposition(TextArea,"source TextInputUpdate",System.Windows.Input.TextCompositionManager.PreviewTextInputUpdateEvent);
    TextArea.TextEntering+=delegate(object sender,System.Windows.Input.TextCompositionEventArgs args){ImeTrace.Write("source TextEntering text="+TraceText(args.Text)+" handled="+args.Handled);};
    TextArea.TextEntered+=delegate(object sender,System.Windows.Input.TextCompositionEventArgs args){ImeTrace.Write("source TextEntered text="+TraceText(args.Text));};
    // 11-08 user: Backspace in a table cell deleted nothing after a Space commit. Which key WPF saw (ImeProcessed = the IME kept it), who handled it, and whether the text changed.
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
// handledEventsToo=true: AvalonEdit and WPF items handle composition events before non-preview
// handlers see them, so a plain handler subscription could hide the commit completely.
static void TraceRoutedComposition(System.Windows.UIElement target,string label,System.Windows.RoutedEvent routedEvent){
    target.AddHandler(routedEvent,new System.Windows.Input.TextCompositionEventHandler(delegate(object sender,System.Windows.Input.TextCompositionEventArgs args){ImeTrace.Write(label+" text="+TraceText(args.Text)+" handled="+args.Handled);}),true);
}
internal static string TraceText(string value){return value==null?"<null>(0)":"["+value+"]("+value.Length+")";}
internal bool AcceptsReturn {get;set;}internal bool AcceptsTab {get;set;}
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern IntPtr ImmGetContext(IntPtr hWnd);[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmReleaseContext(IntPtr hWnd,IntPtr hIMC);[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmNotifyIME(IntPtr hIMC,int action,int index,int value);
// AvalonEdit composes in the IMM32 window, so pending syllables are not in the document yet.
// Commit them before save, mode switches and commands read the text. CPS_COMPLETE alone is not
// enough for the TSF-backed Korean IME (it accepts the notification but sends no result), so
// CommitCompositionText moves the composition string into the document first.
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
internal void CompleteComposition(){RequestCompositionCommit(false,"complete");}internal void CompleteCompositionForViewSwitch(){RequestCompositionCommit(true,"view switch");}
void RequestCompositionCommit(bool forceWindowCommit,string reason){CompositionRequests++;CompositionRequestCaret=CaretOffset;if(!forceWindowCommit&&!TextArea.IsKeyboardFocusWithin)return;if(CommitCompositionText(reason))return;CompleteWindowComposition(TextArea);}
// View switches restore the editing focus after the menu closes, then commit the window's
// IMM context even if WPF's focus/composition flags have not caught up. Also used for rich TSF.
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
// Observable truth from the real run: CPS_COMPLETE returns true and no result text ever arrives,
// so the syllable is still in the window's composition string when the menu opens. Take that
// string out of the same IMM context the IME writes to, cancel the composition so it cannot be
// delivered twice, and enter it through the TextArea's own text input handler
// (TextArea.PerformTextInput -> TextEntering/TextEntered, vendor TextArea.cs:890 and :903), which
// is the path a normal commit uses. Must run while the TextArea still owns keyboard focus:
// AvalonEdit's ImeSupport cancels the composition and releases the context from
// OnLostKeyboardFocus (vendor ImeSupport.cs:69-74). The native deactivation hook and the
// PreviewLostKeyboardFocus fallback must capture it before that bubbling focus-loss handler.
// CPS_CANCEL can synchronously send IME/focus messages; a nested request must not capture the
// same syllable or fall through to CPS_COMPLETE while the outer request still owns it.
bool imeCapturing;
internal bool CommitCompositionText(string reason){
    if(imeCapturing)return true;
    imeCapturing=true;
    try{return CaptureCompositionText(reason);}finally{imeCapturing=false;}
}
bool CaptureCompositionText(string reason){
    if(imeCommitPending>0){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" pending="+imeCommitPending);return false;}
    if(Document==null)return false;
    if(!TextArea.IsKeyboardFocusWithin){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" no focus");return false;}
    var window=PresentationSource.FromVisual(TextArea) as System.Windows.Interop.HwndSource;
    if(window==null){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" no window");return false;}
    IntPtr context=ImmGetContext(window.Handle);
    if(context==IntPtr.Zero){if(ImeTrace.Enabled)ImeTrace.Write("commit capture skipped reason="+reason+" no context focus="+MainWindow.FocusName());return false;}
    int bytes;string text=null;bool cancelled=false;int after;int index=0x0008;
    try{
        bytes=ImmGetCompositionStringW(context,index,IntPtr.Zero,0);
        // Some IMEs keep only the reading string; a Korean syllable is the same text in both.
        if(bytes<=0){index=0x0001;bytes=ImmGetCompositionStringW(context,index,IntPtr.Zero,0);}
        if(bytes>0){
            IntPtr buffer=System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes);
            try{int read=ImmGetCompositionStringW(context,index,buffer,bytes);if(read>0)text=System.Runtime.InteropServices.Marshal.PtrToStringUni(buffer,read/2);}
            finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);}
        }
        // Some IMM implementations count a terminating NUL in the length; never insert it.
        if(text!=null&&text.Length>0&&text[text.Length-1]=='\0')text=text.Substring(0,text.Length-1);
        // The window hook, the menu hook and the deferred retry all reach this routine for the
        // same composition. If the IME ignored CPS_CANCEL and still reports the text we already
        // inserted, do not insert it a second time (a new composition sends WM_IME_STARTCOMPOSITION,
        // which clears the marker).
        bool duplicate=!String.IsNullOrEmpty(text)&&!imeComposing&&String.Equals(text,imeCapturedText,StringComparison.Ordinal)&&unchecked(Environment.TickCount-imeCapturedTick)<5000;
        if(duplicate){
            ImmNotifyIME(context,0x15,0x4,0);
            imeComposing=false;imeCommitPending=0;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();
            if(ImeTrace.Enabled)ImeTrace.Write("commit capture duplicate reason="+reason+" text="+TraceText(text));
            return true;
        }
        // Cancel only what was captured; without text the IME may still deliver a normal result.
        if(!String.IsNullOrEmpty(text))cancelled=ImmNotifyIME(context,0x15,0x4,0);
        after=ImmGetCompositionStringW(context,0x0008,IntPtr.Zero,0);
        if(ImeTrace.Enabled)ImeTrace.Write("commit capture reason="+reason+" hIMC=0x"+context.ToInt64().ToString("X")+" kind="+(index==0x0008?"compstr":"readstr")+" bytes="+bytes+" text="+TraceText(text)+" cancel="+cancelled+" after="+after+" focus="+MainWindow.FocusName());
        if(ImeTrace.Enabled&&String.IsNullOrEmpty(text))DefaultImeWindowProbe(reason,bytes);
    }finally{ImmReleaseContext(window.Handle,context);}
    if(String.IsNullOrEmpty(text))return false;
    imeComposing=false;imeCommitPending=0;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();
    // The captured composition string is a whole IME clause too (the real MS-IME click commit
    // takes this path). PerformTextInput raises TextEntering, so the history records it as typing
    // like any other committed text. The text becomes the duplicate marker only once it really
    // reached the document: a handler that refused the input (a structure guard) must still let
    // the IME's own result arrive once.
    int before=Document.TextLength;
    var version=Document.Version;
    TextArea.PerformTextInput(NormalizeCommittedNewlines(text));
    if(Object.ReferenceEquals(Document.Version,version)){imeCapturedText=null;}
    else{imeCapturedText=text;imeCapturedTick=Environment.TickCount;imeCapturedConsumed=0;}
    if(ImeTrace.Enabled)ImeTrace.Write("commit insert reason="+reason+" text="+TraceText(text)+" len="+before+"->"+Document.TextLength+" caret="+CaretOffset);
    return true;
}
// Trace only: shows whether the composition lives in the HwndSource's associated context or in
// the thread's default IME window context, which decides if CPS_COMPLETE ever had a chance.
void DefaultImeWindowProbe(string reason,int hwndBytes){
    IntPtr defaultWnd=ImmGetDefaultIMEWnd(IntPtr.Zero);
    IntPtr defaultContext=defaultWnd==IntPtr.Zero?IntPtr.Zero:ImmGetContext(defaultWnd);
    int defaultBytes=-1;
    try{if(defaultContext!=IntPtr.Zero)defaultBytes=ImmGetCompositionStringW(defaultContext,0x0008,IntPtr.Zero,0);}
    finally{if(defaultContext!=IntPtr.Zero)ImmReleaseContext(defaultWnd,defaultContext);}
    ImeTrace.Write("commit capture probe reason="+reason+" hwndBytes="+hwndBytes+" defaultWnd=0x"+defaultWnd.ToInt64().ToString("X")+" defaultHIMC=0x"+defaultContext.ToInt64().ToString("X")+" defaultBytes="+defaultBytes);
}
// The IME may have produced the result string after all, and WPF then raises TextInput on
// whoever owns keyboard focus at that moment (the menu item). The TextArea's own hook never sees
// it, so adopt it at the caret the composition belonged to. Only a counted pending result and a
// lost TextArea focus qualify; key/menu text with no IME result is never touched.
internal bool AcceptLateImeCommit(string text){
    if(imeCommitPending<=0||String.IsNullOrEmpty(text)||TextArea.IsKeyboardFocusWithin)return false;
    if(imeCommitTarget<0||!Object.ReferenceEquals(Document,imeCommitTargetDocument))return false;
    int at=Math.Max(0,Math.Min(imeCommitTarget,Document.TextLength)),caret=CaretOffset;
    // The same cell rule the redirect path uses: a syllable never lands outside the row's cells
    // (after raw -> live the remembered point can sit on a rendered table row).
    if(CellClamp!=null)at=CellClamp(at);
    at=Math.Max(0,Math.Min(at,Document.TextLength));
    string adopted=NormalizeCommittedNewlines(text);
    RestoreCommitTypingState();
    MarkImeCommitText();
    int landed;
    using(Document.RunUpdate()){landed=InsertCommittedText(at,adopted);CaretOffset=caret>=at?(caret==at&&landed<at?landed:caret)+adopted.Length:caret;}
    // Landed inside a closing run: the rest of the composition continues from the inside point too.
    if(landed<at)imeCommitTarget=landed+adopted.Length;
    imeCommitPending=Math.Max(0,imeCommitPending-text.Length);
    if(imeCommitPending<=0){imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();/* The counted result is in the document: a command parked behind it runs now, exactly as the other commit paths release it (the 500 ms timer is only the fallback). */if(!ImeBusy)RunParked();}
    if(ImeTrace.Enabled)ImeTrace.Write("late commit adopted text="+TraceText(text)+" at="+at+" pending="+imeCommitPending+" focus="+MainWindow.FocusName());
    return true;
}
// The IME result text is inserted verbatim by the late/click commit paths: they must land at
// the caret the composition belonged to, so they cannot go through PerformTextInput. A result
// that carries a line break must still use the document's own newline. A raw "\r" or "\n"
// recorded into a CRLF document leaves a mixed-line-ending edit in the history and in the rich
// source mirror; a save only normalizes the bytes on disk now (DocumentEncoding.SaveToPath
// leaves the buffer, its history and the mirror untouched), so the wrong newline would stay in
// every later undo/redo of that run. Reads only the first lines, never O(document) on an input
// path.
internal string NormalizeCommittedNewlines(string value){
    if(String.IsNullOrEmpty(value)||(value.IndexOf('\n')<0&&value.IndexOf('\r')<0))return value;
    string newline=DocumentNewline();
    return value.Replace("\r\n","\n").Replace('\r','\n').Replace("\n",newline);
}
internal string DocumentNewline(){
    var document=Document;
    if(document!=null){
        int limit=Math.Min(document.LineCount,16);
        for(int lineNumber=1;lineNumber<=limit;lineNumber++){var line=document.GetLineByNumber(lineNumber);if(line.DelimiterLength>0)return document.GetText(line.EndOffset,line.DelimiterLength);}
    }
    return Environment.NewLine;
}
// WM_IME_ENDCOMPOSITION does not reach this hook after AvalonEdit cancels the composition in
// OnLostKeyboardFocus, so imeComposing would stay true and ImeBusy would block later commands.
// Clear the latch only when the context no longer holds a composition and no result is pending.
// A result that never arrives (menu focus consumed the WM_CHAR) expires on the same 500 ms bound
// RunAfterComposition uses, so one lost commit cannot park commands forever.
internal void RefreshCompositionState(string reason){
    if(imeCommitPending>0&&unchecked(Environment.TickCount-imeCommitPendingTick)>500){
        // The result never arrives (menu focus consumed the WM_CHAR): the same 500 ms bound the
        // timer applies releases it here, so undo and save are not skipped forever by ImeBusy.
        imeCommitPending=0;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();
        if(ImeTrace.Enabled)ImeTrace.Write("composing cleared reason="+reason+" pending expired");
        if(!ImeBusy)RunParked(); /* a command parked behind the lost result runs like the timer's release */
    }
    if(!imeComposing||imeCommitPending>0)return;
    if(ImeCompositionActive())return;
    imeComposing=false;
    if(ImeTrace.Enabled)ImeTrace.Write("composing cleared reason="+reason+" active=False pending=0");
}
// The counted result of a commit requested elsewhere never arrived (the menu consumed its
// WM_CHAR). Undo, save and every store-gated command would be skipped forever behind that count;
// release it on the same 500 ms bound the composition timer uses, without touching a composition
// that is still alive (ClearEndedComposition and the timer own that latch).
internal void ExpireLostCommitResult(string reason){
    if(imeCommitPending<=0||unchecked(Environment.TickCount-imeCommitPendingTick)<=500)return;
    imeCommitPending=0;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();
    if(ImeTrace.Enabled)ImeTrace.Write("pending result expired reason="+reason);
    if(!ImeBusy)RunParked(); /* a command parked behind the lost result runs like the timer's release */
}
// The Korean IME sends WM_IME_ENDCOMPOSITION before the final result, and a result message can
// leave no composition string in the context. Once its counted text has been consumed, such a
// latch is stale: an empty IMM composition string means the IME owns nothing, so undo must not be
// parked behind it. A result whose characters were all delivered proves the composition is over
// even when no END arrived. A composition that never sent END (between START and its first
// update) is left alone: an edit then would run under the IME's store.
internal void ClearEndedComposition(){
    if(!imeComposing||imeCommitPending>0)return;
    if(ImeCompositionActive())return;
    if(!imeCompositionEnded&&!imeResultDelivered)return;
    imeComposing=false;
    if(ImeTrace.Enabled)ImeTrace.Write("composing cleared reason=ended composition active=False pending=0");
}
// The deferred switch gives up after its timeout because the IME can keep reporting a
// composition it will never deliver. Clear every latch so commands, saves and runs are not
// parked behind flags for a composition that is already gone.
internal void AbandonComposition(string reason){
    if(ImeTrace.Enabled)ImeTrace.Write("composition abandoned reason="+reason+" "+CompositionState());
    StopPressWatch();DisarmButtonCaret();
    imeComposing=false;imeCompositionEnded=false;imeCommitPending=0;imeResultDelivered=false;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();
}
internal string CompositionState(){return "busy="+ImeBusy+" composing="+imeComposing+" pending="+imeCommitPending+" active="+ImeCompositionActive();}
// True while IMM holds an in-progress composition string. Covers input that never sent
// WM_IME_STARTCOMPOSITION to our hook (TSF paths), which the imeComposing flag would miss.
internal bool ImeCompositionActive(){return WindowCompositionActive(TextArea);}
internal static bool WindowCompositionActive(Visual owner){var window=PresentationSource.FromVisual(owner) as System.Windows.Interop.HwndSource;if(window==null)return false;IntPtr context=ImmGetContext(window.Handle);if(context==IntPtr.Zero)return false;try{return ImmGetCompositionStringW(context,0x0008,IntPtr.Zero,0)>0;}finally{ImmReleaseContext(window.Handle,context);}}
// IME guard. CPS_COMPLETE only requests the commit: the result string comes back later as
// WM_CHAR -> TextInput and replaces whatever is selected then. A command that selects text
// (live Bold wraps the caret word and selects it) must wait until the committed characters
// are in the document, or the late syllable overwrites its selection.
[System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern int ImmGetCompositionStringW(IntPtr hIMC,int index,IntPtr buffer,int length);
[System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern bool ImmSetCompositionFontW(IntPtr hIMC,ref ImeFont font);
[System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]static extern bool ImmGetCompositionFontW(IntPtr hIMC,out ImeFont font);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]struct ImeFont{public int lfHeight,lfWidth,lfEscapement,lfOrientation,lfWeight;public byte lfItalic,lfUnderline,lfStrikeOut,lfCharSet,lfOutPrecision,lfClipPrecision,lfQuality,lfPitchAndFamily;[System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr,SizeConst=32)]public string lfFaceName;}
bool imeComposing,imeCompositionEnded;int imeCommitPending;int imeCommitPendingTick;string imeCapturedText;int imeCapturedTick;
// How much of imeCapturedText the IME has already reported a second time after ignoring
// CPS_CANCEL; the result delivery path swallows exactly those characters (no composition is
// active then, and WM_IME_STARTCOMPOSITION clears the marker for a genuinely new text).
int imeCapturedConsumed;Action imeParked;TextDocument imeParkedDocument;System.Windows.Threading.DispatcherTimer imeTimer;System.Windows.Interop.HwndSource imeSource;bool imeFontScheduled;
// True once every character of a counted result is in the document. A commit that never sent
// WM_IME_ENDCOMPOSITION (some IMEs only send the result) still left imeComposing armed, so
// ClearEndedComposition's END condition also accepts this proof that the composition is over.
bool imeResultDelivered;
// The click-commit caret move (PlacePressCaret) sets the placing flag so that move does not drop
// the commit's composition point.
bool imeClickPlacing;
// Set by the live preview: true for a press it will consume without moving the caret (a task
// box, a link), so the click-commit placement leaves the caret alone for that press.
internal Func<System.Windows.Input.MouseButtonEventArgs,bool> PressHandledElsewhere;
// Set by the live preview: the offset a TextView-local point means inside a drawn table row (the
// same cell-box rule as its own click), false off a table. The stock hit-test reads a cell's blank
// padding as the next cell's start.
internal delegate bool PointOffset(Point point,out int offset);
internal PointOffset TableOffsetAt;
internal bool ImeComposing { get { return imeComposing; } }
internal bool ImeBusy { get { if (imeCommitPending > 0) ExpireLostCommitResult("ime-busy"); return imeComposing || imeCommitPending > 0; } }
int imeCommitTarget=-1,imeCommitTargetTick;TextDocument imeCommitTargetDocument;
// The typing run the current commit request was made in. Keyboard focus can leave while the
// counted result is still on its way (a menu, the find box, a dialog-opening command's own commit
// request): the focus-loss break must not cost that result its place in the run, so the paths that
// write a requested commit restore the state BeginCompositionCommit saw.
bool imeCommitTypingRemembered,imeCommitTypingBroken;
void RememberCommitTypingState(){imeCommitTypingRemembered=true;imeCommitTypingBroken=typingBroken;}
void RestoreCommitTypingState(){if(!imeCommitTypingRemembered)return;imeCommitTypingRemembered=false;typingBroken=imeCommitTypingBroken;}
void ForgetCommitTypingState(){imeCommitTypingRemembered=false;}
// One composition session: the insertion point is an anchor, so it follows document changes
// (including the composition's own earlier syllables) but never a caret move the user made.
// Two anchors keep the range the composition owns; the id makes a deferred callback from an
// older session a no-op.
int imeSessionId;TextDocument imeSessionDocument;TextAnchor imeSessionStart,imeSessionEnd;bool imeSessionOpen,imeCommitInserting;
internal int ImeSessionId{get{return imeSessionId;}}
// Set by the live preview: pulls an offset inside the caret's own table cell, so a commit
// interrupted by a click cannot land after the row's trailing '|'.
internal Func<int,int> CellClamp;
// The preview's pending closing-edge space must also follow commits which bypass TextEntering.
// True means the preview inserted the complete text; false leaves the plain insertion here.
internal Func<int,string,bool> CommitTextInserter;
// The preview sets this to the offset the text really landed at when it wrote the commit INSIDE a closing run (11-05 rule); -1 otherwise.
internal int CommitLandedOffset=-1;
// Returns where the text landed: `at`, or an earlier offset when the preview put it inside a closing run (the caller keeps the caret there, so the next syllable follows the style).
int InsertCommittedText(int at,string text){CommitLandedOffset=-1;if(CommitTextInserter==null||!CommitTextInserter(at,text))Document.Insert(at,text);int landed=CommitLandedOffset;CommitLandedOffset=-1;return landed>=0&&landed<at?landed:at;}
// Set by the live preview: every caret move re-checks that a rendered table row keeps the
// caret inside a cell (undo/redo restores an offset the row no longer owns).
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
    imeSessionOpen=false;imeSessionStart=null;imeSessionEnd=null;imeSessionDocument=null;
}
internal void CancelCompositionSession(){imeSessionId++;ClearImeSession();}
// The insertion point this composition owns. The end anchor moves after text inserted there
// (again, after that), which is exactly where the next syllable belongs. False when the
// session is gone: document swapped, anchors deleted, or the composition was cancelled.
bool ImeSessionPoint(out int at){
    at=-1;
    if(!imeSessionOpen||imeSessionStart==null||imeSessionEnd==null)return false;
    if(!Object.ReferenceEquals(Document,imeSessionDocument)){ClearImeSession();return false;}
    if(imeSessionStart.IsDeleted||imeSessionEnd.IsDeleted){ClearImeSession();return false;}
    at=Math.Max(0,Math.Min(imeSessionEnd.Offset,Document.TextLength));
    return true;
}
// Probe seams: an offscreen run has no IME, so the composition state is simulated and every
// commit request records the caret it saw (the N8 ordering check reads these).
internal int CompositionRequests;internal int CompositionRequestCaret=-1;
internal void SimulateImeComposition(){imeComposing=true;imeCompositionEnded=false;BeginImeSession();}
internal void ResetCompositionSimulation(){imeComposing=false;imeCompositionEnded=false;imeCommitPending=0;imeResultDelivered=false;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();CancelCompositionSession();}
// Probe seam: the result path of a store that ignored CPS_CANCEL reports the text the capture
// already inserted once more. The capture marker is the state CaptureCompositionText leaves.
internal void SimulateCapturedImeResult(string text){imeCapturedText=text;imeCapturedTick=Environment.TickCount;imeCapturedConsumed=0;imeComposing=false;}
// Probe seam: the typed-input marker a command-shaped edit arms (Backspace, a late commit), so a
// probe can record a typed update that has no TextEntering event of its own.
internal void SimulateTypedKey(){ArmTypedInput();}
// Runs now when nothing is composing; otherwise commits and runs once the result text is in
// the document (or the composition was cancelled). Abandoned if the document is swapped.
internal void RunAfterComposition(Action action){if(!ImeBusy){action();return;}var expectedDocument=Document;Action guarded=delegate{if(Object.ReferenceEquals(Document,expectedDocument))action();};var previous=imeParked;imeParked=previous==null?guarded:(Action)delegate{previous();guarded();};imeParkedDocument=expectedDocument;if(imeComposing)CompleteComposition();ArmImeTimeout();if(!ImeBusy)RunParked();}
// The 500 ms bound that releases a composition which never delivers its result, and lets the
// commands parked behind it run. Called for a new parked action and again from Loaded when a
// reused tab comes back into the tree (Unloaded stops the timer).
void ArmImeTimeout(){
    if(imeTimer==null){imeTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(500)};imeTimer.Tick+=delegate{imeComposing=false;imeCommitPending=0;imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();RunParked();};}
    imeTimer.Stop();imeTimer.Start();
}
void RunParked(){if(imeTimer!=null)imeTimer.Stop();var action=imeParked;var expectedDocument=imeParkedDocument;imeParked=null;imeParkedDocument=null;if(action==null||!Object.ReferenceEquals(Document,expectedDocument))return;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{if(Object.ReferenceEquals(Document,expectedDocument))action();}));}
// Test seam for the probe: pretend a commit of `length` characters is on its way.
internal void SimulateImeCommit(int length){imeComposing=false;imeCommitPending=length;imeCommitPendingTick=Environment.TickCount;imeResultDelivered=false;}
// The counted result characters are taken when the text enters, before any TextEntering handler
// can set Handled. A handled input raises no TextEntered, and the pending style wraps the first
// committed character that way; counting only on TextEntered left that character in the counted
// result, so ImeBusy stayed true and every undo/redo press was skipped by the store guard
// (real Japanese MS-IME: Ctrl+B, commit, arrow, commit, then no undo). The text this event
// carries is inserted by AvalonEdit right after this handler returns, before the posted
// RunParked callback can run, so a parked command still sees the completed input.
// The text is typing: TypingEntering runs in the same event, so every IME result (Korean, Japanese,
// Chinese) joins the continuous typing step like a plain character.
void ImeResultEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){
    if(imeCommitPending<=0||e.Text==null||e.Text.Length==0)return;
    // A store that ignored CPS_CANCEL reports the text the capture already inserted once more.
    // Swallow exactly that report (same text, still fresh, no composition active) so the syllable
    // cannot land twice. A new composition clears the marker at WM_IME_STARTCOMPOSITION, so
    // typing the same syllable again is not touched; the report may arrive in pieces, so the
    // comparison walks the captured text from where the previous piece ended.
    if(!imeComposing&&imeCapturedText!=null&&unchecked(Environment.TickCount-imeCapturedTick)<5000&&imeCapturedConsumed+e.Text.Length<=imeCapturedText.Length&&String.CompareOrdinal(imeCapturedText,imeCapturedConsumed,e.Text,0,e.Text.Length)==0){
        imeCapturedConsumed+=e.Text.Length;
        if(imeCapturedConsumed>=imeCapturedText.Length)imeCapturedConsumed=0;
        imeCommitPending=Math.Max(0,imeCommitPending-e.Text.Length);
        imeResultDelivered=imeCommitPending<=0;
        e.Handled=true;
        if(ImeTrace.Enabled)ImeTrace.Write("duplicate result dropped text="+TraceText(e.Text)+" pending="+imeCommitPending);
        if(!ImeBusy)RunParked();
        return;
    }
    imeCommitPending=Math.Max(0,imeCommitPending-e.Text.Length);
    if(imeCommitPending>0)return;
    imeResultDelivered=true;
    if(!ImeBusy)RunParked();
}
// HwndSource calls the most recently added hook first, and AvalonEdit removes and re-adds its own
// hook on every keyboard focus. Ours is registered once before the first focus, so it stays older
// than AvalonEdit's hook and runs after it, overwriting the oversized font that hook just set.
void ImeSourceChanged(object sender,SourceChangedEventArgs e){HookIme();}
// 2.2.0 (user 11-06: after dragging a picture in from a folder only English could be typed): a drop
// gives the editor keyboard focus while the window is still in the background, so AvalonEdit binds
// its IME context (and resets the text-services focus) for an inactive window; clicking the window
// later restores the same focus without a new GotKeyboardFocus, and the IME stayed unbound. Focus
// taken while inactive is noted and the context is rebuilt once the window is active again.
bool imeRebindPending;Window imeActivationWindow;
// Only then: an ordinary trip to another program and back keeps the context untouched, as in 2.1.0 (11-06 user: after switching
// windows with the caret in the editor, the rebuild left the Korean IME stuck in English until the layout was switched away and back).
// The drop handlers call NoteInactiveImeFocus themselves, so a drag from Explorer is still rebuilt.
// A request is kept for one activation within 30 s of the drop; a drop into the active window clears an older one.
int imeRebindTick;
internal void NoteInactiveImeFocus(){var window=HookImeActivation();imeRebindPending=window!=null&&!window.IsActive;if(imeRebindPending)imeRebindTick=Environment.TickCount;}
Window HookImeActivation(){var window=Window.GetWindow(this);if(window==null||Object.ReferenceEquals(window,imeActivationWindow))return window;if(imeActivationWindow!=null){imeActivationWindow.Activated-=ImeWindowActivated;imeActivationWindow.Deactivated-=ImeWindowDeactivated;}imeActivationWindow=window;window.Activated+=ImeWindowActivated;window.Deactivated+=ImeWindowDeactivated;return window;}
void ImeWindowDeactivated(object sender,EventArgs e){}
// Activated arrives before WPF restores keyboard focus, so the rebuild waits for the input queue.
void ImeWindowActivated(object sender,EventArgs e){if(imeRebindPending&&unchecked(Environment.TickCount-imeRebindTick)>30000)imeRebindPending=false;if(imeRebindPending)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(RebindImeAfterActivation));}
void RebindImeAfterActivation(){if(!imeRebindPending)return;imeRebindPending=false;if(!TextArea.IsKeyboardFocused||!Options.EnableImeSupport||imeActivationWindow==null||!imeActivationWindow.IsActive)return;
/* Rebuilt through a real focus round trip (TextEditor forwards its own focus back to the TextArea), so AvalonEdit's ImeSupport runs its
   ordinary OnLostKeyboardFocus/OnGotKeyboardFocus. Toggling Options.EnableImeSupport instead flips InputMethod.SetIsInputMethodSuspended
   on the focused element, which left the Korean TSF IME locked in English with 한/영 dead (11-06 user, launch path; a review traced it). */
System.Windows.Input.Keyboard.Focus(this);if(!TextArea.IsKeyboardFocused)TextArea.Focus();}
void HookIme(){if(!imeFocusHooked){imeFocusHooked=true;/* No NoteInactiveImeFocus here (11-06 user: at launch the editor takes focus before the window is active, and the rebuild that followed left the Korean IME in English); only the drop handlers note it. The launch case itself (a context bound before the window is in front) is rebuilt by AvalonEdit's ImeSupport on WM_NCACTIVATE (11-22). */
TextArea.GotKeyboardFocus+=delegate{ScheduleImeUi();};Loaded+=delegate{HookImeActivation();};TextArea.LostKeyboardFocus+=delegate{SetImeInline(null);ScheduleImeUi();};TextArea.PreviewKeyDown+=ImeHanjaKeyDown;}var window=PresentationSource.FromVisual(TextArea) as System.Windows.Interop.HwndSource;if(Object.ReferenceEquals(window,imeSource))return;if(imeSource!=null){try{imeSource.RemoveHook(ImeProc);}catch(Exception){}}imeSource=window;if(window!=null)window.AddHook(ImeProc);}
void UnhookIme(){SetImeInline(null);if(imeActivationWindow!=null){imeActivationWindow.Activated-=ImeWindowActivated;imeActivationWindow.Deactivated-=ImeWindowDeactivated;imeActivationWindow=null;}imeRebindPending=false;if(Object.ReferenceEquals(imeCompOwner,this)){HideCompositionBoxes(false);imeCompOwner=null;}if(Object.ReferenceEquals(imeHanjaOwner,this))imeHanjaOwner=null;if(imeSource==null)return;try{imeSource.RemoveHook(ImeProc);}catch(Exception){}imeSource=null;}
// TextEditor.OnGotKeyboardFocus forwards focus to the TextArea, but Keyboard.Focus only reaches an
// element that is connected to a presentation source: the template (which hosts the TextArea) is
// first applied when the editor is measured. A source surface that stayed Collapsed in the basic
// view is measured only after the basic->live switch, so the forward is lost and the editor keeps
// focus; the IME then has no context for the next syllable (r7 unusual-9: focus stayed on
// SourceEditor after the switch and the next 가 went nowhere). Retry after the switch's first layout.
protected override void OnGotKeyboardFocus(System.Windows.Input.KeyboardFocusChangedEventArgs e){
    base.OnGotKeyboardFocus(e);
    if(e.NewFocus!=this||TextArea.IsKeyboardFocusWithin)return;
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{if(IsKeyboardFocusWithin&&!TextArea.IsKeyboardFocusWithin)TextArea.Focus();}));
}
// A normal WPF focus transfer tunnels PreviewLostKeyboardFocus before TextArea's override
// cancels/releases IMM in LostKeyboardFocus. Do not cancel the focus transfer or refocus here.
// Native window deactivation has its own earlier hook: forced focus clearing need not raise
// the cancellable preview event at all.
void ImePreviewLostKeyboardFocus(object sender,System.Windows.Input.KeyboardFocusChangedEventArgs e){
    if(e.OldFocus!=TextArea||!TextArea.IsKeyboardFocusWithin)return;
    if(ImeTrace.Enabled)ImeTrace.Write("source PreviewLostKeyboardFocus new="+(e.NewFocus==null?"null":e.NewFocus.GetType().Name)+" handled="+e.Handled+" "+CompositionState());
    if(Program.IsSelfTest||(!ImeBusy&&!ImeCompositionActive()))return;
    CommitCompositionText("preview lost keyboard focus");
}
// A press while composing must commit at the pre-click caret; the click itself stays unhandled.
// A press WPF delivers is AvalonEdit's to move the caret with, so a press record made by the
// composition poll must not compete with it (the Korean IME passes the click through).
void ImeMouseDown(object sender,System.Windows.Input.MouseButtonEventArgs e){
    if(e.ChangedButton!=System.Windows.Input.MouseButton.Left)return;
    imeLastWpfPressTick=Environment.TickCount;
    DisarmButtonCaret();
    if(imeComposing)CompleteComposition();
}
// The document offset under a point in the text view, resolved through the visual column the
// caret would use (hidden markup and wrapped rows included). False outside the visible text body.
bool OffsetAtPoint(Point point,out int offset){
    offset=0;
    var view=TextArea.TextView;var document=Document;
    if(document==null||view==null)return false;
    if(point.X<0||point.Y<0||point.X>view.ActualWidth||point.Y>=view.ActualHeight)return false;
    // A press in the empty area under the last line still belongs to the document's end; the
    // stock handler clamps the same way (SelectionMouseHandler.GetOffsetFromMousePosition).
    // TextView.GetPosition answers null there, so the click-commit caret stayed at the composition
    // end until a second click (real Japanese MS-IME, 2026-10-30: only the last line was affected).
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
// A real IMM32/TSF IME consumes the left press that commits a composition: WPF never raises
// PreviewMouseDown for it (trace 2026-10-30). The IME result is no trigger either: a converted
// clause can be committed with the result arriving after the button is up, and some IMEs report it
// as a plain WM_IME_CHAR with no counted RESULTSTR (real Japanese MS-IME and ChangJie, 2026-11-01:
// the syllable landed at the composition point and the caret never moved). The physical press is
// the only reliable signal, so a 15 ms poll runs while a composition is live, records the clicked
// offset from the layout that still shows the pre-commit text, and places the caret there once the
// IME has released the store and the committed text has landed. A key typed in between places the
// caret first, so its input is inserted at the clicked place instead of the old composition point.
// A press WPF does deliver (the Korean IME passes it through) cancels the record: AvalonEdit moves
// the caret for that one by itself.
// Armed only for a click that is really on this editor: our window active, text area focused, no
// modifier, and the window under the pointer our own HwndSource (not the IME candidate window, a
// menu popup or another app). Known limit: a press with Shift/Ctrl/Alt held is skipped (shift-click
// selection is not emulated).
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]internal struct ImeScreenPoint{public int X;public int Y;}
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool GetCursorPos(out ImeScreenPoint point);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr WindowFromPoint(ImeScreenPoint point);
bool imeBtnPending;int imeBtnArmTick,imeBtnRaw,imeBtnLength,imeBtnSessionId;bool imeBtnShift;TextAnchor imeBtnOld,imeBtnTarget;TextDocument imeBtnDocument;
// The poll runs while a composition lives. imePressDown is the previous sample; the low bit of
// GetAsyncKeyState catches a press that went down and up between two polls.
bool imePressWatching,imePressDown;int imeBtnStableLength=-1,imeBtnStableTick;int imeLastWpfPressTick=-100000;
// A composition that keeps a stale latch must not keep the poll alive forever: the watch start
// moves with every composition message, and a minute without one stops it.
int imePressWatchStart;
// When the IME last reported the composition over (END, or an empty composition string). Some IMEs
// send END before the result characters: the click placement waits past this point so the result
// cannot land at the clicked place.
int imeCompositionFreeTick=-100000;
System.Windows.Threading.DispatcherTimer imeBtnTimer;System.Windows.Window imeBtnWindow;
// A key right after the click must not lose the click: place the caret now, and the input lands at
// the clicked place. The record stays while the IME still owns the store (the key belongs to it).
void ImeBtnKeyDown(object sender,System.Windows.Input.KeyEventArgs e){if(imeBtnPending)TryPlacePressCaret(true);}
// WPF raises this before TranslateMessage hands the key to the IME, so the form is at the caret when the Hanja / symbol list opens.
void ImeHanjaKeyDown(object sender,System.Windows.Input.KeyEventArgs e){
var key=e.Key==System.Windows.Input.Key.ImeProcessed?e.ImeProcessedKey:e.Key;
if(key==System.Windows.Input.Key.HanjaMode&&imeComposing&&KoreanLayout()){imeHanjaAtCaret=true;RestoreParkedForm();if(ImeTrace.Enabled)ImeTrace.Write("ime hanja key");}}
void ImeBtnMouseDown(object sender,System.Windows.Input.MouseButtonEventArgs e){imeLastWpfPressTick=Environment.TickCount;DisarmButtonCaret();}
// A mouse press WPF itself received means the stock handlers own the caret again: the record is
// over. The composition poll is separate and stops when the composition does.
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
    // A press that began before the composition is not a click on it.
    imePressDown=(GetAsyncKeyState(0x01)&0x8000)!=0;imePressQueued=false;
    if(ImeTrace.Enabled)ImeTrace.Write("ime press watch start down="+imePressDown);
    EnsurePressTimer();
}
void StopPressWatch(){if(ImeTrace.Enabled&&imePressWatching)ImeTrace.Write("ime press watch stop pending="+imeBtnPending);imePressWatching=false;if(!imeBtnPending&&imeBtnTimer!=null)imeBtnTimer.Stop();}
void EnsurePressTimer(){
    if(imeBtnTimer==null){imeBtnTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(15)};imeBtnTimer.Tick+=delegate{PressWatchTick();};}
    imeBtnTimer.Stop();imeBtnTimer.Start();
}
// The result message of a click commit is a second signal for the same press, and the poll above
// usually armed first. Still requires the left button down: a result that arrives with the button
// up is not a click commit (or that press was already placed).
bool imePressQueued;
void NoteMouseCommit(){
    if(imeBtnPending)return;
    short state=GetAsyncKeyState(0x01);
    /* GetAsyncKeyState clears its one-shot "pressed since the last call" bit, which the poll needs
       for a click whose commit result arrives after the button is up; keep the observation. */
    if((state&0x0001)!=0)imePressQueued=true;
    if((state&0x8000)==0)return;
    NotePressCaret();
}
// Resolve the clicked offset from the physical press. The layout here still shows the text before
// the commit, which is what the armed offset and the inserted-length shift are computed against.
void NotePressCaret(){
    // A headless probe has no real pointer, and its own IME cases drive the message seams: the
    // press record stays off so a real mouse button cannot leak into a probe run.
    if(Program.IsSelfTest)return;
    try{
        // WPF's own press for this click is AvalonEdit's: it moved (or moves) the caret itself.
        if(unchecked(Environment.TickCount-imeLastWpfPressTick)<200)return;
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
    // The layout still shows the state before the commit: ask the live preview now whether the
    // press belongs to a task box or a link (it keeps the caret where it was).
    if(PressHandledElsewhere!=null){
        var args=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left);
        args.RoutedEvent=UIElement.PreviewMouseDownEvent;args.Source=TextArea;
        if(PressHandledElsewhere(args))return false;
    }
    return BodyOffsetAt(local,out offset);
}
// The press hit-test without the live preview's task-box / link question (the body right-click menu uses it:
// BodyContextMenu.cs). 10-31 real input: a press in the blank part of a table cell resolved to the next cell's
// start through the stock hit-test; the table rule comes first. A malformed/stale table
// layout must fall back to the stock hit-test instead of failing the input.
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
    // The range the composition owns (the caret point when its session is already gone). A click
    // inside it, or exactly at its edge, belongs after the committed text.
    int start=Math.Max(0,Math.Min(CaretOffset,document.TextLength)),end=start;
    if(imeSessionOpen&&imeSessionStart!=null&&imeSessionEnd!=null&&Object.ReferenceEquals(document,imeSessionDocument)&&!imeSessionStart.IsDeleted&&!imeSessionEnd.IsDeleted){start=imeSessionStart.Offset;end=imeSessionEnd.Offset;}
    if(rawOffset>=start&&rawOffset<=end)rawOffset=end;
    // AfterInsertion: text inserted at the target's own offset (the end of the composition range)
    // lands before it, so the target ends up after the committed text; text inserted before it
    // shifts it right and keeps it on the same character.
    imeBtnTarget=document.CreateAnchor(rawOffset);imeBtnTarget.MovementType=AnchorMovementType.AfterInsertion;
    imeBtnOld=document.CreateAnchor(Math.Max(0,Math.Min(CaretOffset,document.TextLength)));imeBtnOld.MovementType=AnchorMovementType.AfterInsertion;
    imeBtnDocument=document;imeBtnArmTick=Environment.TickCount;imeBtnPending=true;
    // c9 real input: a target after the composition point landed one commit length too far with
    // the anchor value. The product value is the raw offset plus the document's net length change
    // since arming, applied only to a target at/after the composition point; the anchor is trace only.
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
        // The cap passed while the commit is still unfinished: give up without moving.
        if(unchecked(nowTick-imeBtnArmTick)>800){
            if(ImeTrace.Enabled)ImeTrace.Write("ime press caret gave up raw="+imeBtnRaw+" composing="+imeComposing+" pending="+imeCommitPending+" session="+imeSessionId+"/"+imeBtnSessionId+" "+CompositionState());
            DisarmButtonCaret();return;
        }
        TryPlacePressCaret(false);
    }
    // The composition is over and no click is waiting: the poll is done. A pending press keeps the
    // timer alive until its placement decides.
    if(imePressWatching&&!imeBtnPending&&!imeComposing&&imeCommitPending<=0)StopPressWatch();
}
void SampleImePress(){
    short state=GetAsyncKeyState(0x01);
    bool down=(state&0x8000)!=0;
    // The low bit reports a press that went down and up between two polls.
    bool edge=(down||(state&0x0001)!=0||imePressQueued)&&!imePressDown;imePressQueued=false;
    imePressDown=down;
    if(!edge||imeBtnPending)return;
    NotePressCaret();
}
// True when the composition that was live at the press no longer owns the store and no counted
// result is still on its way. A new composition (the user typed immediately, or the IME moved on)
// has its own session id: the arm-time one is over, so the caret may move for it. Moving during
// that new composition is what keeps a key typed right after the click from landing at the old
// place: its preedit follows the caret and its result is written where the caret is then.
bool PressStoreFree(int now){
    if(imeCommitPending>0)return false;
    if(imeSessionOpen&&imeSessionId==imeBtnSessionId){
        // IMM holds the composition string until the IME has really committed it. A composition
        // this session still sees is live however long it lasts (the IME may keep it open after a
        // click on its own window): moving the caret under it would carry the commit to the
        // clicked place. A stale report is cleared by RefreshCompositionState, and the 800 ms cap
        // in PressWatchTick still gives the click up (11-01 review; the old 400 ms escape moved
        // the caret under a live composition).
        if(ImeCompositionActive()||imeComposing)return false;
    }
    return true;
}
void TryPlacePressCaret(bool immediate){
    if(!imeBtnPending)return;
    int now=Environment.TickCount;
    if(!PressStoreFree(now))return;
    if(!immediate){
        int length=Document==null?-1:Document.TextLength;
        // Nothing has landed since the press yet: the result may still be on its way (posted
        // behind this tick, and an END may even precede it), so give it a moment instead of
        // moving the caret under it.
        if(length==imeBtnLength){
            int sinceEnd=unchecked(now-imeCompositionFreeTick);
            if(unchecked(now-imeBtnArmTick)<60||sinceEnd<100)return;
        }
        // A multi-character result arrives as several inputs (WM_IME_CHAR): place only after the
        // text stopped changing for a few ticks, so no committed syllable lands after the move.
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
        // Moved already (a commit that did not sit at the caret, or the user): never move twice.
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
            /* The selection change runs the live table's caret guard, which can pull the caret into a cell: scroll to where the caret really is, not to the requested offset. */
            int placed=CaretOffset;var location=Document.GetLocation(placed);
            ScrollTo(location.Line,location.Column);MarkdownLivePreview.Session.SafeBringCaretToView(TextArea);
        }finally{imeClickPlacing=false;}
    }catch(Exception){}
}
// N8 fallback: when the composition string cannot be read, CPS_COMPLETE only asks for the commit;
// the result arrives later as TextInput, after the click has already moved the caret. Remember the
// caret the syllable belongs to, so the matching input can be inserted there while the caret the
// user clicked keeps its place (shifted when it lies after it).
internal void BeginCompositionCommit(){CompositionRequests++;CompositionRequestCaret=CaretOffset;if(imeCommitTarget<0)RememberCommitTypingState();imeCommitTarget=CaretOffset;imeCommitTargetTick=Environment.TickCount;imeCommitTargetDocument=Document;if(CommitCompositionText("mouse down"))return;if(TextArea.IsKeyboardFocusWithin)CompleteWindowComposition(TextArea);}
void CompositionCommitEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){
// Only a commit that was requested elsewhere (the press/menu path) is redirected; ordinary
// typing keeps AvalonEdit's own selection/indent path.
if(imeCommitTarget<0||e.Text==null||e.Text.Length==0)return;
if(!Object.ReferenceEquals(Document,imeCommitTargetDocument)||(!ImeBusy&&unchecked(Environment.TickCount-imeCommitTargetTick)>250)){imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();return;}
// The commit goes where the composition point is now. The session's end anchor records that
// point and follows text inserted there, so a re-layout or a composition update that moved the
// caret cannot redirect the syllable; the remembered target is only the fallback for a commit
// whose composition session is already gone.
int at;
if(!ImeSessionPoint(out at))at=imeCommitTarget;
if(CellClamp!=null)at=CellClamp(at);
at=Math.Max(0,Math.Min(at,Document.TextLength));
int caret=CaretOffset;
string committed=NormalizeCommittedNewlines(e.Text);int length=committed.Length;
if(ImeTrace.Enabled)ImeTrace.Write("commit enter at="+at+" caret="+caret+" text="+TraceText(committed)+" session="+imeSessionId);
RestoreCommitTypingState();
MarkImeCommitText();
e.Handled=true;
imeCommitInserting=true;
int landed=at;
try{using(Document.RunUpdate()){landed=InsertCommittedText(at,committed);CaretOffset=caret>=at?(caret==at&&landed<at?landed:caret)+length:caret;}}
finally{imeCommitInserting=false;}
imeCommitTarget=(landed<at?landed:at)+length;imeCommitTargetTick=Environment.TickCount;imeCommitTargetDocument=Document;
// ImeResultEntering already took this text out of the counted result when the input entered
// (a handled TextEntering raises no TextEntered); only the target bookkeeping is left here.
if(imeCommitPending<=0){imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();CancelCompositionSession();}
}
// A caret move while nothing is composing is the user's own: a target remembered for a
// composition that never delivered its result must not claim the next input.
void CaretPositionChangedForCommit(object sender,EventArgs e){
if(imeCommitInserting==true)return;
if(ImeBusy)return;
// Only a free caret is normalized; during a composition the IME owns the point and the
// preview must not move it underneath the interim glyphs.
if(CaretGuardChangedForTable!=null)CaretGuardChangedForTable();
// The caret move that belongs to the commit press itself (PlacePressCaret) must not drop the
// composition point the result is written to; any later user move still does.
if(!imeClickPlacing){
if(imeCommitTarget>=0){imeCommitTarget=-1;imeCommitTargetDocument=null;ForgetCommitTypingState();}
if(imeSessionOpen)CancelCompositionSession();
}
}
// The window's rectangle at the last composition message, and the size/move loop (WM_ENTERSIZEMOVE..WM_EXITSIZEMOVE): a moved or
// resized window makes the IME re-ask the position, which is not the Hanja key's lone request (see 0x0288 below).
bool imeWindowSizing;ImeRect imeCompositionWindowRect;
bool ImeWindowMovedSinceComposition(IntPtr hwnd){ImeRect now;if(!GetWindowRect(hwnd,out now))return false;return now.Left!=imeCompositionWindowRect.Left||now.Top!=imeCompositionWindowRect.Top||now.Right!=imeCompositionWindowRect.Right||now.Bottom!=imeCompositionWindowRect.Bottom;}
// Routes the pre-composition selection clear through the live session's single guarded edit owner
// (EditOrigin.ImeStartComposition) when attached, falling back to EditingCommands.Delete when
// detached (원문 view / plain text). Safe inside WM_IME_STARTCOMPOSITION: runs while imeComposing
// is still false, performs only local TextDocument updates (no dialogs, clipboard, or Win32 IME
// calls), and leaves ParkImeForm, HideCompositionBoxes, and RunParked untouched.
internal Func<int,int,bool> GuardedSelectionClear;
// r5: set by the host (RenderSurface) - false for a plain-text (TXT) document, which has no tables, so its rectangle
// takes the ordinary replacement like every other TXT edit. Markdown surfaces (default) keep the table guard.
internal bool TableRectangleGuard=true;
internal void ClearSelectionForImeComposition(){
if(IsReadOnly||Document==null||TextArea.Selection.IsEmpty)return;
// r4 #2: detached (원문 view / plain text) has no session guard; a multi-row rectangle over table rows (the one rule,
// MainWindow.RectangleOverTable) takes no deletion - the selection collapses to the caret and the composition inserts there.
if(TableRectangleGuard&&GuardedSelectionClear==null&&TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection&&MainWindow.RectangleOverTable(TextArea)){TextArea.ClearSelection();return;}
if(GuardedSelectionClear!=null&&!(TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection)){
var segment=TextArea.Selection.SurroundingSegment;
if(segment!=null&&segment.Length>0&&GuardedSelectionClear(segment.Offset,segment.Length))return;
}
System.Windows.Documents.EditingCommands.Delete.Execute(null,TextArea);
}
IntPtr ImeProc(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled){
if(msg==0x0231)imeWindowSizing=true;else if(msg==0x0232)imeWindowSizing=false;
if(ImeTrace.Enabled&&(msg==0x0006||msg==0x001C||msg==0x0007||msg==0x0008||msg==0x0086||msg==0x0281||msg==0x0051))ImeTrace.Write("ime wnd msg=0x"+msg.ToString("X")+" wParam=0x"+wParam.ToInt64().ToString("X")+" lParam=0x"+lParam.ToInt64().ToString("X")+" foreground="+(GetForegroundWindow()==hwnd)+" focused="+TextArea.IsKeyboardFocused);
if(ImeTrace.Enabled){if(msg==0x010D||msg==0x010E||msg==0x010F)ImeTrace.Write("ime msg=0x"+msg.ToString("X")+" lParam=0x"+lParam.ToInt64().ToString("X")+" composing="+imeComposing+" pending="+imeCommitPending);else if(msg==0x0286)ImeTrace.Write("ime WM_IME_CHAR char="+(char)(wParam.ToInt64()&0xFFFF)+" composing="+imeComposing);}
// The hook is window-wide: a composition owned by another control (the find box) must not latch this editor (same rule as MarkdownLivePreview.CompositionMessage); one that started here is still finished here.
if((msg==0x010D||msg==0x010F)&&!imeComposing&&(IsReadOnly||!TextArea.IsKeyboardFocusWithin))return IntPtr.Zero;/* Neon r7 L3: a read-only view has no IMM context (AvalonEdit detaches it), so a stray start could only latch imeComposing with no result */
if(msg==0x010D||msg==0x010F){imeLastCompositionTick=Environment.TickCount;GetWindowRect(hwnd,out imeCompositionWindowRect);}
// A form parked while the Korean layout was active outlives a switch to ja/zh, whose IMEs then open at the screen's top-left: bring it back to the caret first.
if(msg==0x010D&&TextArea.IsKeyboardFocused&&!KoreanLayout())UnparkImeForm(hwnd);
// Korean: the form is parked only while a composition runs (see IMN_SETCOMPOSITIONWINDOW below), from its first message on.
// A new composition: a box judged clamped (imeBoxUnmovable) during the last one may be parked normally again.
if(msg==0x010D){imeBoxMoved=IntPtr.Zero;imeBoxUnmovable=IntPtr.Zero;}
// Parked while typing (as in 2.3.0): with the form left at the composition start (11-07) the IME's own one-syllable box showed over our inline run before the
// WinEvent hook could make it transparent (11-08 user video: underlined copy, a stray syllable to the right, a thick bar). The Hanja key gives the form back,
// measured at the composition start (RestoreParkedForm), so its list still opens under the syllable. The box is still hidden wherever it shows (imeKoreanBoxes).
// A table row draws no inline string (TableRowElement): there the IME's own composition window IS the display, so it is neither parked nor hidden (11-08 user: Korean in a cell was invisible until it committed).
if(msg==0x010D&&TextArea.IsKeyboardFocused&&KoreanLayout()){bool native=NativeCompositionHere();imeKoreanBoxes=!native;imeHanjaAtCaret=false;imeHanjaOwner=this;WatchHanjaKey();WatchImeBoxes();if(!native)ParkImeForm(hwnd);}
// ja/zh: the form stays at the caret (the candidate list is placed from it); only the IME's own copy of the string is made invisible (HideCompositionBoxes).
if(msg==0x010D){bool hideBoxes=TextArea.IsKeyboardFocused&&!KoreanLayout()&&CjkLayout();if(hideBoxes)imeCompOwner=this;if(hideBoxes||Object.ReferenceEquals(imeCompOwner,this))HideCompositionBoxes(hideBoxes);}
// Typing over a selection: the selected text goes as the composition starts (as in Notepad), not when the first syllable lands.
// Routed through EditingCommands.Delete so the live session's structural and hidden-marker guards run.
if(msg==0x010D&&TextArea.IsKeyboardFocused&&!TextArea.Selection.IsEmpty&&CjkLayout())ClearSelectionForImeComposition();
if(msg==0x010D){imeComposing=true;imeCompositionEnded=false;imeResultDelivered=false;imeCapturedText=null;imeCapturedConsumed=0;ForgetCommitTypingState();BeginImeSession();StartPressWatch();ApplyCompositionFont(hwnd);QueueCompositionFont(hwnd);}
else if(msg==0x010F){imePressWatchStart=Environment.TickCount;long flags=lParam.ToInt64();string result=null;int compositionLength=-1;if((flags&0x0800)!=0||(flags&0x0008)!=0){string compositionText=null;IntPtr context=ImmGetContext(hwnd);if(context!=IntPtr.Zero){try{if((flags&0x0800)!=0)result=ReadImeString(context,0x0800);compositionText=ReadImeString(context,0x0008);compositionLength=NormalizedImeLength(compositionText);imeAttrs=null;imeCursor=-1;if(compositionLength>0&&!KoreanLayout()&&CjkLayout()){imeAttrs=ReadImeAttr(context);imeCursor=ImmGetCompositionStringW(context,0x0080,IntPtr.Zero,0);}}finally{ImmReleaseContext(hwnd,context);}}
// MDNote: Korean IME composing syllable is drawn inline by us (the OS composition window is hidden, see ApplyImeUi).
if(compositionLength>=0)SetImeInline(compositionLength>0&&CjkLayout()?compositionText.TrimEnd('\0'):null,imeAttrs,imeCursor);}NoteImeComposition(flags,result,compositionLength);if((flags&0x0800)!=0&&result!=null)NoteMouseCommit();ApplyCompositionFont(hwnd);QueueCompositionFont(hwnd);}
else if(msg==0x010E){SetImeInline(null);imeComposing=false;imeCompositionEnded=true;imeCompositionFreeTick=Environment.TickCount;if(imeCommitPending==0){CancelCompositionSession();if(imeParked!=null)RunParked();}
// The Hanja key ends the composition and then opens the Hanja / symbol list from the form: it must be back at the caret by then.
if(TextArea.IsKeyboardFocused&&KoreanLayout())UnparkImeForm(hwnd);imeKoreanBoxes=false;}
else if(msg==0x0281&&wParam!=IntPtr.Zero){QueueCompositionFont(hwnd);
// MDNote: while this editor has focus under a Korean layout, tell the IME not to show its own composition window (we draw it inline).
long contextFlags=lParam.ToInt64();if((contextFlags&0x80000000L)!=0&&TextArea.IsKeyboardFocused&&CjkLayout()){handled=true;return DefWindowProcW(hwnd,msg,wParam,new IntPtr(unchecked((int)(contextFlags&0x7FFFFFFFL))));}}
else if(msg==0x0051)ScheduleImeUi();
else if(msg==0x0282){long notify=wParam.ToInt64()&0xFFFF;if(notify==0x000A||notify==0x000B)ScheduleCompositionFont();
// MDNote: AvalonEdit's Caret calls ImeSupport.UpdateCompositionWindow on every caret show/move, putting the form at the caret, and the
// Korean MS-IME then draws its own GDI copy of the syllable over our inline run (thinner or raised at small sizes). IMN_SETCOMPOSITIONWINDOW
// is sent synchronously by that call: park the form off-screen and swallow this notification so the IME UI only sees the parked one.
// Korean only (MS Pinyin and the Japanese IME place their candidate lists from this form), and only while composing and before the
// Hanja key (ImeBtnKeyDown): its Hanja / symbol lists open from the composition box, which must then be at the caret.
if(notify==0x000B&&imeComposing&&TextArea.IsKeyboardFocused&&KoreanLayout()&&!imeHanjaAtCaret&&!NativeCompositionHere()&&ParkImeForm(hwnd)){handled=true;return IntPtr.Zero;}
// ja/zh, and Korean after the Hanja key: AvalonEdit's write puts the form at the caret (the END of the drawn string): once it has landed, it is put back at the composition
// start behind the caret's Normal-priority work (PlaceImeCandidate -> LiveCompositionGeometry.Apply; writes only when the form differs, so this ends after one pass).
// Korean before the Hanja key stays parked: moving the form on-screen there is what showed the IME's own syllable box.
if(notify==0x000B&&imeComposing&&!imeCandidateQueued&&TextArea.IsKeyboardFocused&&CjkLayout()&&(!KoreanLayout()||imeHanjaAtCaret||NativeCompositionHere())&&imeInline!=null&&imeInline.Text!=null){imeCandidateQueued=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(PlaceImeCandidate));}}
// WM_IME_REQUEST / IMR_QUERYCHARPOSITION: the new Korean MS-IME opens its Hanja and symbol lists after the syllable is committed and places
// them from this answer; AvalonEdit never answered, so they opened at the screen's top-left (0,0).
if(msg==0x0288){long request=wParam.ToInt64();if(ImeTrace.Enabled)ImeTrace.Write("ime request 0x"+request.ToString("X")+" composing="+imeComposing+" focused="+TextArea.IsKeyboardFocused);
// The Hanja key never reaches WPF (the IME eats it); the only sign is a lone IMR_QUERYCHARPOSITION, asked while the syllable is still
// composing but long after the last WM_IME_COMPOSITION (each of those is followed by its own pair of requests within a few ms).
// A window move or resize also asks (11-22 user video, VM maximize: the form came back at the caret and the IME's own copy of the
// syllable, with its black caret, drew over the cell): no lone request counts during a size/move loop or once the window has moved or
// changed size since the last composition message.
if(request==0x0006&&imeComposing&&!imeHanjaAtCaret&&TextArea.IsKeyboardFocused&&KoreanLayout()&&unchecked(Environment.TickCount-imeLastCompositionTick)>100&&!imeWindowSizing&&!ImeWindowMovedSinceComposition(hwnd)){imeHanjaAtCaret=true;RestoreParkedForm();if(ImeTrace.Enabled)ImeTrace.Write("ime hanja (lone request)");}
if(request==0x0006&&lParam!=IntPtr.Zero&&TextArea.IsKeyboardFocused&&(KoreanLayout()||AnswersCharPositionForCjk())&&AnswerCharPosition(hwnd,lParam)){handled=true;return new IntPtr(1);}}
return IntPtr.Zero;}
// ja/zh: Weasel and other TSF IMEs query IMR_QUERYCHARPOSITION before the composition string is drawn, while it is drawn, and right after a commit.
// Answer in every state with the caret's position (a table cell: its drawn caret / string start) so the candidate window never jumps to the composition form or a stale start.
bool AnswersCharPositionForCjk(){
    if(!CjkLayout()||KoreanLayout())return false;
    return true;
}
// Issue #5 (Rime/Weasel): while a ja/zh string is drawn inline, the composition form belongs to PlaceImeCandidate (the string start). AvalonEdit's caret write moved it
// to the caret (the string end) for one pass before that put it back, and Weasel, which re-asks on every layout change, showed its candidate window there for ~30 ms.
bool KeepCjkCompositionWindow(){
    bool keep=imeComposing&&imeInline!=null&&imeInline.Text!=null&&TextArea.IsKeyboardFocused&&!KoreanLayout()&&CjkLayout();
    // The skipped write used to send IMN_SETCOMPOSITIONWINDOW, which queued PlaceImeCandidate; a scroll or re-wrap mid-composition must still re-anchor (Opus review 11-22).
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
// The caret's top-left in screen pixels with the line height, and the editor as the document rectangle. The caret line is mid-format
// right after a commit, so the caret form saved while composing stands in for it then (same position: the syllable just committed).
// Runs inside the HwndSource hook: a layout that cannot be mapped (window closing, visual detached) leaves the IME's own answer
// instead of escaping to the app-wide handler.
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
    // ja/zh (table cells too): end the answered box where the hidden composition box of the same font ended (NoteCompositionBoxBottom).
    // Before NoteCompositionBoxBottom has ever seen a font (e.g. Consolas/-16 right after toggling raw-source mode), predict its initial bottom
    // from the GDI composition font metrics and the current composition form's top so the very first candidate list does not jump (issue #5).
    if(!KoreanLayout()&&CjkLayout()){
        string fontKey;ImeFont compFont;bool hasFormTop;int formTop;
        if(!ReadCjkCompositionState(hwnd,out fontKey,out compFont,out hasFormTop,out formTop))fontKey=null; /* an unreadable font is no key: it neither records nor matches */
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
// The IMR_QUERYCHARPOSITION answer in the window's client device pixels: the caret (the start of a drawn composition string, RectFromCharacterIndex atImeStart) top-left,
// its height, and the editor as the document rectangle. saved: the caret line had no rectangle, the caret form saved when the form was parked stands in. Probe-readable.
internal bool ImeCharPositionClient(System.Windows.Interop.HwndSource source,int charPos,out ImeScreenPoint at,out int height,out ImeScreenPoint docTop,out ImeScreenPoint docBottom,out bool saved){
    string path;
    return ImeCharPositionClientCore(source,charPos,out at,out height,out docTop,out docBottom,out saved,out path);
}
bool ImeCharPositionClientCore(System.Windows.Interop.HwndSource source,int charPos,out ImeScreenPoint at,out int height,out ImeScreenPoint docTop,out ImeScreenPoint docBottom,out bool saved,out string path){
    at=new ImeScreenPoint();docTop=new ImeScreenPoint();docBottom=new ImeScreenPoint();height=0;saved=false;path="none";
    if(source==null||source.IsDisposed||source.RootVisual==null||source.CompositionTarget==null)return false;
    if(!source.RootVisual.IsAncestorOf(this))return false;
    var toRoot=TransformToAncestor(source.RootVisual);var toDevice=source.CompositionTarget.TransformToDevice;
    // ja/zh on a table row: the cell-aware point the composition form is written at (LiveCompositionGeometry.Position: string start in the cell, or the drawn
    // table caret), so the answer and the form never disagree; the old path answered the previous syllable's remembered start first (issue #5, 11-22 VM: 14/14 moved).
    bool korean=KoreanLayout();bool inTable=!korean&&InTableRow(); /* asked once: InTableRow may construct the caret line */
    if(inTable&&CjkLayout()){
        double cellSize;System.Windows.Media.Typeface cellFace;Point cellPoint=LiveCompositionGeometry.Position(this,out cellSize,out cellFace);
        if(Double.IsNaN(cellPoint.X)||Double.IsNaN(cellPoint.Y))return false;
        Point cellDevice=LiveCompositionGeometry.ToDevice(this,source,cellPoint);
        at.X=(int)cellDevice.X;at.Y=(int)cellDevice.Y;height=Math.Max(1,(int)Math.Round(LiveCompositionGeometry.Metric(cellFace,cellSize).Height*toDevice.M22));path="cell";
        Point cellA=toDevice.Transform(toRoot.Transform(new Point(0,0))),cellB=toDevice.Transform(toRoot.Transform(new Point(ActualWidth,ActualHeight)));
        docTop.X=(int)cellA.X;docTop.Y=(int)cellA.Y;docBottom.X=(int)cellB.X;docBottom.Y=(int)cellB.Y;
        return true;
    }
    bool legacyPath=korean||inTable;
    Rect caret=RectFromCharacterIndex(CaretOffset,false,true);
    ImeInlineElement drawn=caret.IsEmpty?null:ImeDrawnElement();
    if(drawn!=null){
        // A composition string is drawn at the caret: its start (the rectangle above is the start column's), then the asked character within it.
        Point top=toDevice.Transform(toRoot.Transform(caret.TopLeft));Point bottom=toDevice.Transform(toRoot.Transform(caret.BottomLeft));
        height=Math.Max(1,(int)Math.Round(bottom.Y-top.Y));
        at.X=(int)(top.X+ImeCharOffset(drawn.DrawnLine,drawn.Text==null?0:drawn.Text.Length,charPos,toDevice.M11));at.Y=(int)top.Y;
        if(legacyPath)RememberImeStart(top,bottom.Y-top.Y,drawn);
        path="drawn";
    }
    // Korean (and a non-CJK layout on a table row) keeps the remembered-start and saved-form fallbacks; ja/zh never use stale or parked state.
    else if(legacyPath&&ImeStartRecent()){at.X=(int)(imeStartClient.X+ImeCharOffset(imeStartDrawn,imeStartLength,charPos,toDevice.M11));at.Y=(int)imeStartClient.Y;height=Math.Max(1,(int)Math.Round(imeStartHeight));path="remembered";}
    else if(!caret.IsEmpty){Point top=toDevice.Transform(toRoot.Transform(caret.TopLeft));Point bottom=toDevice.Transform(toRoot.Transform(caret.BottomLeft));at.X=(int)top.X;at.Y=(int)top.Y;height=Math.Max(1,(int)Math.Round(bottom.Y-top.Y));path="caret";}
    else if(!legacyPath){
        Rect constructed;ImeInlineElement constructedDrawn;
        if(!ConstructCaretCharRect(out constructed,out constructedDrawn))return false;
        Point top=toDevice.Transform(toRoot.Transform(constructed.TopLeft));Point bottom=toDevice.Transform(toRoot.Transform(constructed.BottomLeft));
        height=Math.Max(1,(int)Math.Round(bottom.Y-top.Y));
        double charOffset=constructedDrawn!=null?ImeCharOffset(constructedDrawn.DrawnLine,constructedDrawn.Text==null?0:constructedDrawn.Text.Length,charPos,toDevice.M11):0;
        at.X=(int)(top.X+charOffset);at.Y=(int)top.Y;
        path="constructed";
    }
    else if(imeCaretFormSaved){saved=true;at=imeCaretForm.ptCurrentPos;height=Math.Max(1,(int)Math.Round(TextArea.TextView.DefaultLineHeight*toDevice.M22));path="saved";}
    else return false;
    Point a=toDevice.Transform(toRoot.Transform(new Point(0,0))),b=toDevice.Transform(toRoot.Transform(new Point(ActualWidth,ActualHeight)));
    docTop.X=(int)a.X;docTop.Y=(int)a.Y;docBottom.X=(int)b.X;docBottom.Y=(int)b.Y;
    return true;
}
// Computes the caret's (x, y, height) by constructing only the caret's own visual line when VisualLinesValid is false or the caret rect is empty.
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
// State half of WM_IME_COMPOSITION; the probe supplies the native result text and composition
// string the IME would report, so message ordering can be exercised without an installed IME.
// A result-only message (GCS_RESULTSTR, no composition string left in the context) ends the
// composition. The Korean IME sends END before the final result, so re-arming the latch here left
// imeComposing true after the text landed and every later undo was skipped by the guard.
// The counted length comes from the result string itself, never from a byte count: an IME may
// report the terminating NUL as part of GCS_RESULTSTR, and a count one larger than the
// characters it delivers left one unit pending forever, which also parks undo behind ImeBusy.
void NoteImeComposition(long flags,string resultText,int compositionLength){
    int resultLength=NormalizedImeLength(resultText);
    if(resultLength>0){imeCommitPending+=resultLength;imeCommitPendingTick=Environment.TickCount;imeResultDelivered=false;if(compositionLength==0)ArmImeTimeout();}
    if(compositionLength>0){imeComposing=true;imeCompositionEnded=false;imeResultDelivered=false;if(!imeSessionOpen)BeginImeSession();StartPressWatch();return;}
    if(compositionLength==0){
        imeComposing=false;imeCompositionEnded=true;imeCompositionFreeTick=Environment.TickCount;
        if(imeCommitPending==0){CancelCompositionSession();if(imeParked!=null)RunParked();}
        return;
    }
    // No context to read: keep the conservative latch. An END already seen marks this as a result
    // hand-off, which ClearEndedComposition releases before a command once the text has landed.
    imeComposing=true;if(!imeSessionOpen)BeginImeSession();
}
// The characters an IMM string reports, without the terminating NUL some IMEs include in the
// reported byte count. Null and an empty string both count as no characters.
static int NormalizedImeLength(string text){
    if(String.IsNullOrEmpty(text))return 0;
    int length=text.Length;
    while(length>0&&text[length-1]=='\0')length--;
    return length;
}
// GCS_COMPSTR/GCS_RESULTSTR of an IMM context as text. Null when the context holds no string.
string ReadImeString(IntPtr context,int index){
    int bytes=ImmGetCompositionStringW(context,index,IntPtr.Zero,0);
    if(bytes<=0)return null;
    IntPtr buffer=System.Runtime.InteropServices.Marshal.AllocHGlobal(bytes);
    try{
        int read=ImmGetCompositionStringW(context,index,buffer,bytes);
        return read>0?System.Runtime.InteropServices.Marshal.PtrToStringUni(buffer,read/2):null;
    }finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);}
}
void QueueCompositionFont(IntPtr hwnd){Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send,new Action(delegate{ApplyCompositionFont(hwnd);}));}
// AvalonEdit also resets the composition font outside WM_IME_COMPOSITION: ImeSupport.CreateContext
// defers to Caret.ShowInternal, which calls UpdateCompositionWindow from a DispatcherPriority.Normal
// BeginInvoke on every caret move, visual line change and focus (Caret.cs:496). Our Send-priority
// re-apply runs before that Normal callback, so the caret paths re-apply at Background, which is
// the first priority below Normal, and only when the IME font actually differs (the apply itself
// can make the IME trivially notify, and the WM_IME_NOTIFY branch above feeds this same queue).
void ScheduleCompositionFont(){if(imeFontScheduled)return;imeFontScheduled=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{imeFontScheduled=false;var window=imeSource;if(window!=null)EnsureCompositionFont(window.Handle);}));}
void EnsureCompositionFont(IntPtr hwnd){if(!TextArea.IsKeyboardFocused)return;if(!TextArea.TextView.VisualLinesValid&&!KoreanLayout()&&CjkLayout())return;var font=CompositionFont();IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;try{ImeFont current;if(ImmGetCompositionFontW(context,out current)&&current.lfHeight==font.lfHeight&&current.lfWeight==font.lfWeight&&current.lfQuality==font.lfQuality&&String.Equals(current.lfFaceName,font.lfFaceName))return;ImmSetCompositionFontW(context,ref font);}finally{ImmReleaseContext(hwnd,context);}}
// AvalonEdit sizes the IME font from the caret's line box (line spacing included), so the
// composing syllable looked larger than the text. Use the em size of the text at the caret.
// ja/zh: while the caret line is being rebuilt CompositionFont() can only fall back to the editor's body size, and on a heading that shrank the
// hidden composition box for one pass, so Rime/Weasel's list jumped (issue #5, 11-22 trace: -32 at the start, -16 on every update). The font
// written while the lines were valid stays; the measured one is written after the redraw (VisualLinesChanged -> ScheduleCompositionFont at Background; QueueCompositionFont
// runs at Send, still before the render, and skips too). Korean keeps its old writes.
void ApplyCompositionFont(IntPtr hwnd){if(!TextArea.IsKeyboardFocused)return;if(!TextArea.TextView.VisualLinesValid&&!KoreanLayout()&&CjkLayout())return;var font=CompositionFont();if(ImeTrace.Enabled)ImeTrace.Write("ime apply font "+font.lfFaceName+"/"+font.lfHeight+" linesValid="+TextArea.TextView.VisualLinesValid);IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;try{ImmSetCompositionFontW(context,ref font);}finally{ImmReleaseContext(hwnd,context);}}
ImeFont CompositionFont(){double size=FontSize;Typeface face=new Typeface(FontFamily,FontStyle,FontWeight,FontStretch);var view=TextArea.TextView;var line=view.VisualLinesValid?view.GetVisualLine(TextArea.Caret.Line):null;if(line!=null){int column=line.GetVisualColumn(Math.Max(0,TextArea.Caret.Offset-line.FirstDocumentLine.Offset));VisualLineElement best=null;foreach(var element in line.Elements){if(element.DocumentLength==0)continue;if(best==null||element.VisualColumn<column)best=element;else break;}if(best!=null&&best.TextRunProperties!=null){size=best.TextRunProperties.FontRenderingEmSize;face=best.TextRunProperties.Typeface;}}var dpi=VisualTreeHelper.GetDpi(this);string name=face.FontFamily.Source;int comma=name.IndexOf(',');if(comma>0)name=name.Substring(0,comma).Trim();return new ImeFont{lfHeight=-(int)Math.Round(size*dpi.DpiScaleY),lfWeight=face.Weight.ToOpenTypeWeight(),lfItalic=(byte)(face.Style==FontStyles.Normal?0:1),lfCharSet=1,lfQuality=4,lfFaceName=name.Length>31?name.Substring(0,31):name};}
// MDNote: Korean IME composing syllable, drawn inline instead of by the OS composition window.
// The OS window paints the syllable on a white box that covers the character right of the caret,
// in GDI colors. AvalonEdit never puts the composition string into the document, so we show it
// as a visual-only zero-document-length element at the caret (underlined, editor font/color,
// pushes the following text right). The committed result still arrives through WM_IME_CHAR ->
// TextInput as before, so undo grouping, dirty state and the composition guards are unchanged.
// ja/zh are drawn inline too (clause attributes from GCS_COMPATTR); their candidate lists stay native (HideCompositionBoxes).
ImeInlineGenerator imeInline;bool imeFocusHooked;
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetKeyboardLayout(uint thread);
[System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="DefWindowProcW")]static extern IntPtr DefWindowProcW(IntPtr hWnd,int msg,IntPtr wParam,IntPtr lParam);
// Probe seam (ImeClickHangProbe): a test that has no Korean layout on its thread asks for the Korean rules.
internal static Func<bool> KoreanLayoutOverride;internal static int ProbeParkCalls;
internal static bool KoreanLayout(){var forced=KoreanLayoutOverride;if(forced!=null&&forced())return true;return (GetKeyboardLayout(0).ToInt64()&0x3FF)==0x12;}
// ko (0x12), ja (0x11), zh (0x04): the OS composition window is hidden and the string is drawn inline.
static bool CjkLayout(){if(KoreanLayout())return true;long lang=GetKeyboardLayout(0).ToInt64()&0x3FF;return lang==0x12||lang==0x11||lang==0x04;}
byte[] imeAttrs;int imeCursor=-1;bool imeCandidateQueued;
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeRect{public int Left;public int Top;public int Right;public int Bottom;}
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeCandForm{public int dwIndex;public int dwStyle;public ImeScreenPoint ptCurrentPos;public ImeRect rcArea;}
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmSetCandidateWindow(IntPtr hIMC,ref ImeCandForm form);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ImeCompForm{public int dwStyle;public ImeScreenPoint ptCurrentPos;public ImeRect rcArea;}
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmSetCompositionWindow(IntPtr hIMC,ref ImeCompForm form);
[System.Runtime.InteropServices.DllImport("imm32.dll")]static extern bool ImmGetCompositionWindow(IntPtr hIMC,out ImeCompForm form);
// The last on-screen form before it was parked: AvalonEdit's caret placement, given back when the composition ends.
static ImeCompForm imeCaretForm;static bool imeCaretFormSaved;
// True when the form was somewhere else and has just been moved off-screen (CFS_FORCE_POSITION at -32000); false when it already was, or no context.
static bool ParkImeForm(IntPtr hwnd){ProbeParkCalls++;IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return false;try{ImeCompForm form;bool read=ImmGetCompositionWindow(context,out form);if(read&&form.dwStyle==0x0020&&form.ptCurrentPos.X==-32000)return false;if(read&&form.ptCurrentPos.X!=-32000){imeCaretForm=form;imeCaretFormSaved=true;}imeParkedWindow=hwnd;form=new ImeCompForm();form.dwStyle=0x0020;form.ptCurrentPos.X=-32000;form.ptCurrentPos.Y=-32000;form.rcArea.Left=-32000;form.rcArea.Top=-32000;form.rcArea.Right=-31999;form.rcArea.Bottom=-31999;ImmSetCompositionWindow(context,ref form);if(ImeTrace.Enabled)ImeTrace.Write("ime form parked");return true;}finally{ImmReleaseContext(hwnd,context);}}
// The Korean MS-IME also ignores ISC_SHOWUICOMPOSITIONWINDOW and clamps the parked form to the monitor's corner, where its composition box
// (a CiceroUIWndFrame top-level window of this thread, about one syllable in size) then shows. A small CiceroUIWndFrame exactly at a monitor
// corner is that box and nothing else (no IME window belongs there), so it is made fully transparent (layered, alpha 0) while it stays there
// and restored when the IME moves it on-screen elsewhere. A WinEvent hook on this thread sees every show and move as it happens.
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
// Boxes made transparent here; the value holds the extended-style bits we added (WS_EX_LAYERED, WS_EX_TRANSPARENT), removed again on restore.
static readonly System.Collections.Generic.Dictionary<IntPtr,int> imeBoxesHidden=new System.Collections.Generic.Dictionary<IntPtr,int>();
// The IME opens its Hanja / symbol lists next to its composition box, so the Hanja key gives the form back at the caret (RestoreParkedForm)
// for the rest of that composition; the box stays transparent there. Before that the form at the caret brings back the IME's own copy of the syllable.
bool imeHanjaAtCaret;int imeLastCompositionTick;
// True while a Korean composition runs: the IME's one-syllable box (CiceroUIWndFrame, small) is made transparent wherever it shows, not only at a monitor corner (CheckImeBox).
static bool imeKoreanBoxes;
static IntPtr imeParkedWindow;
// The form goes to where the composition string starts (the Hanja key converts that syllable, and the list opens under it): measured now while the string is drawn
// (or remembered, ImeCharPositionClient), not the form saved at the composition's first message, which can be the IME's default (0,0) or stale (the Hanja list opened at
// the window's top-left, 11-07 user). The saved form is the fallback when nothing was measured.
void RestoreParkedForm(){
    if(imeParkedWindow==IntPtr.Zero)return;
    IntPtr window=imeParkedWindow;IntPtr context=ImmGetContext(window);if(context==IntPtr.Zero)return;
    try{
        ImeCompForm form;if(!ImmGetCompositionWindow(context,out form)||form.ptCurrentPos.X!=-32000)return;
        ImeScreenPoint at,docTop,docBottom;int height;bool saved;bool measured=false;
        try{measured=ImeCharPositionClient(System.Windows.Interop.HwndSource.FromHwnd(window),0,out at,out height,out docTop,out docBottom,out saved);}
        catch(Exception){at=new ImeScreenPoint();docTop=new ImeScreenPoint();docBottom=new ImeScreenPoint();height=0;saved=true;}
        if(measured&&!saved){form=new ImeCompForm();form.dwStyle=0x0020;form.ptCurrentPos=at;form.rcArea.Left=docTop.X;form.rcArea.Top=docTop.Y;form.rcArea.Right=docBottom.X;form.rcArea.Bottom=docBottom.Y;}
        else if(imeCaretFormSaved)form=imeCaretForm;
        else return;
        ImmSetCompositionWindow(context,ref form);if(ImeTrace.Enabled)ImeTrace.Write("ime form restored at="+form.ptCurrentPos.X+","+form.ptCurrentPos.Y+" measured="+(measured&&!saved));
    }
    finally{ImmReleaseContext(window,context);}
}
static void WatchImeBoxes(){
    WatchImeBoxEvents();
    // A box left at the corner by an earlier composition goes transparent before the IME shows it again.
    EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr window,IntPtr unused){CheckImeBox(window);return true;},IntPtr.Zero);
}
// The Hanja key never reaches WPF and sends no message before the IME opens its list from the (parked) form (11-08 VM trace: nothing between the
// last composition request and the commit), so the list opened at the screen's top-left. A keyboard hook on this thread runs before the text
// framework's own hook (installed earlier, hooks run newest first), so the form is given back at the composition start before the IME sees the key.
delegate IntPtr KeyHookProc(int code,IntPtr wParam,IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr SetWindowsHookExW(int idHook,KeyHookProc proc,IntPtr module,int threadId);
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr wParam,IntPtr lParam);
static KeyHookProc imeHanjaHookProc;static IntPtr imeHanjaHook;static SourceEditor imeHanjaOwner;
static void WatchHanjaKey(){
    if(imeHanjaHookProc!=null)return;
    imeHanjaHookProc=OnHanjaKeyHook;imeHanjaHook=SetWindowsHookExW(2,imeHanjaHookProc,IntPtr.Zero,GetCurrentThreadId()); /* WH_KEYBOARD, this thread only */
    if(ImeTrace.Enabled)ImeTrace.Write("ime hanja hook installed="+(imeHanjaHook!=IntPtr.Zero)+" error="+System.Runtime.InteropServices.Marshal.GetLastWin32Error());
}
static IntPtr OnHanjaKeyHook(int code,IntPtr wParam,IntPtr lParam){
    // lParam bit 31 clear = key down; VK_HANJA 0x19. A managed exception must not escape into the native hook chain.
    try{
        if(ImeTrace.Enabled&&code>=0)ImeTrace.Write("ime key hook vk=0x"+wParam.ToInt64().ToString("X")+" up="+((lParam.ToInt64()&0x80000000L)!=0));
        if(code>=0&&wParam.ToInt64()==0x19&&(lParam.ToInt64()&0x80000000L)==0){
            SourceEditor owner=imeHanjaOwner;
            if(owner!=null&&owner.imeComposing&&!owner.imeHanjaAtCaret&&owner.TextArea.IsKeyboardFocused&&KoreanLayout()){owner.imeHanjaAtCaret=true;owner.RestoreParkedForm();if(ImeTrace.Enabled)ImeTrace.Write("ime hanja (key hook)");}
        }
    }catch(Exception){}
    return CallNextHookEx(imeHanjaHook,code,wParam,lParam);
}
static void WatchImeBoxEvents(){
    if(imeBoxEvents!=null)return;
    imeBoxEvents=OnImeBoxEvent;int pid=GetCurrentProcessId(),tid=GetCurrentThreadId();
    // EVENT_OBJECT_DESTROY..EVENT_OBJECT_SHOW and EVENT_OBJECT_LOCATIONCHANGE, out of context (delivered through this thread's message loop).
    SetWinEventHook(0x8001,0x8002,IntPtr.Zero,imeBoxEvents,pid,tid,0);SetWinEventHook(0x800B,0x800B,IntPtr.Zero,imeBoxEvents,pid,tid,0);
}
// A managed exception escaping a native WinEvent callback ends the process, so the work is guarded here.
static void OnImeBoxEvent(IntPtr hook,int eventType,IntPtr hwnd,int idObject,int idChild,int thread,int time){try{ImeBoxEvent(eventType,hwnd,idObject,idChild);}catch(Exception){}}
static void ImeBoxEvent(int eventType,IntPtr hwnd,int idObject,int idChild){
    if(hwnd==IntPtr.Zero||idObject!=0||idChild!=0)return; /* OBJID_WINDOW / CHILDID_SELF only: caret moves arrive as OBJID_CARET */
    if(hwnd==imeCompBoxNoted&&(eventType==0x8001||eventType==0x8002))imeCompBoxNoted=IntPtr.Zero; /* destroyed, or shown again for a new composition */
    if(eventType==0x8001){imeBoxesHidden.Remove(hwnd);imeCompBoxesHidden.Remove(hwnd);if(hwnd==imeBoxUnmovable)imeBoxUnmovable=IntPtr.Zero;if(hwnd==imeBoxMoved)imeBoxMoved=IntPtr.Zero;return;}
    CheckImeBox(hwnd);
}
// The Japanese IME and MS Pinyin ignore ISC_SHOWUICOMPOSITIONWINDOW too: the text framework's IMM bridge (msctfime) draws their string in
// "MSCTFIME Composition" windows of this thread at the form (the caret, right after our inline run), so the string showed twice. While this
// editor composes ja/zh those windows are made fully transparent and click-through (layered, alpha 0), and they stay where the IME puts
// them, so the candidate and prediction lists keep opening from the form. Restored when the editor loses focus or the layout turns Korean.
// Every editor of the window hooks the same HwndSource, so only the editor that started hiding (imeCompOwner) may restore: an unfocused
// tab's hook or late ApplyImeUi must not show the box again under the focused editor (web Argon review 2026-11-04).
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
    const int want=0x80000|0x20; /* WS_EX_LAYERED | WS_EX_TRANSPARENT */
    bool hidden=imeCompBoxesHidden.ContainsKey(hwnd);int ex=GetWindowLongW(hwnd,-20); /* GWL_EXSTYLE */
    if(imeHideCompBoxes){
        NoteCompositionBoxBottom(hwnd);
        /* The alpha is set again on every check: the IME may reset it while the style bits stay. */
        if(!hidden)imeCompBoxesHidden[hwnd]=want&~ex;
        if((ex&want)!=want)SetWindowLongW(hwnd,-20,ex|want);
        bool clear=SetLayeredWindowAttributes(hwnd,0,0,2); /* LWA_ALPHA */
        if(ImeTrace.Enabled)ImeTrace.Write("ime comp box hidden 0x"+hwnd.ToInt64().ToString("X")+" exstyle=0x"+ex.ToString("X")+" alpha="+clear);
    }else if(hidden){
        int added=imeCompBoxesHidden[hwnd];imeCompBoxesHidden.Remove(hwnd);SetLayeredWindowAttributes(hwnd,0,255,2);
        if(added!=0)SetWindowLongW(hwnd,-20,GetWindowLongW(hwnd,-20)&~added);
        if(ImeTrace.Enabled)ImeTrace.Write("ime comp box restored 0x"+hwnd.ToInt64().ToString("X"));
    }
}
// Issue #5 (Rime/Weasel, measured 11-22 in the VM): the IME places its list under our IMR_QUERYCHARPOSITION box first and then under this hidden
// "MSCTFIME Composition" box (its bottom + 6 px both times). The box starts at our answer's top but is one composition-font line tall: 23 px in edit
// mode (= our 24 px line box, 1 px lower), 21 px in source mode, so there the list moved up 3 px right after every composition started. The box's
// bottom below our last answer is kept per composition font and the next answers end there (CjkAnswerHeight).
// One entry per font (body, heading, code, source mode...): a single slot was overwritten on every switch, so the first composition after it moved again (Neon review 11-22).
static int imeLastAnswerTop=Int32.MinValue;static string imeLastAnswerFont;
static readonly System.Collections.Generic.Dictionary<string,int> imeCompBoxBottoms=new System.Collections.Generic.Dictionary<string,int>();
[System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
// Only the box's first visible position counts (each composition gets a new box): it is shown under our answer, then follows the form a few
// px lower once PlaceImeCandidate writes it, and the IME does not read it again there (11-22 source-mode trace: 283..304, then 287..308; list stayed at 310).
static IntPtr imeCompBoxNoted;
static void NoteCompositionBoxBottom(IntPtr hwnd){
    if(hwnd==imeCompBoxNoted||imeLastAnswerFont==null||imeLastAnswerTop==Int32.MinValue||!IsWindowVisible(hwnd))return;
    /* A box still without a real size is not its first position yet: wait for its LOCATIONCHANGE. */
    ImeRect r;if(!GetWindowRect(hwnd,out r)||r.Bottom-r.Top<4||r.Bottom-r.Top>200)return;
    imeCompBoxNoted=hwnd;
    if(Math.Abs(r.Top-imeLastAnswerTop)>2)return; /* measured gap 0 (source) / 1 (edit); the form move after it is 4 */ /* a box left elsewhere (another line, a stale position) says nothing about this one */
    int offset=r.Bottom-imeLastAnswerTop,known;
    if(!imeCompBoxBottoms.TryGetValue(imeLastAnswerFont,out known)||known!=offset){
        if(imeCompBoxBottoms.Count>=16&&!imeCompBoxBottoms.ContainsKey(imeLastAnswerFont))imeCompBoxBottoms.Clear();
        imeCompBoxBottoms[imeLastAnswerFont]=offset;if(ImeTrace.Enabled)ImeTrace.Write("ime comp box bottom offset="+offset+" font="+imeLastAnswerFont);
    }
}
// Reads the current IMM composition font (key + LOGFONT) and, when on-screen, the composition form's screen Y.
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
// Cold-start height of the hidden "MSCTFIME Composition" box for one LOGFONT before NoteCompositionBoxBottom has ever observed it:
// GDI tmHeight + 2 px (measured: Consolas/-16 -> 19+2 = 21, Malgun Gothic/-16 -> 21+2 = 23). Cached per font key (O(1) after first lookup).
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
    // Once seen at a corner the box stays transparent wherever the IME moves it next: between compositions the form follows the caret,
    // and the next composition may show the box there before its first message parks the form again. A window grown into a list is given back.
    // Korean composition (form at the composition start, not parked): the one-syllable box shows right there, so a CiceroUIWndFrame about one syllable in size is hidden at any position.
    // The size limit is tighter than a list's (a Hanja / symbol list is taller than 60 px and wider than a syllable box), so the list itself is never made transparent.
    bool syllableBox=imeKoreanBoxes&&cls=="CiceroUIWndFrame"&&width<=160&&height<=60;
    bool box=small&&(hidden||syllableBox||AtMonitorCorner(hwnd,r));
    if(box){
        int ex=GetWindowLongW(hwnd,-20); /* GWL_EXSTYLE */
        const int want=0x80000|0x20; /* WS_EX_LAYERED | WS_EX_TRANSPARENT: invisible and click-through while it sits at the caret */
        if(!hidden)imeBoxesHidden[hwnd]=want&~ex;
        if((ex&want)!=want)SetWindowLongW(hwnd,-20,ex|want);
        bool clear=SetLayeredWindowAttributes(hwnd,0,0,2); /* LWA_ALPHA */
        // A window the IME draws with UpdateLayeredWindow refuses LWA_ALPHA: put it off-screen instead (no clamping for SetWindowPos).
        // At most one move per box every 500 ms: an IME that clamps the box back to the corner would otherwise answer every move with a location event that moves it again.
        // A box back at the corner within 500 ms of being moved is clamped there by its IME: it is not moved again (until it is destroyed), so moves and location events cannot ping-pong.
        if(!clear){SetWindowLongW(hwnd,-20,(ex|want)&~imeBoxesHidden[hwnd]);imeBoxesHidden.Remove(hwnd);if((syllableBox||AtMonitorCorner(hwnd,r))&&hwnd!=imeBoxUnmovable){if(hwnd!=imeBoxMoved||unchecked(Environment.TickCount-imeBoxMovedTick)>500){imeBoxMoved=hwnd;imeBoxMovedTick=Environment.TickCount;SetWindowPos(hwnd,IntPtr.Zero,-32000,-32000,0,0,0x0015);}else imeBoxUnmovable=hwnd;}} /* SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE */
        if(ImeTrace.Enabled&&!hidden)ImeTrace.Write("ime box hidden rect="+r.Left+","+r.Top+","+r.Right+","+r.Bottom+" exstyle=0x"+ex.ToString("X")+" alpha="+clear);
    }else if(hidden&&width>0&&height>0){ /* grown past a box: a list now; a box shrunk to nothing while hidden stays tracked */
        int added=imeBoxesHidden[hwnd];imeBoxesHidden.Remove(hwnd);SetLayeredWindowAttributes(hwnd,0,255,2);
        if(added!=0)SetWindowLongW(hwnd,-20,GetWindowLongW(hwnd,-20)&~added);
        if(ImeTrace.Enabled)ImeTrace.Write("ime box restored rect="+r.Left+","+r.Top+","+r.Right+","+r.Bottom);
    }
}
static bool AtMonitorCorner(IntPtr hwnd,ImeRect r){
    IntPtr monitor=MonitorFromWindow(hwnd,2);if(monitor==IntPtr.Zero)return false; /* MONITOR_DEFAULTTONEAREST */
    var info=new ImeMonitorInfo();info.cbSize=System.Runtime.InteropServices.Marshal.SizeOf(typeof(ImeMonitorInfo));
    if(!GetMonitorInfoW(monitor,ref info))return false;
    return AtCorner(r,info.rcMonitor)||AtCorner(r,info.rcWork);
}
static bool AtCorner(ImeRect r,ImeRect area){return Math.Abs(r.Left-area.Left)<=1&&Math.Abs(r.Top-area.Top)<=1;}
// Same placement as AvalonEdit's ImeNativeWrapper.SetCompositionWindow (caret top-left in device pixels of the window), only when parked.
void UnparkImeForm(IntPtr hwnd){
    var source=System.Windows.Interop.HwndSource.FromHwnd(hwnd);if(source==null||source.RootVisual==null||source.CompositionTarget==null)return;
    IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;
    try{
        ImeCompForm form;if(!ImmGetCompositionWindow(context,out form)||form.ptCurrentPos.X!=-32000)return;
        // At WM_IME_ENDCOMPOSITION the caret line is being re-formatted (the inline run just went), so there is no caret rectangle yet:
        // the caret form saved when it was parked is used then (the Hanja key opens its lists right after this message).
        Rect caret=GetRectFromCharacterIndex(CaretOffset);bool saved=caret.IsEmpty;
        if(saved){if(!imeCaretFormSaved){if(ImeTrace.Enabled)ImeTrace.Write("ime form unpark skipped: no caret rect, nothing saved");return;}form=imeCaretForm;}
        else{
            var toRoot=TransformToAncestor(source.RootVisual);var toDevice=source.CompositionTarget.TransformToDevice;
            Point at=toDevice.Transform(toRoot.Transform(caret.TopLeft));Rect area=new Rect(toDevice.Transform(toRoot.Transform(new Point(0,0))),toDevice.Transform(toRoot.Transform(new Point(ActualWidth,ActualHeight))));
            form=new ImeCompForm();form.dwStyle=0x0020;form.ptCurrentPos.X=(int)at.X;form.ptCurrentPos.Y=(int)at.Y;
            form.rcArea.Left=(int)area.Left;form.rcArea.Top=(int)area.Top;form.rcArea.Right=(int)area.Right;form.rcArea.Bottom=(int)area.Bottom;
        }
        ImmSetCompositionWindow(context,ref form);if(ImeTrace.Enabled)ImeTrace.Write("ime form unparked at="+form.ptCurrentPos.X+","+form.ptCurrentPos.Y+" saved="+saved);
    }finally{ImmReleaseContext(hwnd,context);}
}
// GCS_COMPATTR: one attribute byte per composition character (0 input, 1 target converted, 2 converted, 3 target not converted, 4 error).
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
void SetImeInline(string text,byte[] attrs,int cursor){
    if(String.IsNullOrEmpty(text)){if(imeInline==null||imeInline.Text==null)return;imeInline.Text=null;imeInline.Attrs=null;imeStaleRedrawOffset=-1;imeRefusedOffset=-1;imeCaretSets=0;imeStaleRedraws=0;RaiseImeStringChanged();RedrawImeInline();return;}
    if(imeInline==null)imeInline=new ImeInlineGenerator(this);
    // Before every generator that may build a non-empty element at the caret offset (live preview markers would stop the pass before ours), but after the live
    // preview's zero-length lead generators (strut, lazy-quote indent / setext mark slot): VisualLine adds same-offset zero-length elements in generator order,
    // so at a line start our element would otherwise sit left of the quote indent / heading mark slot (see ImeGeneratorSlot).
    ReorderImeGenerator();
    if(String.Equals(imeInline.Text,text)&&SameAttrs(imeInline.Attrs,attrs)&&imeInline.Cursor==cursor){CaretAfterImeInline();return;}
    imeStaleRedrawOffset=-1;imeRefusedOffset=-1;imeCaretSets=0;imeStaleRedraws=0;imeInline.Text=text;imeInline.Attrs=attrs;imeInline.Cursor=cursor;RaiseImeStringChanged();RedrawImeInline();CaretAfterImeInline();
    if(!imeCandidateQueued){imeCandidateQueued=true;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(PlaceImeCandidate));}
}
void SetImeInline(string text){SetImeInline(text,null,-1);}
// Puts the IME generator at its slot (ImeGeneratorSlot); true when it had to move (the view redraws itself when the generator list changes).
bool ReorderImeGenerator(){
    var gen=imeInline;if(gen==null)return false;
    var generators=TextArea.TextView.ElementGenerators;int slot=ImeGeneratorSlot(generators);
    if(generators.IndexOf(gen)==slot)return false;
    generators.Remove(gen);generators.Insert(Math.Min(slot,generators.Count),gen);return true;
}
// Called when a visual line starts to build while a string is drawn: the live preview inserts its lead generators at the list start whenever it is attached again
// (view / mode / document switch), which leaves ours behind the markers until the next SetImeInline, and a line built in between draws the string left of the quote
// indent / heading mark slot. The list is fixed once, outside the build (it may not change while a line is being constructed).
bool imeSlotFixQueued;
internal void CheckImeSlot(){
    var gen=imeInline;if(gen==null||gen.Text==null||imeSlotFixQueued)return;
    var generators=TextArea.TextView.ElementGenerators;if(generators.IndexOf(gen)==ImeGeneratorSlot(generators))return;
    imeSlotFixQueued=true;
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,new Action(delegate{imeSlotFixQueued=false;if(imeInline!=null&&imeInline.Text!=null)ReorderImeGenerator();}));
}
// Index for the IME generator: behind the leading run of live preview generators that only ever build zero-length elements (StrutGenerator, LazyQuoteGenerator),
// ahead of the rest (markers build non-empty hidden elements, which end the pass at their offset, so the IME generator must precede them).
// The IME generator itself is skipped while counting, so the result is the same whether it is in the list yet or not.
int ImeGeneratorSlot(System.Collections.Generic.IList<VisualLineElementGenerator> generators){
    // Right behind the LAST strut / lazy-quote generator wherever it is: a generator another component put ahead of them (the long-line window's) must not leave ours in front of them.
    int slot=0,position=0;
    for(int i=0;i<generators.Count;i++){var g=generators[i];if(Object.ReferenceEquals(g,imeInline))continue;position++;if(g is MarkdownLivePreview.StrutGenerator||g is MarkdownLivePreview.LazyQuoteGenerator)slot=position;}
    return slot;
}
// Visual column where the composition string starts on the caret's visual line (the drawn ImeInlineElement built for the caret offset), -1 when no
// element is drawn there yet. Mapping the caret's document column does not give it: at a line start the element is the first one and the document
// offset maps to the column AFTER it (the end of the string). Used by the candidate window anchor and the IMR_QUERYCHARPOSITION answer.
// True where the line draws no inline composition string (the live preview answers: a drawn table row); the IME's own window shows the syllable there.
internal Func<bool> NativeComposition;
bool NativeCompositionHere(){var ask=NativeComposition;if(ask==null)return false;try{return ask();}catch(Exception){return false;}}
// The style armed for the next input, answered by the host (null when none): the composition string is drawn in it (ImeInlineStyle.WithPending).
internal Func<ImePendingStyle> PendingImeStyle;
// The background of the inline span the composition starts in (highlight, inline code), answered by the live preview (null when none or not
// attached). The span's box lives on the line element, not in the run properties ImeInlineStyle.Pick reads, so without this a syllable typed
// inside an existing highlight or code span was drawn on a hole in the span (11-09 user). Asked once per line build, only on the caret's line.
internal Func<int,Brush> ImeSpanBackground;
// The offset whose run style and span box the composition copies, answered by the live preview (null when not attached). The closing-edge
// space rule keeps the typed space outside the emphasis/code closers and writes the next character back inside them on commit, so a syllable
// composed right after that space must be drawn with the pair's style (italic, bold, size, colour, box) instead of the plain space around it
// (11-09 user). Unchanged offset when nothing applies. Asked once per line build, only on the caret's line.
internal Func<int,int> ImeStyleOffset;
// The size a picked font size will give the next typed text, 0 when none is armed (the table caret and the composition font follow it).
internal double PendingImeSize(){var ask=PendingImeStyle;if(ask==null)return 0;try{var style=ask();return style==null?0:style.Size;}catch(Exception){return 0;}}
// The composition offset whose run style and span box the drawn string copies (ImeStyleOffset), the offset itself when nothing applies.
internal int ImeStyleAt(int offset){var map=ImeStyleOffset;if(map==null)return offset;try{var mapped=map(offset);return mapped>=0?mapped:offset;}catch(Exception){return offset;}}
// The composition string now, null when nothing composes (drawn inline, or by the IME's own window on a table row).
internal string ImeCompositionText{get{var gen=imeInline;return gen==null?null:gen.Text;}}
// The clause attributes of the composition string (1 / 3 = the target clause), null when none were reported.
internal byte[] ImeCompositionAttrs{get{var gen=imeInline;return gen==null?null:gen.Attrs;}}
// Raised by SetImeInline when the composition string changed or ended (before the caret line is redrawn): the live preview lays the string out as text of the
// table cell the caret is in (a table row is one element, so ImeInlineGenerator cannot draw there). Not set on a plain editor.
internal Action ImeStringChanged;
void RaiseImeStringChanged(){var h=ImeStringChanged;if(h==null)return;try{h();}catch(Exception){}}
// Where the composition string is drawn inside a table cell: span in TextView coordinates (scroll subtracted; Left = string start, Width = its width) and the
// offset of the target clause from the start. False on every other line (ImeInlineElement draws there). Answered by the live preview.
internal delegate bool ImeCellSpanProvider(out Rect span,out double target);
internal ImeCellSpanProvider ImeCellSpan;
// True while a composition string is drawn at this document offset (the caret's): the live preview's line-end filler makes itself the caret stop after it on an empty line.
internal bool ImeDrawnAt(int offset){var gen=imeInline;return gen!=null&&gen.Text!=null&&Document!=null&&CaretOffset==offset;}
internal int ImeStartColumn(){var ime=ImeDrawnElement();return ime==null?-1:ime.VisualColumn;}
// The drawn composition element of the caret's visual line (built for the caret offset), null when none is drawn there (or the lines are being rebuilt).
ImeInlineElement ImeDrawnElement(){
    var gen=imeInline;var document=Document;var view=TextArea.TextView;
    if(gen==null||gen.Text==null||document==null||!view.VisualLinesValid)return null;
    int offset=Math.Max(0,Math.Min(CaretOffset,document.TextLength));
    VisualLine visual=view.GetVisualLine(document.GetLineByOffset(offset).LineNumber);
    if(visual==null||visual.IsDisposed||visual.Elements==null)return null;
    foreach(var element in visual.Elements){var ime=element as ImeInlineElement;if(ime!=null&&ime.BuiltOffset==offset)return ime;}
    return null;
}
// The composition start as last measured (window client device pixels, line height, the drawn string's line for per-character offsets), kept for the
// IME requests that arrive while the caret line is being rebuilt (right after a string change or a commit: the Hanja / candidate lists ask then).
Point imeStartClient;double imeStartHeight;bool imeStartKnown;int imeStartTick,imeStartLine,imeStartLength;System.Windows.Media.TextFormatting.TextLine imeStartDrawn;
void RememberImeStart(Point start,double height,ImeInlineElement element){
    var document=Document;if(document==null)return;
    imeStartClient=start;imeStartHeight=height;imeStartKnown=true;imeStartTick=Environment.TickCount;
    imeStartLine=document.GetLineByOffset(Math.Max(0,Math.Min(CaretOffset,document.TextLength))).LineNumber;
    imeStartDrawn=element==null?null:element.DrawnLine;imeStartLength=element==null||element.Text==null?0:element.Text.Length;
}
// The remembered start is current: measured within the last 1.5 s on the caret's line (a composition string drawn there, or the syllable it just committed).
bool ImeStartRecent(){
    var document=Document;if(!imeStartKnown||document==null||unchecked(Environment.TickCount-imeStartTick)>1500)return false;
    return document.GetLineByOffset(Math.Max(0,Math.Min(CaretOffset,document.TextLength))).LineNumber==imeStartLine;
}
// Device pixels from the composition start to character charPos of the drawn string (IMECHARPOSITION.dwCharPos counts from the start of the composition string).
static double ImeCharOffset(System.Windows.Media.TextFormatting.TextLine line,int length,int charPos,double scale){
    if(line==null||charPos<=0)return 0;
    try{return line.GetDistanceFromCharacterHit(new System.Windows.Media.TextFormatting.CharacterHit(Math.Min(charPos,length),0))*scale;}catch(Exception){return 0;}
}
// The caret position as a TextViewPosition, with the composition start as its visual column when a composition is drawn at the caret.
TextViewPosition ImePosition(int offset){
    var location=Document.GetLocation(offset);int start=ImeStartColumn();
    return start>=0&&offset==CaretOffset?new TextViewPosition(location.Line,location.Column,start):new TextViewPosition(location);
}
// The OS composition window is hidden, so the candidate window is anchored by hand: below the line, at the
// target clause start inside the inline string (the composition start when nothing is a target), with the
// inline string excluded so the list never covers it. Runs after the redraw, using the width the generator measured.
void PlaceImeCandidate(){
    imeCandidateQueued=false;
    var window=imeSource;var gen=imeInline;
    if(window==null||gen==null||gen.Text==null||!TextArea.IsKeyboardFocused)return;
    try{
        Point anchor;Rect exclude;if(!ImeCandidateGeometry(window,out anchor,out exclude))return;
        RememberImeStart(new Point(exclude.Left,exclude.Top),exclude.Height,ImeDrawnElement());
        // The composition form (the point the Korean Hanja list and the ja/zh candidate list follow) goes to the composition start too, in basic and live mode alike.
        // Korean before the Hanja key: the form stays parked (an on-screen form shows the IME's own syllable box, 11-08).
        if(!KoreanLayout()||imeHanjaAtCaret||NativeCompositionHere())LiveCompositionGeometry.Apply(this,window);
        if(ImeTrace.Enabled){TraceImeGeometry(anchor,exclude);TraceImeForm(window.Handle);}
        ImeCandForm form=new ImeCandForm();
        form.dwIndex=0;form.dwStyle=0x0080; /* CFS_EXCLUDE */
        form.ptCurrentPos.X=(int)anchor.X;form.ptCurrentPos.Y=(int)anchor.Y;
        form.rcArea.Left=(int)exclude.Left;form.rcArea.Top=(int)exclude.Top;form.rcArea.Right=(int)exclude.Right;form.rcArea.Bottom=(int)exclude.Bottom;
        IntPtr context=ImmGetContext(window.Handle);if(context==IntPtr.Zero)return;
        try{ImmSetCandidateWindow(context,ref form);}finally{ImmReleaseContext(window.Handle,context);}
    }catch(Exception){}
}
void TraceImeForm(IntPtr hwnd){
    try{IntPtr context=ImmGetContext(hwnd);if(context==IntPtr.Zero)return;try{ImeCompForm form;if(ImmGetCompositionWindow(context,out form))ImeTrace.Write("ime form at start style=0x"+form.dwStyle.ToString("X")+" pt="+form.ptCurrentPos.X+","+form.ptCurrentPos.Y);}finally{ImmReleaseContext(hwnd,context);}}catch(Exception){}
}
// MDNOTE_IME_TRACE only: the generator order and the caret line's elements as built, with the candidate geometry (a real-IME session cannot be read any other way).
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
// The candidate window geometry in the window's client device pixels (what PlaceImeCandidate hands to ImmSetCandidateWindow; the probe reads it without the call).
// anchor: below the line at the target clause start; exclude: the drawn composition string (left/top .. right/bottom), at least 1 px wide.
// The composition START column (not the caret's document column, which at a line start maps to the end of the string): anchor and exclude rect begin where the string begins.
internal bool ImeCandidateGeometry(System.Windows.Interop.HwndSource window,out Point anchor,out Rect exclude){
    anchor=new Point();exclude=Rect.Empty;
    var gen=imeInline;var view=TextArea.TextView;var document=Document;
    if(window==null||gen==null||gen.Text==null||document==null||window.CompositionTarget==null)return false;
    var root=window.RootVisual as UIElement;if(root==null)return false;
    var pos=ImePosition(Math.Max(0,Math.Min(CaretOffset,document.TextLength)));
    Point top=view.GetVisualPosition(pos,VisualYPosition.LineTop)-view.ScrollOffset;
    Point bottom=view.GetVisualPosition(pos,VisualYPosition.LineBottom)-view.ScrollOffset;
    double targetX=gen.TargetX,stringWidth=gen.Width;
    // A composition string drawn inside a table cell (no ImeInlineElement): the live preview knows where it starts and how wide it is.
    var cellSpan=ImeCellSpan;Rect span;double cellTarget;
    if(cellSpan!=null&&ImeStartColumn()<0){bool inCell=false;try{inCell=cellSpan(out span,out cellTarget);}catch(Exception){span=Rect.Empty;cellTarget=0;}
        if(inCell&&!span.IsEmpty){top=new Point(span.Left,span.Top);bottom=new Point(span.Left,span.Bottom);targetX=cellTarget;stringWidth=span.Width;}}
    var toDevice=window.CompositionTarget.TransformToDevice;
    anchor=toDevice.Transform(view.TranslatePoint(new Point(top.X+targetX,bottom.Y),root));
    Point left=toDevice.Transform(view.TranslatePoint(new Point(top.X,top.Y),root));
    Point right=toDevice.Transform(view.TranslatePoint(new Point(top.X+stringWidth,bottom.Y),root));
    exclude=new Rect(left,new Point(Math.Max(right.X,left.X+1),right.Y));
    return true;
}
// 11-01 user: the caret blinked left of the syllable being composed. The inline string has no document length, so the visual
// columns before and after it are the same offset and both are valid caret stops: the caret takes the one after it, as in
// Notepad. Only the visual column changes; every caret handler compares offsets, so none of them sees a move.
// Other caret work (live preview snapping, a rebuilt visual line) puts the caret back on the stop before the string, so the
// stop is re-taken whenever the caret moves or the lines are rebuilt while a composition is drawn.
bool imeCaretHooked,imeCaretPlacing;int imeStaleRedrawOffset=-1,imeRefusedOffset=-1,imeRefusedColumn=-1;
// Document offset of the last ImeInlineElement built (ImeInlineGenerator.ConstructElement), -1 when none is drawn. A build at another offset
// (the caret moved to a line that was not built yet) keeps the previous one in imeOrphanOffset until that line is rebuilt once.
int imeDrawnOffset=-1;readonly System.Collections.Generic.List<int> imeOrphanOffsets=new System.Collections.Generic.List<int>();
// Safety net per composition string: caret placements and stale rebuilds this code may start before the string changes again. Any cycle through
// other caret or layout code (live preview snapping between two offsets) ends here; the worst case is the caret drawn left of the string.
// Counted per 500 ms window: a runaway cycle runs thousands of times a second and stops at the limit; scrolling or clicking at human speed never reaches it.
int imeCaretSets,imeStaleRedraws,imeRetryWindowTick;const int ImeRetryLimit=8;
bool ImeRetryWindowOpen(){if(unchecked(Environment.TickCount-imeRetryWindowTick)>500){imeRetryWindowTick=Environment.TickCount;imeCaretSets=0;imeStaleRedraws=0;}return true;}
internal void NoteImeDrawn(int offset){if(imeDrawnOffset>=0&&imeDrawnOffset!=offset&&imeOrphanOffsets.Count<16&&!imeOrphanOffsets.Contains(imeDrawnOffset))imeOrphanOffsets.Add(imeDrawnOffset);imeDrawnOffset=offset;}
void RedrawOrphans(DocumentLine caretLine){for(int i=imeOrphanOffsets.Count-1;i>=0;i--)if(RedrawLeftLine(imeOrphanOffsets[i],caretLine)<0)imeOrphanOffsets.RemoveAt(i);}
// Rebuilds the line of a recorded offset when it is not the caret's line, and forgets the record (once per record, so typing stays O(edited line)).
int RedrawLeftLine(int offset,DocumentLine caretLine){
    var document=Document;if(offset<0||document==null||offset>document.TextLength)return -1;
    DocumentLine left=document.GetLineByOffset(offset);if(left==caretLine)return offset;
    TextArea.TextView.Redraw(left);return -1;
}
void CaretAfterImeInline(){
    var gen=imeInline;var document=Document;if(gen==null||gen.Text==null||document==null||!TextArea.IsKeyboardFocused||imeCaretPlacing)return;
    imeCaretPlacing=true;try{CaretAfterImeInlineCore(gen,document);}finally{imeCaretPlacing=false;}
}
void CaretAfterImeInlineCore(ImeInlineGenerator gen,TextDocument document){
    if(!imeCaretHooked){imeCaretHooked=true;
        TextArea.Caret.PositionChanged+=delegate{if(imeInline!=null&&imeInline.Text!=null)CaretAfterImeInline();};
        /* A rebuilt line may now accept a column the old build refused: one new try per rebuild (setting the column itself rebuilds nothing). */
        /* Normal, queued after the caret's own ShowInternal for this rebuild and before the frame is rendered: at Render the caret was drawn left of the string for a frame. */
        TextArea.TextView.VisualLinesChanged+=delegate{if(imeInline!=null&&imeInline.Text!=null){imeRefusedOffset=-1;Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,new Action(CaretAfterImeInline));}};}
    try{
        var caret=TextArea.Caret;var line=TextArea.TextView.GetOrConstructVisualLine(document.GetLineByNumber(caret.Line));
        /* No element on the caret's line (the caret moved to another line while composing): rebuild once for this offset, which also clears the old line. */
        /* Building the caret's line just now may have moved the record off the line that still shows the old string. */
        ImeRetryWindowOpen();
        if(imeOrphanOffsets.Count>0)RedrawOrphans(document.GetLineByNumber(caret.Line));
        /* A table row draws the string as text of its cell (MarkdownLivePreview.CellText), not as an ImeInlineElement: nothing to rebuild for it here. */
        bool drawnHere=false;foreach(var element in line.Elements)if(element is ImeInlineElement||element is MarkdownLivePreview.TableRowElement){drawnHere=true;break;}
        if(!drawnHere&&imeStaleRedrawOffset!=caret.Offset&&imeStaleRedraws<ImeRetryLimit){imeStaleRedrawOffset=caret.Offset;imeStaleRedraws++;RedrawImeInline();}
        foreach(var element in line.Elements){if(!(element is ImeInlineElement))continue;int after=element.VisualColumn+element.VisualLength;int at=caret.Offset;
            /* The element sits where the caret was when the line was built. A caret that moved since (a click while composing) leaves it stale: its "after" column then
               names another offset, Caret.RevalidateVisualColumn resets the caret to its own stop, that reset re-enters this method and sets the column again, and every round
               re-posts Caret.ShowInternal at Normal priority, so the line rebuild (Render) that would replace the element never runs (freeze, live view, 2.1.0). Nothing is
               set for a stale element; the line is rebuilt once per caret offset so the string follows the caret. */
            if(((ImeInlineElement)element).BuiltOffset!=at){if(imeStaleRedrawOffset!=at&&imeStaleRedraws<ImeRetryLimit){imeStaleRedrawOffset=at;imeStaleRedraws++;RedrawImeInline();}if(ImeTrace.Enabled)ImeTrace.Write("ime caret after skipped: stale element vc="+after+" caret="+at);break;}
            /* A column the caret logic refused once (Revalidate moved the caret off it) is not asked for again for this caret offset. */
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
    // The lines the string was drawn on before, when the caret has left them (a click or caret move to another line while composing): rebuilt once, so no copy stays behind.
    imeDrawnOffset=RedrawLeftLine(imeDrawnOffset,line);RedrawOrphans(line);
    if(imeInline==null||imeInline.Text==null){imeDrawnOffset=-1;imeOrphanOffsets.Clear();
        /* Composition over: any built line on screen that still carries a string is rebuilt; once per composition, not per update (collected before the first Redraw above may invalidate the list). */
        if(ended!=null)foreach(var visual in ended)TextArea.TextView.Redraw(visual);}
}
// Hides (Korean layout, editor focused) or restores the IME's own composition window by re-sending
// WM_IME_SETCONTEXT to the default window procedure with ISC_SHOWUICOMPOSITIONWINDOW cleared or set.
void ApplyImeUi(){
    bool hide=TextArea.IsKeyboardFocused&&CjkLayout();
    /* Restored before the source check: an editor that was unhooked (view switch, tab close) must not leave the box hidden. */
    if((!hide||KoreanLayout())&&(hide||imeCompOwner==null||Object.ReferenceEquals(imeCompOwner,this))){HideCompositionBoxes(false);imeCompOwner=null;}
    if(!hide)SetImeInline(null);
    var window=imeSource;if(window==null)return;
    DefWindowProcW(window.Handle,0x0281,new IntPtr(1),new IntPtr(unchecked(hide?(int)0x4000000F:(int)0xC000000F)));
}
void ScheduleImeUi(){Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(ApplyImeUi));}
internal Brush CaretBrush {get{return TextArea.Caret.CaretBrush;}set{TextArea.Caret.CaretBrush=value;}}
internal int CaretIndex {get{return CaretOffset;}set{CaretOffset=Math.Max(0,Math.Min(value,Document.TextLength));}}
internal TextWrapping TextWrapping {get{return WordWrap?TextWrapping.Wrap:TextWrapping.NoWrap;}set{WordWrap=value!=TextWrapping.NoWrap;}}






internal new void ScrollToLine(int line){base.ScrollToLine(line+1);}
internal int GetLineIndexFromCharacterIndex(int index){return Document.GetLineByOffset(Math.Max(0,Math.Min(index,Document.TextLength))).LineNumber-1;}
internal int GetCharacterIndexFromLineIndex(int line){return Document.GetLineByNumber(Math.Max(1,Math.Min(line+1,Document.LineCount))).Offset;}
internal int GetFirstVisibleLineIndex(){var view=TextArea.TextView;view.EnsureVisualLines();return view.VisualLines.Count==0?0:view.VisualLines[0].FirstDocumentLine.LineNumber-1;}
internal int GetCharacterIndexFromPoint(Point point,bool snap){var view=TextArea.TextView;view.EnsureVisualLines();Point local=TranslatePoint(point,view);var pos=view.GetPositionFloor(local+view.ScrollOffset);return pos.HasValue?Document.GetOffset(pos.Value.Location):-1;}
internal Rect GetRectFromCharacterIndex(int index){return GetRectFromCharacterIndex(index,false);}
internal Rect GetRectFromCharacterIndex(int index,bool trailing){return RectFromCharacterIndex(index,trailing,false);}
// atImeStart: the rectangle at the start of the drawn composition string (ImeStartColumn) when the index is the caret's and a string is drawn there.
Rect RectFromCharacterIndex(int index,bool trailing,bool atImeStart){var view=TextArea.TextView;if(!view.VisualLinesValid)return Rect.Empty;index=Math.Max(0,Math.Min(index,Document.TextLength));if(trailing&&index<Document.TextLength)index++;var loc=Document.GetLocation(index);var line=view.GetVisualLine(loc.Line);if(line==null)return Rect.Empty;var pos=atImeStart?ImePosition(index):new TextViewPosition(loc);Point top=view.GetVisualPosition(pos,VisualYPosition.LineTop)-view.ScrollOffset;Point bottom=view.GetVisualPosition(pos,VisualYPosition.LineBottom)-view.ScrollOffset;top=view.TranslatePoint(top,this);bottom=view.TranslatePoint(bottom,this);return new Rect(top.X,top.Y,0,Math.Max(1,bottom.Y-top.Y));}
}
// MDNote: visual-only inline IME composition text (see SourceEditor.SetImeInline).
internal sealed class ImeInlineGenerator:VisualLineElementGenerator{
    readonly SourceEditor owner;internal string Text;internal byte[] Attrs;internal int Cursor=-1;
    internal SourceEditor Owner{get{return owner;}}
    // Measured when the element is built (device-independent units): whole string, and the start of the target clause.
    internal double Width;internal double TargetX;
    internal ImeInlineGenerator(SourceEditor owner){this.owner=owner;}
    public override void StartGeneration(ITextRunConstructionContext context){base.StartGeneration(context);owner.CheckImeSlot();}
    public override int GetFirstInterestedOffset(int startOffset){
        if(String.IsNullOrEmpty(Text))return -1;
        var line=CurrentContext.VisualLine;int caret=owner.CaretOffset;
        if(caret<line.FirstDocumentLine.Offset||caret>line.LastDocumentLine.EndOffset)return -1;
        return caret>=startOffset?caret:-1;
    }
    public override VisualLineElement ConstructElement(int offset){
        var context=CurrentContext;string text=Text;byte[] attrs=Attrs;
        var props=ImeInlineStyle.WithPending(owner,context.GlobalTextRunProperties);
        // First build with the editor's base font so Width/TargetX exist; the element re-formats with the caret text's run properties
        // (heading, bold ...) once the colorizers have run (ImeInlineElement.CreateTextRun).
        var line=FormatLine(context.TextView,text,attrs,props);
        owner.NoteImeDrawn(offset);
        var element=new ImeInlineElement(line,offset,this,text,attrs,props);
        // The enclosing ==/` box is the element background, not a run background: TextView merges neighbouring elements with the same brush into
        // one rounded box, so the composing syllable joins the span instead of drawing its own square, offset box (user 11-09, VM photo).
        var spanBack=owner.ImeSpanBackground;if(spanBack!=null)element.BackgroundBrush=spanBack(owner.ImeStyleAt(offset));
        return element;
    }
    // Formats the composition string with the given run properties and records its measured Width and TargetX.
    internal System.Windows.Media.TextFormatting.TextLine FormatLine(System.Windows.DependencyObject view,string text,byte[] attrs,System.Windows.Media.TextFormatting.TextRunProperties props){
        var formatter=System.Windows.Media.TextFormatting.TextFormatter.Create(System.Windows.Media.TextOptions.GetTextFormattingMode(view));
        var line=formatter.FormatLine(new ImeInlineSource(text,attrs,props),0,32000,new ImeInlineParagraph(props),null);
        Width=line.WidthIncludingTrailingWhitespace;
        int target=-1;if(attrs!=null)for(int i=0;i<attrs.Length&&i<text.Length;i++)if(attrs[i]==1||attrs[i]==3){target=i;break;}
        TargetX=target<=0?0:line.GetDistanceFromCharacterHit(new System.Windows.Media.TextFormatting.CharacterHit(target,0));
        return line;
    }
}
// Run properties of the inline composition string: the editor's own font and colour, plus the clause styling.
internal sealed class ImeInlineProps:System.Windows.Media.TextFormatting.TextRunProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties baseProps;readonly TextDecorationCollection decorations;readonly Brush background;
    internal ImeInlineProps(System.Windows.Media.TextFormatting.TextRunProperties baseProps,bool target){
        this.baseProps=baseProps;
        Brush foreground=baseProps.ForegroundBrush??Brushes.Black;
        decorations=new TextDecorationCollection();
        // The run's own decorations (a strikethrough run, or one armed for the next input) stay under the clause underline.
        if(baseProps.TextDecorations!=null)foreach(var d in baseProps.TextDecorations)if(d.Location!=TextDecorationLocation.Underline)decorations.Add(d);
        // Korean composes one syllable at a time and Windows Notepad shows it without an underline (only the highlight), so the clause underline is for ja/zh.
        if(!SourceEditor.KoreanLayout())decorations.Add(new TextDecoration(TextDecorationLocation.Underline,new Pen(foreground,target?2:1),0,TextDecorationUnit.FontRecommended,TextDecorationUnit.Pixel));
        decorations.Freeze();
        if(target){var c=SystemColors.HighlightColor;var b=new SolidColorBrush(Color.FromArgb(70,c.R,c.G,c.B));b.Freeze();background=b;}
        // The rest keeps the run's own background (inline code's box) so the syllable does not punch a hole in it.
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
    // The document offset the element was built for (the caret offset of that line build).
    internal readonly int BuiltOffset;
    readonly ImeInlineGenerator generator;readonly string text;readonly byte[] attrs;
    // The line handed to the text source and the font values it was formatted with (the editor's base font at first).
    System.Windows.Media.TextFormatting.TextLine current;Typeface curFace;double curEm;Brush curBrush;TextDecorationCollection curDeco;Brush curBack;
    // What the element is drawn with (valid once the line's text runs were created): the composition string, its line and the typeface / size it was formatted with.
    // The live preview reads them for the composition form's font (LiveCompositionGeometry) and the heading mark's ink (HeadingMark).
    internal string Text{get{return text;}}
    internal System.Windows.Media.TextFormatting.TextLine DrawnLine{get{return current;}}
    internal Typeface DrawnFace{get{return curFace;}}
    internal double DrawnEm{get{return curEm;}}
    // The background the drawn line carries (the enclosing span's box, or the armed style's): read by the probes.
    internal Brush DrawnBackground{get{return BackgroundBrush??curBack;}}
    internal ImeInlineElement(System.Windows.Media.TextFormatting.TextLine line,int builtOffset,ImeInlineGenerator generator,string text,byte[] attrs,System.Windows.Media.TextFormatting.TextRunProperties baseProps):base(line,0){
        BuiltOffset=builtOffset;this.generator=generator;this.text=text;this.attrs=attrs;current=line;curFace=baseProps.Typeface;curEm=baseProps.FontRenderingEmSize;curBrush=baseProps.ForegroundBrush;curDeco=baseProps.TextDecorations;curBack=baseProps.BackgroundBrush;
    }
    // Runs after the colorizers: the composition takes the typeface, size and colour the text around the caret has (a heading or bold run
    // draws the syllable in that weight at once instead of after the commit). The underline and target background stay the clause styling.
    // A line whose font equals the formatted one is reused, so plain lines cost nothing extra; Width and TargetX follow the final line.
    public override System.Windows.Media.TextFormatting.TextRun CreateTextRun(int startVisualColumn,ITextRunConstructionContext context){
        var chosen=ImeInlineStyle.WithPending(generator.Owner,ImeInlineStyle.Pick(this,context,generator.Owner.ImeStyleAt(BuiltOffset)));
        if(!ImeInlineStyle.Same(chosen,curFace,curEm,curBrush)||!Object.ReferenceEquals(chosen.TextDecorations,curDeco)||!Object.ReferenceEquals(chosen.BackgroundBrush,curBack)){
            current=generator.FormatLine(context.TextView,text,attrs,chosen);curFace=chosen.Typeface;curEm=chosen.FontRenderingEmSize;curBrush=chosen.ForegroundBrush;curDeco=chosen.TextDecorations;curBack=chosen.BackgroundBrush;
        }
        return new ImeInlineRun(this,current,TextRunProperties);
    }
    // No caret stop inside the provisional text; the caret stays where the document says it is.
    public override int GetNextCaretPosition(int visualColumn,System.Windows.Documents.LogicalDirection direction,CaretPositioningMode mode){return -1;}
}
// A style armed for the next input (B / I / S / highlight / code / colour / size pressed with no selection): the pair is written only when the first syllable commits,
// so while it composes nothing around the caret carries the style yet. The host answers it (SourceEditor.PendingImeStyle) and the syllable is drawn in it.
internal sealed class ImePendingStyle{internal bool Bold,Italic,Strike,Highlight,Code;internal Brush Color;internal double Size;internal FontFamily CodeFamily;internal Brush CodeBackground;internal Brush HighlightBackground;
    // 11-22: a style the toggle just ended at the caret (MarkdownLivePreview closeEndCaret): the run around the caret has it, the commit will not.
    internal bool NoBold,NoItalic,NoStrike,NoHighlight;}
internal sealed class ImePendingProps:System.Windows.Media.TextFormatting.TextRunProperties{
    readonly System.Windows.Media.TextFormatting.TextRunProperties baseProps;readonly ImePendingStyle style;readonly Typeface face;readonly TextDecorationCollection decorations;
    internal ImePendingProps(System.Windows.Media.TextFormatting.TextRunProperties baseProps,ImePendingStyle style,TextDecorationCollection strike){
        this.baseProps=baseProps;this.style=style;var old=baseProps.Typeface;
        face=new Typeface(style.Code&&style.CodeFamily!=null?style.CodeFamily:old.FontFamily,style.Italic?FontStyles.Italic:(style.NoItalic?FontStyles.Normal:old.Style),style.Bold?FontWeights.Bold:(style.NoBold?FontWeights.Normal:old.Weight),old.Stretch);
        decorations=style.Strike?strike:(style.NoStrike?null:baseProps.TextDecorations);
    }
    public override Typeface Typeface{get{return face;}}
    public override double FontRenderingEmSize{get{return style.Size>0?style.Size:baseProps.FontRenderingEmSize;}}
    public override double FontHintingEmSize{get{return style.Size>0?style.Size:baseProps.FontHintingEmSize;}}
    public override TextDecorationCollection TextDecorations{get{return decorations;}}
    public override Brush ForegroundBrush{get{return style.Color??baseProps.ForegroundBrush;}}
    public override Brush BackgroundBrush{get{return style.Code&&style.CodeBackground!=null?style.CodeBackground:(style.Highlight&&style.HighlightBackground!=null?style.HighlightBackground:(style.NoHighlight?null:baseProps.BackgroundBrush));}}
    public override System.Globalization.CultureInfo CultureInfo{get{return baseProps.CultureInfo;}}
    public override TextEffectCollection TextEffects{get{return baseProps.TextEffects;}}
}
// The composition run properties with the enclosing inline span's background (highlight / inline code) under them. The box is painted
// from the element's BackgroundBrush on a committed line, which the run properties Pick reads do not carry; the composing syllable takes
// it from here so it does not punch a hole in the span. The brush is the session's frozen one, so a rebuild compares and reuses its line.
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
// Which run properties the inline composition string uses. Order: the element's own (when a colorizer changed them), the nearest
// preceding text element of the visual line, the nearest following one, the editor's base font. Elements that are not plain document
// text (markers, widgets) and sizes under 4 (hidden delimiter lines) are skipped.
internal static class ImeInlineStyle{
    // The chosen run properties with the armed style laid over them (unchanged when nothing is armed). The strikethrough collection is shared so a
    // rebuild with the same arm compares equal by reference (ImeInlineElement.CreateTextRun reformats only on a change).
    static readonly TextDecorationCollection strikeOnly=System.Windows.TextDecorations.Strikethrough;
    // The chosen properties with the enclosing span's box under them (highlight yellow, inline-code grey). The host answers the box for the
    // composition offset from the caret line's own parse (MarkdownLivePreview.Session.ImeSpanBackgroundAt); unchanged when it has none or when
    // the run already carries a background of its own (a table cell's run properties do).
    internal static System.Windows.Media.TextFormatting.TextRunProperties WithSpanBackground(SourceEditor owner,int offset,System.Windows.Media.TextFormatting.TextRunProperties p){
        if(owner==null||p==null||p.BackgroundBrush!=null)return p;
        var source=owner.ImeSpanBackground;if(source==null)return p;
        Brush brush;try{brush=source(offset);}catch(Exception){return p;}
        return brush==null?p:new ImeSpanProps(p,brush);
    }
    internal static System.Windows.Media.TextFormatting.TextRunProperties WithPending(SourceEditor owner,System.Windows.Media.TextFormatting.TextRunProperties p){
        if(owner==null||p==null)return p;var source=owner.PendingImeStyle;if(source==null)return p;
        ImePendingStyle style;try{style=source();}catch(Exception){return p;}
        if(style==null)return p;
        return new ImePendingProps(p,style,strikeOnly);
    }
    // styleOffset: the offset whose run style the composition copies (ImeStyleOffset), the element's own offset when nothing applies. The
    // closing-edge space rule maps the caret back to the pair's inside edge, so the syllable takes the style the commit will give it.
    internal static System.Windows.Media.TextFormatting.TextRunProperties Pick(ImeInlineElement self,ITextRunConstructionContext context,int styleOffset){
        var global=context.GlobalTextRunProperties;
        System.Windows.Media.TextFormatting.TextRunProperties own=self.TextRunProperties;
        if(own!=null&&Usable(own)&&!Same(own,global.Typeface,global.FontRenderingEmSize,global.ForegroundBrush))return own;
        var line=context.VisualLine;var elements=line==null?null:line.Elements;
        if(elements!=null){
            // The mapped spot is not the caret's: take the run that covers the character just before it, the text the committed syllable
            // will join. O(elements of the caret line), only when the map moved the offset.
            if(styleOffset!=self.BuiltOffset&&line.FirstDocumentLine!=null){
                int relative=styleOffset-line.FirstDocumentLine.Offset;
                VisualLineElement inside=null;
                if(relative>0)for(int i=0;i<elements.Count;i++){var element=elements[i];if(!(element is VisualLineText)||element.DocumentLength<=0)continue;
                    if(element.RelativeTextOffset>=relative||element.RelativeTextOffset+element.DocumentLength<relative)continue;
                    if(inside==null||element.RelativeTextOffset>inside.RelativeTextOffset)inside=element;}
                System.Windows.Media.TextFormatting.TextRunProperties mapped=inside==null?null:inside.TextRunProperties;
                if(mapped!=null&&Usable(mapped))return mapped;
            }
            int index=-1;for(int i=0;i<elements.Count;i++)if(Object.ReferenceEquals(elements[i],self)){index=i;break;}
            if(index>=0){
                for(int i=index-1;i>=0;i--){var found=TextProps(elements[i]);if(found!=null)return found;}
                for(int i=index+1;i<elements.Count;i++){var found=TextProps(elements[i]);if(found!=null)return found;}
                // No text on the line yet (an empty "# " heading): the hidden prefix carries the line's style too.
                for(int i=index-1;i>=0;i--){var p=elements[i].TextRunProperties;if(p!=null&&Usable(p))return p;}
            }
        }
        return global;
    }
    static System.Windows.Media.TextFormatting.TextRunProperties TextProps(VisualLineElement element){
        if(!(element is VisualLineText)||element.DocumentLength<=0)return null;
        System.Windows.Media.TextFormatting.TextRunProperties p=element.TextRunProperties;
        return p!=null&&Usable(p)?p:null;
    }
    static bool Usable(System.Windows.Media.TextFormatting.TextRunProperties p){return p.Typeface!=null&&p.FontRenderingEmSize>=4;}
    internal static bool Same(System.Windows.Media.TextFormatting.TextRunProperties p,Typeface face,double em,Brush brush){
        return p.FontRenderingEmSize==em&&Object.ReferenceEquals(p.ForegroundBrush,brush)&&p.Typeface.Equals(face);
    }
}
// The TextRun of ImeInlineElement: the same embedded object as FormattedTextRun, drawing the element's re-formatted line.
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
