using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
/* Body right-click menu (user 12-03): 잘라내기 / 복사 / 서식 없이 복사 / 붙여넣기 / 서식 없이 붙여넣기 / 모두 선택,
   plus 링크 over a selection while editing Markdown, and 코드 복사 first inside a fenced block. Reading view keeps the
   copy items and 모두 선택 only (nothing to paste into). The reading view, both edit views, 원문 and TXT all draw
   on the one SourceEditor, so one menu serves them all.
   Every item runs the method the 편집 menu item runs (Cut/Copy/CopyReadable/PasteClipboard/SelectAll), so the clipboard
   rules stay in their owners (HANDOFF: ClipboardRetry, never Clipboard.SetText). Nothing is created at startup: the
   menu is built on the first open and then reused; it is opened by hand (ContextMenuOpening is handled) the way the
   tab menu is, so one ContextMenu serves every tab's TextArea. */
public partial class MainWindow {
    internal static Action<string> LiveCodeCopyHook;
    ContextMenu bodyMenu;
    MenuItem bodyCodeCopy,bodyCut,bodyCopy,bodyCopyPlain,bodyPaste,bodyPastePlain,bodySelectAll,bodyLink;
    Separator bodySepCode,bodySepAll,bodySepPaste,bodySepLink;
    // The offset the last right press resolved to (-1: none) and whether it landed on a drawn picture outside the
    // selection; then the target of one open (editor, fenced block), released when the popup closes (Sol 12-03: a closed
    // tab's document must not stay reachable from the reused menu). bodyMenuOpens counts opens so a late release never
    // clears the next open's target.
    // bodyMenuPressAnchor: the same place while a composition is still landing (r5), so a late commit above it shifts it.
    int bodyMenuPressAt=-1;TextAnchor bodyMenuPressAnchor;TextDocument bodyMenuPressDocument;bool bodyMenuPressDrawn;int bodyMenuOpens;
    // Detaches the handlers a waiting DeferBodyPress holds (null when none); r5: they must not outlive a swapped document.
    // r6 (Neon L2): bodyPressOwner is the editor they hang on, so releasing another tab leaves them alone.
    Action bodyPressCleanup;SourceEditor bodyPressOwner;
    SourceEditor bodyMenuSource;TextDocument bodyCodeDocument;TextAnchor bodyCodeStart,bodyCodeEnd;
    void HookBodyMenu(ICSharpCode.AvalonEdit.Editing.TextArea area){
        if(area==null)return;
        area.PreviewMouseRightButtonDown-=BodyMenuPointer;
        area.PreviewMouseRightButtonDown+=BodyMenuPointer;
        area.ContextMenuOpening-=BodyMenuOpening;
        area.ContextMenuOpening+=BodyMenuOpening;
    }
    // A right press on the body: PreviewCommitComposition (window level) has already asked a live syllable to commit.
    bool PressOnBody(MouseButtonEventArgs e){
        var area=source==null?null:source.TextArea;
        var origin=e.OriginalSource as DependencyObject;
        if(area==null||origin==null)return false;
        return Object.ReferenceEquals(origin,area)||(origin is Visual&&area.IsAncestorOf(origin));
    }
    // A TextBox hosted in the text (an inline editor of a drawn block) keeps its own menu.
    static bool FromInlineTextBox(DependencyObject origin,DependencyObject area){
        for(int guard=0;origin!=null&&guard<64;guard++){
            if(Object.ReferenceEquals(origin,area))return false;
            if(origin is TextBoxBase)return true;
            origin=(origin is Visual)?VisualTreeHelper.GetParent(origin):LogicalTreeHelper.GetParent(origin);
        }
        return false;
    }
    void BodyMenuPointer(object sender,MouseButtonEventArgs e){
        bodyMenuPressAt=-1;bodyMenuPressAnchor=null;bodyMenuPressDocument=null;
        var area=source==null?null:source.TextArea;
        if(area==null||!Object.ReferenceEquals(sender,area)||source.Visibility!=Visibility.Visible)return;
        if(FromInlineTextBox(e.OriginalSource as DependencyObject,area))return;
        Point local;
        try{local=e.GetPosition(area.TextView);}catch(InvalidOperationException){return;}
        if(!BodyMenuPress(local))return;
        if(!area.IsKeyboardFocusWithin)area.Focus();
    }
    // The pointer half of the rule: a press outside the selection moves the caret there, a press inside it keeps the
    // selection. local is a TextView point. The hit-test is the one a left press uses (table cells first), minus the
    // task-box / link question, which belongs to the left button only.
    internal bool BodyMenuPress(Point local){
        bodyMenuPressAt=-1;bodyMenuPressAnchor=null;bodyMenuPressDocument=null;bodyMenuPressDrawn=false;
        var editor=source;
        if(editor==null||editor.Document==null||editor.Visibility!=Visibility.Visible)return false;
        int offset;
        if(!editor.BodyOffsetAt(local,out offset))return false;
        bodyMenuPressAt=offset;
        if(editor.ImeBusy||editor.ImeCompositionActive()){
            // r5: a commit landing before the menu opens shifts the pressed place (same rule as DeferBodyPress)
            var pressDocument=editor.Document;
            int pressCaret=Math.Max(0,Math.Min(editor.CaretIndex,pressDocument.TextLength));
            bodyMenuPressDocument=pressDocument;
            bodyMenuPressAnchor=pressDocument.CreateAnchor(Math.Max(0,Math.Min(offset,pressDocument.TextLength)));
            bodyMenuPressAnchor.MovementType=offset<pressCaret?AnchorMovementType.BeforeInsertion:AnchorMovementType.AfterInsertion;
        }
        // A commit still pending (the window's right-press handler began it) lands at the caret it began at, so the move
        // waits for it: an anchor keeps the pressed place across the committed text and the move is queued behind the
        // commit (FIFO, so ahead of a paste chosen from the menu this press opens). Review 2.6.1 r3.
        // The picture flag is read now, from the layout the press was made on (the commit can rewrap the line later), so
        // an open over a drawn block still offers no paste.
        if(editor.ImeBusy||editor.ImeCompositionActive()){
            bool keep=BodySelectionContains(local);
            bodyMenuPressDrawn=!keep&&BodyDrawnBlockAt(local);
            DeferBodyPress(editor,offset,keep,bodyMenuPressDrawn);
            return true;
        }
        bodyMenuPressDrawn=ApplyBodyPress(editor,local,offset);
        return true;
    }
    // The caret rule of a right press: true when the press is on a drawn picture outside the selection.
    bool ApplyBodyPress(SourceEditor editor,Point local,int offset){
        if(BodySelectionContains(local))return false;
        // A drawn picture opens as source once the caret enters it: a right press leaves it drawn and the caret where it
        // is. A selection elsewhere goes as with any press outside it (collapsed at the caret, which stays off the
        // picture), so no item can act on it; the open has no text place of its own either (PrepareBodyMenu).
        if(BodyDrawnBlockAt(local)){
            if(editor.SelectionLength>0)editor.Select(editor.CaretIndex,0);
            return true;
        }
        editor.Select(offset,0);
        return false;
    }
    // The press during a composition: the decision is taken now, on the layout the press was made on (keep the selection,
    // a drawn picture, or move the caret), and carried out once the composition has landed - the commit can rewrap lines,
    // so the old point is not hit-tested again (review 2.6.1 r4, Neon 3 / Sol 7). The anchor moves with the committed text
    // (BeforeInsertion for a place before the caret, AfterInsertion otherwise, as ArmPressCaret does). The move is dropped
    // when the anchor was deleted, the tab changed, or the user acted in between: another press or a key on the text
    // area, or 모두 선택 from the menu, bump bodyPressGeneration (handlers live only while the move waits).
    int bodyPressGeneration;
    void DeferBodyPress(SourceEditor editor,int offset,bool keep,bool drawn){
        var document=editor.Document;
        if(document==null)return;
        if(bodyPressCleanup!=null)bodyPressCleanup();
        int generation=++bodyPressGeneration;
        if(keep)return;
        int caret=Math.Max(0,Math.Min(editor.CaretIndex,document.TextLength));
        var anchor=document.CreateAnchor(Math.Max(0,Math.Min(offset,document.TextLength)));
        anchor.MovementType=offset<caret?AnchorMovementType.BeforeInsertion:AnchorMovementType.AfterInsertion;
        var area=editor.TextArea;
        // r5: every handler detaches itself on its first fire (the generation bump already cancels the move), and one
        // cleanup also detaches them when the parked callback never runs (the document was swapped: SourceEditor drops it).
        Action cleanup=null;
        MouseButtonEventHandler pressed=null;KeyEventHandler typed=null;EventHandler changed=null;
        bool detached=false;
        cleanup=delegate{
            if(detached)return;
            detached=true;
            area.PreviewMouseDown-=pressed;area.PreviewKeyDown-=typed;editor.DocumentChanged-=changed;
            if(Object.ReferenceEquals(bodyPressCleanup,cleanup)){bodyPressCleanup=null;bodyPressOwner=null;}
        };
        pressed=delegate{bodyPressGeneration++;cleanup();};
        typed=delegate(object sender,KeyEventArgs e){if(e.Key!=Key.ImeProcessed){bodyPressGeneration++;cleanup();}};
        changed=delegate{cleanup();};
        area.PreviewMouseDown+=pressed;area.PreviewKeyDown+=typed;editor.DocumentChanged+=changed;
        bodyPressCleanup=cleanup;bodyPressOwner=editor;
        editor.RunAfterComposition(delegate{
            cleanup();
            if(generation!=bodyPressGeneration)return;
            if(!Object.ReferenceEquals(source,editor)||!Object.ReferenceEquals(editor.Document,document)||anchor.IsDeleted||editor.Visibility!=Visibility.Visible)return;
            if(drawn){if(editor.SelectionLength>0)editor.Select(editor.CaretIndex,0);return;}
            editor.Select(Math.Max(0,Math.Min(anchor.Offset,document.TextLength)),0);
        });
    }
    // Whether the press is on the drawn selection (review 2.6.1 r2, Sol 1 / Neon 1). Decided from the rectangles the
    // selection layer paints, not from the offset the hit-test maps the point to: blank space right of a line's end (or
    // below the last line) maps to the line-end offset, which equals the selection end when the selection ends there, so an
    // offset test kept the selection for a press outside the highlight and Paste / Cut then acted on it. The rectangles are
    // the ones LiveTableSelectionLayer paints (stock BackgroundGeometryBuilder rectangles, per cell for rendered table
    // rows), in TextView coordinates (scroll already subtracted, as local is); a rectangle selection is one segment per
    // row, so each row counts alone. Only the visible visual lines are walked. The right half of the last selected glyph
    // is inside its rectangle; the small stub drawn after a line break the selection runs through is inside as well.
    bool BodySelectionContains(Point local){
        var editor=source;
        if(editor==null)return false;
        var selection=editor.TextArea.Selection;
        if(selection==null||selection.IsEmpty)return false;
        var view=editor.TextArea.TextView;
        try{
            view.EnsureVisualLines();
            foreach(List<Rect> group in LiveTableSelectionLayer.CollectSelectionRectGroups(view,selection))
                foreach(Rect rect in group)if(rect.Contains(local))return true;
        }catch(Exception){return false;}
        return false;
    }
    // Whether the press is on a picture that stands for its source and turns back into it when the caret enters: a
    // drawn Mermaid diagram, HTML table, display formula (one line or folded lines) or Live's whole-line [TOC] box. The
    // visual line under the press answers through the elements the session built for it (what is on screen now), one-
    // and multi-line blocks alike; nothing here parses text. An inline formula in prose and Basic's [TOC] box (drawn
    // after its marker text, which stays editable) are no such picture. The raw 원문 view and TXT draw none.
    bool BodyDrawnBlockAt(Point local){
        if(PlainText||!LivePreviewAttached)return false;
        var view=source.TextArea.TextView;
        ICSharpCode.AvalonEdit.Rendering.VisualLine visual;
        try{visual=view.GetVisualLineFromVisualTop(local.Y+view.ScrollOffset.Y);}catch(Exception){return false;}
        if(visual==null||visual.IsDisposed)return false;
        foreach(ICSharpCode.AvalonEdit.Rendering.VisualLineElement element in visual.Elements)if(BodyPictureElement(element))return true;
        return false;
    }
    static bool BodyPictureElement(ICSharpCode.AvalonEdit.Rendering.VisualLineElement element){
        if(element is MermaidElement||element is HtmlTableElement)return true;
        var math=element as MathElement;
        if(math!=null)return math.Display;
        var toc=element as MarkdownLivePreview.TocElement;
        return toc!=null&&toc.DocumentLength>0;
    }
    void BodyMenuOpening(object sender,ContextMenuEventArgs e){
        var area=source==null?null:source.TextArea;
        if(area==null||!Object.ReferenceEquals(sender,area)||source.Visibility!=Visibility.Visible)return;
        if(FromInlineTextBox(e.OriginalSource as DependencyObject,area))return;
        bool keyboard=e.CursorLeft<0;
        /* The popup takes the keyboard from the editor: a syllable still composing is committed first (the mouse path did it at the press; MenuKeyCommitComposition covers F10 but not the menu key). */
        if(keyboard)CommitCompositionForMenu("body menu key");
        ContextMenu menu=BodyMenuForOpen(keyboard);
        if(menu==null)return;
        e.Handled=true;
        ShowBodyMenu(menu,keyboard);
    }
    // keyboard (Shift+F10 / menu key): the caret never moves and the fence is looked up at the caret.
    internal ContextMenu BodyMenuForOpen(bool keyboard){
        var editor=source;
        if(editor==null||editor.Document==null)return null;
        int at=-1;bool drawn=false;
        if(keyboard)at=editor.CaretIndex;
        else{
            at=bodyMenuPressAt;
            // r5: a press made during a composition follows the committed text; a deleted place counts as unseen
            if(bodyMenuPressAnchor!=null)at=bodyMenuPressAnchor.IsDeleted||!Object.ReferenceEquals(bodyMenuPressDocument,editor.Document)?-1:bodyMenuPressAnchor.Offset;
            drawn=at>=0&&bodyMenuPressDrawn;
            if(at<0){
                // the press was not seen (focus came from elsewhere): read the pointer where it is now
                try{
                    Point pointer=Mouse.GetPosition(editor.TextArea.TextView);
                    if(!editor.BodyOffsetAt(pointer,out at))at=-1;
                    else drawn=!BodySelectionContains(pointer)&&BodyDrawnBlockAt(pointer);
                }catch(Exception){at=-1;drawn=false;}
            }
            if(at<0)at=editor.CaretIndex;
        }
        bodyMenuPressAt=-1;bodyMenuPressAnchor=null;bodyMenuPressDocument=null;bodyMenuPressDrawn=false;
        return PrepareBodyMenu(at,drawn);
    }
    void ShowBodyMenu(ContextMenu menu,bool keyboard){
        menu.FontFamily=FontFamily;
        menu.PlacementTarget=source;
        if(keyboard){
            Rect rect=source.GetRectFromCharacterIndex(source.CaretIndex);
            if(rect.IsEmpty)rect=new Rect(0,0,0,0);
            menu.PlacementRectangle=rect;menu.Placement=PlacementMode.Bottom;
        }else{
            menu.PlacementRectangle=Rect.Empty;menu.Placement=PlacementMode.MousePoint;
        }
        menu.IsOpen=true;
    }
    MenuItem BodyItem(string key,string gesture,Action click){
        var item=new MenuItem {Header=T(key),Tag=key,InputGestureText=gesture};
        item.Click+=delegate{if(item.IsEnabled&&bodyMenuSource!=null&&Object.ReferenceEquals(bodyMenuSource,source))click();};
        bodyMenu.Items.Add(item);
        return item;
    }
    Separator BodySeparator(){var separator=new Separator();bodyMenu.Items.Add(separator);return separator;}
    // Built on the first open only. The items call what the 편집 menu calls (Editor.cs): 모두 선택 source.SelectAll,
    // 복사 source.Copy, 서식 없이 복사 CopyReadable, 잘라내기 source.Cut (editing only), 붙여넣기 PasteClipboard(false),
    // 서식 없이 붙여넣기 PasteClipboard(true). 링크 is the ribbon / Ctrl+K path.
    void BuildBodyMenu(){
        if(bodyMenu!=null)return;
        bodyMenu=new ContextMenu();
        bodyMenu.Closed+=BodyMenuClosed;
        bodyCodeCopy=BodyItem("코드 복사","",delegate{CopyBodyCode();});
        bodySepCode=BodySeparator();
        // 12-03 user test ("우클릭 메뉴 순서 파일 메뉴 순서랑 맞춰", then "모두 선택 -- 복사 서식 잘라 -- 붙여 서식"): the 편집 menu order
        // (Editor.cs) in three groups. The paste separator goes with the paste items (editing only), so reading shows no stray line.
        bodySelectAll=BodyItem("모두 선택","Ctrl+A",delegate{bodyPressGeneration++;source.SelectAll();});
        bodySepAll=BodySeparator();
        bodyCopy=BodyItem("복사","Ctrl+C",delegate{source.Copy();});
        bodyCopyPlain=BodyItem("서식 없이 복사","Ctrl+Shift+C",delegate{CopyReadable();});
        bodyCut=BodyItem("잘라내기","Ctrl+X",delegate{if(editing)source.Cut();});
        bodySepPaste=BodySeparator();
        bodyPaste=BodyItem("붙여넣기","Ctrl+V",delegate{PasteClipboard(false);});
        bodyPastePlain=BodyItem("서식 없이 붙여넣기","Ctrl+Shift+V",delegate{PasteClipboard(true);});
        bodySepLink=BodySeparator();
        bodyLink=BodyItem("링크","Ctrl+K",delegate{RunAfterCompositionOrNow(InsertLink);});
    }
    // The popup closed: drop what this open pointed at, so the reused menu holds no tab's editor or document. An item's
    // Click is raised after the menu has hidden (MenuItem queues it at Render priority), so the release waits below
    // that; an open in between (the count moved, or the menu is up again) keeps its own target.
    void BodyMenuClosed(object sender,RoutedEventArgs e){
        int open=bodyMenuOpens;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{ReleaseBodyMenuTarget(open);}));
    }
    void ReleaseBodyMenuTarget(int open){
        if(bodyMenu==null||bodyMenu.IsOpen||open!=bodyMenuOpens)return;
        ClearBodyMenuReferences(null);
    }
    // The one release: the editor, the fenced block's document and the placement target. closing: the editor of a tab or
    // window going away (only its own references go), null for all. The host calls it where a surface is released.
    internal void ClearBodyMenuReferences(SourceEditor closing){
        // a waiting right-press move of a closing tab: detach its handlers (the menu's own release, closing null, leaves
        // it: the move is still wanted once the composition lands)
        if(closing!=null&&bodyPressCleanup!=null&&Object.ReferenceEquals(closing,bodyPressOwner))bodyPressCleanup();
        // r6 (Neon L2): a press anchor of the closing tab goes even when no menu opened on it
        if(closing!=null&&bodyMenuPressDocument!=null&&Object.ReferenceEquals(closing.Document,bodyMenuPressDocument)){bodyMenuPressAnchor=null;bodyMenuPressDocument=null;}
        if(closing!=null&&!Object.ReferenceEquals(closing,bodyMenuSource)&&(bodyMenu==null||!Object.ReferenceEquals(closing,bodyMenu.PlacementTarget))&&(bodyCodeDocument==null||!Object.ReferenceEquals(closing.Document,bodyCodeDocument)))return;
        bodyMenuSource=null;bodyCodeDocument=null;bodyCodeStart=bodyCodeEnd=null;bodyMenuPressAnchor=null;bodyMenuPressDocument=null;
        if(bodyMenu!=null){if(bodyMenu.IsOpen)bodyMenu.IsOpen=false;bodyMenu.PlacementTarget=null;}
    }
    static Visibility BodyShown(bool shown){return shown?Visibility.Visible:Visibility.Collapsed;}
    internal ContextMenu PrepareBodyMenu(int offset){return PrepareBodyMenu(offset,false);}
    // Refreshes the one menu for the surface it is about to open on: headers in the current language (Localization's pass
    // never reaches a menu outside the window tree), visibility by mode, enabled state by selection. offset is the document
    // position the 코드 복사 lookup uses. The clipboard is never read here (a locked clipboard would stall the open), so
    // the paste items stay enabled whenever pasting is possible at all.
    // onPicture: a right press on a drawn picture outside the selection (BodyMenuPress). The caret and selection stayed
    // where they were, somewhere unrelated to the press, so nothing that acts on them is offered for this open: cut,
    // copy, link (the selection) and paste (it would replace that selection or land at that caret). 코드 복사 (the
    // fence under the press) and 모두 선택 stay.
    internal ContextMenu PrepareBodyMenu(int offset,bool onPicture){
        BuildBodyMenu();
        bodyMenuOpens++;
        var editor=source;bodyMenuSource=editor;
        foreach(object entry in bodyMenu.Items){var item=entry as MenuItem;if(item!=null&&item.Tag is string)item.Header=T((string)item.Tag);}
        bool edit=editing,busy=documentOperationBusy,place=!onPicture;
        // Selection.Length, not SelectionLength: a zero-width multi-row rectangle has a positive surrounding
        // segment but selects nothing (Neon r3 #2).
        bool selected=place&&editor!=null&&editor.TextArea.Selection!=null&&editor.TextArea.Selection.Length>0;
        int start,end;
        int code=LiveCodeRange(offset,out start,out end);
        // Anchors, not offsets (r4 #3): text inserted above the block after the menu opened (a late IME commit) moves them
        // with the block. Text typed exactly at an edge belongs to the body (FencedBlockContent: start is column 0 of the first body line, end
        // the end of the last body line before its break): the start stays before it, the end moves after it (r5).
        bodyCodeDocument=code==2?editor.Document:null;bodyCodeStart=bodyCodeEnd=null;
        if(code==2){
            bodyCodeStart=editor.Document.CreateAnchor(start);bodyCodeStart.MovementType=AnchorMovementType.BeforeInsertion;
            bodyCodeEnd=editor.Document.CreateAnchor(end);bodyCodeEnd.MovementType=AnchorMovementType.AfterInsertion;
        }
        bodyCodeCopy.Visibility=BodyShown(code!=0);bodySepCode.Visibility=BodyShown(code!=0);
        bodyCodeCopy.IsEnabled=code==2;
        bodyCut.Visibility=BodyShown(edit);bodyCut.IsEnabled=edit&&!busy&&selected;
        bodyCopy.IsEnabled=selected;bodyCopyPlain.IsEnabled=selected;
        bodySepPaste.Visibility=BodyShown(edit);
        bodyPaste.Visibility=BodyShown(edit);bodyPaste.IsEnabled=edit&&!busy&&place;
        bodyPastePlain.Visibility=BodyShown(edit);bodyPastePlain.IsEnabled=edit&&!busy&&place;
        bodySelectAll.IsEnabled=editor!=null&&editor.Document!=null;
        bool link=!PlainText&&edit&&selected;
        bodySepLink.Visibility=BodyShown(link);bodyLink.Visibility=BodyShown(link);bodyLink.IsEnabled=link&&!busy&&!LinkRejectsSelection();
        return bodyMenu;
    }
    // The fenced block holding offset, through MarkdownLivePreview.FencedBlockContent (one owner of the fence rules, raw
    // 원문 view included). 0: not in a fence (TXT never is), 1: a fence with an empty body, 2: start/end of the body.
    int LiveCodeRange(int offset,out int start,out int end){
        start=end=-1;
        var editor=source;
        if(editor==null||editor.Document==null||PlainText)return 0;
        var document=editor.Document;
        if(offset<0||offset>document.TextLength)return 0;
        DocumentLine line=document.GetLineByOffset(offset);
        if(MarkdownLivePreview.FencedBlockContent(document,line,out start,out end)&&end>start){
            // a body of blank lines only has nothing to copy: the same disabled item as an empty fence
            for(int at=start;at<end;at++){char c=document.GetCharAt(at);if(c!='\r'&&c!='\n')return 2;}
            start=end=-1;
            return 1;
        }
        start=end=-1;
        DocumentLine opener,closer;char fenceChar;int fenceLength;
        MarkdownLivePreview.FenceStatus status=MarkdownLivePreview.TryFencePair(document,line,MarkdownLivePreview.CommandBlockScanLimit,out opener,out fenceChar,out fenceLength,out closer);
        return status==MarkdownLivePreview.FenceStatus.Closed||status==MarkdownLivePreview.FenceStatus.Unclosed?1:0;
    }
    // The text 코드 복사 copies: the lines between the fences with trailing line breaks dropped (the basic view's own
    // copy, CodeHighlight.cs). null: not in a fence, "": a fence with nothing in it.
    internal string LiveCodeBodyAt(int offset){
        int start,end;
        int code=LiveCodeRange(offset,out start,out end);
        if(code==0)return null;
        if(code==1)return "";
        return source.Document.GetText(start,end-start).TrimEnd('\r','\n');
    }
    void CopyBodyCode(){
        var document=source==null?null:source.Document;
        var startAnchor=bodyCodeStart;var endAnchor=bodyCodeEnd;
        if(document==null||!Object.ReferenceEquals(document,bodyCodeDocument)||startAnchor==null||endAnchor==null||startAnchor.IsDeleted||endAnchor.IsDeleted)return;
        int from=startAnchor.Offset,to=endAnchor.Offset;
        if(from<0||to<=from||to>document.TextLength)return;
        string text=document.GetText(from,to-from);
        // the block is used once per open
        bodyCodeDocument=null;bodyCodeStart=bodyCodeEnd=null;
        CopyLiveCode(text.TrimEnd('\r','\n'));
    }
    // Probes capture the text instead of writing the user's clipboard (the same rule as Markdown.LinkOpener).
    void CopyLiveCode(string text){
        if(String.IsNullOrEmpty(text))return;
        Action<string> hook=LiveCodeCopyHook;
        if(hook!=null){hook(text);return;}
        // a clipboard another process holds must not throw out of a menu click
        if(!ClipboardRetry.TrySetText(text))ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
    }
}
}
