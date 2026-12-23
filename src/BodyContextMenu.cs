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
public partial class MainWindow {
#if PROBES
    internal static Action<string> LiveCodeCopyHook;
#endif
    ContextMenu bodyMenu;
    MenuItem bodyCodeCopy,bodyCut,bodyCopy,bodyCopyPlain,bodyPaste,bodyPastePlain,bodySelectAll,bodyLink;
    MenuItem bodyTableColumnLeft,bodyTableColumnRight,bodyTableRowUp,bodyTableRowDown,bodySortUp,bodySortDown,bodyUnique,bodyCompare;
    Separator bodySepCode,bodySepAll,bodySepPaste,bodySepCompare,bodySepLink,bodySepLines,bodySepTable;
    int bodyMenuPressAt=-1;TextAnchor bodyMenuPressAnchor;TextDocument bodyMenuPressDocument;bool bodyMenuPressDrawn;int bodyMenuOpens;
    Action bodyPressCleanup;SourceEditor bodyPressOwner;
    SourceEditor bodyMenuSource;TextDocument bodyCodeDocument,bodyTableDocument;TextAnchor bodyCodeStart,bodyCodeEnd,bodyTableAnchor;
    void HookBodyMenu(ICSharpCode.AvalonEdit.Editing.TextArea area){
        if(area==null)return;
        area.PreviewMouseRightButtonDown-=BodyMenuPointer;
        area.PreviewMouseRightButtonDown+=BodyMenuPointer;
        area.ContextMenuOpening-=BodyMenuOpening;
        area.ContextMenuOpening+=BodyMenuOpening;
    }
    bool PressOnBody(MouseButtonEventArgs e){
        var area=source==null?null:source.TextArea;
        var origin=e.OriginalSource as DependencyObject;
        if(area==null||origin==null)return false;
        return Object.ReferenceEquals(origin,area)||(origin is Visual&&area.IsAncestorOf(origin));
    }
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
    internal bool BodyMenuPress(Point local){
        bodyMenuPressAt=-1;bodyMenuPressAnchor=null;bodyMenuPressDocument=null;bodyMenuPressDrawn=false;
        var editor=source;
        if(editor==null||editor.Document==null||editor.Visibility!=Visibility.Visible)return false;
        int offset;
        if(!editor.BodyOffsetAt(local,out offset))return false;
        bodyMenuPressAt=offset;
        if(editor.OwnsActiveComposition){
            var pressDocument=editor.Document;
            int pressCaret=Math.Max(0,Math.Min(editor.CaretIndex,pressDocument.TextLength));
            bodyMenuPressDocument=pressDocument;
            bodyMenuPressAnchor=pressDocument.CreateAnchor(Math.Max(0,Math.Min(offset,pressDocument.TextLength)));
            bodyMenuPressAnchor.MovementType=offset<pressCaret?AnchorMovementType.BeforeInsertion:AnchorMovementType.AfterInsertion;
        }
        if(EditorOwnsComposition()){
            bool keep=BodySelectionContains(local);
            bodyMenuPressDrawn=!keep&&BodyDrawnBlockAt(local);
            DeferBodyPress(editor,offset,keep,bodyMenuPressDrawn);
            return true;
        }
        bodyMenuPressDrawn=ApplyBodyPress(editor,local,offset);
        return true;
    }
    bool ApplyBodyPress(SourceEditor editor,Point local,int offset){
        if(BodySelectionContains(local))return false;
        if(BodyDrawnBlockAt(local)){
            if(editor.SelectionLength>0)editor.Select(editor.CaretIndex,0);
            return true;
        }
        editor.Select(offset,0);
        return false;
    }
    // IME commit can rewrap the text, so never hit-test the original pointer coordinates after commit.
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
        RunAfterEditorComposition("body press",delegate{
            cleanup();
            if(generation!=bodyPressGeneration)return;
            if(!Object.ReferenceEquals(source,editor)||!Object.ReferenceEquals(editor.Document,document)||anchor.IsDeleted||editor.Visibility!=Visibility.Visible)return;
            if(drawn){if(editor.SelectionLength>0)editor.Select(editor.CaretIndex,0);return;}
            editor.Select(Math.Max(0,Math.Min(anchor.Offset,document.TextLength)),0);
        },captureCommitTarget:false);
    }
    // AvalonEdit can map whitespace outside the painted selection to a selected offset; hit-test the painted rectangles.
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
        return toc!=null&&toc.WholeLine;
    }
    void BodyMenuOpening(object sender,ContextMenuEventArgs e){
        var area=source==null?null:source.TextArea;
        if(area==null||!Object.ReferenceEquals(sender,area)||source.Visibility!=Visibility.Visible)return;
        if(FromInlineTextBox(e.OriginalSource as DependencyObject,area))return;
        bool keyboard=e.CursorLeft<0;
        /* WPF can route a late IME result to the popup after it takes keyboard focus. */
        if(keyboard)CommitCompositionForMenu("body menu key");
        ContextMenu menu=BodyMenuForOpen(keyboard);
        if(menu==null)return;
        e.Handled=true;
        ShowBodyMenu(menu,keyboard);
    }
    internal ContextMenu BodyMenuForOpen(bool keyboard){
        var editor=source;
        if(editor==null||editor.Document==null)return null;
        int at=-1;bool drawn=false;
        if(keyboard)at=editor.CaretIndex;
        else{
            at=bodyMenuPressAt;
            if(bodyMenuPressAnchor!=null)at=bodyMenuPressAnchor.IsDeleted||!Object.ReferenceEquals(bodyMenuPressDocument,editor.Document)?-1:bodyMenuPressAnchor.Offset;
            drawn=at>=0&&bodyMenuPressDrawn;
            if(at<0){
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
    MenuItem BodyItem(string key,string commandId,Action click){
        var item=new MenuItem {Header=T(key),Tag=key};
        BindShortcutMenu(item,commandId);
        item.Click+=delegate{if(item.IsEnabled&&bodyMenuSource!=null&&Object.ReferenceEquals(bodyMenuSource,source))click();};
        bodyMenu.Items.Add(item);
        return item;
    }
    Separator BodySeparator(){var separator=new Separator();bodyMenu.Items.Add(separator);return separator;}
    void BuildBodyMenu(){
        if(bodyMenu!=null)return;
        bodyMenu=new ContextMenu();
        bodyMenu.Closed+=BodyMenuClosed;
        bodyCodeCopy=BodyItem("코드 복사","",delegate{CopyBodyCode();});
        bodySepCode=BodySeparator();
        bodySelectAll=BodyItem("모두 선택","edit.selectAll",delegate{bodyPressGeneration++;SelectAllFromMenu();});
        bodySepAll=BodySeparator();
        bodyCopy=BodyItem("복사","edit.copy",CopyFromMenu);
        bodyCopyPlain=BodyItem("서식 없이 복사","edit.copyPlain",CopyPlainFromMenu);
        bodyCut=BodyItem("잘라내기","edit.cut",CutFromMenu);
        bodySepPaste=BodySeparator();
        bodyPaste=BodyItem("붙여넣기","edit.paste",delegate{PasteClipboard(false);});
        bodyPastePlain=BodyItem("서식 없이 붙여넣기","edit.pastePlain",delegate{PasteClipboard(true);});
        bodySepCompare=BodySeparator();
        bodyCompare=BodyItem("클립보드와 문서비교","",CompareWithClipboardFromMenu);
        bodySepLink=BodySeparator();
        bodyLink=BodyItem("링크","format.link",delegate{RunAfterCompositionOrNow(InsertLink);});
        bodySepLines=BodySeparator();
        bodySortUp=BodyItem("줄 오름차순 정렬","edit.sortLinesAscending",delegate{SortSelectedLines(false);});
        bodySortDown=BodyItem("줄 내림차순 정렬","edit.sortLinesDescending",delegate{SortSelectedLines(true);});
        bodyUnique=BodyItem("중복된 줄 지우기","edit.removeDuplicateLines",RemoveDuplicateLines);
        bodySepTable=BodySeparator();
        bodyTableColumnLeft=BodyItem("열 왼쪽으로 이동","table.moveColumnLeft",delegate{RunBodyTableMove(0);});
        bodyTableColumnRight=BodyItem("열 오른쪽으로 이동","table.moveColumnRight",delegate{RunBodyTableMove(1);});
        bodyTableRowUp=BodyItem("행 위로 이동","table.moveRowUp",delegate{RunBodyTableMove(2);});
        bodyTableRowDown=BodyItem("행 아래로 이동","table.moveRowDown",delegate{RunBodyTableMove(3);});
    }
    void BodyMenuClosed(object sender,RoutedEventArgs e){
        int open=bodyMenuOpens;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{ReleaseBodyMenuTarget(open);}));
    }
    void ReleaseBodyMenuTarget(int open){
        if(bodyMenu==null||bodyMenu.IsOpen||open!=bodyMenuOpens)return;
        ClearBodyMenuReferences(null);
    }
    internal void ClearBodyMenuReferences(SourceEditor closing){
        if(closing!=null&&bodyPressCleanup!=null&&Object.ReferenceEquals(closing,bodyPressOwner))bodyPressCleanup();
        if(closing!=null&&bodyMenuPressDocument!=null&&Object.ReferenceEquals(closing.Document,bodyMenuPressDocument)){bodyMenuPressAnchor=null;bodyMenuPressDocument=null;}
        if(closing!=null&&!Object.ReferenceEquals(closing,bodyMenuSource)&&(bodyMenu==null||!Object.ReferenceEquals(closing,bodyMenu.PlacementTarget))&&(bodyCodeDocument==null||!Object.ReferenceEquals(closing.Document,bodyCodeDocument))&&(bodyTableDocument==null||!Object.ReferenceEquals(closing.Document,bodyTableDocument)))return;
        bodyMenuSource=null;bodyCodeDocument=null;bodyCodeStart=bodyCodeEnd=null;bodyTableDocument=null;bodyTableAnchor=null;bodyMenuPressAnchor=null;bodyMenuPressDocument=null;
        if(bodyMenu!=null){if(bodyMenu.IsOpen)bodyMenu.IsOpen=false;bodyMenu.PlacementTarget=null;}
    }
    static Visibility BodyShown(bool shown){return shown?Visibility.Visible:Visibility.Collapsed;}
    internal ContextMenu PrepareBodyMenu(int offset){return PrepareBodyMenu(offset,false);}
    internal ContextMenu PrepareBodyMenu(int offset,bool onPicture){
        BuildBodyMenu();
        bodyMenuOpens++;
        var editor=source;bodyMenuSource=editor;
        foreach(object entry in bodyMenu.Items){var item=entry as MenuItem;if(item!=null&&item.Tag is string)item.Header=T((string)item.Tag);}
        bool edit=editing,busy=DocumentActionBlocked,place=!onPicture;
        bool selected=place&&editor!=null&&editor.TextArea.Selection!=null&&editor.TextArea.Selection.Length>0;
        int start,end;
        int code=LiveCodeRange(offset,out start,out end);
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
        bodyCompare.IsEnabled=editor!=null&&editor.Document!=null&&!busy;
        bool link=!PlainText&&edit&&selected;
        bodySepLink.Visibility=BodyShown(link);bodyLink.Visibility=BodyShown(link);bodyLink.IsEnabled=link&&!busy&&!LinkRejectsSelection();
        bool lines=place&&CanEditSelectedLines();
        bodySepLines.Visibility=BodyShown(lines);bodySortUp.Visibility=BodyShown(lines);bodySortDown.Visibility=BodyShown(lines);bodyUnique.Visibility=BodyShown(lines);
        bool canColLeft=false,canColRight=false,canRowUp=false,canRowDown=false;
        bool tableMenu=!PlainText&&edit&&place&&editor!=null&&editor.Document!=null&&LiveTableAt(offset)&&MarkdownTableCommands.CanMoveTableAxis(editor.Document,offset,out canColLeft,out canColRight,out canRowUp,out canRowDown);
        bodyTableDocument=tableMenu?editor.Document:null;bodyTableAnchor=null;
        if(tableMenu){
            int clamped=Math.Max(0,Math.Min(offset,editor.Document.TextLength));
            int caret=Math.Max(0,Math.Min(editor.CaretIndex,editor.Document.TextLength));
            bodyTableAnchor=editor.Document.CreateAnchor(clamped);
            bodyTableAnchor.MovementType=clamped<caret?AnchorMovementType.BeforeInsertion:AnchorMovementType.AfterInsertion;
        }
        bool tableAllow=tableMenu&&!busy&&!MultiRowRectangle();
        bodySepTable.Visibility=BodyShown(tableMenu);
        bodyTableColumnLeft.Visibility=BodyShown(tableMenu);bodyTableColumnLeft.IsEnabled=tableAllow&&canColLeft;
        bodyTableColumnRight.Visibility=BodyShown(tableMenu);bodyTableColumnRight.IsEnabled=tableAllow&&canColRight;
        bodyTableRowUp.Visibility=BodyShown(tableMenu);bodyTableRowUp.IsEnabled=tableAllow&&canRowUp;
        bodyTableRowDown.Visibility=BodyShown(tableMenu);bodyTableRowDown.IsEnabled=tableAllow&&canRowDown;
        ApplyMenuSkin(bodyMenu);
        return bodyMenu;
    }
    void RunBodyTableMove(int axisAction){
        var owner=source;
        var document=bodyTableDocument;
        var anchor=bodyTableAnchor;
        bodyTableDocument=null;bodyTableAnchor=null;
        if(owner==null||document==null||anchor==null||!Object.ReferenceEquals(owner.Document,document)||!LiveFormat||MultiRowRectangle())return;
        try{owner.RunAfterComposition(delegate{
            if(!LiveFormat||!Object.ReferenceEquals(owner,source)||!Object.ReferenceEquals(document,source.Document)||anchor.IsDeleted||MultiRowRectangle())return;
            int target=Math.Max(0,Math.Min(anchor.Offset,document.TextLength));
            if(!LiveTableAt(target)||DocumentActionBlocked||!LiveTableCommandReady(target))return;
            ExecuteLiveCommandCore(document,source.SelectionStart,source.SelectionLength,delegate(TextDocument d,int s,int l){
                return TableMoveCommand(d,target,axisAction);
            });
            UpdateTableTools();
        });}catch(Exception ex){ReportCommandFailure(ex);}
    }
    int LiveCodeRange(int offset,out int start,out int end){
        start=end=-1;
        var editor=source;
        if(editor==null||editor.Document==null||PlainText)return 0;
        var document=editor.Document;
        if(offset<0||offset>document.TextLength)return 0;
        DocumentLine line=document.GetLineByOffset(offset);
        if(MarkdownLivePreview.FencedBlockContent(document,line,out start,out end)&&end>start){
            if(!MarkdownLivePreview.FenceBodyEmpty(document,start,end))return 2;
            start=end=-1;
            return 1;
        }
        start=end=-1;
        DocumentLine opener,closer;char fenceChar;int fenceLength;
        MarkdownLivePreview.FenceStatus status=MarkdownLivePreview.TryFencePair(document,line,MarkdownLivePreview.CommandBlockScanLimit,out opener,out fenceChar,out fenceLength,out closer);
        return status==MarkdownLivePreview.FenceStatus.Closed||status==MarkdownLivePreview.FenceStatus.Unclosed?1:0;
    }
    internal string LiveCodeBodyAt(int offset){
        int start,end;
        int code=LiveCodeRange(offset,out start,out end);
        if(code==0)return null;
        if(code==1)return "";
        return MarkdownLivePreview.FenceBodyText(source.Document,start,end);
    }
    void CopyBodyCode(){
        var document=source==null?null:source.Document;
        var startAnchor=bodyCodeStart;var endAnchor=bodyCodeEnd;
        if(document==null||!Object.ReferenceEquals(document,bodyCodeDocument)||startAnchor==null||endAnchor==null||startAnchor.IsDeleted||endAnchor.IsDeleted)return;
        int from=startAnchor.Offset,to=endAnchor.Offset;
        if(from<0||to<=from||to>document.TextLength)return;
        if(livePreview!=null&&!livePreview.ResolveEditThrough(to,MarkdownLivePreview.CommandBlockScanLimit))return;
        string text=MarkdownLivePreview.FenceBodyText(document,from,to);
        bodyCodeDocument=null;bodyCodeStart=bodyCodeEnd=null;
        if(text==null)return;
        CopyLiveCode(text);
    }
    void CopyLiveCode(string text){
        if(String.IsNullOrEmpty(text))return;
#if PROBES
        Action<string> hook=LiveCodeCopyHook;
        if(hook!=null){hook(text);return;}
#endif
        if(!ClipboardRetry.TrySetText(text))ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
    }
}
}
