using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
namespace MDNote {public partial class MainWindow {
    static bool FieldOwnsFunctionKey(IInputElement focused){return focused is TextBoxBase||focused is ComboBox||focused is ComboBoxItem;}
    static bool FieldOwnsShortcut(ShortcutCommand command,ModifierKeys modifiers,Key key){
        return command.Scope!=ShortcutScope.Window||modifiers==ModifierKeys.None&&key>=Key.F1&&key<=Key.F24;
    }
#if PROBES
    internal static Func<IInputElement> FunctionKeyFocus;
#endif
    bool shortcutAltRelease,shortcutF10Release,toolbarAltPending;
    void TrackToolbarAlt(object sender,KeyEventArgs e){
        Key key=ShortcutGesture.EventKey(e,captureIme:false);
        if((key==Key.LeftAlt||key==Key.RightAlt)&&e.IsRepeat)return;
        toolbarAltPending=!e.Handled&&key==Key.LeftAlt&&CommandModifiers()==ModifierKeys.Alt&&
            EditorOwnsKeyboard()&&!MenuOwnsFocus()&&!CompositionOwnsStore()&&!ImmersionPopupOpen()&&!IsDocumentDialogOpen;
    }
    [DllImport("user32.dll",ExactSpelling=true)]static extern bool GetKeyboardState([Out] byte[] state);
    [DllImport("user32.dll",ExactSpelling=true)]static extern uint MapVirtualKeyExW(uint code,uint mapType,IntPtr layout);
    [DllImport("user32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int ToUnicodeEx(uint key,uint scanCode,byte[] state,[Out] StringBuilder text,int capacity,uint flags,IntPtr layout);
    internal static bool CtrlAltProducesText(Key key,ModifierKeys modifiers){
        const ModifierKeys ctrlAlt=ModifierKeys.Control|ModifierKeys.Alt;
        if((modifiers&ctrlAlt)!=ctrlAlt||(modifiers&ModifierKeys.Windows)!=0)return false;
        uint vk=(uint)KeyInterop.VirtualKeyFromKey(key);if(vk==0)return false;
        var state=new byte[256];if(!GetKeyboardState(state))return false;
        IntPtr layout=System.Windows.Forms.InputLanguage.CurrentInputLanguage.Handle;
        var text=new StringBuilder(8);
        // Bit 2 (Windows 10 1607+) keeps the probe from consuming or arming a dead key.
        int count=ToUnicodeEx(vk,MapVirtualKeyExW(vk,0,layout),state,text,text.Capacity,4,layout);
        if(count<0)return true;
        for(int i=0;i<count&&i<text.Length;i++)if(!Char.IsControl(text[i]))return true;
        return false;
    }
    internal bool DispatchShortcut(KeyEventArgs e,ModifierKeys modifiers){
        if(e.Handled)return false;
        Key key=ShortcutGesture.EventKey(e,captureIme:false);
        string id;
        if(key==Key.None||(modifiers&(ModifierKeys.Control|ModifierKeys.Alt))==0&&(key<Key.F1||key>Key.F24)||
           !ShortcutStore.TryGetCommand(modifiers,key,out id))return false;
        var command=ShortcutCatalog.Find(id);
        if(command.Scope==ShortcutScope.Native||id=="edit.copy"||id=="edit.cut"||id=="edit.selectAll")return false;
        if(CtrlAltProducesText(key,modifiers))return false;
#if PROBES
        var focused=FunctionKeyFocus!=null?FunctionKeyFocus():Keyboard.FocusedElement;
#else
        var focused=Keyboard.FocusedElement;
#endif
        bool inField=FieldOwnsFunctionKey(focused);
        if(inField&&FieldOwnsShortcut(command,modifiers,key))return false;
        if(command.Scope!=ShortcutScope.Window&&(focused is TreeView||focused is TreeViewItem||
            outlineHost!=null&&outlineHost.IsKeyboardFocusWithin))return false;
        if(ImmersionPopupOpen()||MenuOwnsFocus()||IsDocumentDialogOpen)return false;
        bool lineCommand=id=="edit.moveLineUp"||id=="edit.moveLineDown"||id=="edit.duplicateLineUp"||id=="edit.duplicateLineDown"||
            id=="edit.sortLinesAscending"||id=="edit.sortLinesDescending"||id=="edit.removeDuplicateLines";
        if(lineCommand&&!EditorOwnsKeyboard()&&focused!=null)return false;
        bool tableLevel=id=="table.indent"||id=="table.outdent";
        bool defer=MustQueueEditorAction();
        if(tableLevel&&(!LiveFormat||!defer&&!TableLevelShortcutAtCaret()))return false;
        if(inField&&FindFieldOwnsEscape(Key.Escape,focused))return false;
        e.Handled=true;
        if((modifiers&ModifierKeys.Alt)!=0)shortcutAltRelease=true;
        if(key==Key.F10&&modifiers==ModifierKeys.None)shortcutF10Release=true;
        if(!(defer&&tableLevel)&&!ShortcutAvailable(command))return true;
        bool capturesNow=id=="edit.paste"||id=="edit.pastePlain"||id=="edit.dateTime"||
            id=="format.link"||id=="format.image"||id=="table.insert"||
            id=="tabs.next"||id=="tabs.previous"||id=="file.save"||id=="file.saveAs";
        if(defer&&!capturesNow){
            bool modal=id=="file.open"||id=="file.openEncoding"||id=="file.print"||id=="file.compare"||
                id=="edit.goToLine"||id=="view.chooseFont"||id=="view.chooseDefaultColor";
            int? intent=modal?(int?)tabSelectionIntent:null;
            CommitCompositionForKeyboardCommand();
            RunAfterEditorComposition("shortcut",delegate{
                if(!CompositionOwnsStore()&&ShortcutAvailable(command)&&(!tableLevel||TableLevelShortcutAtCaret()))ExecuteShortcut(id);
            },expectedTabIntent:intent);
        }else if(!ExecuteShortcut(id)&&(modifiers&ModifierKeys.Alt)==0)e.Handled=false;
        return e.Handled;
    }
    bool TableLevelShortcutAtCaret(){return LiveFormat&&MarkdownStructuralInput.TableAtCaret(source.Document,source.CaretIndex);}
    void ShortcutKeyUp(object sender,KeyEventArgs e){
        Key key=ShortcutGesture.EventKey(e,captureIme:false);
        if(key==Key.LeftAlt||key==Key.RightAlt){
            ModifierKeys modifiers=CommandModifiers();
            bool enter=toolbarAltPending&&key==Key.LeftAlt&&modifiers==ModifierKeys.None;
            toolbarAltPending=false;
            if(shortcutAltRelease){e.Handled=true;if((modifiers&ModifierKeys.Alt)==0)shortcutAltRelease=false;}
            else if(!e.Handled){
                if(enter&&TryFocusToolbarFromEditor())e.Handled=true;
                else CommitCompositionForMenu("Alt release");
            }
        }else if(key==Key.F10&&shortcutF10Release){e.Handled=true;shortcutF10Release=false;}
    }
    bool ShortcutAvailable(ShortcutCommand command){
        switch(command.Scope){
            case ShortcutScope.Editor:return source!=null;
            case ShortcutScope.Editing:return source!=null&&editing&&!documentOperationBusy;
            case ShortcutScope.Markdown:return LiveFormat;
            case ShortcutScope.Table:return LiveTableCaret;
            default:return true;
        }
    }
    static void PressShortcutControl(FrameworkElement control){
        var button=control as ButtonBase;if(button!=null){button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));return;}
        var item=control as MenuItem;if(item!=null)item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    bool ExecuteShortcut(string id){
        switch(id){
            case "file.new":NewFile();break;
            case "file.open":OpenDialog();break;
            case "file.openEncoding":OpenWithEncoding();break;
            case "file.save":SaveFromUi(false);break;
            case "file.saveAs":SaveFromUi(true);break;
            case "file.compare":ShowDocumentDiff();break;
            case "file.print":Print();break;
            case "edit.toggleEdit":Toggle();break;
            case "edit.undo":Undo();break;
            case "edit.redo":Redo();break;
            case "edit.copyPlain":return CopyReadable();
            case "edit.paste":PasteClipboard(false);break;
            case "edit.pastePlain":PasteClipboard(true);break;
            case "edit.find":ToggleSearch(false);break;
            case "edit.replace":ToggleSearch(true);break;
            case "edit.goToLine":ShowGoToLine();break;
            case "edit.toggleLineMark":ToggleCaretLineMark();break;
            case "edit.nextLineMark":GoToLineMark(true);break;
            case "edit.previousLineMark":GoToLineMark(false);break;
            case "edit.clearLineMarks":ClearLineMarks();break;
            case "edit.navigateBack":return NavigateBack();
            case "edit.navigateForward":return NavigateForward();
            case "edit.moveLineUp":RunLineMove(false,true);break;
            case "edit.moveLineDown":RunLineMove(false,false);break;
            case "edit.duplicateLineUp":RunLineMove(true,true);break;
            case "edit.duplicateLineDown":RunLineMove(true,false);break;
            case "edit.sortLinesAscending":SortSelectedLines(false);break;
            case "edit.sortLinesDescending":SortSelectedLines(true);break;
            case "edit.removeDuplicateLines":RemoveDuplicateLines();break;
            case "edit.dateTime":InsertDateTime();break;
            case "edit.toggleTxtMode":ToggleTextMode();break;
            case "view.wordWrap":SetWrap(!wordWrap);SavePreferences();break;
            case "view.headingMarks":ToggleHeadingMarksFromHeader();break;
            case "view.outline":SetOutlinePanel(outline.Visibility!=Visibility.Visible);break;
            case "view.toggleHeadingFold":ToggleCurrentHeadingFold();break;
            case "view.foldAllHeadings":FoldAllDocumentHeadings();break;
            case "view.unfoldAllHeadings":UnfoldAllDocumentHeadings();break;
            case "view.sidebarSearch":OpenSidebarSearch();break;
            case "view.zoomIn":Zoom(2);break;
            case "view.zoomOut":Zoom(-2);break;
            case "view.zoomReset":SetBaseFont(family,16);break;
            case "view.chooseFont":ChooseFont();break;
            case "view.chooseDefaultColor":ChooseColor();break;
            case "view.resetDefaultColor":customColor=null;RenderPreservingView();break;
            case "view.liveMode":SetLiveMode(hideMarkers);break;
            case "view.darkMode":SetDark(!dark);break;
            case "view.focusMode":ToggleFocusFromHeader();break;
            case "view.typewriterMode":SetTypewriterMode(!typewriterMode);break;
            case "view.readingImmersion":SetReadingImmersion(!readingImmersion);break;
            case "view.alwaysOnTop":SetAlwaysOnTop(!Topmost);break;
            case "format.sourceView":if(!PlainText)preview.IsChecked=preview.IsChecked!=true;break;
            case "format.heading":SetHeading(lastHeadingLevel);break;
            case "format.paragraph":SetHeading(0);break;
            case "format.fontSize":if(!RibbonCollapsed()&&!OpenHiddenFunctionControl(sizes)){sizes.Focus();sizes.IsDropDownOpen=true;}break;
            case "format.bold":ToggleFormat("bold");break;
            case "format.italic":ToggleFormat("italic");break;
            case "format.strike":ToggleFormat("strike");break;
            case "format.underline":LiveUnderline();break;
            case "format.highlight":ToggleFormat("highlight");break;
            case "format.inlineCode":ToggleFormat("code");break;
            case "format.superscript":LiveScript(true);break;
            case "format.subscript":LiveScript(false);break;
            case "format.textColor":if(!RibbonCollapsed()&&!OpenHiddenFunctionControl(colorHover))OpenColorPaletteFromKeyboard();break;
            case "format.clearTextColor":ClearTextColor();break;
            case "format.list":ApplyLastList();break;
            case "format.bulletList":PressShortcutControl(listBulletMenuItem);break;
            case "format.numberList":PressShortcutControl(listNumberMenuItem);break;
            case "format.taskList":ToggleTaskList();break;
            case "format.toggleCheck":ToggleCurrentCheck();break;
            case "format.quote":Quote();break;
            case "format.codeBlock":ToggleCodeBlock();break;
            case "format.rule":LiveRule();break;
            case "format.link":InsertLink();break;
            case "format.image":InsertImage();break;
            case "table.insert":ShowCustomTable();break;
            case "table.alignLeft":EditTable(6);break;
            case "table.alignCenter":EditTable(7);break;
            case "table.alignRight":EditTable(8);break;
            case "table.rowAdd":EditTable(0);break;
            case "table.rowRemove":EditTable(1);break;
            case "table.columnAdd":EditTable(2);break;
            case "table.columnRemove":EditTable(3);break;
            case "table.moveColumnLeft":MoveTableAxis(0);break;
            case "table.moveColumnRight":MoveTableAxis(1);break;
            case "table.moveRowUp":MoveTableAxis(2);break;
            case "table.moveRowDown":MoveTableAxis(3);break;
            case "table.delete":EditTable(4);break;
            case "table.paragraphAfter":EditTable(5);break;
            case "table.outdent":RunTableLevelShortcut(false);break;
            case "table.indent":RunTableLevelShortcut(true);break;
            case "tabs.previous":RequestTabCycle(-1,MustQueueEditorAction());break;
            case "tabs.next":RequestTabCycle(1,MustQueueEditorAction());break;
            case "tabs.close":if(activeDocument!=null)CloseTab(activeDocument);break;
            case "tabs.reopenClosed":ReopenClosedTab();break;
            case "tabs.closeOthers":CloseOtherTabs(activeDocument,false);break;
            case "tabs.closeRight":CloseOtherTabs(activeDocument,true);break;
            case "tabs.revealInExplorer":{string file=TabFilePath(activeDocument);if(file.Length>0)FolderTreeReveal(file);break;}
            case "tabs.copyPath":{string file=TabFilePath(activeDocument);if(file.Length>0)ClipboardRetry.TrySetText(file);break;}
            case "tabs.moveToNewWindow":if(CanMoveTabToNewWindow(activeDocument))MoveTabToNewWindow();break;
            default:
                if(id.Length==9&&id.StartsWith("format.h",StringComparison.Ordinal)&&id[8]>='1'&&id[8]<='6'){
                    int level=id[8]-'1';if(level<headingButtons.Count)PressShortcutControl(headingButtons[level]);
                }else return false;
                break;
        }
        return true;
    }
    bool RibbonCollapsed(){return ribbonHost==null||ribbonHost.Visibility!=Visibility.Visible;}
    bool OpenHiddenFunctionControl(FrameworkElement control){
        if(control==null||control.IsVisible)return false;
        if(ribbonOverflow==null||ribbonOverflowMenu==null||ribbonOverflow.Visibility!=Visibility.Visible||!(ribbonOverflow.ActualWidth>0))return false;
        OpenOverflowMenu(ribbonOverflow,ribbonOverflowMenu);
        return true;
    }
    bool DateTimeSelectionUnsafe(){
        if(!LivePreviewAttached||livePreview==null||source==null||source.SelectionLength<=0)return false;
        return livePreview.TryGuardedReplace(source.SelectionStart,source.SelectionLength,null,MarkdownLivePreview.EditOrigin.DateTime)==MarkdownLivePreview.GuardOutcome.Refused;
    }
    internal static bool DateTimeCutsCodeSpan(string text,int from,int to){
        if(String.IsNullOrEmpty(text))return false;
        int length=text.Length,budget=length*8+256;
        for(int p=0;p<length;p++){
            char c=text[p];
            if(c=='\\'){p++;continue;}
            if(c!='`')continue;
            int run=1;while(p+run<length&&text[p+run]=='`')run++;
            int close=-1;
            for(int q=p+run;q<length;){
                if(text[q]!='`'){q++;budget--;continue;}
                int next=1;while(q+next<length&&text[q+next]=='`')next++;
                if(next==run){close=q;break;}
                q+=next;budget-=next;
            }
            if(budget<0)return true;
            if(close<0){p+=run-1;continue;}
            int open=p,spanEnd=close+run;
            if(from<spanEnd&&to>open&&!(from<=open&&to>=spanEnd)&&!(from>=open+run&&to<=close))return true;
            p=spanEnd-1;
        }
        return false;
    }

    internal static string DateTimeStamp(){return DateTime.Now.ToString("g",System.Globalization.CultureInfo.CurrentCulture);}
    void InsertDateTime(){
        if(source==null||source.Document==null||!editing||documentOperationBusy||source.IsReadOnly)return;
        string stamp=DateTimeStamp();
        try{RunAfterEditorComposition("date time",delegate{
            try{
                if(!editing||DocumentActionBlocked||source==null||source.Document==null||source.IsReadOnly)return;
                if(LiveFormat&&LivePreviewWanted){
                    FlushDocumentChanges();
                    if(source.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection)source.Select(source.CaretIndex,0);
                    if(DateTimeSelectionUnsafe())return;
                    source.EndTypingRun();
                    var data=new System.Windows.DataObject();data.SetText(stamp,System.Windows.TextDataFormat.UnicodeText);
                    LivePasteCore(data,false,stamp,true);
                    source.EndTypingRun();
                    source.Focus();
                }else if(!LivePreviewWanted)InsertStampNow(stamp);
            }catch(Exception ex){ReportCommandFailure(ex);}
        });}catch(Exception ex){ReportCommandFailure(ex);}
    }
    void InsertStampNow(string stamp){
        if(source==null||!editing||documentOperationBusy||source.IsReadOnly||source.Document==null)return;
        var document=source.Document;int start=source.SelectionStart,length=source.SelectionLength;
        if(source.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection){start=source.CaretIndex;length=0;}
        start=Math.Max(0,Math.Min(start,document.TextLength));length=Math.Max(0,Math.Min(length,document.TextLength-start));
        source.EndTypingRun();
        using(document.RunUpdate()){document.Replace(start,length,stamp);source.Select(start+stamp.Length,0);}
        source.Focus();
    }
    void SetupShortcutMenu(){
        var item=AddMenu(topMenu,"단축키");topMenu.Items.Remove(item);topMenu.Items.Insert(3,item);
        item.Click+=delegate{CommitCompositionForMenu("shortcut settings");RunAfterModalComposition(ShowShortcutSettings);};
        AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler(TrackToolbarAlt),true);
        PreviewKeyUp+=ShortcutKeyUp;
        PreviewMouseDown+=delegate{toolbarAltPending=false;};
        Deactivated+=delegate{shortcutAltRelease=shortcutF10Release=toolbarAltPending=false;};
    }
    readonly Dictionary<MenuItem,string> shortcutMenus=new Dictionary<MenuItem,string>();
    readonly Dictionary<FrameworkElement,string> shortcutTipIds=new Dictionary<FrameworkElement,string>();
    readonly Dictionary<FrameworkElement,Func<string>> shortcutTipCaptions=new Dictionary<FrameworkElement,Func<string>>();
    readonly HashSet<FrameworkElement> shortcutNameControls=new HashSet<FrameworkElement>();
    void BindShortcutMenu(MenuItem item,string id){if(item==null||String.IsNullOrEmpty(id))return;shortcutMenus[item]=id;item.InputGestureText=ShortcutStore.DisplayText(id);}
    static string ShortcutTip(string label,string id){string keys=ShortcutStore.DisplayText(id,true);return keys.Length==0?label:label+" ("+keys+")";}
    static string WithoutShortcutSuffix(string label){int at=label.LastIndexOf("(Ctrl+",StringComparison.Ordinal);return at>=0&&label.EndsWith(")",StringComparison.Ordinal)?label.Substring(0,at).TrimEnd():label;}
    void BindShortcutTip(FrameworkElement control,string id,string label){BindShortcutTip(control,id,delegate{return WithoutShortcutSuffix(T(label));});}
    void BindShortcutTip(FrameworkElement control,string id,Func<string> caption){
        if(control==null)return;
        if(!shortcutTipIds.ContainsKey(control)){
            ToolTipService.SetShowOnDisabled(control,true);
            control.ToolTipOpening+=delegate{RefreshShortcutTip(control);};
            string existingName=System.Windows.Automation.AutomationProperties.GetName(control);
            if(!String.IsNullOrEmpty(existingName)&&existingName.IndexOf('(')>=0&&!Object.ReferenceEquals(control,editButton))shortcutNameControls.Add(control);
        }
        shortcutTipIds[control]=id;shortcutTipCaptions[control]=caption;RefreshShortcutTip(control);
    }
    void BindShortcutTip(FrameworkElement control,string legacyId,string caption,string unused){
        var command=ShortcutCatalog.FindLegacy(legacyId);if(command!=null)BindShortcutTip(control,command.Id,caption);
        if(tableActions.Count==11&&Object.ReferenceEquals(control,tableActions[5])){
            BindShortcutTip(tableActions[6],"table.alignLeft","왼쪽 정렬");
            BindShortcutTip(tableActions[7],"table.alignCenter","가운데 정렬");
            BindShortcutTip(tableActions[8],"table.alignRight","오른쪽 정렬");
            BindShortcutTip(tableActions[9],"table.outdent",delegate{return T(liveLevelOutdentReason??"표 내어쓰기");});
            BindShortcutTip(tableActions[10],"table.indent",delegate{return T(liveLevelIndentReason??"표 들여쓰기");});
        }
    }
    void RefreshShortcutTip(FrameworkElement control){
        string tip=ShortcutTip(shortcutTipCaptions[control](),shortcutTipIds[control]);
        control.ToolTip=tip;
        if(shortcutNameControls.Contains(control))System.Windows.Automation.AutomationProperties.SetName(control,tip);
    }
    void SetupShortcutPresentation(){
        BindShortcutMenu(wrapToggle,"view.wordWrap");BindShortcutMenu(headingMarksMenu,"view.headingMarks");
        BindShortcutMenu(liveModeMenu,"view.liveMode");BindShortcutMenu(darkToggle,"view.darkMode");
        BindShortcutMenu(focusToggle,"view.focusMode");BindShortcutMenu(typewriterToggle,"view.typewriterMode");
        BindShortcutMenu(readingImmersionToggle,"view.readingImmersion");
        BindShortcutMenu(textModeMenu,"edit.toggleTxtMode");BindShortcutMenu(headingBodyItem,"format.paragraph");
        BindShortcutMenu(listBulletMenuItem,"format.bulletList");BindShortcutMenu(listNumberMenuItem,"format.numberList");
        for(int i=0;i<headingButtons.Count;i++)BindShortcutMenu(headingButtons[i],"format.h"+(i+1));
        BindShortcutTip(quickNew,"file.new","새 문서 만들기 (Ctrl+N)");BindShortcutTip(quickOpen,"file.open","파일 열기 (Ctrl+O)");
        BindShortcutTip(saveMain,"file.save","저장 (Ctrl+S)");BindShortcutTip(saveChevron,"file.saveAs","다른 이름으로 저장 (Ctrl+Shift+S)");
        BindShortcutTip(quickFind,"edit.find","찾기 열기/닫기 (Ctrl+F)");BindShortcutTip(quickReplace,"edit.replace","바꾸기 열기/닫기 (Ctrl+H)");
        BindShortcutTip(quickDark,"view.darkMode","다크 모드 켜기/끄기");BindShortcutTip(quickPin,"view.alwaysOnTop","항상 위");
        BindShortcutTip(editButton,"edit.toggleEdit",delegate{return WithoutShortcutSuffix(EditToggleTip());});
        BindShortcutTip(preview,"format.sourceView",SourceToggleTip);BindShortcutTip(quickText,"edit.toggleTxtMode",TextToggleTip);
        BindShortcutTip(undoButton,"edit.undo","실행 취소 (Ctrl+Z)");BindShortcutTip(redoButton,"edit.redo","다시 실행 (Ctrl+Y)");
        BindShortcutTip(boldButton,"format.bold","굵게");BindShortcutTip(italicButton,"format.italic","기울임");
        BindShortcutTip(strikeButton,"format.strike","취소선");BindShortcutTip(underlineButton,"format.underline","밑줄");
        BindShortcutTip(markButton,"format.highlight","형광펜");BindShortcutTip(codeButton,"format.inlineCode","인라인 코드");
        BindShortcutTip(headingButton,"format.heading","마지막 선택 제목 적용");BindShortcutTip(listButton,"format.list","마지막 선택 목록 적용");
        BindShortcutTip(taskButton,"format.taskList","체크리스트 삽입");BindShortcutTip(quoteButton,"format.quote","인용문 켜기/끄기");
        BindShortcutTip(ruleButton,"format.rule","구분선 삽입");BindShortcutTip(blockButton,"format.codeBlock","코드 블록 삽입");
        BindShortcutTip(linkButton,"format.link","링크(URL) 삽입");BindShortcutTip(imageButton,"format.image","이미지 삽입 (Ctrl+Shift+I)");
        BindShortcutTip(tableButton,"table.insert","표 삽입");BindShortcutTip(colorArrow,"format.textColor","글자색 선택");
        BindShortcutTip(sizes,"format.fontSize","선택한 글자 크기 설정");BindShortcutTip(sidebarSearchButton,"view.sidebarSearch","사이드바 검색");
        SetupTabShortcutPresentation();
        foreach(var item in languageItems)item.Click+=delegate{RefreshShortcutLabels();};
        ShortcutStore.Changed+=ShortcutLabelsChanged;
        Closed+=delegate{ShortcutStore.Changed-=ShortcutLabelsChanged;};
        RefreshShortcutLabels();
    }
    void ShortcutLabelsChanged(object sender,EventArgs e){RefreshShortcutLabels();}
    void RefreshShortcutLabels(){
        foreach(var pair in shortcutMenus)pair.Key.InputGestureText=ShortcutStore.DisplayText(pair.Value);
        foreach(var control in shortcutTipIds.Keys)RefreshShortcutTip(control);
        if(outlineButton!=null)outlineButton.ToolTip=OutlineToggleTip();
        RefreshTabShortcutLabels();
        RefreshOverflowShortcutLabels(topOverflowMenu);RefreshOverflowShortcutLabels(ribbonOverflowMenu);
    }
    void UpdateTabCloseShortcutTip(TabItem tab){
        var row=tab==null?null:tab.Header as StackPanel;
        var close=row==null||row.Children.Count<2?null:row.Children[1] as Button;
        if(close!=null)close.ToolTip=ShortcutTip(WithoutShortcutSuffix(T("탭 닫기 (Ctrl+W)")),"tabs.close");
    }
    void SetupTabShortcutPresentation(){
        ((System.Collections.Specialized.INotifyCollectionChanged)documentTabs.Items).CollectionChanged+=delegate(object sender,System.Collections.Specialized.NotifyCollectionChangedEventArgs e){
            if(e.NewItems!=null)foreach(object entry in e.NewItems)UpdateTabCloseShortcutTip(entry as TabItem);
        };
    }
    void RefreshTabShortcutLabels(){
        foreach(var tab in documents)UpdateTabCloseShortcutTip(tab.Item);
    }
    internal static string FunctionKeyText(string legacyId){
        var command=ShortcutCatalog.FindLegacy(legacyId);return command==null?"":ShortcutStore.DisplayText(command.Id,true);
    }
#if PROBES
    internal static string[] LegacyFunctionKeys(ShortcutProfile profile){return ShortcutStore.LegacyFunctionKeys(profile);}
    internal static string[] DefaultFunctionKeys(){return ShortcutStore.LegacyFunctionKeys(ShortcutStore.Defaults);}
    void ExecuteFunction(string id){var command=ShortcutCatalog.FindLegacy(id);if(command!=null&&ShortcutAvailable(command))ExecuteShortcut(command.Id);}
#endif
    void ShowShortcutSettings(){
        Rect ownerArea=WorkAreaFor(this,new Rect(Left,Top,Math.Max(ActualWidth,MinWidth),Math.Max(ActualHeight,MinHeight)));
        ApplyShortcutProfile(ShortcutDialog.Show(this,ownerArea,T,RunModalDialog<bool?>,ShortcutStore.Current,dark));
    }
}}
