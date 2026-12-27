using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using Rx=System.Text.RegularExpressions;
namespace MDNote {
public partial class MainWindow {
    Menu topMenu; MenuItem darkToggle; Button quickFind,quickReplace,quickDark;
    readonly Border searchHost=new Border {Visibility=Visibility.Collapsed};
    StackPanel replaceRow;
    TextBox replacement;
    CheckBox matchCase;
    CheckBox matchRegex;
    CheckBox matchSelection;
    TextAnchor searchScopeStart,searchScopeEnd;TextDocument searchScopeDocument;int searchScopeId;bool searchScopeSyncing;
    TextBlock matchCount;
    Button replaceOneButton,replaceAllButton;
    bool searchBusy,searchBuilt;
    /* WPF TextBox.Text excludes the live Korean IME syllable until commit. */
    string searchComposing="";int searchComposingStart=-1,searchComposingBase=-1,searchComposingReplace=0;
    /* Clicking a non-focusable WPF replace button does not force the replacement field's IME composition to commit. */
    string replaceComposing="";int replaceComposingStart=-1,replaceComposingBase=-1,replaceComposingReplace=0;
    TextBlock searchHint,replaceHint;
    string QueryText(){
        if(query==null)return "";
        string composing=searchComposing;
        if(composing==null||composing.Length==0)return query.Text;
        return ComposeSearchFieldText(query,composing,searchComposingStart,searchComposingBase,searchComposingReplace);
    }
    static string ComposeSearchFieldText(TextBox field,string composing,int start,int baseLen,int replaceLen){
        string text=field.Text;
        int at=start;
        if(at<0)at=0;
        if(at>text.Length)at=text.Length;
        bool fits=at+composing.Length<=text.Length&&String.CompareOrdinal(text,at,composing,0,composing.Length)==0;
        if(baseLen<0){
            if(fits)return text;
            return text.Substring(0,at)+composing+text.Substring(at);
        }
        if(fits&&text.Length==baseLen-replaceLen+composing.Length)return text;
        int skip=text.Length>=baseLen?replaceLen:0;
        return text.Substring(0,at)+composing+text.Substring(Math.Min(text.Length,at+skip));
    }
    string ReplacementText(){
        if(replacement==null)return "";
        string composing=replaceComposing;
        if(composing==null||composing.Length==0)return replacement.Text;
        return ComposeSearchFieldText(replacement,composing,replaceComposingStart,replaceComposingBase,replaceComposingReplace);
    }
    StringComparison Comparison {get{return matchCase!=null&&matchCase.IsChecked==true?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase;}}
    Button SearchButton(Panel panel,string caption,Action action){var button=ActionButton(panel,caption,action);button.SetResourceReference(Control.BorderBrushProperty,"Line");button.Margin=new Thickness(6,0,0,0);CompactSearchButton(button);string key=OriginalKey(caption);button.ToolTip=T(key=="이전"?"이전 검색 결과":key=="다음"?"다음 검색 결과":key=="바꾸기"?"현재 항목 바꾸기":key=="모두 바꾸기"?"모든 일치 항목 바꾸기":key=="닫기"?"찾기/바꾸기 닫기 (Esc)":key);return button;}
    void CompactSearchButton(Button button){button.MinHeight=Ui.SquareSize;button.Height=Ui.SquareSize;button.VerticalAlignment=VerticalAlignment.Center;button.Padding=new Thickness(10,0,10,0);}
    void ToggleSearch(bool replace){if(searchHost.Visibility==Visibility.Visible&&replaceRow!=null&&(replaceRow.Visibility==Visibility.Visible)==replace)CloseSearch();else if(replace)ShowReplace();else ShowSearch();}
    void UpdateSearchToggles(){bool open=searchHost.Visibility==Visibility.Visible&&replaceRow!=null;quickFind.Tag=open&&replaceRow.Visibility!=Visibility.Visible?"Active":null;quickReplace.Tag=open&&replaceRow.Visibility==Visibility.Visible?"Active":null;}
    Button FindBarIcon(string icon,string tip,Action action){var button=new Button();SetupButton(button,"",action);button.Content=Ui.GridIcon(icon);Ui.Square(button);button.ToolTip=T(tip);System.Windows.Automation.AutomationProperties.SetName(button,T(tip));return button;}
    Button SearchIcon(Panel panel,string icon,string tip,Action action){var button=FindBarIcon(icon,tip,action);panel.Children.Add(button);return button;}
    Grid SearchField(TextBox field,string placeholder,TextBlock trailing){
        Ui.ToolbarText(field);field.SetResourceReference(Control.BackgroundProperty,"Paper");field.SetResourceReference(Control.ForegroundProperty,"SearchInk");field.SetResourceReference(Control.BorderBrushProperty,"Line");field.Width=Double.NaN;field.Height=28;field.Margin=new Thickness(0);field.Padding=new Thickness(6,0,trailing!=null?66:8,0);field.VerticalContentAlignment=VerticalAlignment.Center;
        var grid=new Grid {Width=260,Height=28,Margin=new Thickness(0,4,0,4)};grid.Children.Add(field);
        var hint=new TextBlock {Text=placeholder,Margin=new Thickness(9,0,0,0),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,IsHitTestVisible=false};hint.SetResourceReference(TextBlock.ForegroundProperty,"SearchMuted");grid.Children.Add(hint);
        if(trailing!=null){trailing.MinWidth=0;trailing.Margin=new Thickness(0,0,9,0);trailing.HorizontalAlignment=HorizontalAlignment.Right;trailing.VerticalAlignment=VerticalAlignment.Center;trailing.IsHitTestVisible=false;trailing.FontSize=Ui.LabelSize;trailing.SetResourceReference(TextBlock.ForegroundProperty,"SearchMuted");grid.Children.Add(trailing);}
        if(field==query)searchHint=hint;else replaceHint=hint;
        UpdateSearchFieldHint(field);return grid;
    }
    void BuildSearchBar(){}
    void EnsureSearchBuilt(){
        if(searchBuilt)return;
        searchBuilt=true;
        query=new TextBox {Width=220,Margin=new Thickness(8,4,6,4)};
        search=new StackPanel {Orientation=Orientation.Vertical,Visibility=Visibility.Collapsed};
        replaceRow=new StackPanel {Orientation=Orientation.Vertical,Visibility=Visibility.Collapsed};
        replacement=new TextBox {Width=200,Padding=new Thickness(5,3,5,3),Margin=new Thickness(6,3,6,3)};
        matchCase=new CheckBox {Content="대소문자 구분",VerticalAlignment=VerticalAlignment.Center};
        matchRegex=new CheckBox {VerticalAlignment=VerticalAlignment.Center};
        matchCount=new TextBlock {Text="0 / 0",MinWidth=60,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,6,0)};
        searchHost.Child=search;searchHost.Padding=new Thickness(8,0,0,0);searchHost.BorderThickness=new Thickness(0,0,0,1);searchHost.SetResourceReference(Border.BackgroundProperty,"Ribbon");searchHost.SetResourceReference(Border.BorderBrushProperty,"Line");DockPanel.SetDock(searchHost,Dock.Top);
        if(!root.Children.Contains(searchHost)){int insertAt=root.Children.IndexOf(ribbonHost)+1;if(insertAt<=0)insertAt=root.Children.Count;root.Children.Insert(insertAt,searchHost);}
        var row=new DockPanel {LastChildFill=true};search.Children.Add(row);var close=FindBarIcon("close","찾기/바꾸기 닫기 (Esc)",CloseSearch);close.Margin=new Thickness(1,0,Ui.RightEdge,0);DockPanel.SetDock(close,Dock.Right);row.Children.Add(close);
        var controls=new WrapPanel {Orientation=Orientation.Horizontal};row.Children.Add(controls);controls.Children.Add(SearchField(query,"찾기",matchCount));
        var previousButton=SearchIcon(controls,"up","이전 검색 결과",delegate{FindNext(true);});previousButton.Margin=new Thickness(6,0,0,0);
        var nextButton=SearchIcon(controls,"down","다음 검색 결과",Find);nextButton.Margin=new Thickness(1,0,0,0);
        matchSelection=new CheckBox {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,4,0),Focusable=false};matchSelection.Style=(Style)Resources["SquareToggle"];matchSelection.Content=Ui.GridIcon("selection");matchSelection.ToolTip=T("선택 영역에서만 찾기 (Alt+L)");System.Windows.Automation.AutomationProperties.SetName(matchSelection,T("선택 영역만"));controls.Children.Add(matchSelection);
        matchSelection.Checked+=delegate{SearchScopeToggled(true);};matchSelection.Unchecked+=delegate{SearchScopeToggled(false);};
        matchCase.Focusable=false;
        matchCase.Style=(Style)Resources["SquareToggle"];matchCase.Content=Ui.GridIcon("case");matchCase.ToolTip=T("대소문자 구분");matchCase.Margin=new Thickness(1,0,0,0);matchCase.VerticalAlignment=VerticalAlignment.Center;System.Windows.Automation.AutomationProperties.SetName(matchCase,T("대소문자 구분"));controls.Children.Add(matchCase);
        matchRegex.Focusable=false;matchRegex.Style=(Style)Resources["SquareToggle"];matchRegex.Content=Ui.GridIcon("regex");matchRegex.ToolTip=T("정규식");matchRegex.Margin=new Thickness(1,0,0,0);System.Windows.Automation.AutomationProperties.SetName(matchRegex,T("정규식"));controls.Children.Add(matchRegex);
        search.Children.Add(replaceRow);var replaceWrap=new WrapPanel {Orientation=Orientation.Horizontal};replaceRow.Children.Add(replaceWrap);replaceWrap.Children.Add(SearchField(replacement,"바꿀 내용",null));replaceOneButton=SearchButton(replaceWrap,"바꾸기",ReplaceOne);replaceAllButton=SearchButton(replaceWrap,"모두 바꾸기",ReplaceAll);AddReplacePreviewOption(replaceWrap);
        replaceOneButton.LostMouseCapture+=ReplacePressReleased;replaceAllButton.LostMouseCapture+=ReplacePressReleased;
        replaceOneButton.ToolTip=T("현재 항목 바꾸기 (Enter, Alt+R)");replaceAllButton.ToolTip=T("모든 일치 항목 바꾸기 (Alt+A)");
        query.TextChanged+=delegate{QueryCompositionEnded();RefreshSearchNow();};System.Windows.Input.TextCompositionManager.AddPreviewTextInputStartHandler(query,QueryCompositionStarted);System.Windows.Input.TextCompositionManager.AddPreviewTextInputUpdateHandler(query,QueryCompositionUpdated);query.PreviewTextInput+=delegate{QueryCompositionEnded();};query.LostKeyboardFocus+=delegate{QueryCompositionEnded();};matchCase.Checked+=delegate{RefreshSearchNow();};matchCase.Unchecked+=delegate{RefreshSearchNow();};matchRegex.Checked+=delegate{RegexOptionChanged();};matchRegex.Unchecked+=delegate{RegexOptionChanged();};query.KeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){ReplaceFieldKey(sender,e);if(e.Handled)return;if(e.Key==System.Windows.Input.Key.Enter){System.Windows.Input.ModifierKeys modifiers=CommandModifiers();FindNext((modifiers&System.Windows.Input.ModifierKeys.Shift)!=0);e.Handled=true;}};
        replacement.TextChanged+=delegate{ReplaceCompositionEnded();if(replaceExpansion!=null){CancelReplaceExpansion();RefreshReplaceButtonState();}};System.Windows.Input.TextCompositionManager.AddPreviewTextInputStartHandler(replacement,ReplaceCompositionStarted);System.Windows.Input.TextCompositionManager.AddPreviewTextInputUpdateHandler(replacement,ReplaceCompositionUpdated);replacement.PreviewTextInput+=delegate{ReplaceCompositionEnded();};replacement.LostKeyboardFocus+=delegate{ReplaceCompositionEnded();};
        replacement.KeyDown+=ReplaceFieldKey;
        SyncSearchInvalidation();
        /* WPF reports IME-handled Escape as Key.ImeProcessed with Escape in ImeProcessedKey. */
        PreviewKeyDown+=SearchEscapeKey;
        PreviewKeyDown+=SearchSelectionArrowKey;
        PreviewKeyDown+=SearchScopeKey;
        Closed+=delegate{StopSearchRefreshTimer();ClearRawLfCache();if(searchRefreshTimer!=null){searchRefreshTimer.Tick-=SearchRefreshTick;searchRefreshTimer=null;}if(searchHookSource!=null){searchHookSource.TextChanged-=SearchSourceChanged;searchHookSource.DocumentChanged-=SearchSourceDocumentReplaced;searchHookSource=null;}if(searchHookDocument!=null){searchHookDocument.Changing-=SearchDocumentChanging;searchHookDocument=null;}SetSearchProjectionHook(null);};
        Ui.ToolbarText(searchHost,FontFamily);TranslateTree(searchHost);Ui.SetIconTheme(dark,this);
    }
    void SearchEscapeKey(object sender,System.Windows.Input.KeyEventArgs e){
        if(e.Handled||!searchBuilt||search.Visibility!=Visibility.Visible)return;
        if(SearchKey(e.Key,e.ImeProcessedKey)!=System.Windows.Input.Key.Escape)return;
        if(SidebarSearchOwnsEscape())return;
        var focused=FindEscapeFocus();
        if(BodyCompositionOwnsEscape(e.Key,focused))return;
        if(FindFieldOwnsEscape(e.Key,focused)){QueryCompositionEnded();ReplaceCompositionEnded();ScheduleSearchRefresh();return;}
        if(SearchBarEscape())e.Handled=true;
    }
    bool SearchBarEscape(){
        bool handled;
        if(SearchPopupOwnsEscape(out handled))return handled;
        CloseSearch();return true;
    }
    bool SearchPopupOwnsEscape(out bool handled){
        handled=true;
        if(tablePickerMenu!=null&&tablePickerMenu.IsOpen){CloseTablePicker(false);tablePickerEscClosed=true;return true;}
        if(colorPopup.IsOpen){colorPopup.IsOpen=false;return true;}
        if(ImmersionPopupOpen()||MenuOwnsFocus()){handled=false;return true;}
        return false;
    }
    internal static System.Windows.Input.Key SearchKey(System.Windows.Input.Key key,System.Windows.Input.Key imeKey){
        return key==System.Windows.Input.Key.ImeProcessed?imeKey:key;
    }
#if PROBES
    internal static Func<bool> FindEscapeKoreanProbe=null;
    internal static Func<System.Windows.IInputElement> FindEscapeFocusProbe=null;
#endif
    System.Windows.IInputElement FindEscapeFocus(){
#if PROBES
        if(FindEscapeFocusProbe!=null)return FindEscapeFocusProbe();
#endif
        return System.Windows.Input.Keyboard.FocusedElement;
    }
    static bool FindEscapeKorean(){
#if PROBES
        if(FindEscapeKoreanProbe!=null)return FindEscapeKoreanProbe();
#endif
        return SourceEditor.KoreanLayout();
    }
    internal bool CompositionOwnsEscape(System.Windows.Input.Key key){
        var focused=FindEscapeFocus();
        return BodyCompositionOwnsEscape(key,focused)||FindFieldOwnsEscape(key,focused);
    }
    bool BodyCompositionOwnsEscape(System.Windows.Input.Key key,System.Windows.IInputElement focused){
        if(source==null||source.Visibility!=Visibility.Visible)return false;
        var element=focused as Visual;if(element==null)return false;
        if(!Object.ReferenceEquals(element,source)&&!source.IsAncestorOf(element))return false;
        bool korean=FindEscapeKorean();
        if(korean)return false;
        if(key==System.Windows.Input.Key.ImeProcessed)return true;
        return source.OwnsActiveComposition;
    }
    internal bool FindFieldOwnsEscape(System.Windows.Input.Key key,System.Windows.IInputElement focused){
        if(!searchBuilt||search.Visibility!=Visibility.Visible)return false;
        var element=focused as Visual;if(element==null)return false;
        bool inQuery=query!=null&&(Object.ReferenceEquals(element,query)||query.IsAncestorOf(element));
        bool inReplace=!inQuery&&replacement!=null&&(Object.ReferenceEquals(element,replacement)||replacement.IsAncestorOf(element));
        if(!inQuery&&!inReplace)return false;
        bool korean=FindEscapeKorean();
        if(korean)return false;
        if(key==System.Windows.Input.Key.ImeProcessed)return true;
        if((inQuery?searchComposing:replaceComposing).Length>0)return true;
        return SourceEditor.WindowCompositionActive(inQuery?(Visual)query:replacement);
    }
    void QueryCompositionStarted(object sender,System.Windows.Input.TextCompositionEventArgs args){ChangeSearchComposition(query,SearchCompositionText(args),true);ScheduleSearchRefresh();}
    void QueryCompositionUpdated(object sender,System.Windows.Input.TextCompositionEventArgs args){ChangeSearchComposition(query,SearchCompositionText(args),false);ScheduleSearchRefresh();}
    void QueryCompositionEnded(){ChangeSearchComposition(query,"",false);}
    void ReplaceCompositionStarted(object sender,System.Windows.Input.TextCompositionEventArgs args){ChangeSearchComposition(replacement,SearchCompositionText(args),true);}
    void ReplaceCompositionUpdated(object sender,System.Windows.Input.TextCompositionEventArgs args){ChangeSearchComposition(replacement,SearchCompositionText(args),false);}
    void ReplaceCompositionEnded(){ChangeSearchComposition(replacement,"",false);}
    static string SearchCompositionText(System.Windows.Input.TextCompositionEventArgs args){string composing=args.TextComposition==null?null:args.TextComposition.CompositionText;return String.IsNullOrEmpty(composing)?args.Text:composing;}
    void ChangeSearchComposition(TextBox field,string value,bool start){
        if(field==null)return;
        if(field==query)SetSearchComposition(field,value,start,ref searchComposing,ref searchComposingStart,ref searchComposingBase,ref searchComposingReplace);
        else SetSearchComposition(field,value,start,ref replaceComposing,ref replaceComposingStart,ref replaceComposingBase,ref replaceComposingReplace);
        UpdateSearchFieldHint(field);
    }
    static void SetSearchComposition(TextBox field,string value,bool start,ref string composing,ref int at,ref int baseLen,ref int replaceLen){
        if(String.IsNullOrEmpty(value)){composing="";at=-1;baseLen=-1;replaceLen=0;return;}
        if(start||at<0){at=Math.Max(0,field.SelectionStart);baseLen=field.Text.Length;replaceLen=field.SelectionLength;}
        composing=value;
    }
    void UpdateSearchFieldHint(TextBox field){
        bool finding=field==query;
        TextBlock hint=finding?searchHint:replaceHint;
        if(hint!=null)hint.Visibility=field.Text.Length==0&&(finding?searchComposing:replaceComposing).Length==0?Visibility.Visible:Visibility.Collapsed;
    }
    void ToggleSearchSelectionScope(){matchSelection.IsChecked=matchSelection.IsChecked!=true;}
    void SearchScopeKey(object sender,System.Windows.Input.KeyEventArgs e){
        if(e.Handled||!searchBuilt||searchHost.Visibility!=Visibility.Visible)return;
        if(searchComposing.Length>0||replaceComposing.Length>0)return;
        System.Windows.Input.ModifierKeys modifiers=CommandModifiers();
        if((modifiers&System.Windows.Input.ModifierKeys.Alt)==0||(modifiers&System.Windows.Input.ModifierKeys.Control)!=0)return;
        if(ShortcutGesture.EventKey(e,captureIme:false)!=System.Windows.Input.Key.L)return;
        if(!searchHost.IsKeyboardFocusWithin&&!EditorOwnsKeyboard())return;
        if(MenuOwnsFocus()||ImmersionPopupOpen()||IsDocumentDialogOpen||(!searchHost.IsKeyboardFocusWithin&&source!=null&&source.OwnsActiveComposition))return;
        e.Handled=true;shortcutAltRelease=true;
        ToggleSearchSelectionScope();
    }
    void ReplaceFieldKey(object sender,System.Windows.Input.KeyEventArgs e){
        bool inQuery=Object.ReferenceEquals(sender,query);
        if(e.Handled||(inQuery?searchComposing:replaceComposing).Length>0)return;
        System.Windows.Input.Key key=ShortcutGesture.EventKey(e,captureIme:false);
        System.Windows.Input.ModifierKeys modifiers=CommandModifiers();
        bool control=(modifiers&System.Windows.Input.ModifierKeys.Control)!=0;
        bool shift=(modifiers&System.Windows.Input.ModifierKeys.Shift)!=0;
        if(replaceRow.Visibility!=Visibility.Visible)return;
        if((modifiers&System.Windows.Input.ModifierKeys.Alt)!=0){
            if((key==System.Windows.Input.Key.A&&!control)||(key==System.Windows.Input.Key.Enter&&control&&!CtrlAltProducesText(key,modifiers))){e.Handled=true;shortcutAltRelease=true;ReplaceAll();}
            else if(key==System.Windows.Input.Key.R&&!control){e.Handled=true;shortcutAltRelease=true;ReplaceOne();}
            return;
        }
        if(inQuery||key!=System.Windows.Input.Key.Enter||control||shift)return;
        e.Handled=true;ReplaceOne();
    }
    void SyncReplaceCompositionFromIme(){
        if(replaceComposing.Length>0)return;
        if(replacement==null||!replacement.IsKeyboardFocusWithin)return;
        string text=QueryCompositionString(replacement);
        if(String.IsNullOrEmpty(text))return;
        ChangeSearchComposition(replacement,text,true);
    }
    void SyncQueryCompositionFromIme(){
        if(searchComposing.Length>0)return;
        if(query==null||!query.IsKeyboardFocusWithin)return;
        string text=QueryCompositionString(query);
        if(String.IsNullOrEmpty(text))return;
        ChangeSearchComposition(query,text,true);
    }
    static string QueryCompositionString(UIElement owner){
        var window=PresentationSource.FromVisual(owner) as System.Windows.Interop.HwndSource;
        if(window==null)return null;
        IntPtr context=SearchImmGetContext(window.Handle);
        if(context==IntPtr.Zero)return null;
        try{return SourceEditor.ReadNormalizedImeString(context,0x0008,allowReadingFallback:true);}
        finally{SearchImmReleaseContext(window.Handle,context);}
    }
    [System.Runtime.InteropServices.DllImport("imm32.dll",EntryPoint="ImmGetContext")]static extern IntPtr SearchImmGetContext(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("imm32.dll",EntryPoint="ImmReleaseContext")]static extern bool SearchImmReleaseContext(IntPtr hWnd,IntPtr hIMC);
    void ShowSearch(){RunAfterEditorComposition("search",delegate{OpenSearch(false);});}
    void ShowReplace(){RunAfterEditorComposition("replace",delegate{if(!editing){if(DocumentActionBlocked)return;SetMode(true);if(!editing)return;}OpenSearch(true);});}
    void OpenSearch(bool replace){EnsureSearchBuilt();DisarmSearchSelectionCollapse();search.Visibility=Visibility.Visible;searchHost.Visibility=Visibility.Visible;replaceRow.Visibility=replace?Visibility.Visible:Visibility.Collapsed;if(readingImmersion)ApplyPageInsets();UpdateSearchToggles();RefreshSearchNow();query.Focus();query.SelectAll();}
    void CloseSearch(){
        if(!searchBuilt){if(source!=null)source.Focus();return;}
        int keepStart,keepLength;bool keep=SearchMatchOnClose(out keepStart,out keepLength);
        QueryCompositionEnded();ReplaceCompositionEnded();StopSearchRefreshTimer();DropSearchCache();ClearSearchScope();
        search.Visibility=Visibility.Collapsed;searchHost.Visibility=Visibility.Collapsed;SetSearchProjectionHook(null);if(readingImmersion)ApplyPageInsets();UpdateSearchToggles();UpdateSearchHighlight(null,-1);
        if(source!=null){source.Focus();if(source.IsKeyboardFocusWithin&&!source.TextArea.IsKeyboardFocusWithin)source.TextArea.Focus();}
        if(keep&&source!=null&&source.Document!=null&&keepStart>=0&&keepStart+keepLength<=source.Document.TextLength){
            if(source.SelectionStart!=keepStart||source.SelectionLength!=keepLength)source.Select(keepStart,keepLength);
            ArmSearchSelectionCollapse(keepStart,keepLength);
        }else DisarmSearchSelectionCollapse();
        /* The window-level IME hook counts find-field results that never reach AvalonEdit's TextArea. */
        if(source!=null&&source.ImeBusy&&!source.NativeEditorCompositionActive())source.AbandonComposition("find closed");
    }
    bool SearchMatchOnClose(out int start,out int length){
        start=-1;length=0;
        if(searchHost==null||searchHost.Visibility!=Visibility.Visible)return false;
        SyncQueryCompositionFromIme();
        if(source==null||source.Document==null||QueryText().Length==0)return false;
        bool described=false;
        bool isProtected=false;
        SearchMap map;List<int> matches;
        if(TryGetCurrentSearch(out map,out matches)){
            described=true;
            int current=Current(map,matches);
            if(current>=0)MatchSourceRange(map,current,matches[current],QueryText().Length,out start,out length,out isProtected);
        }
        if(isProtected){start=-1;length=0;return false;}
        if(start<0&&described&&sourceHighlight!=null&&sourceHighlight.SourceStart>=0&&sourceHighlight.SourceLength>0){
            start=sourceHighlight.SourceStart;length=sourceHighlight.SourceLength;
        }
        return start>=0&&length>0&&start+length<=source.Document.TextLength;
    }
    /* AvalonEdit's default arrow handler steps from the caret after clearing selection rather than collapsing to the selected edge. */
    int searchCollapseStart=-1,searchCollapseLength;ICSharpCode.AvalonEdit.Document.TextDocument searchCollapseDocument;
    void ArmSearchSelectionCollapse(int start,int length){searchCollapseStart=start;searchCollapseLength=length;searchCollapseDocument=source==null?null:source.Document;}
    void DisarmSearchSelectionCollapse(){searchCollapseStart=-1;searchCollapseLength=0;searchCollapseDocument=null;}
    void SearchSelectionArrowKey(object sender,System.Windows.Input.KeyEventArgs e){
        if(e.Handled||searchCollapseStart<0||source==null)return;
        if(source.Document==null||!Object.ReferenceEquals(searchCollapseDocument,source.Document)){DisarmSearchSelectionCollapse();return;}
        if(!source.TextArea.IsKeyboardFocusWithin)return;
        System.Windows.Input.Key key=SearchKey(e.Key,e.ImeProcessedKey);
        if(key!=System.Windows.Input.Key.Left&&key!=System.Windows.Input.Key.Right)return;
        System.Windows.Input.ModifierKeys modifiers=CommandModifiers();
        if((modifiers&(System.Windows.Input.ModifierKeys.Shift|System.Windows.Input.ModifierKeys.Control|System.Windows.Input.ModifierKeys.Alt))!=0)return;
        if(source.OwnsActiveComposition)return;
        int start=searchCollapseStart,length=searchCollapseLength;
        DisarmSearchSelectionCollapse();
        if(source.SelectionStart!=start||source.SelectionLength!=length)return;
        e.Handled=true;
        source.Select(key==System.Windows.Input.Key.Left?start:start+length,0);
        MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);
    }
    internal struct SearchProjectionKey {
        internal ICSharpCode.AvalonEdit.Document.TextDocument Document;
        internal object Version;
        internal bool CodeMode;
        internal bool LiveVisible;
        internal MarkdownLivePreview.Session LiveSession;
        internal MarkdownLivePreview.Session.VisibleProjectionKey LiveKey;
        internal bool RegexOn;
        internal bool ScopeActive;
        internal int ScopeStart,ScopeEnd,ScopeId;

        internal bool Equals(SearchProjectionKey other){
            return Object.ReferenceEquals(Document,other.Document)&&
                Object.ReferenceEquals(Version,other.Version)&&
                CodeMode==other.CodeMode&&
                LiveVisible==other.LiveVisible&&
                Object.ReferenceEquals(LiveSession,other.LiveSession)&&
                RegexOn==other.RegexOn&&
                ScopeActive==other.ScopeActive&&ScopeStart==other.ScopeStart&&ScopeEnd==other.ScopeEnd&&ScopeId==other.ScopeId&&
                LiveKey.SameAs(other.LiveKey);
        }
    }
    SearchProjectionKey CurrentSearchProjectionKey(){
        ICSharpCode.AvalonEdit.Document.TextDocument document=source==null?null:source.Document;
        bool liveVisible=LiveVisibleSearch;
        int scopeStart,scopeEnd;bool scoped=SearchScopeBounds(out scopeStart,out scopeEnd);
        return new SearchProjectionKey {
            Document=document,
            Version=document==null?null:document.Version,
            CodeMode=CodeMode,
            LiveVisible=liveVisible,
            LiveSession=liveVisible?livePreview:null,
            LiveKey=liveVisible?livePreview.ProjectionKey():new MarkdownLivePreview.Session.VisibleProjectionKey(),
            RegexOn=RegexOn,
            ScopeActive=scoped,
            ScopeStart=scopeStart,
            ScopeEnd=scopeEnd,
            ScopeId=scoped?searchScopeId:0
        };
    }
    bool SearchScopeBounds(out int start,out int end){
        start=-1;end=-1;
        if(searchScopeDocument==null||source==null||!Object.ReferenceEquals(searchScopeDocument,source.Document))return false;
        start=searchScopeStart.Offset;end=Math.Max(start,searchScopeEnd.Offset);
        return true;
    }
    bool SearchScopeAllows(int start,int end){
        int scopeStart,scopeEnd;
        if(!SearchScopeBounds(out scopeStart,out scopeEnd))return true;
        return start>=scopeStart&&end<=scopeEnd;
    }
    void SearchScopeToggled(bool on){
        if(searchScopeSyncing)return;
        if(on){if(!LockSearchScope()){SetSearchScopeChecked(false);return;}}
        else if(searchScopeDocument!=null)DropSearchScope();
        CancelParallelSearch();SearchCacheReset();ClearProtectedActiveMatch();RefreshSearchNow();
    }
    bool LockSearchScope(){
        TextDocument document=source==null?null:source.Document;
        if(document!=null&&MultiRowRectangle()){ShowStatusNotice(T("여러 줄 사각형 선택에서는 선택 영역만 찾을 수 없습니다."));return false;}
        if(document==null||source.SelectionLength<=0){ShowStatusNotice(T("찾을 영역을 먼저 선택하세요."));return false;}
        int start=source.SelectionStart;
        searchScopeStart=document.CreateAnchor(start);searchScopeStart.MovementType=AnchorMovementType.BeforeInsertion;searchScopeStart.SurviveDeletion=true;
        searchScopeEnd=document.CreateAnchor(start+source.SelectionLength);searchScopeEnd.MovementType=AnchorMovementType.AfterInsertion;searchScopeEnd.SurviveDeletion=true;
        searchScopeDocument=document;searchScopeId++;
        return true;
    }
    void DropSearchScope(){searchScopeDocument=null;searchScopeStart=null;searchScopeEnd=null;searchScopeId++;}
    void SetSearchScopeChecked(bool on){
        if(matchSelection==null||(matchSelection.IsChecked==true)==on)return;
        searchScopeSyncing=true;
        try{matchSelection.IsChecked=on;}finally{searchScopeSyncing=false;}
    }
    void ClearSearchScope(){
        if(searchScopeDocument!=null)DropSearchScope();
        SetSearchScopeChecked(false);
    }
    internal sealed class SearchMap {
        string value;
        internal ITextSource Snapshot;
        internal Func<string> BuildText;
        internal string Text {
            get{
                if(BuildText!=null){value=BuildText();BuildText=null;}
                if(value==null&&Snapshot!=null)value=Snapshot.Text;
                return value??"";
            }
            set{this.value=value;BuildText=null;}
        }
        internal int[] SourceOffsets;
        internal string ParagraphSource;
        internal int[] SourceEnds;
        internal int SourceStartOffset,SourceEndOffset=-1;
        internal bool[] Protected;
        internal int[] SourceOrder;
        internal List<HtmlTableVisibleMap> HtmlMaps;
        internal int[] LineViewStarts,LineDocStarts;
        internal List<int> Lengths;
        internal bool OnlyNonEmptyMatches;
        internal bool TimedOut;
        internal int ScopeStart=-1,ScopeEnd=-1,ScopeTextLength;
        internal int LiteralBase;
        internal bool SplitStartPair,SplitEndPair;
        internal SearchHighlight.MatchRanges HighlightRanges;
        internal SearchMap ForSubset(List<int> lengths){var copy=(SearchMap)MemberwiseClone();copy.Lengths=lengths;copy.OnlyNonEmptyMatches=false;copy.HighlightRanges=null;return copy;}
        static bool IsReorderedCaptionSeparator(int tok,HtmlTableVisibleMap hm){
            int local=tok-hm.VisibleBase;
            return local==hm.CaptionTokenCount&&hm.UnitIds!=null&&local<hm.UnitIds.Length&&hm.UnitIds[local]==-1;
        }
        bool IsReorderedCaptionToken(int tok,out HtmlTableVisibleMap map){
            map=null;
            if(HtmlMaps==null||SourceOffsets==null||tok<0||tok>=SourceOffsets.Length)return false;
            HtmlTableVisibleMap hm=MarkdownLivePreview.Session.FindHtmlMapAt(HtmlMaps,SourceOffsets[tok]);
            if(hm==null||!hm.OutOfOrder||hm.CaptionTokenCount<=0)return false;
            int local=tok-hm.VisibleBase;
            if(local<0)return false;
            if(local<hm.CaptionTokenCount||IsReorderedCaptionSeparator(tok,hm)){map=hm;return true;}
            return false;
        }
        int FindOrderIndex(int[] order,int visToken){
            int keyStart=SourceOffsets[visToken];
            int lo=0,hi=order.Length-1;
            while(lo<=hi){
                int mid=lo+((hi-lo)>>1);
                int cur=order[mid];
                int cmp=SourceOffsets[cur].CompareTo(keyStart);
                if(cmp==0)cmp=cur.CompareTo(visToken);
                if(cmp==0)return mid;
                if(cmp<0)lo=mid+1;
                else hi=mid-1;
            }
            return -1;
        }
        int SkipReorderedCaption(int[] order,int idx){
            HtmlTableVisibleMap hm;
            if(!IsReorderedCaptionToken(order[idx],out hm))return order[idx]+1;
            int capFirstOrd=FindOrderIndex(order,hm.VisibleBase);
            if(capFirstOrd<=0)return 0;
            return order[capFirstOrd-1]+1;
        }
        static void AccumulateOrderSlice(int[] order,int from,int to,ref int minT,ref int maxT,ref int covered){
            if(from>to)return;
            int first=order[from],last=order[to];
            if(first<minT)minT=first;
            if(last>maxT)maxT=last;
            covered+=to-from+1;
        }
        internal bool IsCaptionMatch(int visStart,int sourceOffset){
            if(HtmlMaps==null||SourceOffsets==null)return false;
            HtmlTableVisibleMap hm=MarkdownLivePreview.Session.FindHtmlMapAt(HtmlMaps,sourceOffset);
            return hm!=null&&hm.CaptionTokenCount>0&&hm.CaptionSourceStart>=0&&
                visStart>=hm.VisibleBase&&visStart<hm.VisibleBase+hm.CaptionTokenCount;
        }
        int LowerBoundRange(int lo,int hi,int sourceOffset){
            if(SourceEnds!=null){
                while(lo<hi){
                    int mid=(lo+hi)>>1;
                    if(SourceEnds[mid]<=sourceOffset)lo=mid+1;
                    else hi=mid;
                }
            }else{
                while(lo<hi){
                    int mid=(lo+hi)>>1;
                    if(SourceOffsets[mid]<sourceOffset)lo=mid+1;
                    else hi=mid;
                }
            }
            return lo;
        }
        internal int ReplaceContinuationIndex(int sourceOffset,bool fromCaption){
            if(SourceOffsets==null)return VisibleIndex(sourceOffset,false);
            int count=SourceOffsets.Length;
            if(count==0)return 0;
            if(HtmlMaps!=null){
                HtmlTableVisibleMap hm=MarkdownLivePreview.Session.FindHtmlMapAt(HtmlMaps,sourceOffset);
                if(hm==null&&fromCaption&&sourceOffset>0)hm=MarkdownLivePreview.Session.FindHtmlMapAt(HtmlMaps,sourceOffset-1);
                if(hm!=null){
                    int tableVisEnd=Math.Min(count,hm.VisibleBase+(hm.SourceStarts!=null?hm.SourceStarts.Length:0));
                    int capFirst=Math.Min(count,hm.VisibleBase);
                    int capTextEnd=Math.Min(tableVisEnd,capFirst+hm.CaptionTokenCount);
                    if(fromCaption){
                        if(hm.CaptionSourceStart>=0&&sourceOffset>=hm.CaptionSourceStart&&sourceOffset<=hm.CaptionSourceEnd){
                            if(capFirst>=capTextEnd)return capFirst;
                            return LowerBoundRange(capFirst,capTextEnd,sourceOffset);
                        }
                    }else if(sourceOffset>hm.OpenerOffset){
                        int capBlockEnd=capTextEnd;
                        if(hm.CaptionTokenCount>0&&capTextEnd<tableVisEnd&&IsReorderedCaptionSeparator(capTextEnd,hm))capBlockEnd=capTextEnd+1;
                        return LowerBoundRange(capBlockEnd,tableVisEnd,sourceOffset);
                    }
                }
            }
            return VisibleIndex(sourceOffset,false);
        }
        internal void SelectionVisibleRange(int selStart,int selEnd,out int backVis,out int fwdVis,out bool canMatchCurrent){
            if(selStart>=selEnd){backVis=fwdVis=VisibleIndex(selStart,false);canMatchCurrent=true;return;}
            if(SourceOffsets==null||SourceOffsets.Length==0||SourceOrder==null){
                int s=VisibleIndex(selStart,false),e=VisibleIndex(selEnd,true);
                if(e<s)e=s;
                backVis=s;fwdVis=e;canMatchCurrent=e>s;return;
            }
            int[] order=SourceOrder;
            int count=SourceOffsets.Length;
            int ordFirst=0,high=count;
            if(SourceEnds!=null){
                while(ordFirst<high){
                    int mid=(ordFirst+high)>>1;
                    if(SourceEnds[order[mid]]<=selStart)ordFirst=mid+1;
                    else high=mid;
                }
            }else{
                while(ordFirst<high){
                    int mid=(ordFirst+high)>>1;
                    if(SourceOffsets[order[mid]]<selStart)ordFirst=mid+1;
                    else high=mid;
                }
            }
            int loEnd=0,hiEnd=count-1,ordLast=-1;
            while(loEnd<=hiEnd){
                int mid=loEnd+((hiEnd-loEnd)>>1);
                if(SourceOffsets[order[mid]]<selEnd){ordLast=mid;loEnd=mid+1;}
                else hiEnd=mid-1;
            }
            int minT=int.MaxValue,maxT=-1,covered=0;
            if(ordFirst<=ordLast){
                int cur=ordFirst;
                if(HtmlMaps!=null&&HtmlMaps.Count>0){
                    int mLo=0,mHi=HtmlMaps.Count;
                    while(mLo<mHi){
                        int mid=(mLo+mHi)>>1;
                        if(HtmlMaps[mid].CloserEndOffset<=selStart)mLo=mid+1;
                        else mHi=mid;
                    }
                    for(int i=mLo;i<HtmlMaps.Count&&HtmlMaps[i].OpenerOffset<selEnd;i++){
                        HtmlTableVisibleMap hm=HtmlMaps[i];
                        if(!hm.OutOfOrder||hm.CaptionTokenCount<=0||hm.CaptionSourceStart<0)continue;
                        int capFirstOrd=FindOrderIndex(order,hm.VisibleBase);
                        if(capFirstOrd<0)continue;
                        int capTextEndOrd=Math.Min(count-1,capFirstOrd+hm.CaptionTokenCount-1);
                        int capBlockEndOrd=capTextEndOrd;
                        if(capTextEndOrd+1<count&&IsReorderedCaptionSeparator(order[capTextEndOrd+1],hm))capBlockEndOrd=capTextEndOrd+1;
                        if(capBlockEndOrd<cur)continue;
                        if(hm.CaptionImplicitRowSep>=0&&selStart>=hm.CaptionSourceStart&&selEnd<=hm.CaptionSourceEnd){
                            int impSepOrd=FindOrderIndex(order,hm.VisibleBase+hm.CaptionImplicitRowSep);
                            if(impSepOrd>=cur&&impSepOrd<=ordLast&&impSepOrd<capFirstOrd){
                                AccumulateOrderSlice(order,cur,impSepOrd-1,ref minT,ref maxT,ref covered);
                                cur=impSepOrd+1;
                                if(cur>ordLast)break;
                            }
                        }
                        if(capFirstOrd>ordLast)break;
                        AccumulateOrderSlice(order,cur,Math.Min(ordLast,capFirstOrd-1),ref minT,ref maxT,ref covered);
                        AccumulateOrderSlice(order,Math.Max(cur,capFirstOrd),Math.Min(ordLast,capTextEndOrd),ref minT,ref maxT,ref covered);
                        cur=Math.Max(cur,capBlockEndOrd+1);
                        if(cur>ordLast)break;
                    }
                }
                AccumulateOrderSlice(order,cur,ordLast,ref minT,ref maxT,ref covered);
            }
            if(covered>0){
                backVis=minT;fwdVis=maxT+1;canMatchCurrent=covered==maxT-minT+1;return;
            }
            fwdVis=VisibleIndex(selEnd,true);
            backVis=VisibleIndex(selStart,false);
            if(HtmlMaps!=null){
                HtmlTableVisibleMap startMap=MarkdownLivePreview.Session.FindHtmlMapAt(HtmlMaps,selStart);
                if(startMap!=null&&startMap.OutOfOrder&&startMap.CaptionTokenCount>0&&
                    startMap.CaptionSourceStart>=0&&selStart>=startMap.CaptionSourceStart&&
                    selStart<startMap.CaptionSourceEnd&&selEnd>startMap.CaptionSourceEnd&&
                    backVis==Math.Min(count,startMap.VisibleBase+startMap.CaptionTokenCount)){
                    backVis=VisibleIndex(startMap.CaptionSourceEnd,false);
                }
            }
            canMatchCurrent=false;
        }
        internal int VisibleIndex(int sourceOffset){return VisibleIndex(sourceOffset,false);}
        internal int VisibleIndex(int sourceOffset,bool isEnd){
            if(SourceOffsets!=null){
                int count=SourceOffsets.Length;
                if(count==0)return 0;
                if(HtmlMaps!=null){
                    HtmlTableVisibleMap hm=MarkdownLivePreview.Session.FindHtmlMapAt(HtmlMaps,sourceOffset);
                    if(hm!=null&&hm.CaptionTokenCount>0&&hm.CaptionSourceStart>=0&&
                        (isEnd?(sourceOffset>hm.CaptionSourceStart&&sourceOffset<=hm.CaptionSourceEnd):(sourceOffset>=hm.CaptionSourceStart&&sourceOffset<hm.CaptionSourceEnd))){
                        int first=hm.VisibleBase,capEnd=Math.Min(count,first+hm.CaptionTokenCount);
                        if(first>=capEnd)return Math.Min(count,first);
                        if(isEnd){
                            int lo=first,hi=capEnd-1,hit=-1;
                            while(lo<=hi){
                                int mid=lo+((hi-lo)>>1);
                                if(SourceOffsets[mid]<sourceOffset){hit=mid;lo=mid+1;}
                                else hi=mid-1;
                            }
                            return hit<first?first:hit+1;
                        }
                        int lo2=first,hi2=capEnd;
                        if(SourceEnds!=null){
                            while(lo2<hi2){
                                int mid=(lo2+hi2)>>1;
                                if(SourceEnds[mid]<=sourceOffset)lo2=mid+1;
                                else hi2=mid;
                            }
                        }else{
                            while(lo2<hi2){
                                int mid=(lo2+hi2)>>1;
                                if(SourceOffsets[mid]<sourceOffset)lo2=mid+1;
                                else hi2=mid;
                            }
                        }
                        return lo2;
                    }
                }
                int[] order=SourceOrder;
                if(isEnd){
                    int lo=0,hi=count-1,hit=-1;
                    while(lo<=hi){
                        int mid=lo+((hi-lo)>>1);
                        int tok=order!=null?order[mid]:mid;
                        if(SourceOffsets[tok]<sourceOffset){hit=mid;lo=mid+1;}
                        else hi=mid-1;
                    }
                    if(hit<0)return 0;
                    return order!=null?SkipReorderedCaption(order,hit):hit+1;
                }
                int low=0,high=count,midIdx;
                if(SourceEnds!=null){
                    while(low<high){
                        midIdx=(low+high)>>1;
                        int tok=order!=null?order[midIdx]:midIdx;
                        if(SourceEnds[tok]<=sourceOffset)low=midIdx+1;
                        else high=midIdx;
                    }
                }else{
                    while(low<high){
                        midIdx=(low+high)>>1;
                        int tok=order!=null?order[midIdx]:midIdx;
                        if(SourceOffsets[tok]<sourceOffset)low=midIdx+1;
                        else high=midIdx;
                    }
                }
                if(low>=count)return count;
                if(order==null)return low;
                int next=order[low];
                if(sourceOffset<SourceOffsets[next])return low==0?0:SkipReorderedCaption(order,low-1);
                HtmlTableVisibleMap nextMap;
                if(IsReorderedCaptionToken(next,out nextMap))return SkipReorderedCaption(order,low);
                return next;
            }
            if(LineDocStarts!=null){
                if(sourceOffset<=LineDocStarts[0])return ScopeStart>=0&&sourceOffset<ScopeStart?sourceOffset-LineDocStarts[0]:0;
                int last=LineDocStarts.Length-1;
                if(sourceOffset>=LineDocStarts[last])return LineViewStarts[last]+(ScopeStart>=0?sourceOffset-LineDocStarts[last]:0);
                int low=0,high=last-1;
                while(low<high){int mid=(low+high+1)>>1;if(LineDocStarts[mid]<=sourceOffset)low=mid;else high=mid-1;}
                return LineViewStarts[low]+Math.Min(sourceOffset-LineDocStarts[low],LineViewStarts[low+1]-LineViewStarts[low]);
            }
            return sourceOffset;
        }
        internal int DocumentOffset(int viewOffset){
            int line=-1;
            return AdvanceDocumentOffset(viewOffset,ref line);
        }
        internal int AdvanceDocumentOffset(int viewOffset,ref int line){
            if(LineViewStarts==null)return viewOffset;
            if(viewOffset<=0)return LineDocStarts[0];
            int last=LineViewStarts.Length-1;
            if(viewOffset>=LineViewStarts[last])return LineDocStarts[last];
            int low=0,high=last-1;
            if((uint)line<(uint)last&&LineViewStarts[line]<=viewOffset){
                low=line;
                int step=1;
                while(step<=high-low&&LineViewStarts[low+step]<=viewOffset){low+=step;step*=2;}
                high=low+Math.Min(step-1,high-low);
            }
            while(low<high){int mid=(low+high+1)>>1;if(LineViewStarts[mid]<=viewOffset)low=mid;else high=mid-1;}
            line=low;
            return LineDocStarts[low]+(viewOffset-LineViewStarts[low]);
        }
        internal void DocumentRange(int matchPos,int visLen,int documentLength,ref int line,out int start,out int length){
            start=AdvanceDocumentOffset(matchPos,ref line);
            int endOffset=visLen==0?start:AdvanceDocumentOffset(matchPos+visLen,ref line);
            if(start<0)start=0;
            if(start>documentLength)start=documentLength;
            if(endOffset<start)endOffset=start;
            if(endOffset>documentLength)endOffset=documentLength;
            length=endOffset-start;
        }
    }
    ICSharpCode.AvalonEdit.Document.TextDocument rawLfDocument;
    object rawLfVersion;
    string rawLfText;
    int[] rawLfLineViewStarts,rawLfLineDocStarts;
    int rawLfStart=-1,rawLfEnd=-1;
    bool RawLfCurrent(TextDocument document,object version,int start=-1,int end=-1){
        return rawLfText!=null&&rawLfStart==start&&rawLfEnd==end&&Object.ReferenceEquals(rawLfDocument,document)&&Object.ReferenceEquals(rawLfVersion,version);
    }
    void ClearRawLfCache(){rawLfDocument=null;rawLfVersion=null;rawLfText=null;rawLfLineViewStarts=null;rawLfLineDocStarts=null;}
    string RawLfView(out int[] lineViewStarts,out int[] lineDocStarts){
        ICSharpCode.AvalonEdit.Document.TextDocument document=source==null?null:source.Document;
        object version=document==null?null:document.Version;
        if(document!=null&&RawLfCurrent(document,version)){
            lineViewStarts=rawLfLineViewStarts;lineDocStarts=rawLfLineDocStarts;
            return rawLfText;
        }
        string raw=source==null?"":source.Text;
        string text;
        BuildLfView(raw,out text,out lineViewStarts,out lineDocStarts);
        if(document!=null){rawLfDocument=document;rawLfVersion=version;rawLfStart=rawLfEnd=-1;rawLfText=text;rawLfLineViewStarts=lineViewStarts;rawLfLineDocStarts=lineDocStarts;}
        return text;
    }
    internal static void BuildLfView(string raw,out string lfText,out int[] lineViewStarts,out int[] lineDocStarts){
        if(String.IsNullOrEmpty(raw)||raw.IndexOf('\r')<0){
            lfText=raw??"";lineViewStarts=null;lineDocStarts=null;return;
        }
        CompactLfSnapshot(new StringTextSource(raw),System.Threading.CancellationToken.None,out lfText,out lineViewStarts,out lineDocStarts,0);
    }
    static bool SplitsCrLf(ITextSource text,int offset){
        return offset>0&&offset<text.TextLength&&text.GetCharAt(offset)=='\n'&&text.GetCharAt(offset-1)=='\r';
    }
    static void BuildScopedLfView(SearchMap map,ITextSource source,System.Threading.CancellationToken token){
        token.ThrowIfCancellationRequested();
        int start=map.ScopeStart,end=map.ScopeEnd;
        if(start<end&&SplitsCrLf(source,start))start++;
        map.SplitStartPair=SplitsSourcePair(source,start);
        map.SplitEndPair=SplitsSourcePair(source,end);
        if(map.LineViewStarts!=null)return;
        string text;
        ReadLfSnapshot(source.CreateSnapshot(start,end-start),token,out text,out map.LineViewStarts,out map.LineDocStarts,start);
        if(map.LineViewStarts==null){
            map.LineViewStarts=new int[]{0,text.Length};
            map.LineDocStarts=new int[]{start,end};
        }
        if(start<end&&SplitsCrLf(source,end))map.LineDocStarts[map.LineDocStarts.Length-1]++;
        map.Text=text;
    }
    sealed class LfSnapshot {
        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ITextSource,LfSnapshot> Views=
            new System.Runtime.CompilerServices.ConditionalWeakTable<ITextSource,LfSnapshot>();
        static readonly WeakReference latest=new WeakReference(null);
        internal readonly string Text;
        internal readonly int[] ViewStarts,DocStarts;
        internal LfSnapshot(string text,int[] views,int[] docs){Text=text;ViewStarts=views;DocStarts=docs;}
        internal void Remember(ITextSource snapshot){
            lock(Views){
                var previous=latest.Target as ITextSource;
                if(Object.ReferenceEquals(previous,snapshot))return;
                if(previous!=null)Views.Remove(previous);
                Views.Add(snapshot,this);
                latest.Target=snapshot;
            }
        }
    }
    static void BuildSnapshotLfView(ITextSource snapshot,System.Threading.CancellationToken token,out string lfText,out int[] lineViewStarts,out int[] lineDocStarts,int origin=0){
        token.ThrowIfCancellationRequested();
        bool retain=origin==0&&snapshot.TextLength>=ParallelSearchThreshold&&ImmutableSearchSnapshot(snapshot);
        LfSnapshot view;
        if(retain&&LfSnapshot.Views.TryGetValue(snapshot,out view)){
            lfText=view.Text;lineViewStarts=view.ViewStarts;lineDocStarts=view.DocStarts;
            return;
        }
        ReadLfSnapshot(snapshot,token,out lfText,out lineViewStarts,out lineDocStarts,origin);
        if(retain)new LfSnapshot(lfText,lineViewStarts,lineDocStarts).Remember(snapshot);
    }
    static void ReadLfSnapshot(ITextSource snapshot,System.Threading.CancellationToken token,out string lfText,out int[] lineViewStarts,out int[] lineDocStarts,int origin){
        token.ThrowIfCancellationRequested();
        if(!ImmutableSearchSnapshot(snapshot))snapshot=new StringTextSource(snapshot.Text);
        int length=snapshot.TextLength;
        for(int at=0;at<length;){
            token.ThrowIfCancellationRequested();
            int count=Math.Min(SearchBlockSize,length-at);
            if(snapshot.IndexOf('\r',at,count)>=0){
                CompactLfSnapshot(snapshot,token,out lfText,out lineViewStarts,out lineDocStarts,origin);
                return;
            }
            at+=count;
        }
        token.ThrowIfCancellationRequested();
        lfText=snapshot.Text;lineViewStarts=null;lineDocStarts=null;
        token.ThrowIfCancellationRequested();
    }
    sealed class LfPart {
        internal int Start,End,FirstLine,ViewStart,ViewLength,Lines;
        internal SearchBufferWriter Writer;
        internal void Read(ITextSource snapshot,System.Threading.CancellationToken token,IntPtr destination,int[] views,int[] docs,int origin){
            if(Writer==null)Writer=SearchBufferWriter.Rent(snapshot);
            int offset=Start,written=0,line=FirstLine;
            while(offset<End){
                token.ThrowIfCancellationRequested();
                int count=Math.Min(End-offset,SearchBlockSize);
                char[] buffer=Writer.Fill(snapshot,offset,count);
                if(offset+count<End&&buffer[count-1]=='\r')count--;
                if(views==null){
                    for(int i=0;i<count;i++){
                        char c=buffer[i];
                        if(c>'\r')continue;
                        if(c=='\r'){
                            Lines++;
                            if(i+1<count&&buffer[i+1]=='\n'){i++;ViewLength--;}
                        }else if(c=='\n')Lines++;
                    }
                    ViewLength+=count;
                }else{
                    int size=0;
                    for(int i=0;i<count;i++){
                        char c=buffer[i];
                        if(c!='\r'&&c!='\n'){buffer[size++]=c;continue;}
                        if(c=='\r'&&i+1<count&&buffer[i+1]=='\n')i++;
                        buffer[size++]='\n';
                        views[line]=ViewStart+written+size;docs[line++]=origin+offset+i+1;
                    }
                    if(size>ViewLength-written)throw new System.IO.InvalidDataException();
                    Marshal.Copy(buffer,0,IntPtr.Add(destination,checked((ViewStart+written)*2)),size);
                    written+=size;
                }
                offset+=count;
            }
            if(views!=null&&(written!=ViewLength||line!=FirstLine+Lines))throw new System.IO.InvalidDataException();
        }
    }
    static void CompactLfSnapshot(ITextSource snapshot,System.Threading.CancellationToken token,out string lfText,out int[] lineViewStarts,out int[] lineDocStarts,int origin){
        int length=snapshot.TextLength,workers=SearchWorkers(length,length);
        var parts=new LfPart[workers];
        int start=0;
        for(int i=0;i<workers;i++){
            int end=(int)((long)length*(i+1)/workers);
            if(SplitsCrLf(snapshot,end))end++;
            parts[i]=new LfPart {Start=start,End=end};
            start=end;
        }
        var options=new System.Threading.Tasks.ParallelOptions {MaxDegreeOfParallelism=workers,CancellationToken=token};
        try{
            if(workers==1)parts[0].Read(snapshot,token,IntPtr.Zero,null,null,origin);
            else System.Threading.Tasks.Parallel.For(0,workers,options,delegate(int i){parts[i].Read(snapshot,token,IntPtr.Zero,null,null,origin);});
            int lines=1,size=0;
            foreach(var part in parts){
                part.FirstLine=lines;part.ViewStart=size;
                lines+=part.Lines;size+=part.ViewLength;
            }
            token.ThrowIfCancellationRequested();
            int[] views=new int[lines+1],docs=new int[lines+1];
            docs[0]=origin;views[lines]=size;docs[lines]=origin+length;
            // Only the unpublished string is pinned; workers own disjoint slices and join before publication.
            string result=new string('\0',size);
            GCHandle pin=GCHandle.Alloc(result,GCHandleType.Pinned);
            try{
                IntPtr address=pin.AddrOfPinnedObject();
                if(workers==1)parts[0].Read(snapshot,token,address,views,docs,origin);
                else System.Threading.Tasks.Parallel.For(0,workers,options,delegate(int i){parts[i].Read(snapshot,token,address,views,docs,origin);});
            }finally{pin.Free();}
            token.ThrowIfCancellationRequested();
            lfText=result;lineViewStarts=views;lineDocStarts=docs;
        }finally{foreach(var part in parts)if(part.Writer!=null)part.Writer.Release();}
    }
    bool LiveVisibleSearch {get{return CodeMode&&LivePreviewAttached&&livePreview.SearchHiddenMarkup;}}
    static SearchMap FromVisibleProjection(MarkdownLivePreview.Session.VisibleProjection proj){
        return new SearchMap {Text=proj.Text,SourceOffsets=proj.SourceStarts,SourceEnds=proj.SourceEnds,SourceStartOffset=proj.SourceStartOffset,SourceEndOffset=proj.SourceEndOffset,Protected=proj.Protected,SourceOrder=proj.SourceOrder,HtmlMaps=proj.HtmlMaps};
    }
    SearchMap Map(){
        int scopeStart,scopeEnd;
        bool scoped=SearchScopeBounds(out scopeStart,out scopeEnd);
        SearchMap map;
        if(LiveVisibleSearch){
            var projection=scoped&&scopeEnd-scopeStart<ParallelSearchThreshold
                ?livePreview.VisibleProjectionRange(scopeStart,scopeEnd):livePreview.VisibleProjectionNow();
            if(projection==null)return null;
            map=FromVisibleProjection(projection);
        }else map=new SearchMap();
        if(scoped){map.ScopeStart=scopeStart;map.ScopeEnd=scopeEnd;map.ScopeTextLength=source.Document.TextLength;}
        if(map.SourceOffsets!=null)return map;
        if(RegexOn){
            if(scoped)BuildScopedLfView(map,source.Document,System.Threading.CancellationToken.None);
            else map.Text=RawLfView(out map.LineViewStarts,out map.LineDocStarts);
        }else if(scoped){
            map.LiteralBase=scopeStart;
            map.Text=source.Document.GetText(scopeStart,scopeEnd-scopeStart);
        }else map.Text=source.Text;
        return map;
    }
    List<int> Matches(SearchMap map){
        if(Object.ReferenceEquals(map,parallelSearchMap)&&LargeSearchCurrent())return parallelSearchMatches;
        string needle=QueryText();
        if(needle.Length==0)return new List<int>();
        if(RegexOn)return RegexMatches(map,needle);
        if(map.ScopeStart>=0)return ScopedLiteralMatches(map,null,needle,Comparison,System.Threading.CancellationToken.None);
        return ParallelTextMatches(map.Text,needle,Comparison,System.Threading.CancellationToken.None);
    }
    static List<int> SearchScopeRuns(SearchMap map,int textLength,System.Threading.CancellationToken token){
        var runs=new List<int>();
        int start=map.ScopeStart,end=map.ScopeEnd;
        if(end<=start)return runs;
        int[] offsets=map.SourceOffsets;
        if(offsets==null){
            int low=Math.Max(0,map.VisibleIndex(start,false)),high=Math.Min(textLength,map.VisibleIndex(end,true));
            if(high>low){runs.Add(low);runs.Add(high);}
            return runs;
        }
        int[] ends=map.SourceEnds;
        int count=Math.Min(textLength,offsets.Length),runStart=-1;
        for(int k=0;k<count;k++){
            if((k&16383)==0)token.ThrowIfCancellationRequested();
            bool inside=offsets[k]>=start&&(ends!=null?ends[k]:offsets[k]+1)<=end;
            if(inside){if(runStart<0)runStart=k;}
            else if(runStart>=0){runs.Add(runStart);runs.Add(k);runStart=-1;}
        }
        if(runStart>=0){runs.Add(runStart);runs.Add(count);}
        return runs;
    }
    static bool SearchScopeKeeps(SearchMap map,int matchPos,int visLen){
        int start,length;bool isProtected;
        MapMatchSourceRange(map,matchPos,visLen,map.ScopeTextLength,out start,out length,out isProtected);
        return start>=map.ScopeStart&&start+length<=map.ScopeEnd;
    }
    int SelectedStart(SearchMap map){
        if(source.SelectionLength<=0)return map.VisibleIndex(source.SelectionStart,false);
        int backVis,fwdVis;bool canMatch;
        map.SelectionVisibleRange(source.SelectionStart,source.SelectionStart+source.SelectionLength,out backVis,out fwdVis,out canMatch);
        return backVis;
    }
    int SelectedEnd(SearchMap map){
        if(source.SelectionLength<=0)return map.VisibleIndex(source.SelectionStart,false);
        int backVis,fwdVis;bool canMatch;
        map.SelectionVisibleRange(source.SelectionStart,source.SelectionStart+source.SelectionLength,out backVis,out fwdVis,out canMatch);
        return fwdVis;
    }
    ICSharpCode.AvalonEdit.Document.TextDocument protectedActiveDoc;object protectedActiveVersion;int protectedActiveVisStart=-1,protectedActiveCaret=-1;string protectedActiveQuery;StringComparison protectedActiveComparison;SearchProjectionKey protectedActiveKey;
    void ClearProtectedActiveMatch(){protectedActiveDoc=null;protectedActiveVersion=null;protectedActiveVisStart=-1;protectedActiveCaret=-1;protectedActiveQuery=null;protectedActiveKey=new SearchProjectionKey();}
    int activeSelectionStart,activeSelectionLength,activeVisibleLength;
    void SetActiveMatch(int visStart,int visibleLength){
        protectedActiveDoc=source==null?null:source.Document;
        protectedActiveVersion=protectedActiveDoc==null?null:protectedActiveDoc.Version;
        protectedActiveVisStart=visStart;protectedActiveCaret=source.CaretOffset;
        activeSelectionStart=source.SelectionStart;activeSelectionLength=source.SelectionLength;activeVisibleLength=visibleLength;
        selectionSearch=null;
        protectedActiveQuery=QueryText();protectedActiveComparison=Comparison;protectedActiveKey=CurrentSearchProjectionKey();
    }
    int Current(SearchMap map,List<int> matches){
        if(map.SourceStartOffset>0&&source.SelectionStart<map.SourceStartOffset)return -1;
        if(map.ScopeStart>=0&&(source.SelectionStart<map.ScopeStart||source.SelectionStart+source.SelectionLength>map.ScopeEnd))return -1;
        if(protectedActiveVisStart>=0&&source.SelectionStart==activeSelectionStart&&source.SelectionLength==activeSelectionLength&&
            Object.ReferenceEquals(protectedActiveDoc,source.Document)&&
            Object.ReferenceEquals(protectedActiveVersion,source.Document.Version)&&
            source.CaretOffset==protectedActiveCaret&&
            protectedActiveQuery==QueryText()&&protectedActiveComparison==Comparison&&
            protectedActiveKey.Equals(CurrentSearchProjectionKey())){
            int pFound=matches.BinarySearch(protectedActiveVisStart);
            if(pFound>=0&&(map.Lengths==null||pFound<map.Lengths.Count&&map.Lengths[pFound]==activeVisibleLength))return pFound;
        }
        int start,end;bool canMatch;
        if(source.SelectionLength<=0){start=end=map.VisibleIndex(source.SelectionStart,false);canMatch=true;}
        else map.SelectionVisibleRange(source.SelectionStart,source.SelectionStart+source.SelectionLength,out start,out end,out canMatch);
        if(!canMatch)return -1;
        if(map.Lengths==null){if(end-start!=QueryText().Length)return -1;int plain=matches.BinarySearch(start);return plain>=0?plain:-1;}
        int found=matches.BinarySearch(start);if(found<0||found>=map.Lengths.Count)return -1;return map.Lengths[found]==end-start?found:-1;
    }
    bool RegexOn {get{return matchRegex!=null&&matchRegex.IsChecked==true;}}
    Rx.Regex searchRegexCache;string searchRegexPattern;Rx.RegexOptions searchRegexOptions;bool searchRegexInvalid,searchRegexBackground;
    Rx.RegexOptions SearchRegexOptionsNow(){return Rx.RegexOptions.Multiline|Rx.RegexOptions.CultureInvariant|(matchCase!=null&&matchCase.IsChecked==true?Rx.RegexOptions.None:Rx.RegexOptions.IgnoreCase);}
    internal Rx.Regex SearchRegex(string pattern,Rx.RegexOptions options){
        bool background=UsesParallelSearch;
        if(searchRegexPattern!=pattern||searchRegexOptions!=options||searchRegexBackground!=background||(searchRegexCache==null&&!searchRegexInvalid)){
            searchRegexPattern=pattern;searchRegexOptions=options;searchRegexBackground=background;searchRegexCache=null;searchRegexInvalid=false;
            try{searchRegexCache=new Rx.Regex(pattern,options,TimeSpan.FromMilliseconds(background?2000:100));}
            catch(ArgumentException){searchRegexInvalid=true;}
        }
        return searchRegexCache;
    }
    static bool ValidSurrogateSpan(string text,int start,int length){
        return start>=0&&length>=0&&start<=text.Length-length&&
            (start==0||!Char.IsSurrogatePair(text,start-1))&&
            (start+length==0||!Char.IsSurrogatePair(text,start+length-1));
    }
    static bool SplitsSourcePair(ITextSource text,int offset){
        return offset>0&&offset<text.TextLength&&Char.IsLowSurrogate(text.GetCharAt(offset))&&Char.IsHighSurrogate(text.GetCharAt(offset-1));
    }
    static bool HasUnpairedSurrogate(string text){
        for(int i=0;i<text.Length;i++){
            if(!Char.IsSurrogate(text[i]))continue;
            if(!Char.IsSurrogatePair(text,i))return true;
            i++;
        }
        return false;
    }
    static bool ValidMatchSpan(SearchMap map,int start,int length){
        return map.Lengths==null&&map.SourceOffsets==null||
            !(map.SplitStartPair&&start==0)&&!(map.SplitEndPair&&start+length==map.Text.Length)&&ValidSurrogateSpan(map.Text,start,length);
    }
    static bool SplitsMapSourcePair(SearchMap map,int index){
        string text=map.Text;
        if(index<=0||index>=text.Length||!Char.IsHighSurrogate(text[index-1])||!Char.IsLowSurrogate(text[index]))return false;
        int[] offsets=map.SourceOffsets,ends=map.SourceEnds;
        if(offsets==null)return true;
        return index<offsets.Length&&offsets[index]==offsets[index-1]+1&&(ends==null||ends[index-1]==offsets[index]);
    }
    struct MapRegexMatch {
        internal readonly Rx.Match Match;
        internal readonly int RunStart,RunEnd;
        internal int Index {get{return RunStart+Match.Index;}}
        internal int Length {get{return Match.Length;}}
        internal MapRegexMatch(Rx.Match match,int runStart,int runEnd){Match=match;RunStart=runStart;RunEnd=runEnd;}
    }
    struct MapRegexCursor {
        readonly SearchMap map;
        readonly string text;
        readonly List<int> runs;
        int next,start,end;
        string run;
        Rx.Match found;
        internal MapRegexCursor(SearchMap map,System.Threading.CancellationToken token){
            this.map=map;text=map.Text;
            runs=map.ScopeStart<0?null:SearchScopeRuns(map,text.Length,token);
            next=start=0;end=text.Length;run=runs==null?text:null;found=null;
        }
        internal bool MoveNext(Rx.Regex regex,System.Threading.CancellationToken token,int budgetMilliseconds,System.Diagnostics.Stopwatch clock,out MapRegexMatch match){
            while(true){
                if(run==null){
                    if(runs==null||next>=runs.Count){match=default(MapRegexMatch);return false;}
                    start=runs[next++];end=runs[next++];run=text.Substring(start,end-start);
                }
                found=NextRegexMatch(regex,run,found,token,budgetMilliseconds,clock);
                if(found==null){run=null;continue;}
                int index=start+found.Index;
                if(found.Length==0?SplitsMapSourcePair(map,index):runs!=null&&!ValidMatchSpan(map,index,found.Length))continue;
                if(runs!=null&&!SearchScopeKeeps(map,index,found.Length))continue;
                match=new MapRegexMatch(found,start,end);return true;
            }
        }
    }
    static IEnumerable<MapRegexMatch> EnumerateMapRegex(SearchMap map,Rx.Regex regex,System.Threading.CancellationToken token,int budgetMilliseconds,System.Diagnostics.Stopwatch clock){
        if(clock==null)clock=System.Diagnostics.Stopwatch.StartNew();
        var cursor=new MapRegexCursor(map,token);
        MapRegexMatch match;
        while(cursor.MoveNext(regex,token,budgetMilliseconds,clock,out match))yield return match;
    }
    static IEnumerable<Rx.Match> EnumerateRegex(Rx.Regex regex,string text,System.Threading.CancellationToken token,int budgetMilliseconds,System.Diagnostics.Stopwatch clock=null){
        if(clock==null)clock=System.Diagnostics.Stopwatch.StartNew();
        Rx.Match found=null;
        while((found=NextRegexMatch(regex,text,found,token,budgetMilliseconds,clock))!=null)yield return found;
    }
    static Rx.Match NextRegexMatch(Rx.Regex regex,string text,Rx.Match found,System.Threading.CancellationToken token,int budgetMilliseconds,System.Diagnostics.Stopwatch clock){
        while(true){
            CheckRegexBudget(regex,text,token,budgetMilliseconds,clock);
            found=found==null?regex.Match(text):found.NextMatch();
            CheckRegexBudget(regex,text,token,budgetMilliseconds,clock);
            if(!found.Success)return null;
            if(found.Length==0||ValidSurrogateSpan(text,found.Index,found.Length))return found;
        }
    }
    static long CheckRegexBudget(Rx.Regex regex,string text,System.Threading.CancellationToken token,int budgetMilliseconds,System.Diagnostics.Stopwatch clock){
        token.ThrowIfCancellationRequested();
        long now=clock.ElapsedMilliseconds;
        if(now>=budgetMilliseconds)throw new Rx.RegexMatchTimeoutException(text,regex.ToString(),TimeSpan.FromMilliseconds(budgetMilliseconds));
        return now;
    }
    static void ScanRegex(Rx.Regex regex,string text,List<int> starts,List<int> lengths,System.Threading.CancellationToken token,int budgetMilliseconds){
        if(regex==null||String.IsNullOrEmpty(text))return;
        foreach(Rx.Match found in EnumerateRegex(regex,text,token,budgetMilliseconds,null)){starts.Add(found.Index);lengths.Add(found.Length);}
    }
    static LiteralSkip LinearRegexPrefix(Rx.Regex regex,string pattern){
        const Rx.RegexOptions allowed=Rx.RegexOptions.IgnoreCase|Rx.RegexOptions.Multiline|Rx.RegexOptions.Singleline|Rx.RegexOptions.CultureInvariant|Rx.RegexOptions.Compiled|Rx.RegexOptions.ExplicitCapture;
        if((regex.Options&~allowed)!=0||pattern.Length==0||pattern.Length>SearchBlockSize)return null;
        bool ignoreCase=(regex.Options&Rx.RegexOptions.IgnoreCase)!=0;
        if(ignoreCase&&(regex.Options&Rx.RegexOptions.CultureInvariant)==0)return null;
        int width=pattern.Length;
        bool afterRepeat=false,space=false;
        for(int i=0;i<pattern.Length;i++){
            char c=pattern[i];
            bool repeat=c=='\\',white;
            if(repeat){
                if(i==0||i+2>=pattern.Length||pattern[i+2]!='+'||(pattern[i+1]!='s'&&pattern[i+1]!='S'))return null;
                width=Math.Min(width,i);
                white=pattern[i+1]=='s';i+=2;
            }else{
                if(".^$*+?{}[]()|".IndexOf(c)>=0||Char.IsSurrogate(c))return null;
                if(ignoreCase&&c>=128&&Char.ToUpperInvariant(c)!=Char.ToLowerInvariant(c))return null;
                white=Char.IsWhiteSpace(c);
            }
            if(afterRepeat&&space==white)return null;
            afterRepeat=repeat;space=white;
        }
        return new LiteralSkip(pattern.Substring(0,width),ignoreCase,true);
    }
    static long LinearRegexTime(Rx.Regex regex,string text,System.Threading.CancellationToken token,int budget,System.Diagnostics.Stopwatch clock,long started){
        long now=CheckRegexBudget(regex,text,token,budget,clock);
        if(regex.MatchTimeout!=Rx.Regex.InfiniteMatchTimeout&&now-started>=regex.MatchTimeout.TotalMilliseconds)
            throw new Rx.RegexMatchTimeoutException(text,regex.ToString(),regex.MatchTimeout);
        return now;
    }
    static bool CollectLinearRegex(Rx.Regex regex,string text,List<int> starts,List<int> lengths,System.Threading.CancellationToken token,int budget,System.Diagnostics.Stopwatch clock){
        token.ThrowIfCancellationRequested();
        if(regex.GetType()!=typeof(Rx.Regex))return false;
        string pattern=regex.ToString();
        LiteralSkip prefix=LinearRegexPrefix(regex,pattern);
        if(prefix==null)return false;
        int width=prefix.Word.Length,at=0,limit=text.Length-width+1,lastCheck=0;
        bool ignoreCase=(regex.Options&Rx.RegexOptions.IgnoreCase)!=0;
        bool timed=regex.MatchTimeout!=Rx.Regex.InfiniteMatchTimeout;
        long started=CheckRegexBudget(regex,text,token,budget,clock),rejected=0;
        while(at<limit){
            int stop=at+Math.Min(limit-at,SearchBlockSize);
            int hit=prefix.Find(text,null,at,stop);
            if(hit==LiteralSkip.UseFramework)return false;
            if(hit<0){
                LinearRegexTime(regex,text,token,budget,clock,started);
                at=stop;continue;
            }
            int end=hit+width,i=width;
            for(;i<pattern.Length;i++){
                char c=pattern[i];
                if(c=='\\'){
                    bool white=pattern[i+1]=='s';
                    int first=end;
                    while(end<text.Length&&Char.IsWhiteSpace(text[end])==white){
                        end++;
                        if((end&(SearchBlockSize-1))==0)LinearRegexTime(regex,text,token,budget,clock,started);
                    }
                    if(first==end)break;
                    i+=2;
                }else{
                    if(end==text.Length||text[end]!=c&&(!ignoreCase||Char.ToLowerInvariant(text[end])!=Char.ToLowerInvariant(c)))break;
                    end++;
                }
            }
            if(i<pattern.Length){
                LinearRegexTime(regex,text,token,budget,clock,started);
                rejected+=end-hit;
                if(rejected>text.Length)return false;
                at=hit+1;continue;
            }
            if(timed||end-lastCheck>=SearchBlockSize){
                started=LinearRegexTime(regex,text,token,budget,clock,started);
                lastCheck=end;
            }
            if(ValidSurrogateSpan(text,hit,end-hit)){starts.Add(hit);lengths.Add(end-hit);}
            at=end;
        }
        CheckRegexBudget(regex,text,token,budget,clock);
        return true;
    }
    static List<int> CollectRegexMatches(SearchMap map,Rx.Regex regex,System.Threading.CancellationToken token,int budgetMilliseconds){
        token.ThrowIfCancellationRequested();
        var starts=new List<int>();var lengths=new List<int>();
        map.Lengths=lengths;map.OnlyNonEmptyMatches=true;
        if(regex!=null){
            try{
                var clock=System.Diagnostics.Stopwatch.StartNew();
                if(map.ScopeStart<0&&CollectLinearRegex(regex,map.Text,starts,lengths,token,budgetMilliseconds,clock))return starts;
                starts.Clear();lengths.Clear();
                var cursor=new MapRegexCursor(map,token);
                MapRegexMatch found;
                while(cursor.MoveNext(regex,token,budgetMilliseconds,clock,out found)){
                    starts.Add(found.Index);lengths.Add(found.Length);
                    if(found.Length==0)map.OnlyNonEmptyMatches=false;
                }
            }
            catch(Rx.RegexMatchTimeoutException){starts.Clear();lengths.Clear();map.TimedOut=true;}
        }
        return starts;
    }
    List<int> RegexMatches(SearchMap map,string pattern){
        return CollectRegexMatches(map,SearchRegex(pattern,SearchRegexOptionsNow()),System.Threading.CancellationToken.None,200);
    }
    void RegexOptionChanged(){CancelParallelSearch();SearchCacheReset();ClearProtectedActiveMatch();RefreshSearchNow();}
    void UpdateRegexTip(){
        bool invalid=false;
        if(RegexOn){string pattern=QueryText();if(pattern.Length>0){SearchRegex(pattern,SearchRegexOptionsNow());invalid=searchRegexInvalid;}}
        object tip=invalid?T("정규식이 올바르지 않습니다"):null;
        if(!Object.Equals(query.ToolTip,tip))query.ToolTip=tip;
    }
    static int LenAt(SearchMap map,int index,int plainLength){return map.Lengths==null?plainLength:map.Lengths[index];}
    sealed class SearchSourceWriter : System.IO.TextWriter {
        StringBuilder output;
        public override Encoding Encoding {get{return System.Text.Encoding.Unicode;}}
        public override void Write(char value){output.Append(value);}
        public override void Write(char[] buffer,int index,int count){output.Append(buffer,index,count);}
        public override void Write(string value){output.Append(value);}
        internal void Append(StringBuilder target,ITextSource source,int offset,int length){
            if(length==0)return;
            output=target;
            source.WriteTextTo(this,offset,length);
            output=null;
        }
    }
    static void AppendProjected(StringBuilder target,SearchMap map,ITextSource raw,int start,int end,string newline){
        string text=map.Text;
        int copied=start;
        for(int at;copied<end&&(at=text.IndexOf('\n',copied,end-copied))>=0;copied=at+1){
            target.Append(text,copied,at-copied);
            int stop=map.SourceEnds!=null?map.SourceEnds[at]:map.SourceOffsets[at]+1;
            char last=stop>0&&stop<=raw.TextLength?raw.GetCharAt(stop-1):'\0';
            if(last=='\n')target.Append(stop>1&&raw.GetCharAt(stop-2)=='\r'?"\r\n":"\n");
            else if(last=='\r')target.Append('\r');
            else target.Append(newline);
        }
        if(copied<end)target.Append(text,copied,end-copied);
    }
    static void AppendMatchGroup(StringBuilder target,MapRegexMatch match,int groupNum,SearchMap map,ITextSource raw,SearchSourceWriter writer,string newline){
        if(groupNum<0)return;
        Rx.Group g=match.Match.Groups[groupNum];
        if(!g.Success||g.Length==0)return;
        int index=match.RunStart+g.Index;
        if(map.SourceOffsets!=null){AppendProjected(target,map,raw,index,index+g.Length,newline);return;}
        int dStart=map.DocumentOffset(index);
        int dEnd=map.DocumentOffset(index+g.Length);
        if(dEnd-dStart==g.Length&&map.Text.IndexOf('\n',index,g.Length)<0)target.Append(map.Text,index,g.Length);
        else writer.Append(target,raw,dStart,dEnd-dStart);
    }
    static string ExpandMatchReplacement(MapRegexMatch match,Rx.Regex regex,SearchMap map,string replaceWith,ITextSource raw,SearchSourceWriter writer,string newline){
        bool projected=map.SourceOffsets!=null;
        if(!projected&&map.LineViewStarts==null)return match.Match.Result(replaceWith);
        int contextStart=map.ScopeStart<0?0:Math.Max(map.ScopeStart,map.DocumentOffset(match.RunStart));
        int contextEnd=map.ScopeStart<0?raw.TextLength:Math.Min(map.ScopeEnd,map.DocumentOffset(match.RunEnd));
        var sb=new StringBuilder(replaceWith.Length+16);
        int i=0,len=replaceWith.Length;
        while(i<len){
            int dollar=replaceWith.IndexOf('$',i);
            if(dollar<0){sb.Append(replaceWith,i,len-i);break;}
            if(dollar>i)sb.Append(replaceWith,i,dollar-i);
            if(dollar+1>=len){sb.Append('$');break;}
            char next=replaceWith[dollar+1];
            if(next=='$'){sb.Append('$');i=dollar+2;continue;}
            if(next=='&'){AppendMatchGroup(sb,match,0,map,raw,writer,newline);i=dollar+2;continue;}
            if(next=='+'){
                int[] groupNumbers=regex.GetGroupNumbers();
                int lastGroup=groupNumbers[groupNumbers.Length-1];
                if(lastGroup>=0)AppendMatchGroup(sb,match,lastGroup,map,raw,writer,newline);
                i=dollar+2;continue;
            }
            if(projected&&(next=='`'||next=='\''||next=='_')){
                AppendProjected(sb,map,raw,next=='\''?match.Index+match.Length:match.RunStart,next=='`'?match.Index:match.RunEnd,newline);
                i=dollar+2;continue;
            }
            if(next=='`'){
                int dStart=Math.Min(contextEnd,map.DocumentOffset(match.Index));
                writer.Append(sb,raw,contextStart,dStart-contextStart);
                i=dollar+2;continue;
            }
            if(next=='\''){
                int dEnd=Math.Min(contextEnd,map.DocumentOffset(match.Index+match.Length));
                writer.Append(sb,raw,dEnd,contextEnd-dEnd);
                i=dollar+2;continue;
            }
            if(next=='_'){writer.Append(sb,raw,contextStart,contextEnd-contextStart);i=dollar+2;continue;}
            if(next=='{'){
                int close=replaceWith.IndexOf('}',dollar+2);
                if(close>dollar+2){
                    string gName=replaceWith.Substring(dollar+2,close-dollar-2);
                    bool allDigits=true;
                    for(int di=0;di<gName.Length;di++){char dc=gName[di];if(dc<'0'||dc>'9'){allDigits=false;break;}}
                    if(allDigits){
                        int num;
                        if(!Int32.TryParse(gName,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out num))
                            return match.Match.Result(replaceWith);
                        if(regex.GroupNameFromNumber(num).Length>0){AppendMatchGroup(sb,match,num,map,raw,writer,newline);i=close+1;continue;}
                    }else{
                        int gNum=regex.GroupNumberFromName(gName);
                        if(gNum>=0){AppendMatchGroup(sb,match,gNum,map,raw,writer,newline);i=close+1;continue;}
                    }
                }
                sb.Append('$');i=dollar+1;continue;
            }
            if(next>='0'&&next<='9'){
                int dEnd=dollar+2;
                while(dEnd<len&&replaceWith[dEnd]>='0'&&replaceWith[dEnd]<='9')dEnd++;
                int num;
                if(!Int32.TryParse(replaceWith.Substring(dollar+1,dEnd-dollar-1),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out num))
                    return match.Match.Result(replaceWith);
                if(regex.GroupNameFromNumber(num).Length>0)AppendMatchGroup(sb,match,num,map,raw,writer,newline);
                else sb.Append(replaceWith,dollar,dEnd-dollar);
                i=dEnd;continue;
            }
            sb.Append('$');i=dollar+1;
        }
        return sb.ToString();
    }
    sealed class RegexReplacementValues {
        internal string[] Values;
        internal bool TooLarge,TimedOut,InvalidSurrogate;
    }
    static RegexReplacementValues ResolveRegexValues(SearchMap map,List<int> matches,Rx.Regex regex,ICSharpCode.AvalonEdit.Document.ITextSource raw,string replaceWith,int singleTargetIndex,System.Threading.CancellationToken token,int budget,string newline){
        var result=new RegexReplacementValues();
        if(regex==null||singleTargetIndex>=matches.Count)return result;
        try{
            var values=new string[singleTargetIndex>=0?1:matches.Count];
            var writer=new SearchSourceWriter();
            int index=0;long removed=0,inserted=0;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            foreach(MapRegexMatch found in EnumerateMapRegex(map,regex,token,budget,clock)){
                if(index>=matches.Count||found.Index!=matches[index]||found.Length!=map.Lengths[index])return result;
                if(singleTargetIndex<0||index==singleTargetIndex){
                    string expanded=ExpandMatchReplacement(found,regex,map,replaceWith,raw,writer,newline);
                    int at,len;bool prot;
                    MapMatchSourceRange(map,found.Index,found.Length,raw.TextLength,out at,out len,out prot,index);
                    bool noOp=singleTargetIndex>=0&&found.Length==0&&expanded.Length==0;
                    if(!noOp&&(!ValidMatchSpan(map,found.Index,found.Length)||HasUnpairedSurrogate(expanded))){
                        result.InvalidSurrogate=true;return result;
                    }
                    CheckRegexBudget(regex,map.Text,token,budget,clock);
                    removed+=len;inserted+=expanded.Length;
                    if(inserted>Math.Max(ReplaceAllLimit,raw.TextLength)){result.TooLarge=true;return result;}
                    values[singleTargetIndex>=0?0:index]=expanded;
                    if(singleTargetIndex>=0||index==matches.Count-1){
                        if(ReplaceProjectionTooLarge(raw.TextLength,removed,inserted))result.TooLarge=true;
                        else result.Values=values;
                        return result;
                    }
                }
                index++;
            }
        }catch(Rx.RegexMatchTimeoutException){result.TimedOut=true;}
        catch(ArgumentException){}
        catch(OutOfMemoryException){result.TooLarge=true;}
        return result;
    }
    System.Threading.CancellationTokenSource replaceExpansion;
    void CancelReplaceExpansion(){if(replaceExpansion!=null){replaceExpansion.Cancel();replaceExpansion=null;}}
    async void WithReplacementValues(SearchMap map,List<int> matches,string replaceWith,int singleTargetIndex,Action<string[]> apply){
        if(map.Lengths==null||replaceWith.IndexOf('$')<0){apply(null);return;}
        var regex=SearchRegex(QueryText(),SearchRegexOptionsNow());
        var raw=source.Document.CreateSnapshot();string newline=documentNewline;
        RegexReplacementValues result;
        if(UsesParallelSearch){
            var request=new System.Threading.CancellationTokenSource();replaceExpansion=request;
            var token=request.Token;
            int start=source.SelectionStart,length=source.SelectionLength,caret=source.CaretOffset;
            var session=LivePreviewAttached?livePreview:null;
            var rowVisibility=replaceRow.Visibility;
            RefreshReplaceButtonState();
            try{
                result=await System.Threading.Tasks.Task.Run(delegate{return ResolveRegexValues(map,matches,regex,raw,replaceWith,singleTargetIndex,token,5000,newline);},token);
                if(replaceExpansion!=request||!ReplaceAllowed()||EditorOwnsComposition()||searchBusy||ReplacementText()!=replaceWith||
                    replaceRow.Visibility!=rowVisibility||!Object.ReferenceEquals(session,LivePreviewAttached?livePreview:null))return;
                SearchMap current;List<int> currentMatches;
                if(!TryGetCurrentSearch(out current,out currentMatches)||!Object.ReferenceEquals(current,map))return;
                if(singleTargetIndex>=0&&(source.SelectionStart!=start||source.SelectionLength!=length||source.CaretOffset!=caret||Current(map,matches)!=singleTargetIndex))return;
            }catch(OperationCanceledException){return;}
            finally{if(replaceExpansion==request){replaceExpansion=null;RefreshReplaceButtonState();}request.Dispose();}
        }else{
            result=ResolveRegexValues(map,matches,regex,raw,replaceWith,singleTargetIndex,System.Threading.CancellationToken.None,200,newline);
        }
        if(result.TooLarge)ShowStatusNotice(T("결과가 너무 커서 바꾸지 않았습니다."));
        else if(result.TimedOut)ShowStatusNotice(T("시간 초과"));
        else if(result.InvalidSurrogate)ShowPasteStructureRefusal();
        else if(result.Values!=null)apply(result.Values);
    }
    SearchMap searchCacheMap;List<int> searchCacheMatches;string searchCacheQuery;StringComparison searchCacheComparison;
    ICSharpCode.AvalonEdit.Document.TextDocument searchCacheSource;object searchCacheVersion;
    SearchProjectionKey searchCacheKey;
    bool searchTextStale,searchTextPending;
    System.Windows.Threading.DispatcherTimer searchRefreshTimer;
    const int SearchRefreshDelay=250;
    int searchRefreshRetries;
    SourceEditor searchHookSource;
    ICSharpCode.AvalonEdit.Document.TextDocument searchHookDocument;
    MarkdownLivePreview.Session searchHookSession;
    void SetSearchProjectionHook(MarkdownLivePreview.Session session){
        if(Object.ReferenceEquals(searchHookSession,session))return;
        if(searchHookSession!=null)searchHookSession.SearchProjectionChanged-=SearchProjectionInvalidated;
        searchHookSession=session;
        if(session!=null)session.SearchProjectionChanged+=SearchProjectionInvalidated;
    }
    void SyncSearchProjectionHook(){SetSearchProjectionHook(!searchWindowClosed&&searchHost.Visibility==Visibility.Visible&&LiveVisibleSearch?livePreview:null);}
    void SearchProjectionInvalidated(object sender,EventArgs args){
        if(searchWindowClosed||searchHost.Visibility!=Visibility.Visible||!LiveVisibleSearch||!Object.ReferenceEquals(sender,livePreview)||QueryText().Length==0)return;
        SearchCacheReset();ClearProtectedActiveMatch();searchTextPending=true;
        ScheduleSearchRefresh();
    }
    void SearchCacheReset(){CancelReplaceExpansion();searchCacheMap=null;searchCacheMatches=null;searchCacheSource=null;searchCacheVersion=null;searchCacheKey=new SearchProjectionKey();searchTextStale=true;paintedSearch=null;clearedHighlight=null;if(sourceHighlight!=null){sourceHighlight.ClearActive();sourceHighlight.ClearExtras();}}
    void SyncSearchInvalidation(){
        if(!searchBuilt)return;
        if(!Object.ReferenceEquals(searchHookSource,source)){
            if(searchHookSource!=null){searchHookSource.TextChanged-=SearchSourceChanged;searchHookSource.DocumentChanged-=SearchSourceDocumentReplaced;}
            searchHookSource=source;
            if(searchHookSource!=null){searchHookSource.TextChanged+=SearchSourceChanged;searchHookSource.DocumentChanged+=SearchSourceDocumentReplaced;}
        }
        SyncSearchDocumentHook();
        if(searchScopeDocument!=null&&(source==null||!Object.ReferenceEquals(searchScopeDocument,source.Document)))ClearSearchScope();
    }
    void SyncSearchDocumentHook(){
        ICSharpCode.AvalonEdit.Document.TextDocument document=searchHookSource==null?null:searchHookSource.Document;
        if(Object.ReferenceEquals(searchHookDocument,document))return;
        if(searchHookDocument!=null)searchHookDocument.Changing-=SearchDocumentChanging;
        searchHookDocument=document;
        if(document!=null)document.Changing+=SearchDocumentChanging;
    }
    void SearchDocumentChanging(object sender,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs args){
        SearchCacheReset();
        bool wholeDoc=args!=null&&source!=null&&source.Document!=null&&args.Offset==0&&args.RemovalLength==source.Document.TextLength;
        if(wholeDoc&&searchScopeDocument!=null&&(applyingLoadedFile||loading&&!combiningSearchEdits))ClearSearchScope();
        if(!applyingLoadedFile&&!searchWindowClosed&&(!loading||(!wholeDoc&&!DocumentHistory.Applying&&searchBuilt&&searchHost!=null&&searchHost.Visibility==Visibility.Visible)))searchTextPending=true;
        RefreshReplaceButtonState();
    }
    void SearchSourceDocumentReplaced(object sender,EventArgs args){DropSearchCache();ClearSearchScope();SyncSearchDocumentHook();SyncSearchProjectionHook();}
    void SearchSourceChanged(object sender,EventArgs args){SearchDocumentChanged();}
    void SearchDocumentChanged(){
        SearchCacheReset();
        if(applyingLoadedFile||searchWindowClosed)return;
        if(loading&&!searchTextPending)return;
        searchTextPending=true;
        ScheduleSearchRefresh();
    }
    void ScheduleSearchRefresh(){
        if(loading||applyingLoadedFile||searchWindowClosed||!searchBuilt||searchHost.Visibility!=Visibility.Visible)return;
        RefreshReplaceButtonState();
        if(searchRefreshTimer==null){searchRefreshTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(SearchRefreshDelay)};searchRefreshTimer.Tick+=SearchRefreshTick;}
        searchRefreshTimer.Stop();searchRefreshRetries=0;searchRefreshTimer.Start();
    }
    void SearchRefreshTick(object sender,EventArgs args){
        searchRefreshTimer.Stop();
        SyncQueryCompositionFromIme();
        if(RefreshSearchCore("pause"))return;
        if(searchTextPending&&searchRefreshRetries++<8&&!searchWindowClosed&&searchHost.Visibility==Visibility.Visible){searchRefreshTimer.Start();return;}
        searchTextPending=false;
    }
    void StopSearchRefreshTimer(){if(searchRefreshTimer!=null&&searchRefreshTimer.IsEnabled)searchRefreshTimer.Stop();searchTextPending=false;}
    bool SearchCacheCurrent(){return SearchCacheDescribesQuery()&&!searchCacheMap.TimedOut;}
    bool SearchCacheDescribesQuery(){
        SyncSearchInvalidation();
        if(searchTextStale||searchCacheMap==null||searchCacheMatches==null)return false;
        if(searchCacheQuery!=QueryText()||searchCacheComparison!=Comparison)return false;
        if(!searchCacheKey.Equals(CurrentSearchProjectionKey()))return false;
        return true;
    }
    SearchMap SearchMapCached(bool retryTimeout=false){
        if(SearchCacheDescribesQuery()&&(!retryTimeout||!searchCacheMap.TimedOut))return searchCacheMap;
        var map=Map();
        if(map==null){WaitForSearchProjection();return null;}
        searchCacheMap=map;searchCacheMatches=Matches(map);searchCacheQuery=QueryText();searchCacheComparison=Comparison;
        SearchHighlight.PrepareMatches(map,searchCacheMatches,searchCacheQuery.Length,source.Document.TextLength);
        searchCacheSource=source.Document;searchCacheVersion=source.Document.Version;
        searchCacheKey=CurrentSearchProjectionKey();
        searchTextStale=false;searchTextPending=false;
        if(searchRefreshTimer!=null&&searchRefreshTimer.IsEnabled)searchRefreshTimer.Stop();
        return map;
    }
    void WaitForSearchProjection(){
        SearchCacheReset();searchTextPending=true;
        matchCount.Text=T("검색 중…");matchCount.ToolTip=null;UpdateSearchHighlight(null,-1);
        ScheduleSearchRefresh();
    }
    List<int> SearchMatchesCached(SearchMap map){return Object.ReferenceEquals(map,searchCacheMap)&&searchCacheMatches!=null?searchCacheMatches:Matches(map);}
    WeakReference selectionSearch,paintedSearch,clearedHighlight;
    int searchSelectionStart,searchSelectionLength,searchSelectionIndex;
    int paintedMatch,paintedStart,paintedLength;
    string paintedSearchLanguage,paintedCount;
    int SearchCurrentCached(SearchMap map,List<int> matches){
        if(matches.Count==0)return -1;
        int length=source.SelectionLength;
        if(length==0){
            if(protectedActiveVisStart>=0&&source.CaretOffset==protectedActiveCaret)return Current(map,matches);
            if(map.Lengths==null||map.OnlyNonEmptyMatches)return -1;
        }
        int start=source.SelectionStart;
        if(selectionSearch!=null&&Object.ReferenceEquals(selectionSearch.Target,map)){
            if(searchSelectionStart==start&&searchSelectionLength==length)return searchSelectionIndex;
        }else selectionSearch=new WeakReference(map);
        int index=Current(map,matches);
        searchSelectionStart=start;searchSelectionLength=length;searchSelectionIndex=index;
        return index;
    }
    bool SelectMatch(SearchMap map,int matchIndex,int start,bool recordNavHistory=false){
        int at,length;bool isProtected;MatchSourceRange(map,matchIndex,start,QueryText().Length,out at,out length,out isProtected);
        if(length<0||(length==0&&map.Lengths==null)||at<0||at>source.Document.TextLength||at+length>source.Document.TextLength)return false;
        int origin=recordNavHistory?CaptureNavOriginOffset():0;
        ClearProtectedActiveMatch();
        source.Select(at,isProtected?0:length);
        SetActiveMatch(start,map.Lengths==null?QueryText().Length:map.Lengths[matchIndex]);
        source.ScrollToLine(source.GetLineIndexFromCharacterIndex(at));
        bool windowRevealed=LongLineWindow.Reveal(source,at,length);
        if(!source.WordWrap&&!windowRevealed)RevealSourceHorizontally(at,length);
        // Deferred long-line layout can move the match out of view after the initial reveal.
        QueueSearchCaretReveal();
        ViewHold.End(source);var focusSurface=FocusSurfaceOf(source);if(focusSurface!=null)focusSurface.CentreAfterJump();
        if(recordNavHistory)RecordNavigationJump(origin,at);
        return true;
    }
    void QueueSearchCaretReveal(){
        SourceEditor editor=source;
        if(editor==null)return;
        int expectedCaret=editor.CaretOffset;
        int expectedScrollVer=editor.ExternalScrollVersion;
        editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
            if(!Object.ReferenceEquals(editor,source)||editor.Document==null)return;
            if(editor.CaretOffset!=expectedCaret||editor.ExternalScrollVersion!=expectedScrollVer)return;
            if(!CaretRowOnScreen(editor))MarkdownLivePreview.Session.SafeBringCaretToView(editor.TextArea);
        }));
    }
    static bool CaretRowOnScreen(SourceEditor editor){
        var view=editor.TextArea.TextView;
        if(view==null||editor.Document==null)return true;
        try{view.EnsureVisualLines();}
        catch(InvalidOperationException){return true;}
        catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){return true;}
        int caret=Math.Max(0,Math.Min(editor.CaretOffset,editor.Document.TextLength));
        ICSharpCode.AvalonEdit.Document.DocumentLine line=editor.Document.GetLineByOffset(caret);
        ICSharpCode.AvalonEdit.Rendering.VisualLine visual=view.GetVisualLine(line.LineNumber);
        if(visual==null||visual.IsDisposed)return false;
        int relative=caret-line.Offset;
        int column=Math.Max(0,Math.Min(visual.GetVisualColumn(Math.Min(relative,line.Length)),visual.VisualLength));
        Point position=visual.GetVisualPosition(column,ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
        double top=view.VerticalOffset,bottom=top+((System.Windows.Controls.Primitives.IScrollInfo)view).ViewportHeight;
        return position.Y>=top-1&&position.Y<=bottom+1;
    }
    void RevealSourceHorizontally(int start,int length){
        source.UpdateLayout();
        Rect first=source.GetRectFromCharacterIndex(start,false);
        if(first.IsEmpty||Double.IsInfinity(first.Left))return;
        Rect last=source.GetRectFromCharacterIndex(Math.Max(start,start+length-1),true);
        if(last.IsEmpty||Double.IsInfinity(last.Right))last=first;
        double viewportWidth=source.ViewportWidth,viewportHeight=source.ViewportHeight;
        if(viewportWidth<=0||viewportHeight<=0)return;
        double left=first.Left,right=Math.Max(last.Right,first.Right),top=first.Top,bottom=Math.Max(last.Bottom,first.Bottom),margin=24;
        if(left<margin||right>viewportWidth-margin){double centered=(left+right)/2-viewportWidth/2;if(Math.Abs(centered)>=.5)source.ScrollToHorizontalOffset(Math.Max(0,source.HorizontalOffset+centered));}
        if(top<margin||bottom>viewportHeight-margin){double centered=(top+bottom)/2-viewportHeight/2;if(Math.Abs(centered)>=.5)source.ScrollToVerticalOffset(Math.Max(0,source.VerticalOffset+centered));}
    }
    void RefreshSearch(){RefreshSearchCore("cheap");}
    void RefreshSearchNow(){RefreshSearchCore("now");}
    bool SearchHighlightCleared(){
        return clearedHighlight!=null&&sourceHighlight!=null&&Object.ReferenceEquals(clearedHighlight.Target,sourceHighlight)&&
            sourceHighlight.SourceStart<0&&VisualTreeHelper.GetParent(sourceHighlight)!=null;
    }
    bool RefreshPublishedSearch(string needle){
        if(searchTextPending||searchWindowClosed||
           !Object.ReferenceEquals(searchHookSource,source)||source==null||
           !Object.ReferenceEquals(searchHookDocument,source.Document)||
           searchScopeDocument!=null&&!Object.ReferenceEquals(searchScopeDocument,source.Document))return false;
        if(needle.Length==0){
            if(!searchTextStale||parallelSearchCancellation!=null||replaceExpansion!=null||!SearchHighlightCleared()||
               query.ToolTip!=null||matchCount.Text!="0 / 0"||matchCount.ToolTip!=null||
               !Object.ReferenceEquals(searchHookSession,LiveVisibleSearch?livePreview:null))return false;
            SetReplaceButtonState(false);return true;
        }
        if(paintedSearchLanguage!=language)return false;
        bool parallel=UsesParallelSearch;
        if(parallel&&parallelSearchMap==null&&parallelSearchCancellation!=null&&parallelSearchQuery==needle&&
           parallelSearchComparison==Comparison&&Object.ReferenceEquals(searchHookSession,parallelSearchKey.LiveSession)&&
           parallelSearchKey.Equals(CurrentSearchProjectionKey())){
            if(RegexOn||query.ToolTip!=null)UpdateRegexTip();
            StopSearchRefreshTimer();
            return true;
        }
        SearchMap map=parallel?parallelSearchMap:searchCacheMap;
        List<int> matches=parallel?parallelSearchMatches:searchCacheMatches;
        if(map==null||matches==null||paintedSearch==null||!Object.ReferenceEquals(paintedSearch.Target,map))return false;
        if(parallel){
            if(parallelSearchCancellation==null||parallelSearchQuery!=needle||parallelSearchComparison!=Comparison)return false;
        }else if(searchTextStale||parallelSearchCancellation!=null||searchCacheQuery!=needle||searchCacheComparison!=Comparison)return false;
        var key=CurrentSearchProjectionKey();
        if(!Object.ReferenceEquals(searchHookSession,key.LiveSession)||!key.Equals(parallel?parallelSearchKey:searchCacheKey))return false;
        searchBusy=true;
        try{
            PaintSearchResult(map,matches,SearchCurrentCached(map,matches),true);
            SetReplaceButtonState(replaceExpansion==null&&(!map.TimedOut&&matches.Count>0||replacePress)&&ReplaceAllowed());
        }finally{searchBusy=false;}
        return true;
    }
    bool RefreshEditedProjection(string needle){
        SearchMap old=parallelSearchMap;
        if(old==null||old.SourceOffsets==null||old.SourceOrder!=null||old.HtmlMaps!=null||old.ParagraphSource!=null||
           parallelSearchVersion==null||parallelSearchQuery!=needle||parallelSearchComparison!=Comparison||
           parallelSearchKey.RegexOn||parallelSearchKey.ScopeActive||!parallelSearchKey.LiveVisible)return false;
        var key=CurrentSearchProjectionKey();
        if(Object.ReferenceEquals(key.Version,parallelSearchVersion))return false;
        var expected=parallelSearchKey;
        expected.Version=key.Version;expected.LiveKey.Version=key.LiveKey.Version;
        if(!expected.Equals(key))return false;
        TextChangeEventArgs edit=null;
        foreach(var change in parallelSearchVersion.GetChangesTo(key.Document.Version)){
            if(edit!=null||change.InsertionLength!=change.RemovalLength||change.InsertionLength==0)return false;
            edit=change;
        }
        if(edit==null)return false;
        var line=key.Document.GetLineByOffset(edit.Offset);
        int length=edit.InsertionLength;
        if(line.Length>MarkdownLivePreview.ParseLimit||length>line.EndOffset-edit.Offset)return false;
        int body=PlainSearchBody(key.Document.GetText(line.Offset,line.Length));
        if(body<0||edit.Offset<line.Offset+body)return false;
        int at=old.VisibleIndex(edit.Offset);
        if(at>old.Text.Length-length)return false;
        string replacement=edit.InsertedText.Text;
        for(int i=0;i<length;i++){
            int p=at+i;
            if(old.SourceOffsets[p]!=edit.Offset+i||old.SourceEnds!=null&&old.SourceEnds[p]!=edit.Offset+i+1||
               old.Protected!=null&&old.Protected[p]||old.Text[p]!=edit.RemovedText.GetCharAt(i)||
               !Char.IsLetter(old.Text[p])||!Char.IsLetter(replacement[i]))return false;
        }
        var projection=old.ForSubset(null);
        string prior=old.Text;
        CancelParallelSearch();
        var request=parallelSearchCancellation=new System.Threading.CancellationTokenSource();
        var token=request.Token;
        projection.BuildText=delegate{
            using(var output=new SearchStringBuffer(prior.Length)){
                output.Append(prior,0,at);
                output.Append(replacement,0,length);
                token.ThrowIfCancellationRequested();
                output.Append(prior,at+length,prior.Length-at-length);
                return output.Finish();
            }
        };
        parallelSearchKey=key;parallelSearchDocument=key.Document;parallelSearchVersion=key.Document.Version;
        parallelSearchQuery=needle;parallelSearchComparison=Comparison;
        matchCount.Text=T("검색 중…");matchCount.ToolTip=null;RefreshReplaceButtonState();UpdateSearchHighlight(null,-1);
        StartLargeSearch(request,null,key,needle,parallelSearchComparison,false,projection);
        return true;
    }
    bool RefreshSearchCore(string mode){
        if(loading||applyingLoadedFile||searchBusy||!searchBuilt||searchHost.Visibility!=Visibility.Visible)return false;
        SyncQueryCompositionFromIme();
        string needle=QueryText();
        if(mode=="cheap"&&RefreshPublishedSearch(needle))return true;
        SyncSearchInvalidation();SyncSearchProjectionHook();UpdateRegexTip();
        if(needle.Length==0){
            StopSearchRefreshTimer();searchTextStale=true;CancelParallelSearch();
            if(matchCount.Text!="0 / 0")matchCount.Text="0 / 0";
            if(matchCount.ToolTip!=null)matchCount.ToolTip=null;
            if(!SearchHighlightCleared()){
                UpdateSearchHighlight(null,-1);
                if(sourceHighlight!=null)clearedHighlight=new WeakReference(sourceHighlight);
            }
            paintedSearch=null;SetReplaceButtonState(false);return true;
        }
        if(mode!="now"&&mode!="pause"&&searchTextPending){if(!loading)ScheduleSearchRefresh();return false;}
        if(UsesParallelSearch){
            StopSearchRefreshTimer();
            if(RefreshEditedProjection(needle))return true;
        }
        if(RefreshParallelSearch())return true;
        searchBusy=true;try{var map=SearchMapCached();if(map==null)return false;var matches=SearchMatchesCached(map);int current=SearchCurrentCached(map,matches);ApplySearchDisplay(map,matches,current);}finally{searchBusy=false;}
        return true;
    }
    void ApplySearchDisplay(SearchMap map,List<int> matches,int current){
        PaintSearchResult(map,matches,current);
        RefreshReplaceButtonState();
    }
    void PaintSearchResult(SearchMap map,List<int> matches,int current,bool published=false){
        clearedHighlight=null;
        bool sameMap=published||paintedSearch!=null&&Object.ReferenceEquals(paintedSearch.Target,map);
        bool sameMatch=sameMap&&paintedMatch==current;
        if(!sameMatch||paintedSearchLanguage!=language)
            paintedCount=map.TimedOut?T("시간 초과"):(current+1)+" / "+matches.Count;
        if(matchCount.Text!=paintedCount)matchCount.Text=paintedCount;
        string tip=map.TimedOut?paintedCount:null;
        if(!Object.Equals(matchCount.ToolTip,tip))matchCount.ToolTip=tip;
        paintedSearchLanguage=language;
        if(sameMatch&&sourceHighlight!=null&&sourceHighlight.SourceStart==paintedStart&&sourceHighlight.SourceLength==paintedLength&&
           VisualTreeHelper.GetParent(sourceHighlight)!=null)return;
        if(map.TimedOut)UpdateSearchHighlight(null,-1);
        else if(current>=0)ShowSearchHighlight(map,current,matches[current]);
        else UpdateSearchHighlightAll(map,matches);
        if(!sameMap)paintedSearch=new WeakReference(map);
        paintedMatch=current;
        paintedStart=sourceHighlight==null?-1:sourceHighlight.SourceStart;
        paintedLength=sourceHighlight==null?0:sourceHighlight.SourceLength;
    }
    bool TryGetCurrentSearch(out SearchMap map,out List<int> matches){
        map=null;matches=null;
        if(searchTextPending)return false;
        if(UsesParallelSearch){
            if(!LargeSearchCurrent())return false;
            map=parallelSearchMap;matches=parallelSearchMatches;
        }else{
            if(!SearchCacheCurrent())return false;
            map=searchCacheMap;matches=searchCacheMatches;
        }
        return true;
    }
    bool TryGetSearchMapKey(SearchMap map,out SearchProjectionKey key){
        if(map!=null){
            if(Object.ReferenceEquals(map,parallelSearchMap)){key=parallelSearchKey;return true;}
            if(Object.ReferenceEquals(map,searchCacheMap)){key=searchCacheKey;return true;}
        }
        key=new SearchProjectionKey();
        return false;
    }
    bool AcquireSearchForAction(out SearchMap map,out List<int> matches,int navigation=0,bool strictAfter=false,TextAnchor afterAnchor=null,TextDocument afterAnchorDocument=null,bool afterInCaption=false,int afterVis=-1,SearchProjectionKey afterVisKey=default(SearchProjectionKey),bool recordNavHistory=false){
        if(TryGetCurrentSearch(out map,out matches))return true;
        if(QueryText().Length==0)return false;
        if(UsesParallelSearch){
            if(navigation!=0&&!loading&&!applyingLoadedFile&&!searchBusy&&!searchWindowClosed&&searchHost.Visibility==Visibility.Visible){
                searchTextPending=false;
                UpdateRegexTip();
                RefreshParallelSearch(true);
                pendingSearchDirection=navigation;
                pendingSearchRecordNavHistory=recordNavHistory;
                pendingSearchStrictAfter=strictAfter;
                pendingSearchAnchor=afterAnchor;
                pendingSearchAnchorDocument=afterAnchorDocument;
                pendingSearchAfterCaption=afterInCaption;
                pendingSearchAfterVis=(afterVis>=0&&parallelSearchKey.Equals(afterVisKey))?afterVis:-1;
            }
            return false;
        }
        map=SearchMapCached(navigation!=0);if(map==null)return false;
        matches=SearchMatchesCached(map);
        if(!map.TimedOut)return true;
        ApplySearchDisplay(map,matches,-1);
        return false;
    }
    bool ReplaceAllowed(){
        return editing&&!DocumentActionBlocked&&!loading&&!applyingLoadedFile&&!searchWindowClosed&&searchHost.Visibility==Visibility.Visible;
    }
    bool TryGetReplaceResult(bool acquire,out SearchMap map,out List<int> matches){
        map=null;matches=null;
        if(!ReplaceAllowed()||replaceExpansion!=null)return false;
        bool ready=acquire?AcquireSearchForAction(out map,out matches):TryGetCurrentSearch(out map,out matches);
        return ready&&matches.Count>0;
    }
    void RefreshReplaceButtonState(){
        if(replaceOneButton==null||replaceAllButton==null)return;
        SearchMap map;List<int> matches;
        SetReplaceButtonState(TryGetReplaceResult(false,out map,out matches)||
            replacePress&&QueryText().Length>0&&ReplaceAllowed()&&replaceExpansion==null);
    }
    void SetReplaceButtonState(bool enabled){
        if(replaceOneButton==null||replaceAllButton==null)return;
        SetLocalEnabled(replaceOneButton,enabled);
        SetLocalEnabled(replaceAllButton,enabled);
    }
    /* The press commits the open composition, and that edit would disable the button before its click. */
    bool replacePress;
    void NoteReplacePress(DependencyObject pressed){
        var element=pressed as System.Windows.Media.Visual;
        replacePress=element!=null&&replaceOneButton!=null&&(replaceOneButton.IsAncestorOf(element)||replaceAllButton.IsAncestorOf(element));
    }
    bool TakeReplacePress(){bool pressed=replacePress;replacePress=false;return pressed;}
    /* WPF drops the capture just before it raises Click. */
    void ReplacePressReleased(object sender,System.Windows.Input.MouseEventArgs e){
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{replacePress=false;RefreshReplaceButtonState();}));
    }
    void ReplaceWhenFound(bool atSelection,Action replace){
        SearchMap map;List<int> matches;
        if(!UsesParallelSearch||searchBusy||!ReplaceAllowed()||replaceExpansion!=null||QueryText().Length==0||TryGetCurrentSearch(out map,out matches))return;
        searchTextPending=false;UpdateRegexTip();RefreshParallelSearch();
        if(parallelSearchMap!=null)return;
        string replaceWith=ReplacementText();int start=source.SelectionStart,length=source.SelectionLength;
        pendingReplace=GuardActiveSurface(delegate{
            if(ReplacementText()==replaceWith&&(!atSelection||source.SelectionStart==start&&source.SelectionLength==length))replace();
        });
    }
    void ShowSearchHighlight(SearchMap map,int matchIndex,int index){
        if(index<0||map==null||searchHost.Visibility!=Visibility.Visible){UpdateSearchHighlight(map,index);return;}
        var highlight=EnsureSourceHighlight();if(highlight==null)return;
        int start=index,length=QueryText().Length;bool isProtected;
        if(map.SourceOffsets!=null||map.Lengths!=null)
            MatchSourceRange(map,matchIndex,index,length,out start,out length,out isProtected);
        if(highlight.SourceStart==start&&highlight.SourceLength==length)return;
        highlight.ClearExtras();
        highlight.SetActive(start,length);highlight.Reposition();
    }
    void MatchSourceRange(SearchMap map,int matchIndex,int matchPos,int plainLength,out int start,out int length,out bool isProtected){
        MapMatchSourceRange(map,matchPos,LenAt(map,matchIndex,plainLength),source.Document.TextLength,out start,out length,out isProtected,matchIndex);
    }
    internal static void MapMatchSourceRange(SearchMap map,int matchPos,int visLen,int documentLength,out int start,out int length,out bool isProtected,int matchIndex=-1){
        isProtected=false;
        start=matchPos;
        length=visLen;
        if(map==null||matchPos<0)return;
        if(map.LineViewStarts!=null){
            int line=-1;
            map.DocumentRange(matchPos,visLen,documentLength,ref line,out start,out length);
            return;
        }
        int[] offsets=map.SourceOffsets;
        if(offsets==null)return;
        if(matchIndex>=0&&map.HighlightRanges!=null){
            map.HighlightRanges.GetSourceRange(matchIndex,out start,out length,out isProtected);
            return;
        }
        bool[] prot=map.Protected;
        if(visLen==0&&map.Lengths!=null){
            start=matchPos<offsets.Length?offsets[matchPos]:(map.SourceEndOffset>=0?map.SourceEndOffset:documentLength);
            if(start<0)start=0;
            if(start>documentLength)start=documentLength;
            length=0;
            isProtected=matchPos<offsets.Length&&prot!=null&&prot[matchPos];
            int[] zeroEnds=map.SourceEnds;
            if(map.ScopeStart>=0&&zeroEnds!=null&&matchPos>0&&matchPos<=offsets.Length&&matchPos<=zeroEnds.Length&&offsets[matchPos-1]>=map.ScopeStart&&offsets[matchPos-1]<=map.ScopeEnd&&(matchPos>=offsets.Length||offsets[matchPos]>map.ScopeEnd)){
                start=Math.Min(zeroEnds[matchPos-1],map.ScopeEnd);
                if(start<0)start=0;
                if(start>documentLength)start=documentLength;
                isProtected=false;
            }
            return;
        }
        if(matchPos>=offsets.Length)return;
        int[] ends=map.SourceEnds;
        int last=Math.Min(offsets.Length-1,matchPos+Math.Max(1,visLen)-1);
        if(map.ParagraphSource!=null&&visLen>0&&documentLength==map.ParagraphSource.Length){
            start=offsets[matchPos];
            length=(ends==null?offsets[last]+1:ends[last])-start;
            return;
        }
        int minStart=offsets[matchPos];
        int maxEnd=ends!=null?ends[matchPos]:minStart+1;
        for(int k=matchPos;k<=last;k++){
            if(prot!=null&&prot[k])isProtected=true;
            if(offsets[k]<minStart)minStart=offsets[k];
            int tokenEnd=ends!=null?ends[k]:offsets[k]+1;
            if(tokenEnd>maxEnd)maxEnd=tokenEnd;
        }
        if(minStart<0)minStart=0;
        if(minStart>documentLength)minStart=documentLength;
        if(maxEnd<minStart)maxEnd=minStart;
        if(maxEnd>documentLength)maxEnd=documentLength;
        start=minStart;
        length=maxEnd-minStart;
    }
    static readonly char[] SearchCellEscapes={'|','\r','\n'};
    static bool ReplacementMayEscapePipe(ICSharpCode.AvalonEdit.Document.TextDocument document,int sourceOffset,int sourceEnd,string value){
        int clampedEnd=document!=null?Math.Min(Math.Max(sourceOffset,sourceEnd),document.TextLength):0;
        bool nearTrailingPipe=document!=null&&clampedEnd<document.TextLength&&(document.GetCharAt(clampedEnd)=='\\'||document.GetCharAt(clampedEnd)=='|');
        return nearTrailingPipe||(value.Length>0&&(value.IndexOfAny(SearchCellEscapes)>=0||value[value.Length-1]=='\\'));
    }
    static string ReplacementForMatch(TextDocument document,SearchCell cell,int start,int end,string value,int backslashes=-1){
        if(cell.Row==null||!ReplacementMayEscapePipe(document,start,end,value))return value;
        if(backslashes<0){
            backslashes=0;
            for(int p=start-1;p>=cell.Left&&document.GetCharAt(p)=='\\';p--)backslashes++;
        }
        string escaped=EscapeCellMatchBody(cell,start,value,ref backslashes);
        if(escaped==null)return null;
        return FinishCellMatch(document,cell,end,escaped,backslashes);
    }
    static string FinishCellMatch(TextDocument document,SearchCell cell,int end,string escaped,int backslashes){
        if(!MarkdownTableCommands.NeedsTrailingBackslashBeforePipe(document,cell.Offset,cell.Offset+cell.Row.Length,end,backslashes))return escaped;
        return MarkdownTableCommands.CellParityChangesCode(cell.Row,end-cell.Offset)?null:escaped+"\\";
    }
    static string EscapeCellMatchBody(SearchCell cell,int start,string value,ref int backslashes){
        bool altersCode;
        string escaped=MarkdownTableCommands.SerializeCellContent(value,ref backslashes,start!=cell.Right&&cell.Row[start-cell.Offset]=='|',out altersCode);
        return altersCode&&MarkdownTableCommands.CellParityChangesCode(cell.Row,start-cell.Offset)?null:escaped;
    }
    static bool AllBackslashes(TextDocument document,int from,int to){
        for(int p=from;p<to;p++)if(document.GetCharAt(p)!='\\')return false;
        return true;
    }
    sealed class BackslashTail {internal int Length=-1,Count;}
    static int PrecedingBackslashes(StringBuilder buffer,TextDocument document,int bufferStart,BackslashTail tail){
        int length=buffer.Length,count;
        if(tail.Length<0)count=PrecedingBackslashes(buffer,document,bufferStart);
        else{
            int q=length-1;
            while(q>=tail.Length&&buffer[q]=='\\')q--;
            count=q>=tail.Length?length-1-q:length-tail.Length+tail.Count;
        }
        tail.Length=length;tail.Count=count;
        return count;
    }
    static int PrecedingBackslashes(StringBuilder buffer,TextDocument document,int bufferStart){
        int count=0,q=buffer.Length-1;
        while(q>=0&&buffer[q]=='\\'){count++;q--;}
        if(q<0){var line=document.GetLineByOffset(bufferStart);for(int p=bufferStart-1;p>=line.Offset&&document.GetCharAt(p)=='\\';p--)count++;}
        return count;
    }
    static bool RewriteTableBackslashChain(TextDocument document,SearchCell cell,List<int> starts,List<int> ends,List<string> rawVals,int leadingBackslashes,out string rewritten,out bool unchangedByProtection){
        int chainStart=starts[0],chainEnd=ends[ends.Count-1];
        string original=document.GetText(chainStart,chainEnd-chainStart);
        rewritten=original;unchangedByProtection=true;
        var escaped=new StringBuilder();var plain=new StringBuilder();
        int backslashes=leadingBackslashes,copied=chainStart;
        for(int k=0;k<starts.Count;k++){
            string gap=document.GetText(copied,starts[k]-copied);
            escaped.Append(gap);plain.Append(gap);backslashes+=gap.Length;
            string body=EscapeCellMatchBody(cell,starts[k],rawVals[k],ref backslashes);
            if(body==null)return false;
            escaped.Append(body);plain.Append(rawVals[k]);
            copied=ends[k];
        }
        string result=FinishCellMatch(document,cell,chainEnd,escaped.ToString(),backslashes);
        if(result==null)return false;
        rewritten=result;
        unchangedByProtection=rewritten!=plain.ToString()&&rewritten==original;
        return rewritten!=original;
    }
    sealed class SearchCellRow {
        internal DocumentLine Line;
        internal string Text;
        internal List<MarkdownLivePreview.Cell> Cells;
    }
    struct SearchCell {
        internal string Row;
        internal int Offset,Left,Right;
    }
    static SearchCell SearchCellAt(TextDocument document,int start,int end,ref SearchCellRow cached){
        var line=document.GetLineByOffset(start);
        if(end>line.EndOffset)return default(SearchCell);
        if(cached==null||cached.Line!=line){
            string text=document.GetText(line);
            cached=new SearchCellRow { Line=line,Text=text,Cells=MarkdownLivePreview.SplitCells(text) };
            if(MarkdownLivePreview.IsTableDelimiter(text)){
                var block=MarkdownLivePreview.BlockAt(document,line,false,Int32.MaxValue);
                if(!block.StateKnown||(block.Before.Table&&block.Before.TableStart==line.PreviousLine))cached.Cells.Clear();
            }
        }
        var cells=cached.Cells;
        start-=line.Offset;end-=line.Offset;
        int left=0,right=cells.Count;
        while(left<right){
            int mid=left+(right-left)/2;
            int a,b;MarkdownLivePreview.CellBounds(cells,mid,out a,out b);
            if(start<a)right=mid;
            else if(start>b)left=mid+1;
            else if(end<=b)return new SearchCell { Row=cached.Text,Offset=line.Offset,Left=line.Offset+a,Right=line.Offset+b };
            else break;
        }
        return default(SearchCell);
    }
    sealed class SearchCellChange {
        internal SearchCell Cell;
        internal int First,Last,WrittenStart,WrittenEnd;
    }
    sealed class SearchCellPlan {
        readonly List<SearchCellChange> changes=new List<SearchCellChange>();
        int structuralEnd;
        internal void Add(SearchCell cell,int start,int end,int writtenStart,int length){
            var previous=changes.Count==0?null:changes[changes.Count-1];
            if(cell.Row==null){
                if(previous!=null&&start<previous.Cell.Right)changes.RemoveAt(changes.Count-1);
                structuralEnd=end;
                return;
            }
            if(cell.Left<structuralEnd)return;
            if(previous==null||previous.Cell.Left!=cell.Left){
                previous=new SearchCellChange { Cell=cell,First=start,WrittenStart=writtenStart };
                changes.Add(previous);
            }
            previous.Last=end;previous.WrittenEnd=writtenStart+length;
        }
        internal void Normalize(ref int start,ref int end,ref string value,ref int caret,ref int view){
            int origin=start,copied=start,delta=0,mappedCaret=caret,mappedView=view;
            StringBuilder result=null;
            foreach(var change in changes){
                SearchCell cell=change.Cell;
                int before=change.First-cell.Left,after=cell.Right-change.Last;
                int left=change.WrittenStart-before,right=change.WrittenEnd+after;
                string updated=cell.Row.Substring(cell.Left-cell.Offset,before)+
                    value.Substring(change.WrittenStart-origin,change.WrittenEnd-change.WrittenStart)+
                    cell.Row.Substring(change.Last-cell.Offset,after);
                int local=change.WrittenEnd-left;
                string normalized=MarkdownTableCommands.NormalizeCellResult(cell.Row,cell.Left-cell.Offset,cell.Right-cell.Offset,updated,ref local,
                    delegate(int from){
                        int threshold=left+delta+from;
                        if(mappedCaret>=threshold)mappedCaret++;
                        if(mappedView>=threshold)mappedView++;
                    });
                if(updated==normalized)continue;
                if(result==null)result=new StringBuilder();
                if(left<origin)start=cell.Left;
                if(left>copied)result.Append(value,copied-origin,left-copied);
                result.Append(normalized);
                copied=right;
                if(cell.Right>end)end=cell.Right;
                delta+=normalized.Length-updated.Length;
            }
            if(result==null)return;
            if(copied<origin+value.Length)result.Append(value,copied-origin,origin+value.Length-copied);
            value=result.ToString();caret=mappedCaret;view=mappedView;
        }
    }
    bool SourceInTableRow(int offset){
        ICSharpCode.AvalonEdit.Document.TextDocument document=source!=null?source.Document:null;
        if(document==null||offset<0||offset>document.TextLength)return false;
        if(livePreview!=null&&LivePreviewAttached)return livePreview.Info(document.GetLineByOffset(offset)).Table;
        return MarkdownLivePreview.SnapshotTableRows(document).IsTableRow(offset);
    }
    void RefreshSearchForView(){
        SyncSearchProjectionHook();
        if(searchHost==null||!searchBuilt||searchHost.Visibility!=Visibility.Visible){
            paintedSearch=null;
            if(sourceHighlight!=null)UpdateSearchHighlight(null,-1);
            return;
        }
        SearchMap map;List<int> matches;
        if(TryGetCurrentSearch(out map,out matches)){
            RefreshReplaceButtonState();
            return;
        }
        RefreshSearchNow();
    }
    void Find(){FindNext(false);}
    int NextMatchIndex(SearchMap map,List<int> matches,int current,bool previous,bool strictAfter=false,TextAnchor afterAnchor=null,TextDocument afterAnchorDocument=null,bool afterInCaption=false,int afterVis=-1){
        if(!previous&&afterAnchor!=null&&source!=null&&Object.ReferenceEquals(afterAnchorDocument,source.Document)&&!afterAnchor.IsDeleted){
            int after=(strictAfter&&afterVis>=0)?afterVis:map.ReplaceContinuationIndex(afterAnchor.Offset,afterInCaption);
            if(strictAfter)after++;
            int pos=matches.BinarySearch(after);
            if(pos<0)pos=~pos;
            return pos==matches.Count?0:pos;
        }
        if(current>=0)return (current+(previous?matches.Count-1:1))%matches.Count;
        int anchor=previous?SelectedStart(map):SelectedEnd(map);
        if(!previous&&strictAfter)anchor++;
        int insertion=matches.BinarySearch(anchor);
        if(insertion<0)insertion=~insertion;
        return previous?(insertion==0?matches.Count-1:insertion-1):(insertion==matches.Count?0:insertion);
    }
    void FindNext(bool previous){FindNextStep(previous,false,recordNavHistory:true);}
    void FindNextStep(bool previous,bool strictAfter,TextAnchor afterAnchor=null,TextDocument afterAnchorDocument=null,bool afterInCaption=false,int afterVis=-1,SearchProjectionKey afterVisKey=default(SearchProjectionKey),bool recordNavHistory=false){
        SyncQueryCompositionFromIme();
        if(QueryText().Length==0){ShowSearch();return;}
        SearchMap map;List<int> matches;
        if(!AcquireSearchForAction(out map,out matches,previous?-1:1,strictAfter,afterAnchor,afterAnchorDocument,afterInCaption,afterVis,afterVisKey,recordNavHistory))return;
        if(matches.Count==0){ApplySearchDisplay(map,matches,-1);return;}
        SearchProjectionKey destKey;
        int resolvedAfterVis=(afterVis>=0&&TryGetSearchMapKey(map,out destKey)&&destKey.Equals(afterVisKey))?afterVis:-1;
        int chosen=NextMatchIndex(map,matches,Current(map,matches),previous,strictAfter,afterAnchor,afterAnchorDocument,afterInCaption,resolvedAfterVis);
        searchBusy=true;try{SelectMatch(map,chosen,matches[chosen],recordNavHistory);}finally{searchBusy=false;}
        RefreshSearchNow();
    }
    bool PrepareReplace(out SearchMap map,out List<int> matches){
        map=null;matches=null;
        if(searchBusy||!ReplaceAllowed())return false;
        FlushDocumentChanges();
        if(TryGetReplaceResult(true,out map,out matches))return true;
        if(matches!=null&&matches.Count==0)ApplySearchDisplay(map,matches,-1);
        return false;
    }
    void ReplaceOne(){StartReplaceOne(TakeReplacePress());}
    void StartReplaceOne(bool wait){RunAfterEditorComposition("replace",delegate{ReplaceOneNow(wait);});}
    void ReplaceOneNow(bool wait){
        SyncQueryCompositionFromIme();SearchMap map;List<int> matches;
        if(!PrepareReplace(out map,out matches)){if(wait)ReplaceWhenFound(true,delegate{StartReplaceOne(false);});return;}
        int queryLength=QueryText().Length;SyncReplaceCompositionFromIme();string replaceWith=ReplacementText();
        int current=Current(map,matches);
        if(current<0){
            int chosen=NextMatchIndex(map,matches,current,false);
            searchBusy=true;try{if(!SelectMatch(map,chosen,matches[chosen]))return;}finally{searchBusy=false;}
            if(!TryGetReplaceResult(true,out map,out matches))return;
            current=Current(map,matches);if(current<0)return;
            ApplySearchDisplay(map,matches,current);
        }
        WithReplacementValues(map,matches,replaceWith,current,delegate(string[] values){ApplyReplaceOne(map,matches,current,queryLength,values==null?replaceWith:values[0]);});
    }
    bool ApplySearchMatch(bool visible,int at,int end,string replacement,bool? inTable=null,bool selectReplacement=false){
        if(visible&&(livePreview==null||!LivePreviewAttached))return false;
        int start=visible?livePreview.VisibleReplaceStart(at,end):at,stop=at==end?start:end;
        SearchCellRow row=null;
        SearchCell cell=default(SearchCell);
        if(!PlainText&&(!visible||ReplacementMayEscapePipe(source.Document,start,stop,replacement))&&(inTable??SourceInTableRow(start)))
            cell=SearchCellAt(source.Document,start,stop,ref row);
        string value=ReplacementForMatch(source.Document,cell,start,stop,replacement);
        return value!=null&&ApplySearchMatchPrepared(visible,at,end,value,cell,selectReplacement);
    }
    bool ApplySearchMatchPrepared(bool visible,int at,int end,string value,SearchCell cell,bool selectReplacement=false){
        if(HasUnpairedSurrogate(value)||((at!=end||value.Length!=0)&&(SplitsSourcePair(source.Document,at)||SplitsSourcePair(source.Document,end))))return false;
        if(visible){
            if(livePreview==null||!LivePreviewAttached)return false;
            int scopeStart=-1,scopeEnd=-1;
            if(SearchScopeBounds(out scopeStart,out scopeEnd)){
                if(!SearchScopeAllows(livePreview.VisibleReplaceStart(at,end),end))return false;
                return livePreview.ReplaceVisible(at,end,value,scopeStart,scopeEnd);
            }
            return livePreview.ReplaceVisible(at,end,value);
        }
        bool live=LivePreviewAttached&&livePreview!=null;
        if(live&&at==end&&value.Length>0&&!livePreview.CanInsertZeroWidthAt(at))return false;
        int selectionStart=at,selectionEnd=at+value.Length;
        if(cell.Row!=null){
            var plan=new SearchCellPlan();
            plan.Add(cell,at,end,at,value.Length);
            plan.Normalize(ref at,ref end,ref value,ref selectionStart,ref selectionEnd);
        }
        if(!SearchScopeAllows(at,end))return false;
        if(RectangleSelectionHelper.JoinsNewline(source.Document,at,end-at,value))return false;
        if(live&&livePreview.StructureGate(at,end-at,value))return false;
        if(selectReplacement){
            source.BeginChange();try{
                if(at!=end||value.Length>0)source.Document.Replace(at,end-at,value);
                source.Select(selectionStart,selectionEnd-selectionStart);
            }finally{source.EndChange();}
        }else if(at!=end||value.Length>0)source.Document.Replace(at,end-at,value);
        return true;
    }
    static bool HasPipeInRange(TextDocument document,int from,int to){
        for(int p=from;p<to;p++)if(document.GetCharAt(p)=='|')return true;
        return false;
    }
    string RawBackslashChain(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values,int first,int groupLast,int at,int len,StringBuilder rewritten,BackslashTail tail,int groupStart,SearchCell cell,out int lastIdx,out int chainEnd,out bool unchanged,out int skipThrough){
        lastIdx=first;chainEnd=at+len;unchanged=false;skipThrough=-1;
        TextDocument document=source.Document;
        DocumentLine line=document.GetLineByOffset(at);
        if(at+len>line.EndOffset||HasPipeInRange(document,at,at+len))return null;
        int cj=first,cEnd=at+len;
        while(cj<groupLast){
            int nAt,nLen;bool nProt;
            MatchSourceRange(map,cj+1,matches[cj+1],queryLength,out nAt,out nLen,out nProt);
            if(nProt||nAt<cEnd||nAt+nLen>cell.Right||!AllBackslashes(document,cEnd,nAt)||HasPipeInRange(document,nAt,nAt+nLen))break;
            cj++;cEnd=nAt+nLen;
        }
        if(!MarkdownTableCommands.HasPipeAfterBackslashes(document,line.EndOffset,cEnd)){skipThrough=cj;return null;}
        var cs=new List<int>();var ce=new List<int>();var cv=new List<string>();
        for(int k=first;k<=cj;k++){
            int a,l;bool p;
            MatchSourceRange(map,k,matches[k],queryLength,out a,out l,out p);
            cs.Add(a);ce.Add(a+l);cv.Add(values==null?replaceWith:values[k]);
        }
        string text;
        RewriteTableBackslashChain(document,cell,cs,ce,cv,PrecedingBackslashes(rewritten,document,groupStart,tail),out text,out unchanged);
        lastIdx=cj;chainEnd=cEnd;
        return text;
    }
    int ReplaceBackslashChain(bool visible,int oi,int count,SearchHighlight.MatchRanges ranges,bool?[] visInTable,MarkdownLivePreview.TableRowSnapshot snapshot,string replaceWith,string[] values,TextAnchor[] rowStarts,TextAnchor[] rowEnds,int rowStart,int at0,int end0,out int failed){
        failed=0;
        TextDocument document=source.Document;
        if(PlainText||visInTable==null||snapshot==null||!visInTable[ranges.DescendingIndex(oi)].GetValueOrDefault())return -1;
        int effAt0=visible?livePreview.VisibleReplaceStart(at0,end0):at0;
        int effEnd0=at0==end0?effAt0:end0;
        DocumentLine line=document.GetLineByOffset(effEnd0);
        if(effEnd0>line.EndOffset||!MarkdownTableCommands.HasPipeAfterBackslashes(document,line.EndOffset,effEnd0))return -1;
        SearchCellRow row=null;
        SearchCell cell=SearchCellAt(document,effAt0,effEnd0,ref row);
        if(cell.Row==null)return -1;
        var cs=new List<int>();var ce=new List<int>();var cv=new List<string>();
        cs.Add(effAt0);ce.Add(effEnd0);cv.Add(values==null?replaceWith:values[ranges.DescendingIndex(oi)]);
        int oj=oi,curStart=effAt0;
        while(oj+1<count){
            int k=oj+1,m=ranges.DescendingIndex(k);
            if(ranges.IsProtected(m))break;
            int a=ranges.SourceStart(m),b=ranges.SourceEnd(m),ri=k-rowStart;
            if(rowStarts!=null&&ri>=0&&ri<rowStarts.Length&&rowStarts[ri]!=null){a=rowStarts[ri].Offset;b=rowEnds[ri].Offset;}
            if(visible){bool empty=a==b;a=livePreview.VisibleReplaceStart(a,b);if(empty)b=a;}
            if(b<a||b>curStart||a<cell.Left||!AllBackslashes(document,b,curStart))break;
            bool? known=visInTable[m];
            if(!known.HasValue)known=snapshot.IsTableRow(a);
            if(!known.Value)break;
            oj=k;curStart=a;
            cs.Add(a);ce.Add(b);cv.Add(values==null?replaceWith:values[m]);
        }
        cs.Reverse();ce.Reverse();cv.Reverse();
        int leftAt=cs[0];
        if(leftAt<line.Offset)return -1;
        int leading=0;
        for(int p=leftAt-1;p>=line.Offset&&document.GetCharAt(p)=='\\';p--)leading++;
        string rewritten;bool unchanged;
        bool needsEdit=RewriteTableBackslashChain(document,cell,cs,ce,cv,leading,out rewritten,out unchanged);
        if(rowStarts!=null)for(int k=oi+1;k<=oj;k++){int ri=k-rowStart;if(ri>=0&&ri<rowStarts.Length){rowStarts[ri]=null;rowEnds[ri]=null;}}
        int n=oj-oi+1;
        int callStart=n==1&&at0==end0?at0:leftAt;
        int callEnd=n==1&&at0==end0?end0:effEnd0;
        if(unchanged)failed=n;
        else if(needsEdit&&!ApplySearchMatchPrepared(visible,callStart,callEnd,rewritten,cell))failed=n;
        return oj;
    }
    void ApplyReplaceOne(SearchMap map,List<int> matches,int current,int queryLength,string replaceWith){
        int matchedLength=LenAt(map,current,queryLength);
        if((matchedLength!=0||replaceWith.Length!=0)&&!ValidMatchSpan(map,matches[current],matchedLength)){ShowPasteStructureRefusal();return;}
        SearchProjectionKey beforeKey;bool hasBeforeKey=TryGetSearchMapKey(map,out beforeKey);
        int at,length;bool isProtected;MatchSourceRange(map,current,matches[current],queryLength,out at,out length,out isProtected);
        bool afterInCaption=!isProtected&&map.IsCaptionMatch(matches[current],at);
        bool done=false;
        TextDocument anchorDocument=source.Document;
        object beforeVersion=anchorDocument.Version;
        TextAnchor anchor=!isProtected?VisibleMatchAnchor(at+length,AnchorMovementType.AfterInsertion):null;
        if(!isProtected){
            if(LivePreviewAttached&&livePreview!=null&&at+length>=0&&at+length<=anchorDocument.TextLength)
                livePreview.ResolveEditThrough(at+length,MarkdownLivePreview.CommandBlockScanLimit);
            searchBusy=true;try{
                done=ApplySearchMatch(map.SourceOffsets!=null,at,at+length,replaceWith,selectReplacement:true);
                if(done&&length==0&&anchor!=null&&source.SelectionLength==0&&source.CaretOffset<anchor.Offset)source.Select(anchor.Offset,0);
            }finally{searchBusy=false;}
        }
        if(!done){ShowPasteStructureRefusal();return;}
        int afterVis=(hasBeforeKey&&length==0&&Object.ReferenceEquals(anchorDocument.Version,beforeVersion))?matches[current]:-1;
        FlushDocumentChanges();FindNextStep(false,length==0,anchor,anchorDocument,afterInCaption,afterVis,beforeKey);RefreshSearchNow();}
    const long ReplaceAllLimit=64000000L;
    internal static bool ReplaceProjectionTooLarge(long documentLength,long removedChars,long insertedChars){return insertedChars>removedChars&&documentLength-removedChars+insertedChars>ReplaceAllLimit;}
    bool ValidateReplaceAll(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values){
        if(values==null&&HasUnpairedSurrogate(replaceWith)||map.Lengths==null&&HasUnpairedSurrogate(QueryText())){ShowPasteStructureRefusal();return false;}
        long removed=0,inserted=0;
        if(map.SourceOffsets==null&&map.Lengths==null&&values==null){
            removed=(long)queryLength*matches.Count;
            inserted=(long)replaceWith.Length*matches.Count;
        }else for(int i=0;i<matches.Count;i++){
            if(!ValidMatchSpan(map,matches[i],LenAt(map,i,queryLength))||values!=null&&HasUnpairedSurrogate(values[i])){ShowPasteStructureRefusal();return false;}
            int at,len;bool prot;MatchSourceRange(map,i,matches[i],queryLength,out at,out len,out prot);
            removed+=len;inserted+=values==null?replaceWith.Length:values[i].Length;
        }
        if(ReplaceProjectionTooLarge(source.Document.TextLength,removed,inserted)){ShowStatusNotice(T("결과가 너무 커서 바꾸지 않았습니다."));return false;}
        return true;
    }
    void ReplaceAll(){StartReplaceAll(replacePreview,TakeReplacePress());}
    void StartReplaceAll(bool preview,bool wait){
        if(!preview){RunAfterEditorComposition("replace all",delegate{ReplaceAllNow(null,wait);});return;}
        int intent=tabSelectionIntent;
        SyncQueryCompositionFromIme();SyncReplaceCompositionFromIme();
        TextBox field=searchComposing.Length>0?query:replaceComposing.Length>0?replacement:null;
        if(field==null){RunAfterEditorComposition("replace preview",delegate{ReplaceAllNow(intent,wait);},expectedTabIntent:intent);return;}
        SourceEditor.CompleteWindowComposition(field);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,GuardActiveSurface(delegate{ReplaceAllNow(intent,wait);}));
    }
    void ReplaceAllNow(int? previewIntent,bool wait){
        if(previewIntent.HasValue&&previewIntent.Value!=tabSelectionIntent)return;
        SyncQueryCompositionFromIme();SearchMap map;List<int> matches;
        if(!PrepareReplace(out map,out matches)){
            if(wait)ReplaceWhenFound(false,delegate{
                if(!previewIntent.HasValue||previewIntent.Value==tabSelectionIntent)StartReplaceAll(previewIntent.HasValue,false);
            });
            return;
        }
        int queryLength=QueryText().Length;SyncReplaceCompositionFromIme();string replaceWith=ReplacementText();
        WithReplacementValues(map,matches,replaceWith,-1,delegate(string[] values){
            if(previewIntent.HasValue){
                if(previewIntent.Value==tabSelectionIntent)PreviewReplaceAll(map,matches,queryLength,replaceWith,values,previewIntent.Value);
            }
            else ApplyReplaceAll(map,matches,queryLength,replaceWith,values);
        });
    }
    TextAnchor VisibleMatchAnchor(int offset,AnchorMovementType movement){
        TextAnchor anchor=source.Document.CreateAnchor(offset);
        anchor.MovementType=movement;anchor.SurviveDeletion=true;
        return anchor;
    }
    static bool BulkReplaceValueSafe(string value){
        if(String.IsNullOrEmpty(value))return true;
        for(int i=0;i<value.Length;i++){
            char c=value[i];
            if(c=='\r'||c=='\n'||c=='<'||c=='>'||c=='|')return false;
        }
        return true;
    }
    bool CanBulkReplaceInLive(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values,System.Collections.BitArray selected=null){
        if(livePreview==null||!LivePreviewAttached)return false;
        if(values==null&&!BulkReplaceValueSafe(replaceWith))return false;
        DocumentLine checkedLine=null;bool checkedSafe=false;int checkedMinOffset=0,checkedLength=0;
        for(int i=0;i<matches.Count;i++){
            if(selected!=null&&!selected[i])continue;
            int at,len;bool prot;
            MatchSourceRange(map,i,matches[i],queryLength,out at,out len,out prot);
            if(prot)return false;
            string val=values==null?replaceWith:values[i];
            if(values!=null&&!BulkReplaceValueSafe(val))return false;
            if(!livePreview.PlainLineReplacePreservesStructure(at,len,val.Length-len,ref checkedLine,ref checkedSafe,ref checkedMinOffset,ref checkedLength))return false;
        }
        return true;
    }
    static bool SearchWord(string value,int start,int end){
        if(start>=end)return false;
        for(int i=start;i<end;i++)if(!Char.IsLetterOrDigit(value[i]))return false;
        return true;
    }
    static bool SimpleVisibleWordLine(string text,int start,int end,out int hidden){
        hidden=0;
        int emphasis=0;
        for(int i=start;i<end;i++){
            char c=text[i];
            if(Char.IsLetterOrDigit(c)||c==' '||c=='\t'||c==','||c=='!'||c=='?')continue;
            if(c=='.'&&(i+1==end||text[i+1]==' '))continue;
            if(c!='*')return false;
            int first=i;
            if(i+1<end&&text[i+1]=='*')i++;
            if(emphasis==0){
                if(hidden!=0||first==start||text[first-1]!=' '||i+1==end||!Char.IsLetterOrDigit(text[i+1]))return false;
                emphasis=i-first+1;
            }else{
                if(i-first+1!=emphasis||!Char.IsLetterOrDigit(text[first-1])||i+1<end&&text[i+1]!=' ')return false;
                hidden=2*emphasis;
                emphasis=0;
            }
        }
        return emphasis==0;
    }
    List<DocumentHistory.Edit> PlanLiveWordEdits(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values,bool rawChecked){
        int count=matches.Count;
        if(count<2||livePreview==null||!LivePreviewAttached||map.HtmlMaps!=null&&map.HtmlMaps.Count!=0)return null;
        if(values==null&&!SearchWord(replaceWith,0,replaceWith.Length))return null;
        TextDocument document=source.Document;
        var ranges=map.HighlightRanges;
        int first=ranges.SourceStart(0),last=ranges.SourceEnd(count-1);
        if(last<=first||!SearchScopeAllows(first,last)||!CanCombineSearchEdits(document,first,last,map.ParagraphSource))return null;
        if(!rawChecked&&!livePreview.ResolveEditThrough(last,MarkdownLivePreview.CommandBlockScanLimit))return null;
        bool visible=map.SourceOffsets!=null;
        var edits=new List<DocumentHistory.Edit>(count);
        string paragraphs=map.ParagraphSource,previousWord=null;
        DocumentLine checkedLine=null;bool checkedSafe=false;int checkedMinOffset=0,checkedLength=0;
        int previousEnd=-1;
        for(int i=0;i<count;i++){
            int at=ranges.SourceStart(i),end=ranges.SourceEnd(i);
            if(at<=previousEnd||at>=end||end>last||ranges.IsProtected(i))return null;
            string value=values==null?replaceWith:values[i];
            if(values!=null&&!SearchWord(value,0,value.Length))return null;
            if(paragraphs!=null){
                if(end-at!=queryLength||!SearchWord(paragraphs,at,end))return null;
                int delta=value.Length-(end-at);
                if(rawChecked){
                    previousEnd=paragraphs.IndexOfAny(ParagraphBreaks,end);
                    if(previousEnd<0)previousEnd=paragraphs.Length;
                }else if(livePreview.PlainLineReplacePreservesStructure(at,end-at,delta,ref checkedLine,ref checkedSafe,ref checkedMinOffset,ref checkedLength)){
                    previousEnd=checkedLine.EndOffset;
                }else{
                    var firstLine=document.GetLineByOffset(at);
                    if(at!=firstLine.Offset||!Char.IsLetter(value[0])||firstLine.Length+delta>MarkdownLivePreview.ParseLimit||
                        livePreview.StructureGate(at,end-at,value))return null;
                    previousEnd=firstLine.EndOffset;
                }
                if(previousWord==null||String.CompareOrdinal(paragraphs,at,previousWord,0,end-at)!=0)
                    previousWord=paragraphs.Substring(at,end-at);
                edits.Add(new DocumentHistory.Edit {At=at,Removed=previousWord,Inserted=value});
                continue;
            }
            DocumentLine line=document.GetLineByOffset(at);
            previousEnd=line.EndOffset;
            if(end>previousEnd||line.Length>MarkdownLivePreview.ParseLimit||
                line.Length-(end-at)+value.Length>MarkdownLivePreview.ParseLimit)return null;
            bool table;
            if(!livePreview.CanCoalesceReplaceGroup(line,line,out table)||table)return null;
            string row=document.GetText(line.Offset,line.Length);
            int body=Char.IsLetter(row[0])?0:PlainSearchBody(row);
            if(body<0||at<line.Offset+body||at==line.Offset+body&&!Char.IsLetter(value[0]))return null;
            int hidden;
            if(!SearchWord(row,at-line.Offset,end-line.Offset)||body==0&&!SimpleVisibleWordLine(row,0,row.Length,out hidden))return null;
            if(visible&&(end-at!=LenAt(map,i,queryLength)||String.CompareOrdinal(row,at-line.Offset,map.Text,matches[i],end-at)!=0))return null;
            if(livePreview.StructureGate(at,end-at,value))return null;
            edits.Add(new DocumentHistory.Edit {At=at,Removed=row.Substring(at-line.Offset,end-at),Inserted=value});
        }
        return edits;
    }
    string ResolveBulkMatchValue(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values,int idx,int gLastIdx,int at,int len,SearchCell cell,StringBuilder rewritten,BackslashTail tail,int gFirstAt,ref int chainSkipThrough,out int consumedLastIdx,out int afterEnd,out bool chainUnchanged){
        consumedLastIdx=idx;afterEnd=at+len;chainUnchanged=false;
        string rawVal=values==null?replaceWith:values[idx];
        if(cell.Row==null)return rawVal;
        if(idx>chainSkipThrough){
            int chainLast,chainEnd,skipThrough;
            string chainedVal=RawBackslashChain(map,matches,queryLength,replaceWith,values,idx,gLastIdx,at,len,rewritten,tail,gFirstAt,cell,out chainLast,out chainEnd,out chainUnchanged,out skipThrough);
            if(skipThrough>chainSkipThrough)chainSkipThrough=skipThrough;
            if(chainedVal!=null){
                consumedLastIdx=chainLast;
                afterEnd=chainEnd;
                return chainedVal;
            }
        }
        int prevSlash=PrecedingBackslashes(rewritten,source.Document,gFirstAt,tail);
        string value=ReplacementForMatch(source.Document,cell,at,afterEnd,rawVal,prevSlash);
        if(value!=null)return value;
        chainUnchanged=true;
        return source.Document.GetText(at,len);
    }
    static bool SpanHasLineBreak(ITextSource document,int start,int length){
        return document.IndexOf('\r',start,length)>=0||document.IndexOf('\n',start,length)>=0;
    }
    static void MapAnchorStep(int origAnchor,int at,int len,int valLen,int beforeValPos,bool afterInsertion,ref int mapped,ref bool locked){
        if(locked)return;
        if(len==0){
            if(origAnchor<at){mapped=beforeValPos-(at-origAnchor);locked=true;}
            else if(origAnchor==at){mapped=beforeValPos+(afterInsertion?valLen:0);locked=true;}
        }else{
            if(origAnchor<=at){mapped=beforeValPos-(at-origAnchor);locked=true;}
            else if(origAnchor<at+len){mapped=beforeValPos+(afterInsertion?valLen:0);locked=true;}
        }
    }
    /* LineMarks drops a line whose start falls inside one document change, so a change may not run from an edit that ends at a line start into text that line keeps. */
    static bool CutsLineStart(int first,int end,int lineStart,int lineEnd,bool solid,int nextAt,int nextEnd){
        bool joined=nextAt<=end,takesBreak=nextEnd>lineEnd;
        return end==lineStart&&end>first?!(joined&&takesBreak):first==lineStart&&takesBreak&&!(solid&&joined);
    }
    int[] PrecomputeLiveGroups(int count,SearchHighlight.MatchRanges ranges,bool?[] inTable){
        TextDocument document=source.Document;
        if(livePreview!=null&&LivePreviewAttached&&count>0){
            int maxMatchEnd=0;
            for(int i=0;i<count;i++){int end=ranges.SourceEnd(i);if(end>maxMatchEnd)maxMatchEnd=end;}
            if(maxMatchEnd<=document.TextLength)
                livePreview.ResolveEditThrough(maxMatchEnd,MarkdownLivePreview.CommandBlockScanLimit);
        }
        var endOi=new int[count];
        for(int i=0;i<count;i++)endOi[i]=-1;
        int gStart=0;bool cut=false;
        while(gStart<count){
            int gFirst=ranges.SourceStart(gStart),gEnd=ranges.SourceEnd(gStart);
            DocumentLine line0=document.GetLineByOffset(gFirst);
            int gLast=gStart;bool resumed=cut;cut=false;
            if(gFirst<=line0.EndOffset){
                DocumentLine gLine=document.GetLineByOffset(gEnd);bool solid=true;
                while(gLast+1<count){
                    int nStart=ranges.SourceStart(gLast+1);
                    if(nStart>gLine.EndOffset)break;
                    int nEnd=ranges.SourceEnd(gLast+1);
                    if(CutsLineStart(gFirst,gEnd,gLine.Offset,gLine.EndOffset,solid,nStart,nEnd)){cut=true;break;}
                    gLast++;if(nStart>gEnd)solid=false;
                    if(nEnd>gEnd){gEnd=nEnd;if(gEnd>gLine.EndOffset)gLine=document.GetLineByOffset(gEnd);}
                }
            }
            if(gLast>gStart||cut||resumed||(inTable!=null&&inTable[gStart].GetValueOrDefault())){
                int headOi=count-1-gLast,tailOi=count-1-gStart;
                endOi[headOi]=tailOi;
            }
            gStart=gLast+1;
        }
        return endOi;
    }
    bool TryCoalesceLiveGroup(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values,SearchHighlight.MatchRanges ranges,bool?[] visInTable,int gStart,int gLast,bool caretInsideMatch,ref TextAnchor caretAnchor,ref TextAnchor rawViewAnchor,SearchSourceWriter writer,out int groupSkipped){
        groupSkipped=0;
        if(livePreview==null||!LivePreviewAttached)return false;
        TextDocument document=source.Document;
        int gFirstAt=ranges.SourceStart(gStart),gEnd=ranges.SourceEnd(gLast);
        DocumentLine firstLine=document.GetLineByOffset(gFirstAt);
        DocumentLine lastLine=document.GetLineByOffset(gEnd);
        if(gEnd>lastLine.EndOffset)return false;
        bool isTableRow;
        if(!livePreview.CanCoalesceReplaceGroup(firstLine,lastLine,out isTableRow))return false;
        SearchCellRow row=null;
        var cellPlan=isTableRow?new SearchCellPlan():null;
        if(!isTableRow&&visInTable!=null){
            for(int k=gStart;k<=gLast;k++)if(visInTable[k].GetValueOrDefault())return false;
        }
        long delta=0;
        for(int k=gStart;k<=gLast;k++){
            if(ranges.IsProtected(k))continue;
            int valLen=values==null?replaceWith.Length:values[k].Length;
            int start=ranges.SourceStart(k),stop=ranges.SourceEnd(k);
            if(isTableRow&&start==stop&&valLen>0&&!livePreview.CanInsertZeroWidthAt(start))return false;
            delta+=(long)valLen-(stop-start);
        }
        long estimated=(long)(gEnd-gFirstAt)+delta;
        int initialCapacity=estimated<=16?16:(estimated>int.MaxValue?gEnd-gFirstAt:(int)estimated);
        var rewritten=new StringBuilder(initialCapacity);
        var tail=new BackslashTail();
        int copied=gFirstAt,chainSkipThrough=-1,skippedCount=0;
        int activeStart=-1,activeEnd=-1,activeBufStart=-1,activeBufEnd=-1,activeCount=0;
        bool sawSkippedBreak=false;
        int caretOrig=caretAnchor!=null&&!caretAnchor.IsDeleted?caretAnchor.Offset:-1;
        int viewOrig=rawViewAnchor!=null&&!rawViewAnchor.IsDeleted?rawViewAnchor.Offset:-1;
        bool caretInGroup=caretOrig>=gFirstAt&&caretOrig<=gEnd;
        bool viewInGroup=viewOrig>=gFirstAt&&viewOrig<=gEnd;
        int mappedCaret=0,mappedView=0;
        bool caretLocked=false,viewLocked=false;
        var newlineRun=new RectangleSelectionHelper.NewlineEditRun(gFirstAt);
        for(int k=gStart;k<=gLast;k++){
            int at=ranges.SourceStart(k),end=ranges.SourceEnd(k),len=end-at;
            if(at<copied||end<at)return false;
            SearchCell cell=isTableRow?SearchCellAt(document,at,end,ref row):default(SearchCell);
            if(isTableRow&&(ranges.IsProtected(k)||cell.Row==null))return false;
            writer.Append(rewritten,document,copied,at-copied);
            if(ranges.IsProtected(k)){
                if(activeStart>=0&&len>0&&SpanHasLineBreak(document,at,len))sawSkippedBreak=true;
                writer.Append(rewritten,document,at,len);
                copied=end;skippedCount++;continue;
            }
            string rawVal=values==null?replaceWith:values[k];
            if(!isTableRow&&len==0&&rawVal.Length>0&&!livePreview.CanInsertZeroWidthAt(at)){
                copied=end;skippedCount++;continue;
            }
            int consumedLast,afterEnd;bool chainUnchanged;
            string value=ResolveBulkMatchValue(map,matches,queryLength,replaceWith,values,k,gLast,at,len,cell,rewritten,tail,gFirstAt,ref chainSkipThrough,out consumedLast,out afterEnd,out chainUnchanged);
            int effLen=afterEnd-at;
            if(chainUnchanged){
                if(activeStart>=0&&effLen>0&&SpanHasLineBreak(document,at,effLen))sawSkippedBreak=true;
                writer.Append(rewritten,document,at,effLen);
                copied=afterEnd;skippedCount+=consumedLast-k+1;k=consumedLast;continue;
            }
            if(effLen==0&&value.Length>0&&!livePreview.CanInsertZeroWidthAt(at)){
                copied=afterEnd;skippedCount+=consumedLast-k+1;k=consumedLast;continue;
            }
            if(sawSkippedBreak)return false;
            if(at!=newlineRun.End){
                if(newlineRun.Joins(document))return false;
                newlineRun=new RectangleSelectionHelper.NewlineEditRun(at);
            }
            newlineRun.Append(afterEnd,value);
            int beforeValPos=rewritten.Length;
            if(activeStart<0){activeStart=at;activeBufStart=beforeValPos;}
            if(cellPlan!=null)cellPlan.Add(cell,at,afterEnd,gFirstAt+beforeValPos,value.Length);
            if(caretInGroup)MapAnchorStep(caretOrig,at,effLen,value.Length,beforeValPos,caretInsideMatch,ref mappedCaret,ref caretLocked);
            if(viewInGroup)MapAnchorStep(viewOrig,at,effLen,value.Length,beforeValPos,true,ref mappedView,ref viewLocked);
            rewritten.Append(value);
            activeEnd=afterEnd;activeBufEnd=rewritten.Length;activeCount++;
            copied=afterEnd;k=consumedLast;
        }
        if(newlineRun.Joins(document))return false;
        writer.Append(rewritten,document,copied,gEnd-copied);
        if(activeCount==0){groupSkipped=skippedCount;return true;}
        if(caretInGroup&&!caretLocked)mappedCaret=rewritten.Length-(gEnd-caretOrig);
        if(viewInGroup&&!viewLocked)mappedView=rewritten.Length-(gEnd-viewOrig);
        string activeText=rewritten.ToString(activeBufStart,activeBufEnd-activeBufStart);
        int groupDelta=rewritten.Length-(gEnd-gFirstAt);
        mappedCaret=caretInGroup?gFirstAt+mappedCaret:caretOrig+(caretOrig>gEnd?groupDelta:0);
        mappedView=viewInGroup?gFirstAt+mappedView:viewOrig+(viewOrig>gEnd?groupDelta:0);
        if(cellPlan!=null)cellPlan.Normalize(ref activeStart,ref activeEnd,ref activeText,ref mappedCaret,ref mappedView);
        if(!SearchScopeAllows(activeStart,activeEnd))return false;
        if(RectangleSelectionHelper.JoinsNewline(document,activeStart,activeEnd-activeStart,activeText))return false;
        if(livePreview.StructureGate(activeStart,activeEnd-activeStart,activeText))return false;
        if(activeEnd>activeStart||activeText.Length>0){
            if(activeCount>=2&&activeStart==0&&activeEnd==document.TextLength)LineMarks.NoteRewrite(document);
            document.Replace(activeStart,activeEnd-activeStart,activeText);
        }
        if(caretOrig>=activeStart&&caretOrig<=activeEnd)
            caretAnchor=VisibleMatchAnchor(mappedCaret,caretInsideMatch?AnchorMovementType.AfterInsertion:AnchorMovementType.BeforeInsertion);
        if(viewOrig>=activeStart&&viewOrig<=activeEnd)
            rawViewAnchor=VisibleMatchAnchor(mappedView,AnchorMovementType.AfterInsertion);
        groupSkipped=skippedCount;
        return true;
    }
    sealed class SearchStringBuffer : IDisposable {
        readonly char[] block;
        readonly string result;
        GCHandle pin;
        int used,written;
        internal SearchStringBuffer(int length){
            block=new char[Math.Max(1,Math.Min(length,SearchBlockSize))];
            result=new string('\0',length);
            pin=GCHandle.Alloc(result,GCHandleType.Pinned);
        }
        void Flush(){
            if(used==0)return;
            if(!pin.IsAllocated||used>result.Length-written)throw new System.IO.InvalidDataException();
            Marshal.Copy(block,0,IntPtr.Add(pin.AddrOfPinnedObject(),checked(2*written)),used);
            written+=used;used=0;
        }
        internal void Append(char value){
            if(used==block.Length)Flush();
            block[used++]=value;
        }
        internal void Append(string text,int start,int length){
            while(length>0){
                if(used==block.Length)Flush();
                int copy=Math.Min(length,block.Length-used);
                text.CopyTo(start,block,used,copy);
                used+=copy;start+=copy;length-=copy;
            }
        }
        internal string Finish(){
            Flush();
            if(written!=result.Length)throw new System.IO.InvalidDataException();
            Dispose();
            return result;
        }
        public void Dispose(){if(pin.IsAllocated)pin.Free();}
    }
    sealed class PackedWordHistory : IList<DocumentHistory.Edit> {
        readonly OffsetChangeMap offsets;
        readonly string sourceText,replacement;
        readonly int width;
        internal PackedWordHistory(OffsetChangeMap offsets,string sourceText,int width,string replacement){
            this.offsets=offsets;this.sourceText=sourceText;this.width=width;this.replacement=replacement;
        }
        public int Count {get{return offsets.Count;}}
        public bool IsReadOnly {get{return true;}}
        DocumentHistory.Edit Read(int index,DocumentHistory.Edit part){
            int at=offsets[Count-1-index].Offset;
            part.At=at;
            if(part.Removed==null||String.CompareOrdinal(sourceText,at,part.Removed,0,width)!=0)part.Removed=sourceText.Substring(at,width);
            part.Inserted=replacement;
            return part;
        }
        public DocumentHistory.Edit this[int index]{
            get{return Read(index,new DocumentHistory.Edit());}
            set{throw new NotSupportedException();}
        }
        public IEnumerator<DocumentHistory.Edit> GetEnumerator(){
            // RecordChanges copies each part before advancing this cursor.
            var part=new DocumentHistory.Edit();
            for(int i=0;i<Count;i++)yield return Read(i,part);
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator(){return GetEnumerator();}
        public void CopyTo(DocumentHistory.Edit[] array,int index){for(int i=0;i<Count;i++)array[index++]=this[i];}
        public bool Contains(DocumentHistory.Edit part){return IndexOf(part)>=0;}
        public int IndexOf(DocumentHistory.Edit part){
            if(part==null||part.Inserted!=replacement||part.Removed==null||part.Removed.Length!=width)return -1;
            for(int i=0;i<Count;i++)if(offsets[Count-1-i].Offset==part.At&&String.CompareOrdinal(sourceText,part.At,part.Removed,0,width)==0)return i;
            return -1;
        }
        public void Add(DocumentHistory.Edit part){throw new NotSupportedException();}
        public void Insert(int index,DocumentHistory.Edit part){throw new NotSupportedException();}
        public void RemoveAt(int index){throw new NotSupportedException();}
        public bool Remove(DocumentHistory.Edit part){throw new NotSupportedException();}
        public void Clear(){throw new NotSupportedException();}
    }
    static int PlainSearchBody(string row){
        int body=0;
        if(row.Length==0||row.Length>MarkdownLivePreview.ParseLimit)return -1;
        if(row[0]=='#'){
            MarkdownLivePreview.HeadingRange heading;
            if(!MarkdownLivePreview.TryAtxHeadingAt(row,0,out heading))return -1;
            body=heading.BodyStart;
        }else if(row[0]=='-'||row[0]=='+'||row[0]=='*'){
            MarkdownLivePreview.ListPrefix list;
            if(!MarkdownLivePreview.ReadList(row,out list)||list.Task||list.Ordered)return -1;
            body=list.Body;
        }
        if(body>0&&(body>=row.Length||row[body-1]!=' '))return -1;
        return MarkdownCommands.PlainWordBody(row,body,row.Length)?body:-1;
    }
    static bool PlainSearchRows(TextDocument document,SearchHighlight.MatchRanges ranges){
        if(ranges.SourceStart(0)>document.GetLineByNumber(1).EndOffset||
            ranges.SourceEnd(ranges.Count-1)<document.GetLineByNumber(document.LineCount).Offset)return false;
        for(DocumentLine line=document.GetLineByNumber(1);line!=null;line=line.NextLine){
            if(line.Length==0)continue;
            if(line.Length>MarkdownLivePreview.ParseLimit||PlainSearchBody(document.GetText(line.Offset,line.Length))<0)return false;
        }
        return true;
    }
    bool TryApplyPackedWords(SearchMap map,List<int> matches,int width,string value,string[] values,int count,System.Collections.BitArray selected){
        bool plain=PlainText&&!LivePreviewAttached&&map.SourceOffsets==null;
        if(count<2||width<=0||values!=null||map.Lengths!=null||map.ScopeStart>=0||!SearchWord(value,0,value.Length))return false;
        if(!plain&&(!LivePreviewAttached||livePreview==null||livePreview.IsDisposed))return false;
        bool mixed=!plain&&map.ParagraphSource==null;
        if(mixed&&(map.SourceOffsets==null||map.HtmlMaps!=null||map.SourceOrder!=null||!Char.IsLetter(value[0])))return false;
        TextDocument document=source.Document;
        if(!plain&&document.LineCount>MarkdownLivePreview.CommandBlockScanLimit||
            !CanCombineSearchEdits(document,0,document.TextLength,map.ParagraphSource)||!SearchScopeAllows(0,document.TextLength)||
            ReplaceProjectionTooLarge(document.TextLength,(long)width*count,(long)value.Length*count)||HasUnpairedSurrogate(QueryText()))return false;
        var ranges=map.HighlightRanges;
        bool visible=map.SourceOffsets!=null;
        int delta=value.Length-width,first=document.TextLength,end=0,nextLine=first;
        int caret=source.CaretIndex,caretAfter=caret;
        double scroll=source.VerticalOffset;
        ReplaceViewAnchor keep=null;
        bool tooLarge=false;
        try{
            if(mixed&&!PlainSearchRows(document,ranges))return false;
            string raw=mixed?document.GetText(0,document.TextLength):map.ParagraphSource??map.Text;
            if(raw.Length!=document.TextLength)return false;
            var offsets=new OffsetChangeMap();
            for(int i=matches.Count-1;i>=0;i--){
                if(selected!=null&&!selected[i])continue;
                int at=ranges.SourceStart(i),stop=ranges.SourceEnd(i);
                if(ranges.IsProtected(i)||at<0||stop-at!=width||stop>nextLine||!SearchWord(raw,at,stop))return false;
                int startLine=at==0?0:raw.LastIndexOfAny(ParagraphBreaks,at-1)+1;
                if(!plain&&!mixed&&at==startLine)return false;
                if(mixed&&String.CompareOrdinal(raw,at,map.Text,matches[i],width)!=0)return false;
                nextLine=startLine;
                if(end==0)end=stop;
                if(!plain&&delta>0){
                    int lineEnd=raw.IndexOfAny(ParagraphBreaks,stop);
                    if((lineEnd<0?raw.Length:lineEnd)-startLine+delta>MarkdownLivePreview.ParseLimit)return false;
                }
                first=at;
                if(caret>=stop)caretAfter+=delta;
                else if(caret>at)caretAfter=at+(visible?value.Length:Math.Min(caret-at,value.Length));
                offsets.Add(new OffsetChangeMapEntry(at,width,value.Length));
            }
            if(offsets.Count!=count||!plain&&!visible&&!CanBulkReplaceInLive(map,matches,width,value,null,selected))return false;
            offsets.Freeze();
            keep=CaptureReplaceView(caret);
            int length=checked(end-first+delta*count);
            string text;
            using(var output=new SearchStringBuffer(length)){
                int copied=first;
                for(int i=offsets.Count-1;i>=0;i--){
                    int at=offsets[i].Offset;
                    output.Append(raw,copied,at-copied);
                    output.Append(value,0,value.Length);
                    copied=at+width;
                }
                text=output.Finish();
            }
            var history=new PackedWordHistory(offsets,raw,width,value);
            searchBusy=true;
            try{
                CommitSearchEdits(document,first,end,text,offsets,history,false,caretAfter);
                if(!visible)source.BreakTypingRun();
            }finally{searchBusy=false;}
        }catch(OutOfMemoryException){tooLarge=true;}catch(ArgumentOutOfRangeException){tooLarge=true;}
        FinishReplaceAll(tooLarge,count,null,caretAfter,keep,scroll);
        return true;
    }
    void ApplyReplaceAll(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values){
        if(TryApplyPackedWords(map,matches,queryLength,replaceWith,values,matches.Count,null))return;
        ApplyPlannedReplaceAll(map,matches,queryLength,replaceWith,values);
    }
    void ApplyPlannedReplaceAll(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values){
        if(!ValidateReplaceAll(map,matches,queryLength,replaceWith,values))return;int replaced=matches.Count;string skipped=null;bool tooLarge=false;int caretAtStart=source.CaretIndex,caretAfter=caretAtStart;double scrollAtStart=source.VerticalOffset;ReplaceViewAnchor keepView=CaptureReplaceView(caretAtStart);searchBusy=true;try{
        bool visible=map.SourceOffsets!=null;
        var writer=new SearchSourceWriter();
        bool guarded=visible||(LivePreviewAttached&&!CanBulkReplaceInLive(map,matches,queryLength,replaceWith,values));
        var wordEdits=guarded||map.ParagraphSource!=null?PlanLiveWordEdits(map,matches,queryLength,replaceWith,values,!guarded):null;
        if(wordEdits!=null){
            bool inside=false;
            foreach(var edit in wordEdits){
                if(edit.At>=caretAtStart)break;
                if(caretAtStart<edit.At+edit.Removed.Length){
                    inside=true;
                    if(!guarded)caretAfter-=Math.Max(0,caretAtStart-edit.At-edit.Inserted.Length);
                    break;
                }
                if(!guarded)caretAfter+=edit.Inserted.Length-edit.Removed.Length;
            }
            var anchor=guarded?VisibleMatchAnchor(caretAtStart,inside?AnchorMovementType.AfterInsertion:AnchorMovementType.BeforeInsertion):null;
            ApplySearchEdits(source.Document,wordEdits,writer,map.ParagraphSource,caretAfter,anchor);
            if(anchor!=null&&!anchor.IsDeleted)caretAfter=anchor.Offset;
            if(!visible)source.BreakTypingRun();
        }else if(guarded){
            int count=matches.Count;
            var ranges=map.HighlightRanges;
            bool?[] visInTable=null;
            MarkdownLivePreview.TableRowSnapshot visSnapshot=null;
            if(!PlainText){
                SearchCellRow visRow=null;
                for(int i=0;i<count;i++){
                    if(ranges.IsProtected(i))continue;
                    string rawVal=values==null?replaceWith:values[i];
                    int start=ranges.SourceStart(i),end=ranges.SourceEnd(i);
                    if(visible&&!ReplacementMayEscapePipe(source.Document,start,end,rawVal))continue;
                    if(visInTable==null){visInTable=new bool?[count];visSnapshot=MarkdownLivePreview.SnapshotTableRows(source.Document);}
                    int cellStart=visible&&livePreview!=null&&LivePreviewAttached?livePreview.VisibleReplaceStart(start,end):start;
                    int cellEnd=start==end?cellStart:end;
                    visInTable[i]=visSnapshot.IsTableRow(cellStart)&&SearchCellAt(source.Document,cellStart,cellEnd,ref visRow).Row!=null;
                }
            }
            int[] liveGroupEndOi=!visible&&livePreview!=null&&LivePreviewAttached?PrecomputeLiveGroups(count,ranges,visInTable):null;
            if(visible&&livePreview!=null&&LivePreviewAttached&&count>0){
                int maxMatchEnd=0;
                for(int i=0;i<count;i++){int end=ranges.SourceEnd(i);if(end>maxMatchEnd)maxMatchEnd=end;}
                if(maxMatchEnd<=source.Document.TextLength)
                    livePreview.ResolveEditThrough(maxMatchEnd,MarkdownLivePreview.CommandBlockScanLimit);
            }
            var rawViewAnchor=!visible&&keepView.Line>0?VisibleMatchAnchor(source.Document.GetLineByNumber(keepView.Line).Offset,AnchorMovementType.AfterInsertion):null;
            bool caretInsideMatch=false;
            for(int i=0;i<count;i++){if(!ranges.IsProtected(i)&&ranges.SourceStart(i)<caretAtStart&&caretAtStart<ranges.SourceEnd(i)){caretInsideMatch=true;break;}}
            var caretAnchor=VisibleMatchAnchor(caretAtStart,caretInsideMatch?AnchorMovementType.AfterInsertion:AnchorMovementType.BeforeInsertion);
            int left=0;
            source.RunBulkUpdate(delegate{source.BeginChange();try{
                if(visible&&livePreview!=null&&LivePreviewAttached)livePreview.BeginVisibleReplaceBatch();
                try{
                    int rowStart=0,rowEnd=0;
                    TextAnchor[] rowStarts=null,rowEnds=null;
                    for(int oi=0;oi<count;oi++){
                        if(liveGroupEndOi!=null&&liveGroupEndOi[oi]>=oi){
                            int groupSkipped;
                            if(TryCoalesceLiveGroup(map,matches,queryLength,replaceWith,values,ranges,visInTable,count-1-liveGroupEndOi[oi],count-1-oi,caretInsideMatch,ref caretAnchor,ref rawViewAnchor,writer,out groupSkipped)){
                                left+=groupSkipped;oi=liveGroupEndOi[oi];continue;
                            }
                        }
                        int i=ranges.DescendingIndex(oi);
                        if(ranges.IsProtected(i)||livePreview==null||!LivePreviewAttached){left++;continue;}
                        if(visible&&oi>=rowEnd){
                            rowStart=oi;rowEnd=oi+1;rowStarts=null;rowEnds=null;
                            DocumentLine line=source.Document.GetLineByOffset(ranges.SourceStart(i));
                            if(rowEnd<count&&ranges.Start(count-1-rowEnd)>=line.Offset){
                                while(rowEnd<count&&ranges.Start(count-1-rowEnd)>=line.Offset)rowEnd++;
                                if(visible&&livePreview.Info(line).Styles.Count>0){
                                    rowStarts=new TextAnchor[rowEnd-rowStart];rowEnds=new TextAnchor[rowStarts.Length];
                                    for(int ri=oi+1;ri<rowEnd;ri++){
                                        int mi=ranges.DescendingIndex(ri),a=ranges.SourceStart(mi),b=ranges.SourceEnd(mi);
                                        if(ranges.IsProtected(mi)||b>line.EndOffset)continue;
                                        TextAnchor first=VisibleMatchAnchor(a,AnchorMovementType.AfterInsertion);
                                        rowStarts[ri-rowStart]=first;
                                        rowEnds[ri-rowStart]=a==b?first:VisibleMatchAnchor(b,AnchorMovementType.BeforeInsertion);
                                    }
                                }
                            }
                        }
                        int at2=ranges.SourceStart(i),end2=ranges.SourceEnd(i);
                        if(rowStarts!=null&&rowStarts[oi-rowStart]!=null){
                            at2=rowStarts[oi-rowStart].Offset;end2=rowEnds[oi-rowStart].Offset;
                            rowStarts[oi-rowStart]=null;rowEnds[oi-rowStart]=null;
                        }
                        if(end2<at2){left++;continue;}
                        int chainFailed;
                        int chainLast=ReplaceBackslashChain(visible,oi,count,ranges,visInTable,visSnapshot,replaceWith,values,rowStarts,rowEnds,rowStart,at2,end2,out chainFailed);
                        if(chainLast>=0){left+=chainFailed;oi=chainLast;continue;}
                        bool? inTable=visInTable==null?null:visInTable[i];
                        if(!ApplySearchMatch(visible,at2,end2,values==null?replaceWith:values[i],inTable))left++;
                    }
                }finally{if(visible&&livePreview!=null&&LivePreviewAttached)livePreview.EndVisibleReplaceBatch();}
            }finally{source.EndChange();}});
            replaced=matches.Count-left;if(left>0)skipped=left+T("개는 구조에 걸려 건너뛰었습니다.");
            if(caretAnchor!=null&&!caretAnchor.IsDeleted)caretAfter=caretAnchor.Offset;
            if(!visible&&replaced>0){
                source.BreakTypingRun();
                if(rawViewAnchor!=null&&!rawViewAnchor.IsDeleted)keepView.Line=source.Document.GetLineByOffset(rawViewAnchor.Offset).LineNumber;
            }
        }else{
            TextDocument document=source.Document;
            int anchorStart=keepView.Line>0?source.Document.GetLineByNumber(keepView.Line).Offset:-1,shift=0,queryLines=LineBreakCount(QueryText());
            int caretShift=0,bulkSkipped=0;bool caretLocked=false;
            int count=matches.Count;
            var edits=new List<DocumentHistory.Edit>(Math.Min(count,document.LineCount));
            var rawSnapshot=PlainText||LivePreviewAttached?null:MarkdownLivePreview.SnapshotTableRows(source.Document);
            SearchCellRow rawRow=null;
            int gStartIdx=0,previousEditEnd=0;
            char previousEditLast='\0';
            List<KeyValuePair<int,int>> newlineSkips=null;
            while(gStartIdx<count){
                int gFirstAt,gFirstLen;bool dummyProt;
                MatchSourceRange(map,gStartIdx,matches[gStartIdx],queryLength,out gFirstAt,out gFirstLen,out dummyProt);
                int gEnd=gFirstAt+gFirstLen;
                DocumentLine gLine=source.Document.GetLineByOffset(gEnd);bool gSolid=true;
                int gLastIdx=gStartIdx;
                int gCellLeft=-1,gScopeStart,gScopeEnd;
                if(rawSnapshot!=null&&SearchScopeBounds(out gScopeStart,out gScopeEnd)&&rawSnapshot.IsTableRow(gFirstAt)){
                    SearchCell firstCell=SearchCellAt(source.Document,gFirstAt,gFirstAt+gFirstLen,ref rawRow);
                    if(firstCell.Row!=null)gCellLeft=firstCell.Left;
                }
                while(gLastIdx+1<count){
                    int nextAt,nextLen;bool nextProt;
                    MatchSourceRange(map,gLastIdx+1,matches[gLastIdx+1],queryLength,out nextAt,out nextLen,out nextProt);
                    if(nextAt>gLine.EndOffset||CutsLineStart(gFirstAt,gEnd,gLine.Offset,gLine.EndOffset,gSolid,nextAt,nextAt+nextLen))break;
                    if(gCellLeft>=0){
                        SearchCell nextCell=SearchCellAt(source.Document,nextAt,nextAt+nextLen,ref rawRow);
                        if(nextCell.Row!=null&&nextCell.Left!=gCellLeft)break;
                    }
                    gLastIdx++;if(nextAt>gEnd)gSolid=false;
                    int nextEnd=nextAt+nextLen;
                    if(nextEnd>gEnd){gEnd=nextEnd;if(gEnd>gLine.EndOffset)gLine=source.Document.GetLineByOffset(gEnd);}
                }
                bool direct=gStartIdx==gLastIdx&&(rawSnapshot==null||!rawSnapshot.IsTableRow(gFirstAt));
                StringBuilder rewritten=null;
                if(!direct){
                    long estimated=gEnd-gFirstAt;
                    if(values==null&&map.Lengths==null)estimated+=(long)(gLastIdx-gStartIdx+1)*(replaceWith.Length-queryLength);
                    else for(int i=gStartIdx;i<=gLastIdx;i++){
                        int dummyAt,matchLen;bool dummyP;
                        MatchSourceRange(map,i,matches[i],queryLength,out dummyAt,out matchLen,out dummyP);
                        estimated+=(long)(values==null?replaceWith.Length:values[i].Length)-matchLen;
                    }
                    rewritten=new StringBuilder(estimated<=16?16:(estimated>int.MaxValue?gEnd-gFirstAt:(int)estimated));
                }
                var tail=direct||rawSnapshot==null?null:new BackslashTail();
                SearchCellPlan cellPlan=null;
                string text=null;
                int copied=gFirstAt,chainSkipThrough=-1,shiftBefore=caretShift,skippedBefore=bulkSkipped,lineShiftBefore=shift;
                bool caretLockedBefore=caretLocked;
                var newlineRun=new RectangleSelectionHelper.NewlineEditRun(gFirstAt);
                int runFirst=-1,runLast=-1,skipIndex=0;
                List<KeyValuePair<int,int>> collisions=null;
                for(int i=gStartIdx;i<=gLastIdx;i++){
                    int at,len;bool dummyP;
                    MatchSourceRange(map,i,matches[i],queryLength,out at,out len,out dummyP);
                    if(!direct)writer.Append(rewritten,source.Document,copied,at-copied);
                    if(newlineSkips!=null&&skipIndex<newlineSkips.Count&&i==newlineSkips[skipIndex].Key){
                        int last=newlineSkips[skipIndex++].Value,lastAt,lastLength;bool lastProtected;
                        MatchSourceRange(map,last,matches[last],queryLength,out lastAt,out lastLength,out lastProtected);
                        copied=lastAt+lastLength;
                        if(!direct)writer.Append(rewritten,document,at,copied-at);
                        bulkSkipped+=last-i+1;i=last;
                        continue;
                    }
                    int consumedLast,afterEnd;bool chainUnchanged;
                    SearchCell cell=!direct&&rawSnapshot!=null&&rawSnapshot.IsTableRow(at)?SearchCellAt(source.Document,at,at+len,ref rawRow):default(SearchCell);
                    int chainLimit=newlineSkips!=null&&skipIndex<newlineSkips.Count?newlineSkips[skipIndex].Key-1:gLastIdx;
                    string value=ResolveBulkMatchValue(map,matches,queryLength,replaceWith,values,i,chainLimit,at,len,cell,rewritten,tail,gFirstAt,ref chainSkipThrough,out consumedLast,out afterEnd,out chainUnchanged);
                    if(chainUnchanged){
                        bulkSkipped+=consumedLast-i+1;i=consumedLast;
                        rewritten.Append(value);copied=afterEnd;
                        continue;
                    }
                    if(runFirst<0||at!=newlineRun.End){
                        RecordNewlineCollision(document,newlineRun,runFirst,runLast,ref collisions);
                        newlineRun=new RectangleSelectionHelper.NewlineEditRun(at);runFirst=i;
                    }
                    newlineRun.Append(afterEnd,value);runLast=consumedLast;
                    if(anchorStart>=0&&afterEnd<=anchorStart){
                        int breaks=map.Lengths==null?queryLines*(consumedLast-i+1):
                            CountLineBreaks(map.Text,matches[i],matches[consumedLast]+map.Lengths[consumedLast]);
                        shift+=LineBreakCount(value)-breaks;
                    }
                    len=afterEnd-at;i=consumedLast;
                    if(!direct&&rawSnapshot!=null){
                        if(cellPlan==null)cellPlan=new SearchCellPlan();
                        cellPlan.Add(cell,at,afterEnd,gFirstAt+rewritten.Length,value.Length);
                    }
                    if(direct)text=value;else rewritten.Append(value);
                    copied=afterEnd;
                    if(!caretLocked){
                        if(len>0?afterEnd<=caretAtStart:afterEnd<caretAtStart)caretShift+=value.Length-len;
                        else if(at<caretAtStart){caretShift+=Math.Min(caretAtStart-at,value.Length)-(caretAtStart-at);caretLocked=true;}
                        else caretLocked=true;
                    }
                }
                RecordNewlineCollision(document,newlineRun,runFirst,runLast,ref collisions);
                if(collisions!=null&&newlineSkips==null){
                    newlineSkips=collisions;
                    bulkSkipped=skippedBefore;caretShift=shiftBefore;shift=lineShiftBefore;caretLocked=caretLockedBefore;
                    continue;
                }
                if(bulkSkipped-skippedBefore<gLastIdx-gStartIdx+1){
                    if(!direct)text=rewritten.ToString();
                    if(cellPlan!=null){
                        int mapped=caretAtStart+caretShift-shiftBefore,unused=-1;
                        cellPlan.Normalize(ref gFirstAt,ref gEnd,ref text,ref mapped,ref unused);
                        caretShift=mapped-caretAtStart+shiftBefore;
                    }
                    char left=gFirstAt==previousEditEnd?previousEditLast:gFirstAt>0?document.GetCharAt(gFirstAt-1):'\0';
                    char first=text.Length>0?text[0]:gEnd<document.TextLength?document.GetCharAt(gEnd):'\0';
                    if(collisions==null&&gFirstAt>=previousEditEnd&&SearchScopeAllows(gFirstAt,gEnd)&&
                        !RectangleSelectionHelper.JoinsNewline(document,gFirstAt,gEnd-gFirstAt,text)&&
                        !RectangleSelectionHelper.JoinsNewline(left,first)){
                        edits.Add(new DocumentHistory.Edit {At=gFirstAt,Removed=document.GetText(gFirstAt,gEnd-gFirstAt),Inserted=text,LogicalRewrite=!direct});
                        previousEditEnd=gEnd;previousEditLast=text.Length>0?text[text.Length-1]:left;
                    }else{bulkSkipped=skippedBefore+gLastIdx-gStartIdx+1;caretShift=shiftBefore;shift=lineShiftBefore;caretLocked=caretLockedBefore;}
                }
                newlineSkips=null;
                gStartIdx=gLastIdx+1;
            }
            if(edits.Count>0)ApplySearchEdits(document,edits,writer,map.ParagraphSource,caretAtStart+caretShift);
            caretAfter=caretAtStart+caretShift;
            if(bulkSkipped>0){replaced-=bulkSkipped;skipped=bulkSkipped+T("개는 구조에 걸려 건너뛰었습니다.");}
            source.BreakTypingRun();
            if(shift!=0)keepView.Line=Math.Max(1,keepView.Line+shift);
        }}catch(OutOfMemoryException){tooLarge=true;}catch(ArgumentOutOfRangeException){tooLarge=true;}finally{searchBusy=false;}
        FinishReplaceAll(tooLarge,replaced,skipped,caretAfter,keepView,scrollAtStart);
    }
    void FinishReplaceAll(bool tooLarge,int replaced,string skipped,int caretAfter,ReplaceViewAnchor keepView,double scrollAtStart){
        if(tooLarge){ShowStatusNotice(T("결과가 너무 커서 바꾸지 않았습니다."));RefreshSearchNow();return;}
        if(replaced>0){int caret=Math.Max(0,Math.Min(caretAfter,source.Document.TextLength));searchBusy=true;try{source.Select(caret,0);}finally{searchBusy=false;}{var focusKeep=FocusSurfaceOf(source);if(focusKeep!=null)focusKeep.KeepViewAfterBulkEdit();}keepView.Caret=caret;keepView.Version=source.Document.Version;if(!RestoreReplaceView(keepView))source.ScrollToVerticalOffset(scrollAtStart);}
        FlushDocumentChanges();RefreshSearchNow();ShowStatusNotice(replaced+T("개를 바꿨습니다.")+(skipped==null?"":" "+skipped));}
    bool combiningSearchEdits;
    bool CanCombineSearchEdits(TextDocument document,int first,int end,string paragraphs){
        if(document.IsInUpdate||loading||MultiRowRectangle()||LineMarks.HasAny(document)||HeadingFold.HasAny(document))return false;
        if(paragraphs!=null)return true;
        int tail=document.GetLineByOffset(end).EndOffset;
        return ((ITextSource)document).IndexOf('<',first,Math.Max(end,tail)-first)<0;
    }
    void ApplySearchEdits(TextDocument document,List<DocumentHistory.Edit> edits,SearchSourceWriter writer,string paragraphs,int afterCaret,TextAnchor afterAnchor=null){
        int first=edits[0].At;
        DocumentHistory.Edit last=edits[edits.Count-1];
        int end=last.At+last.Removed.Length;
        bool combine=edits.Count>1&&CanCombineSearchEdits(document,first,end,paragraphs),resized=false;
        long length=end-first;
        for(int i=0;combine&&i<edits.Count;i++){
            DocumentHistory.Edit edit=edits[i];
            if(i>0&&edit.At==edits[i-1].At)combine=false;
            if(edit.Inserted.Length!=edit.Removed.Length)resized=true;
            length+=(long)edit.Inserted.Length-edit.Removed.Length;
        }
        if(!combine){
            source.RunBulkUpdate(delegate{
                for(int i=edits.Count-1;i>=0;i--){
                    DocumentHistory.Edit edit=edits[i];
                    if(edit.LogicalRewrite&&edit.At==0&&edit.Removed.Length==document.TextLength)LineMarks.NoteRewrite(document);
                    document.Replace(edit.At,edit.Removed.Length,edit.Inserted);
                }
            });
            return;
        }
        if(length>int.MaxValue)throw new ArgumentOutOfRangeException("length");
        var rewritten=new StringBuilder((int)length);
        var offsets=new OffsetChangeMap();
        int copied=first;
        for(int i=0;i<edits.Count;i++){
            DocumentHistory.Edit edit=edits[i];
            if(paragraphs==null)writer.Append(rewritten,document,copied,edit.At-copied);
            else rewritten.Append(paragraphs,copied,edit.At-copied);
            rewritten.Append(edit.Inserted);
            copied=edit.At+edit.Removed.Length;
            DocumentHistory.Edit reverse=edits[edits.Count-1-i];
            offsets.Add(new OffsetChangeMapEntry(reverse.At,reverse.Removed.Length,reverse.Inserted.Length));
        }
        offsets.Freeze();
        string text=rewritten.ToString();
        CommitSearchEdits(document,first,end,text,offsets,edits,resized&&length==end-first,afterCaret,afterAnchor);
    }
    void CommitSearchEdits(TextDocument document,int first,int end,string text,OffsetChangeMap offsets,IList<DocumentHistory.Edit> edits,bool checkCancellation,int afterCaret,TextAnchor afterAnchor=null){
        var original=document.CreateSnapshot(first,end-first);
        bool cancelled=checkCancellation&&text==original.Text;
        var replacement=new StringTextSource(text);
        int beforeStart=source.SelectionStart,beforeLength=source.SelectionLength;
        bool whole=first==0&&end==document.TextLength;
        source.RunBulkUpdate(delegate{
            loading=true;combiningSearchEdits=true;
            try{
                if(whole)LineMarks.NoteRewrite(document);
                document.Replace(first,end-first,replacement,offsets);
                int resolvedCaret=afterAnchor!=null&&!afterAnchor.IsDeleted?afterAnchor.Offset:afterCaret;
                int finalCaret=Math.Max(0,Math.Min(resolvedCaret,document.TextLength));
                try{
                    if(!cancelled)History.RecordChanges(edits,beforeSelectionStart:beforeStart,beforeSelectionLength:beforeLength,
                        afterSelectionStart:finalCaret,afterSelectionLength:0,document:document,logicalRewrite:whole);
                }catch{
                    document.Replace(first,text.Length,original);
                    source.Select(beforeStart,beforeLength);
                    throw;
                }
                sourceSnapshotDirty=true;
                if(!PlainText)sourceOutlineDirty=true;
            }finally{combiningSearchEdits=false;loading=false;}
        });
    }
    static void RecordNewlineCollision(TextDocument document,RectangleSelectionHelper.NewlineEditRun run,int first,int last,ref List<KeyValuePair<int,int>> collisions){
        if(first<0||!run.Joins(document))return;
        if(collisions==null)collisions=new List<KeyValuePair<int,int>>();
        collisions.Add(new KeyValuePair<int,int>(first,last));
    }
    static int LineBreakCount(string text){
        return String.IsNullOrEmpty(text)?0:CountLineBreaks(text,0,text.Length);
    }
    static int CountLineBreaks(string text,int start,int end){
        int count=0;for(int i=start;i<end;i++){char c=text[i];if(c=='\r'){count++;if(i+1<end&&text[i+1]=='\n')i++;}else if(c=='\n'||c==(char)0x2028||c==(char)0x2029)count++;}
        return count;
    }
    sealed class ReplaceViewAnchor {internal int Line;internal double Top;internal int Caret;internal int SelectionStart;internal int SelectionLength;internal ICSharpCode.AvalonEdit.Document.TextDocument Document;internal ICSharpCode.AvalonEdit.Document.ITextSourceVersion Version;}
    ReplaceViewAnchor CaptureReplaceView(int caret){
        var anchor=new ReplaceViewAnchor {Caret=caret,Document=source==null?null:source.Document,Top=Double.NaN};
        if(source==null||source.Document==null||source.Document.LineCount==0)return anchor;
        var view=source.TextArea.TextView;if(view==null)return anchor;
        try{
            view.EnsureVisualLines();
            int line=source.GetFirstVisibleLineIndex();
            anchor.Line=Math.Max(1,Math.Min(line<0?1:line+1,source.Document.LineCount));
            double lineTop=view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(anchor.Line,1),ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineTop).Y;
            if(!Double.IsNaN(lineTop)&&!Double.IsInfinity(lineTop))anchor.Top=lineTop+source.Padding.Top-source.VerticalOffset;
        }catch(InvalidOperationException){anchor.Line=0;}
        catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){anchor.Line=0;}
        return anchor;
    }
    bool RestoreReplaceView(ReplaceViewAnchor anchor){
        if(anchor==null||anchor.Line<=0||Double.IsNaN(anchor.Top)||Double.IsInfinity(anchor.Top))return false;
        SourceEditor editor=source;if(editor==null||editor.Document==null)return false;
        var document=editor.Document;var version=anchor.Version;int caret=anchor.Caret,selStart=anchor.SelectionStart,selLength=anchor.SelectionLength,line=anchor.Line;double wasTop=anchor.Top;
        Action<bool> apply=delegate(bool deferred){
            if(editor!=source||editor.Document==null||!Object.ReferenceEquals(document,editor.Document))return;
            if(version!=null&&!Object.ReferenceEquals(version,editor.Document.Version))return;
            if(editor.CaretIndex!=caret||editor.SelectionLength!=selLength||(selLength>0&&editor.SelectionStart!=selStart))return;
            var view=editor.TextArea.TextView;if(view==null)return;
            int number=Math.Max(1,Math.Min(line,editor.Document.LineCount));
            double top=0;int first=0;
            try{
                view.EnsureVisualLines();
                first=editor.GetFirstVisibleLineIndex()+1;
                top=view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(number,1),ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineTop).Y+editor.Padding.Top;
            }
            catch(InvalidOperationException){return;}
            catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){return;}
            if(Double.IsNaN(top)||Double.IsInfinity(top))return;
            if(deferred&&first==number&&Math.Abs((top-editor.VerticalOffset)-wasTop)<=1.0)return;
            if(deferred&&(first<1||first<number-6||first>number+6))return;
            double target=top-wasTop;
            if(target<24){double inset=(top+24-wasTop)/2;target=inset<0?0:inset;}
            if(Math.Abs(target-editor.VerticalOffset)<=0.5)return;
            editor.ScrollToVerticalOffset(Math.Max(0,target));
        };
        apply(false);
        editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{apply(true);}));
        editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate{apply(true);}));
        return true;
    }
}
}
