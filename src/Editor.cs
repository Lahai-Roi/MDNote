using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;

namespace MDNote {
public partial class MainWindow : Window {
    internal enum SaveChoice {Save,Discard,Cancel}
    readonly DockPanel root=new DockPanel();
    readonly Grid area=new Grid();
    SourceEditor source=new SourceEditor();
    readonly TextBlock status=new TextBlock {TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    readonly Button editButton=new Button();
    readonly ContextMenu saveMenu=new ContextMenu();
    readonly Button boldButton=new Button(),italicButton=new Button(),strikeButton=new Button(),underlineButton=new Button();
    readonly Button newlineToggle=new Button();
    readonly Run statusLead=new Run(),statusCaret=new Run(),statusCount=new Run(),statusEncoding=new Run();
    readonly Span statusStats=new Span();
    Button quickNew,quickOpen,quickPin;
    System.Windows.Shapes.Path quickPinBody;
    readonly WrapPanel formatBar=new WrapPanel();
    readonly Border ribbonHost=new Border();
    readonly StackPanel formatting=new StackPanel {Orientation=Orientation.Horizontal};
    readonly CheckBox preview=new CheckBox {Content="원문 편집",IsChecked=false,Focusable=false,VerticalAlignment=VerticalAlignment.Center};
    ScrollViewer ribbonScroll;Border ribbonPreviewHost;
    readonly ComboBox sizes=new ComboBox {IsEditable=true,IsTextSearchEnabled=false,StaysOpenOnEdit=true,Width=76,Margin=new Thickness(2,0,0,0),VerticalAlignment=VerticalAlignment.Center};
    TextBox query;
    StackPanel search;
    string path="",saved="",sizeText="";
    bool editing,loading,dark,wordWrap=true,updatingTools;
    MenuItem gpuToggle;
    bool continueSession;MenuItem continueSessionToggle;bool rememberFilePosition;MenuItem rememberFilePositionToggle;
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<DocumentTab,List<string>> pastedImages=new System.Runtime.CompilerServices.ConditionalWeakTable<DocumentTab,List<string>>();
    double fontSize=16;
    string family=ViewPreferences.DefaultFamily(null);
    Color? customColor;
    internal static bool IsMarkdownPath(string filePath){if(String.IsNullOrEmpty(filePath))return false;string ext=System.IO.Path.GetExtension(filePath);return String.Equals(ext,".md",StringComparison.OrdinalIgnoreCase)||String.Equals(ext,".markdown",StringComparison.OrdinalIgnoreCase);}
    internal static bool IsPlainTextPath(string filePath){return !String.IsNullOrEmpty(filePath)&&!IsMarkdownPath(filePath);}
    internal static bool IsPlainTextMode(bool? mode,string filePath){return mode.HasValue?mode.Value:IsPlainTextPath(filePath);}
    bool PlainText {get{return IsPlainTextMode(textMode,path);}}
    bool CodeMode {get{return true;}}

    static BitmapFrame windowIcon;
    [ThreadStatic] static Style menuBarStyle;
    Style MenuBarStyle(){
        if(menuBarStyle!=null)return menuBarStyle;
        var style=new Style(typeof(MenuItem),(Style)Resources[typeof(MenuItem)]);
        style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Ink")));
        var highlighted=new Trigger {Property=MenuItem.IsHighlightedProperty,Value=true};
        highlighted.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Ink")));
        style.Triggers.Add(highlighted);style.Setters.Add(new Setter(HeightProperty,28.0));
        style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,0,8,0)));
        style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
        style.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.Normal));
        return menuBarStyle=style;
    }
    public MainWindow(){
        Title="새 문서 — MDNote";Width=1080;Height=800;MinWidth=360;MinHeight=420;
        FontSize=12;WindowStartupLocation=WindowStartupLocation.CenterScreen;if(Program.IsSelfTest){ShowInTaskbar=false;ShowActivated=false;WindowStartupLocation=WindowStartupLocation.Manual;Left=-20000;Top=-20000;}
        LoadPreferences();FontFamily=Ui.ChromeFamily(language);Resources["ChromeFont"]=FontFamily;
        RestoreWindowPlacement();SetupWindowPlacement();Resources.MergedDictionaries.Add(Ui.Styles());ApplyWindowPalette();
        Resources["SourceToggleGlyph"]=Ui.CenteredInkIcon("sourceBraceA",16,0.5);
        if(savedPreferences!=null&&(shortcutSavePending||savedPreferences.ShortcutsMigrated||!File.Exists(PreferencesPath)))SavePreferences();
        // A Windows image without working imaging codecs opens without the window icon rather than not at all.
        try{
            if(windowIcon==null)using(var stream=typeof(MainWindow).Assembly.GetManifestResourceStream("MDNote.ico")){
                if(stream!=null){
                    var decoder=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                    BitmapFrame largest=null;foreach(var frame in decoder.Frames)if(largest==null||frame.PixelWidth>largest.PixelWidth)largest=frame;
                    if(largest!=null){Icon=largest;if(largest.IsFrozen)windowIcon=largest;}
                }
            }else Icon=windowIcon;
        }catch(Exception){}
        Content=root;Activated+=delegate{DocumentActivation.ActiveWindow=this;UpdateUndoRedoTools();Ui.ReapplyIconTheme(dark,this);CheckExternalChanges();RestoreSourceFocus();};Closed+=delegate{CloseRibbonPopups();if(DocumentActivation.ActiveWindow==this)DocumentActivation.ActiveWindow=null;frontMatterCacheDoc=null;frontMatterCacheWatchEnd=-1;};
        IsKeyboardFocusWithinChanged+=delegate{if(!loading)UpdateUndoRedoTools();};
        var top=new DockPanel {LastChildFill=true,Margin=new Thickness(7,0,7,0)};
        var topGrid=new Grid();Ui.SlimHorizontal(top,topGrid);var topHost=new Border {Child=topGrid,MinHeight=36,BorderThickness=new Thickness(0,0,0,1)};topHost.SetResourceReference(Border.BackgroundProperty,"Ribbon");topHost.SetResourceReference(Border.BorderBrushProperty,"Line");DockPanel.SetDock(topHost,Dock.Top);root.Children.Add(topHost);
        var commands=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};DockPanel.SetDock(commands,Dock.Left);top.Children.Add(commands);
        quickNew=CommandIcon("new","새 문서 만들기 (Ctrl+N)",NewFile);quickOpen=CommandIcon("open","파일 열기 (Ctrl+O)",delegate{RunAfterModalComposition(OpenDialog);});commands.Children.Add(quickNew);commands.Children.Add(quickOpen);
        var saveIcon=saveMain=CommandIcon("save","저장 (Ctrl+S)",delegate{SaveFromUi(false);});
        var saveArrow=saveChevron=new Button();SetupCommandButton(saveArrow,"다른 이름으로 저장 (Ctrl+Shift+S)",delegate{ApplySaveMenuTheme();saveMenu.IsOpen=true;});
        var saveSplit=saveHover=Ui.SplitButton(saveIcon,saveArrow,22);saveIcon.Width=15+4;saveSplit.Margin=new Thickness(1,0,7,0);
        var saveAs=new MenuItem {Header="다른 이름으로 저장…"};BindShortcutMenu(saveAs,"file.saveAs");saveAs.Click+=delegate{SaveFromUi(true);};saveMenu.Items.Add(saveAs);
        saveMenu.Resources.MergedDictionaries.Add(Resources);commands.Children.Add(saveSplit);
        var divider=Ui.Divider();commands.Children.Add(divider);quickFind=CommandIcon("find","찾기 열기/닫기 (Ctrl+F)",delegate{ToggleSearch(false);});quickReplace=CommandIcon("replace","바꾸기 열기/닫기 (Ctrl+H)",delegate{ToggleSearch(true);});commands.Children.Add(quickFind);commands.Children.Add(quickReplace);var toggleDivider=Ui.Divider();commands.Children.Add(toggleDivider);
        SetupCommandButton(editButton,"수정 시작/종료 · Ctrl+E",Toggle);commands.Children.Add(editButton);
        Ui.ToggleChrome(editButton,false);editButton.MinWidth=78;editButton.Padding=new Thickness(6,0,10,0);editButton.Margin=new Thickness(0,0,4,0);quickDark=new Button();SetupCommandButton(quickDark,"다크 모드 켜기/끄기",delegate{SetDark(!dark);});commands.Children.Add(quickDark);Ui.ToggleChrome(quickDark,true);quickDark.Margin=new Thickness(0,0,4,0);quickDark.Content=Ui.ToggleIcon("dark");quickDark.Tag=dark?"Active":null;
        quickPin=new Button();SetupButton(quickPin,"",delegate{SetAlwaysOnTop(!Topmost);});Ui.TopSquare(quickPin);Ui.ToggleChrome(quickPin,true);quickPin.Margin=new Thickness(0);quickPin.Content=Ui.PinIcon(Ui.ToggleIconScale,out quickPinBody);quickPin.ToolTip="항상 위";System.Windows.Automation.AutomationProperties.SetName(quickPin,T("항상 위"));commands.Children.Add(quickPin);var menuDivider=Ui.Divider();commands.Children.Add(menuDivider);
        var menu=topMenu=new Menu {Background=Brushes.Transparent,VerticalAlignment=VerticalAlignment.Center,Height=28,Padding=new Thickness(0),FontSize=13};menu.SetResourceReference(Menu.ForegroundProperty,"Ink");DockPanel.SetDock(menu,Dock.Left);menu.ItemContainerStyle=MenuBarStyle();top.Children.Add(menu);
        menu.PreviewMouseDown+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs args){
            if(ImeTrace.Enabled)ImeTrace.Write("menu PreviewMouseDown source="+(args.OriginalSource==null?"-":args.OriginalSource.GetType().Name)+" button="+args.ChangedButton+" focus="+FocusName());
            if(args.ChangedButton==System.Windows.Input.MouseButton.Left)CommitCompositionForMenu("menu mouse");
        };
        var file=AddMenu(menu,"파일(_F)");var continueItem=continueSessionToggle=new MenuItem {Header="이전 세션 계속하기",IsCheckable=true,IsChecked=continueSession};continueItem.Click+=delegate{SetContinueSession(continueItem.IsChecked);};file.Items.Add(continueItem);var positionItem=rememberFilePositionToggle=new MenuItem {Header="파일별 마지막 위치 이어하기",IsCheckable=true,IsChecked=rememberFilePosition};positionItem.Click+=delegate{SetRememberFilePosition(positionItem.IsChecked);};file.Items.Add(positionItem);file.Items.Add(new Separator());Item(file,"새로 만들기","file.new",NewFile);Item(file,"열기…","file.open",delegate{RunAfterModalComposition(OpenDialog);});Item(file,T("저장"),"file.save",delegate{SaveFromUi(false);});Item(file,"다른 이름으로 저장…","file.saveAs",delegate{SaveFromUi(true);});file.Items.Add(new Separator());Item(file,"문서 비교…","file.compare",delegate{RunAfterModalComposition(delegate{ShowDocumentDiff();});});file.Items.Add(new Separator());Item(file,"인쇄…","file.print",Print);file.Items.Add(new Separator());Item(file,"끝내기","file.exit",Close);
        var edit=AddMenu(menu,"편집(_E)");Item(edit,"수정 시작/종료","edit.toggleEdit",Toggle);edit.Items.Add(new Separator());Item(edit,"실행 취소","edit.undo",Undo);Item(edit,"다시 실행","edit.redo",Redo);edit.Items.Add(new Separator());Item(edit,"모두 선택","edit.selectAll",SelectAllFromMenu);Item(edit,"복사","edit.copy",CopyFromMenu);Item(edit,"서식 없이 복사","edit.copyPlain",CopyPlainFromMenu);Item(edit,"잘라내기","edit.cut",CutFromMenu);Item(edit,"붙여넣기","edit.paste",delegate{PasteClipboard(false);});Item(edit,"서식 없이 붙여넣기","edit.pastePlain",delegate{PasteClipboard(true);});Item(edit,"이미지 삽입…","format.image",InsertImage);edit.Items.Add(new Separator());Item(edit,"찾기…","edit.find",delegate{ToggleSearch(false);});Item(edit,"바꾸기…","edit.replace",delegate{ToggleSearch(true);});edit.Items.Add(new Separator());Item(edit,"줄 번호로 이동…","edit.goToLine",delegate{RunAfterModalComposition(ShowGoToLine);});AddLineMarkMenu(edit);edit.Items.Add(new Separator());Item(edit,"이전 위치로 이동","edit.navigateBack",delegate{NavigateBack();});Item(edit,"다음 위치로 이동","edit.navigateForward",delegate{NavigateForward();});AddLineCommands(edit);
        var view=AddMenu(menu,"보기(_V)");
        var wrap=wrapToggle=new MenuItem {Header="자동 줄바꿈",IsCheckable=true,IsChecked=true};wrap.Click+=delegate{SetWrap(wrap.IsChecked);};view.Items.Add(wrap);
        BuildHeadingMarksMenu(view);
        outlineMenuToggle=new MenuItem {Header="목차",IsCheckable=true,IsChecked=outline.Visibility==Visibility.Visible};BindShortcutMenu(outlineMenuToggle,"view.outline");
        outlineMenuToggle.Click+=delegate{SetOutlinePanel(outline.Visibility!=Visibility.Visible);};view.Items.Add(outlineMenuToggle);
        var headingFoldMenu=new MenuItem {Header="제목 접기"};Item(headingFoldMenu,"현재 제목 접기/펼치기","view.toggleHeadingFold",ToggleCurrentHeadingFold);Item(headingFoldMenu,"모든 제목 접기","view.foldAllHeadings",FoldAllDocumentHeadings);Item(headingFoldMenu,"모든 제목 펼치기","view.unfoldAllHeadings",UnfoldAllDocumentHeadings);view.Items.Add(headingFoldMenu);
        view.Items.Add(new Separator());
        Item(view,"글자 확대","view.zoomIn",delegate{Zoom(2);});Item(view,"글자 축소","view.zoomOut",delegate{Zoom(-2);});Item(view,"기본 글자 크기","view.zoomReset",delegate{SetBaseFont(family,16);});BuildLineMenu(view);view.Items.Add(new Separator());
        Item(view,"글꼴 및 크기…","view.chooseFont",delegate{RunAfterModalComposition(ChooseFont);});Item(view,"기본 글자색…","view.chooseDefaultColor",delegate{RunAfterModalComposition(ChooseColor);});Item(view,"기본 글자색 초기화","view.resetDefaultColor",delegate{customColor=null;RenderPreservingView();});view.Items.Add(new Separator());
        BuildLiveViewItem(view);darkToggle=new MenuItem {Header="다크 모드",IsCheckable=true,IsChecked=dark};darkToggle.Click+=delegate{SetDark(darkToggle.IsChecked);};view.Items.Add(darkToggle);BuildFocusMenu(view);BuildReadingImmersionItem(view);view.Items.Add(new Separator());
        gpuToggle=new MenuItem {Header="GPU 가속 사용",IsCheckable=true,IsChecked=gpuAcceleration,ToolTip="끄면 메모리를 덜 씁니다. 화면이 끊기면 켜세요."};gpuToggle.Click+=delegate{SetGpuAcceleration(gpuToggle.IsChecked);};view.Items.Add(gpuToggle);
        SetAlwaysOnTop(Topmost);
        var help=AddMenu(menu,"도움말(_H)");Item(help,"MD파일 작성방법","",OpenUsage);Item(help,"MDNote 사용법","",OpenAppUsage);help.Items.Add(new Separator());Item(help,"업데이트 확인","",CheckForUpdates);autoUpdateToggle=new MenuItem {Header="업데이트 자동 확인",IsCheckable=true,IsChecked=autoUpdateCheck};autoUpdateToggle.Click+=delegate{SetAutoUpdateCheck(autoUpdateToggle.IsChecked);};help.Items.Add(autoUpdateToggle);help.Items.Add(new Separator());if(ViewPreferences.IsInstalledBuild()){Item(help,"기본 프로그램으로 설정…","",OpenDefaultAppsSettings);help.Items.Add(new Separator());}Item(help,"MDNote 정보","",ShowAbout);
        var searchCommands=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};top.Children.Add(searchCommands);
        Ui.BalanceDivider(divider,saveArrow,quickFind,top);Ui.BalanceDivider(toggleDivider,quickReplace,editButton,top);Ui.BalanceDivider(menuDivider,quickPin,(FrameworkElement)menu.Items[0],top);Ui.NormalizeBarIcons(commands);BuildRibbon();BuildTabs(view);BuildRecent(file);BuildOpenEncodingMenu(file);BuildOutline(top);
        var statusRow=new DockPanel {LastChildFill=true};textBadge=new Border {Child=new TextBlock {Text="TXT",FontSize=10.5,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center},Padding=new Thickness(6,0,6,0),CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,10,0),Visibility=Visibility.Collapsed,VerticalAlignment=VerticalAlignment.Center};textBadge.SetResourceReference(Border.BackgroundProperty,"Accent");((TextBlock)textBadge.Child).SetResourceReference(TextBlock.ForegroundProperty,"Paper");DockPanel.SetDock(textBadge,Dock.Left);statusRow.Children.Add(textBadge);statusRow.Children.Add(status);var bar=statusBar=new Border {Child=statusRow,Padding=new Thickness(14,4,Ui.RightEdge,4),BorderThickness=new Thickness(0,1,0,0)};bar.SetResourceReference(Border.BorderBrushProperty,"Line");DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);
        BuildSearchBar();BuildTableTools();
        area.SetResourceReference(Grid.BackgroundProperty,"Canvas");root.Children.Add(new AdornerDecorator {Child=area,UseLayoutRounding=true,SnapsToDevicePixels=true});
        SetupSurfaces(false);surfacesReady=true;SetupInteractionLayout();SetupRecovery(file);SetupAutoUpdateCheck();
        ExecutedRoutedEventHandler previewExecuted=EditorPreviewExecuted;CanExecuteRoutedEventHandler previewCanExecute=delegate(object sender,CanExecuteRoutedEventArgs args){if(source!=null&&source.IsKeyboardFocusWithin&&(args.Command==ApplicationCommands.Undo||args.Command==ApplicationCommands.Redo)){args.CanExecute=editing&&(args.Command==ApplicationCommands.Undo?History.CanUndo||MustQueueEditorAction():History.CanRedo);args.Handled=true;}};CommandManager.AddPreviewExecutedHandler(this,previewExecuted);CommandManager.AddPreviewCanExecuteHandler(this,previewCanExecute);Closed+=delegate{CommandManager.RemovePreviewExecutedHandler(this,previewExecuted);CommandManager.RemovePreviewCanExecuteHandler(this,previewCanExecute);};PreviewMouseDown+=PreviewCommitComposition;PreviewKeyDown+=Keys;PreviewKeyDown+=MenuKeyCommitComposition;PreviewMouseWheel+=delegate(object s,MouseWheelEventArgs e){if((Keyboard.Modifiers&ModifierKeys.Control)!=0){Zoom(e.Delta>0?1:-1);e.Handled=true;}};
        SetupCompositionDeactivation();StateChanged+=delegate{if(WindowState!=WindowState.Minimized){if(!readingImmersion&&!changingImmersionBounds)lastRestorableState=WindowState;}else CommitCompositionBeforeDeactivation();};Deactivated+=delegate{CommitCompositionBeforeDeactivation();CloseRibbonPopups();};SizeChanged+=delegate{CloseRibbonPopups();ApplyPageInsets();ApplyOutlinePanelWidth();};LocationChanged+=delegate{CloseRibbonPopups();};ribbonHost.IsVisibleChanged+=delegate(object ribbonSender,System.Windows.DependencyPropertyChangedEventArgs ribbonArgs){if(!(bool)ribbonArgs.NewValue)CloseRibbonPopups();};Closing+=OnWindowClosing;Closing+=OnFilePositionClosing;SetupSaveDialogActivation();SetupMinimizedClosePriority();AllowDrop=true;
        PreviewDragOver+=delegate(object s,DragEventArgs e){bool fileDrop;try{fileDrop=e.Data.GetDataPresent(DataFormats.FileDrop);}catch(Exception){fileDrop=false;}if(fileDrop){e.Effects=DragDropEffects.Copy;e.Handled=true;}};
        Drop+=delegate(object s,DragEventArgs e){
            if(source!=null)source.NoteInactiveImeFocus();
            string[] files;try{if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;files=e.Data.GetData(DataFormats.FileDrop) as string[];}catch(Exception){return;}
            if(files==null||files.Length==0)return;
            e.Handled=true;
            try{if(AcceptImageDrop(files,null))return;}catch(Exception ex){System.Diagnostics.Trace.TraceError("MDNote drop: {0}: {1}",ex.GetType().Name,ex.Message);}
            if(MarkdownCommands.AllImageFiles(files))return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{foreach(string dropped in files){if(MarkdownCommands.IsImageFile(dropped))continue;LoadFile(dropped);}if(source!=null)source.NoteInactiveImeFocus();}));
        };
        SetupSourceOutline();PrepareSource(false,fontSize);editButton.Tag="Active";LayoutMode();HookSourceInputEvents();LiveUpdateTools();
        activeDocument.NavHistory.BindDocument(source.Document);SyncNavigationCaret();FocusActiveSource();
        SetupShortcutMenu();BuildTextModeMenu(edit);BuildLanguages(menu,help);BuildTextQuickButton();BuildStatusControls();ApplyLanguage();SetupShortcutPresentation();if(ImeTrace.Enabled){AttachImeMenuTrace(menu,"menu");PreviewTextInput+=delegate(object traceSender,System.Windows.Input.TextCompositionEventArgs traceArgs){ImeTrace.Write("window TextInput text="+SourceEditor.TraceText(traceArgs.Text)+" handled="+traceArgs.Handled+" focus="+FocusName());};}
        // WPF routes late IME TextInput to the focused menu item instead of the composing TextArea.
        PreviewTextInput+=delegate(object lateSender,System.Windows.Input.TextCompositionEventArgs lateArgs){if(!lateArgs.Handled&&source!=null&&source.Visibility==Visibility.Visible&&!SourceEditor.IsInOtherTextInput(lateArgs.OriginalSource as DependencyObject,source.TextArea)&&source.AcceptLateImeCommit(lateArgs.Text))lateArgs.Handled=true;};
    }
    internal const double EditorScrollInset=4;
    void EditorPreviewExecuted(object sender,ExecutedRoutedEventArgs e){
        if(source==null)return;
        var cmd=e.Command;
        var origin=e.OriginalSource as DependencyObject;
        var visualOrigin=origin is Visual||origin is System.Windows.Media.Media3D.Visual3D;
        if(!copyingForCut&&(cmd==ApplicationCommands.SelectAll||cmd==ApplicationCommands.Cut||cmd==ApplicationCommands.Copy)&&
           (Object.ReferenceEquals(sender,source.TextArea)||Object.ReferenceEquals(origin,source.TextArea)||(visualOrigin&&source.TextArea.IsAncestorOf(origin)))&&
           MustQueueEditorAction()){
            e.Handled=true;
            RunAfterEditorComposition("clipboard command",delegate{if(source!=null&&!EditorOwnsComposition())((RoutedCommand)cmd).Execute(null,source.TextArea);});
            return;
        }
        if(source.IsKeyboardFocusWithin&&(cmd==ApplicationCommands.Undo||cmd==ApplicationCommands.Redo)){
            e.Handled=true;
            if(cmd==ApplicationCommands.Redo)Redo();else Undo();
        }else if((Object.ReferenceEquals(e.Source,source.TextArea)||source.IsKeyboardFocusWithin)&&(cmd==EditingCommands.MoveDownByPage||cmd==EditingCommands.MoveUpByPage))QueueCaretRowVisible();
    }
    void HookSourceInputEvents(){
        source.TextArea.PreviewKeyDown+=SourceStructuralKeys;source.TextArea.PreviewKeyDown+=SourceFixedShortcutKeys;
        source.TextArea.TextEntering+=SourceTextEntering;HookSourceNewlineEntering(source.TextArea);
    }
    void SetupSurfaces(bool hookInput=true){
        /* WPF Auto hinting can switch to Animated during motion and change glyph weight. */TextOptions.SetTextFormattingMode(source,TextFormattingMode.Display);TextOptions.SetTextRenderingMode(source,TextRenderingMode.ClearType);TextOptions.SetTextHintingMode(source,TextHintingMode.Fixed);RenderOptions.SetClearTypeHint(source,ClearTypeHint.Enabled);area.UseLayoutRounding=true;area.SnapsToDevicePixels=true;
        source.AcceptsReturn=true;source.AcceptsTab=true;source.CaretBrush=Foreground;source.Background=Background;source.BorderThickness=new Thickness(0,EditorScrollInset,0,EditorScrollInset);source.Padding=new Thickness(8,0,16,0);source.Loaded+=delegate(object sender,RoutedEventArgs args){ApplySourceInset((SourceEditor)sender);};HookBodyMenu(source.TextArea);HookSourceCut(source.TextArea);DataObject.AddCopyingHandler(source.TextArea,SourceCopyToClipboard);DataObject.AddSettingDataHandler(source.TextArea,SourceSettingData);source.TextArea.PreviewDrop+=SourcePreviewDrop;if(hookInput)HookSourceInputEvents();source.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(delegate(object sender,ScrollChangedEventArgs args){var editor=(SourceEditor)sender;if(!SourceInsetGeometryReady(editor)){insetRecheckSpent=false;QueueSourceInsetRecheck(editor);return;}if(args.VerticalChange!=0&&Math.Abs(args.VerticalChange+args.ViewportHeightChange)<=0.5&&Math.Abs(args.ViewportHeightChange)<=24.5){QueueSourceInsetRecheck(editor);return;}insetRecheckSpent=false;ApplySourceInset(editor);FollowDocumentEnd(editor,args);}));source.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        area.Children.Insert(0,source);source.IsVisibleChanged+=delegate(object shownSender,System.Windows.DependencyPropertyChangedEventArgs shownArgs){if(shownArgs.NewValue is bool&&(bool)shownArgs.NewValue&&Object.ReferenceEquals(shownSender,source))SurfaceShown();};source.PreviewMouseWheel+=FastScroll;
        var sourceSurface=source;source.TextArea.Caret.PositionChanged+=delegate{if(!loading&&Object.ReferenceEquals(sourceSurface,source)){caretClearanceTries=0;QueueCaretClearance();}};
        source.ContentDelta+=delegate(object sender,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
            if(!Object.ReferenceEquals(sourceSurface,source))return;
            if(frontMatterCacheWatchEnd>=0&&change.Offset<=frontMatterCacheWatchEnd)frontMatterCacheWatchEnd=-1;
            if(LineStructureChanged(change,sourceSurface.Document.TextLength))QueueCaretRowVisible();
            if(!loading&&CodeMode){History.RecordDelta(change.Offset,change.RemovedText.Text,change.InsertedText.Text);sourceSnapshotDirty=true;if(!sourceOutlineDirty&&!PlainText)sourceOutlineDirty=OutlineMayChange(source.Document,change);}
        };
        source.TextChanged+=delegate{if(!loading&&CodeMode&&Object.ReferenceEquals(sourceSurface,source)){UpdateTitle();if(sourceOutlineDirty)RefreshOutlineAfterEdit(true);}};
        source.SelectionChanged+=delegate{if(!loading&&Object.ReferenceEquals(sourceSurface,source)){RefreshSearch();RefreshCaretStatusSoon();if(LiveFormat)UpdateTools();}};
        EventHandler sourceLayout=delegate{
            if(!Object.ReferenceEquals(sourceSurface,source))return;
            if(openingLayoutVersion!=null&&source.TextArea.TextView.VisualLinesValid)openingLayoutVersion=null;
            if(!Object.ReferenceEquals(insetSurface,source)||!Object.ReferenceEquals(insetDocument,source.Document)){insetSurface=source;insetDocument=source.Document;insetBucket=-1;insetRecheckPending=false;insetRecheckSpent=false;}
            bool showGutter=textGutter.Visibility==Visibility.Visible;
            if(showGutter)textGutter.InvalidateIfChanged();
            double dpiKey=VisualTreeHelper.GetDpi(this).PixelsPerDip;int bucket=(source.Document.LineCount>99999?2:0)+(showGutter?1:0);
            if(bucket!=insetBucket||dpiKey!=insetDpi){insetBucket=bucket;insetDpi=dpiKey;ApplyPageInsets();}
        };
        source.LayoutUpdated+=sourceLayout;if(activeDocument!=null)activeDocument.SourceLayout=sourceLayout;
        var tracked=sourceSurface.Document;
        EventHandler beforeLoad=delegate{
            if(!applyingLoadedFile||!loading||!bufferTextElided||!Object.ReferenceEquals(sourceSurface,source))return;
            if(LivePreviewAttached)DetachLivePreview(false);
            if(textGutter!=null)textGutter.ReleaseColumns(tracked);
        };
        if(tracked!=null)tracked.UpdateStarted+=beforeLoad;
        source.DocumentChanged+=delegate{
            if(tracked!=null)tracked.UpdateStarted-=beforeLoad;
            tracked=sourceSurface.Document;
            if(tracked!=null)tracked.UpdateStarted+=beforeLoad;
            if(Object.ReferenceEquals(sourceSurface,source)){pendingViewSettings=null;frontMatterCacheWatchEnd=-1;if(!Object.ReferenceEquals(insetDocument,source.Document)){insetDocument=source.Document;insetBucket=-1;}}
        };
        source.TextArea.Caret.PositionChanged+=delegate{if(!loading&&Object.ReferenceEquals(sourceSurface,source))QueueSourceBlockWarmup();};
        source.TextArea.Caret.PositionChanged+=delegate{if(Object.ReferenceEquals(sourceSurface,source))NoteManualCaretMoved();};
        DataObject.AddPastingHandler(source,delegate(object sender,DataObjectPastingEventArgs e){bool present=false;ClipboardRetry.Try(delegate{present=e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText);});if(present)e.FormatToApply=DataFormats.UnicodeText;else e.CancelCommand();});
    }
    // Commit in the window's preview route before child handlers or AvalonEdit's MouseDown can move the caret.
    internal bool mouseDownCompositionCommitted;internal int mouseDownCommitCaret=-1;
    void PreviewCommitComposition(object sender,MouseButtonEventArgs e){
        if(ImeTrace.Enabled)ImeTrace.Write("window PreviewMouseDown source="+(e.OriginalSource==null?"null":e.OriginalSource.GetType().Name)+" button="+e.ChangedButton+" handled="+e.Handled+" at="+e.GetPosition(this)+" focus="+FocusName()+" capture="+MenuCaptureName());
        if(e.ChangedButton==MouseButton.Left&&EditorOwnsComposition()&&PressOnBody(e)&&livePreview!=null&&livePreview.PressClaimed(e)){
            source.BeginCompositionCommit();e.Handled=true;return;
        }
        if(source==null||source.Visibility!=Visibility.Visible||(e.ChangedButton!=MouseButton.Left&&e.ChangedButton!=MouseButton.Middle&&e.ChangedButton!=MouseButton.Right))return;
        bool busy=source.ImeBusy,owns=source.OwnsActiveComposition;
        NoteReplacePress((busy||owns)&&e.ChangedButton==MouseButton.Left?e.OriginalSource as DependencyObject:null);
        if(ImeTrace.Enabled&&(busy||owns))ImeTrace.Write("window preview commit busy="+busy+" owns="+owns+" caret="+source.CaretIndex+" focus="+FocusName());
        if(!owns)return;
        mouseDownCompositionCommitted=true;mouseDownCommitCaret=source.CaretIndex;
        source.BeginCompositionCommit();
    }
    // AvalonEdit falls back to Environment.NewLine when the buffer has no line delimiter.
    void SourceNewlineEntering(object sender,TextCompositionEventArgs e){
        if(e.Handled||source==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        if(source.IsReadOnly)return;
        string value=e.Text;if(value!="\r"&&value!="\n"&&value!="\r\n")return;
        if(String.IsNullOrEmpty(documentNewline)||String.Equals(System.Environment.NewLine,documentNewline,StringComparison.Ordinal))return;
        var document=source.Document;if(document==null)return;
        var line=document.GetLineByOffset(Math.Min(Math.Max(0,source.CaretIndex),document.TextLength));
        if(line.DelimiterLength>0||line.PreviousLine!=null)return;
        e.Handled=true;
        using(document.RunUpdate()){
            source.TextArea.Selection.ReplaceSelectionWithText(documentNewline);
            var strategy=source.TextArea.IndentationStrategy;
            if(strategy!=null){
                var target=document.GetLineByOffset(Math.Min(source.CaretIndex,document.TextLength));
                var deletable=new List<ICSharpCode.AvalonEdit.Document.ISegment>(source.TextArea.ReadOnlySectionProvider.GetDeletableSegments(target));
                if(deletable.Count==1&&deletable[0].Offset==target.Offset&&deletable[0].Length==target.Length)strategy.IndentLine(document,target);
            }
        }
        source.EndTypingRun();
        MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);
    }
    void HookSourceNewlineEntering(ICSharpCode.AvalonEdit.Editing.TextArea area){
        area.TextEntering-=SourceNewlineEntering;
        area.TextEntering+=SourceNewlineEntering;
    }
    void BuildRibbon(){
        formatBar.Orientation=Orientation.Horizontal;var scrollHost=new Grid();ribbonScroll=Ui.SlimHorizontal(formatBar,scrollHost);var ribbonLayout=new DockPanel {LastChildFill=true};ribbonHost.Child=ribbonLayout;var previewHost=ribbonPreviewHost=new Border {Child=preview,Padding=new Thickness(0,4,14,4)};DockPanel.SetDock(previewHost,Dock.Right);ribbonLayout.Children.Add(previewHost);ribbonLayout.Children.Add(scrollHost);ribbonHost.BorderThickness=new Thickness(0,0,0,1);ribbonHost.SetResourceReference(Border.BackgroundProperty,"Ribbon");ribbonHost.SetResourceReference(Border.BorderBrushProperty,"Line");DockPanel.SetDock(ribbonHost,Dock.Top);root.Children.Add(ribbonHost);
        StackPanel group;Ui.Group(formatBar,"편집",Ui.RibbonDividerGap,out group);var undo=undoButton=ActionButton(group,"",Undo);undo.Content=Ui.GridIcon("undo");undo.ToolTip="실행 취소 (Ctrl+Z)";var redo=redoButton=ActionButton(group,"",Redo);redo.Content=Ui.GridIcon("redo");redo.ToolTip="다시 실행 (Ctrl+Y)";
        StackPanel styleGroup,textGroup,listGroup,blockGroup,insertGroup;var paragraphGroup=Ui.Group(formatBar,"문단",Ui.RibbonDividerGap,out styleGroup);paragraphGroup.Tag="CompactStart";Ui.Group(formatBar,"글자",Ui.RibbonDividerGap,out textGroup);Ui.Group(formatBar,"목록",Ui.RibbonDividerGap,out listGroup);Ui.Group(formatBar,"블록",Ui.RibbonDividerGap,out blockGroup);Ui.Group(formatBar,"삽입",Ui.RibbonDividerGap,out insertGroup);
        BuildParagraphControls(styleGroup,listGroup,blockGroup);
        SetupButton(boldButton,"B",delegate{ToggleFormat("bold");});boldButton.Content=Ui.GridIcon("bold");boldButton.ToolTip=T("굵게");textGroup.Children.Add(boldButton);
        SetupButton(italicButton,"A",delegate{ToggleFormat("italic");});italicButton.Content=Ui.GridIcon("italic");italicButton.ToolTip=T("기울임");textGroup.Children.Add(italicButton);
        SetupButton(strikeButton,"S",delegate{ToggleFormat("strike");});strikeButton.Content=Ui.GridIcon("strike");strikeButton.ToolTip=T("취소선");textGroup.Children.Add(strikeButton);
        SetupButton(underlineButton,"U",delegate{LiveUnderline();});underlineButton.Content=Ui.GridIcon("underline");underlineButton.ToolTip=T("밑줄");System.Windows.Automation.AutomationProperties.SetName(underlineButton,T("밑줄"));textGroup.Children.Add(underlineButton);
        SetupButton(markButton,"H",delegate{ToggleFormat("highlight");});markButton.Content=Ui.GridIcon("highlight");markButton.ToolTip=T("형광펜");textGroup.Children.Add(markButton);
        SetupButton(codeButton,"〈 〉",delegate{ToggleFormat("code");});codeButton.Content=Ui.InlineCodeIcon();codeButton.ToolTip=T("인라인 코드");textGroup.Children.Add(codeButton);
        BuildColorControl(textGroup);
        sizes.FontFamily=Ui.LabelFamily;
        InputMethod.SetIsInputMethodEnabled(sizes,false);sizes.Items.Add("크기");foreach(int n in new int[]{12,14,16,18,20,24,28,32,40,48})sizes.Items.Add(n+" px");sizes.SelectedIndex=0;sizeText=sizes.Text;sizes.PreviewKeyDown+=FontSizeKeyDown;sizes.AddHandler(UIElement.PreviewMouseUpEvent,new MouseButtonEventHandler(FontSizeItemMouseUp),true);sizes.IsKeyboardFocusWithinChanged+=delegate{if(!sizes.IsKeyboardFocusWithin&&!sizes.IsDropDownOpen)CommitFontSize(false);};System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.IsDropDownOpenProperty,typeof(ComboBox)).AddValueChanged(sizes,FontSizeDropStateChanged);Closed+=delegate{System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.IsDropDownOpenProperty,typeof(ComboBox)).RemoveValueChanged(sizes,FontSizeDropStateChanged);};sizes.DropDownClosed+=delegate{RefreshSizeBox();};sizes.GotKeyboardFocus+=delegate(object sender,KeyboardFocusChangedEventArgs args){var box=args.OriginalSource as TextBox;if(box!=null)Dispatcher.BeginInvoke(new Action(delegate{box.SelectAll();}));};sizes.ToolTip="선택한 글자 크기 설정";styleGroup.Children.Add(sizes);
        sizes.Loaded+=delegate{RefreshSizeBox();};sizes.IsEnabledChanged+=delegate{RefreshSizeBox();};sizes.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler(delegate{FitSizeCaption();}),true);sizes.SizeChanged+=delegate{FitSizeCaption();};
        foreach(UIElement child in styleGroup.Children)formatControls.Add(child);foreach(UIElement child in textGroup.Children)formatControls.Add(child);
        SetupButton(linkButton,"링크",InsertLink);linkButton.Content=Ui.GridIcon("link");linkButton.ToolTip="링크(URL) 삽입";System.Windows.Automation.AutomationProperties.SetName(linkButton,T("링크(URL) 삽입"));insertGroup.Children.Add(linkButton);insertGroup.Children.Add(new Border {Width=3});foreach(var compact in new Button[]{quoteButton,linkButton,codeButton}){compact.Padding=new Thickness(5,1,5,1);compact.Margin=new Thickness(1,0,1,0);}linkButton.Width=Ui.SquareSize;codeButton.Width=Ui.SquareSize;linkButton.Padding=new Thickness(4,0,4,0);codeButton.Padding=new Thickness(4,0,4,0);BuildImageControl(insertGroup);BuildTableControl(insertGroup);foreach(UIElement child in insertGroup.Children)formatControls.Add(child);
        preview.Style=(Style)Resources["FormatViewToggle"];preview.Margin=new Thickness(0);preview.Checked+=delegate{SwitchSurface();};preview.Unchecked+=delegate{SwitchSurface();};preview.ToolTip=SourceToggleTip();CompactRibbon(formatBar);Ui.NormalizeBarIcons(formatBar);formatBar.Margin=new Thickness(7,0,7,0);preview.MinHeight=22;preview.Height=22;preview.FontSize=Ui.LabelSize;sizes.FontSize=Ui.LabelSize;sizes.MinHeight=28;sizes.Height=28;sizes.Width=60;sizes.Margin=new Thickness(-4,0,1,0);sizes.BorderBrush=Brushes.Transparent;sizes.Background=Brushes.Transparent;
    }
    readonly List<UIElement> formatControls=new List<UIElement>();
    void SetupButton(Button b,string name,Action action){b.Content=name;b.ToolTip=name;b.MinHeight=26;b.Focusable=false;b.Click+=delegate{action();};}
    void SetupCommandButton(Button button,string description,Action action){SetupButton(button,"",action);Ui.TopSquare(button);button.ToolTip=description;System.Windows.Automation.AutomationProperties.SetName(button,T(description));}
    void SetupCommandIcon(Button button,string icon,string description,Action action){SetupCommandButton(button,description,action);button.Content=Ui.Icon(icon);}
    Button CommandIcon(string icon,string description,Action action){var button=new Button();SetupCommandIcon(button,icon,description,action);return button;}
    Button ActionButton(Panel panel,string name,Action action){var b=new Button();SetupButton(b,name,action);panel.Children.Add(b);return b;}
    MenuItem AddMenu(Menu menu,string name){var m=new MenuItem {Header=name,Padding=new Thickness(5,0,5,0)};menu.Items.Add(m);return m;}
    void Item(MenuItem parent,string name,string commandId,Action action){var m=new MenuItem {Header=name,Tag=commandId};BindShortcutMenu(m,commandId);m.Click+=delegate{action();};parent.Items.Add(m);}
    static string MenuCaptureName(){var captured=Mouse.Captured;return captured==null?"null":captured.GetType().Name;}
    void AttachImeMenuTrace(ItemsControl parent,string label){
        foreach(object entry in parent.Items){
            var item=entry as MenuItem;if(item==null)continue;
            string path=label+" ["+((item.Header as string)??"?")+"]";
            item.SubmenuOpened+=delegate{ImeTrace.Write("menu SubmenuOpened "+path+" focus="+FocusName()+" capture="+MenuCaptureName());};
            item.SubmenuClosed+=delegate{ImeTrace.Write("menu SubmenuClosed "+path+" focus="+FocusName()+" capture="+MenuCaptureName());};
            MouseButtonEventHandler mouseTrace=delegate(object sender,MouseButtonEventArgs args){
                Point at=args.GetPosition(item);
                ImeTrace.Write("menu item "+args.RoutedEvent.Name+" "+path+" button="+args.ChangedButton+" handled="+args.Handled+" source="+(args.OriginalSource==null?"null":args.OriginalSource.GetType().Name)+" at="+at+" size="+item.ActualWidth+","+item.ActualHeight+" open="+item.IsSubmenuOpen+" focus="+FocusName()+" capture="+MenuCaptureName());
            };
            item.AddHandler(Mouse.PreviewMouseDownEvent,mouseTrace,true);
            item.AddHandler(Mouse.PreviewMouseUpEvent,mouseTrace,true);
            item.AddHandler(MenuItem.ClickEvent,new RoutedEventHandler(delegate{ImeTrace.Write("menu Click "+path+" focus="+FocusName()+" capture="+MenuCaptureName());}),true);
            if(item.Items.Count>0)AttachImeMenuTrace(item,path);
        }
    }
    void SetAlwaysOnTop(bool value){
        Topmost=value;quickPin.Tag=value?"Active":null;
        if(value)quickPinBody.SetBinding(System.Windows.Shapes.Shape.FillProperty,new System.Windows.Data.Binding("Stroke"){Source=quickPinBody});
        else quickPinBody.Fill=Brushes.Transparent;
        if(value&&diffWindow!=null)diffWindow.SetAlwaysOnTop(true);
    }
    void SetDark(bool value){if(DeferViewSettings){QueueViewSettings(delegate(PendingViewSettings pending){pending.Dark=value;});return;}SetDarkNow(value);}
    void SetDarkNow(bool value){
        FinishComposition();if(dark==value)return;
        var bookmark=CaptureView();ViewHold.End(source);viewTransition=true;viewTransitionVersion++;ClearTransitionMask();
        dark=value;loading=true;try{Theme();}finally{loading=false;}
        LayoutMode();LiveUpdateTools();RefreshOutline();SavePreferences();RestoreView(bookmark);
    }
    static readonly string[] ThemeKeys={"Ink","Muted","Paper","Ribbon","Canvas","Line","Hover","Accent","AccentSoft"};
    static readonly string[] LightTheme={"#263242","#3E4A5C","#FFFFFF","#ECEEF1","#FFFFFF","#C7CED9","#DADCE0","#2563EB","#E8F0FF"};
    static readonly string[] DarkTheme={"#E8E8E8","#C6C6C6","#272727","#383838","#272727","#515151","#474747","#90BFFF","#344454"};
    internal static Brush ThemeToken(string key,bool darkMode){for(int i=0;i<ThemeKeys.Length;i++)if(ThemeKeys[i]==key)return Ui.Brush((darkMode?DarkTheme:LightTheme)[i]);return null;}
    void ApplySaveMenuTheme(){if(saveMenu==null)return;ApplyMenuSkin(saveMenu);if(!dark){saveMenu.SetResourceReference(Control.BackgroundProperty,"Paper");saveMenu.SetResourceReference(Control.ForegroundProperty,"Ink");}}
    void Theme(){
        ApplyWindowPalette();ApplySourcePalette();
        darkToggle.IsChecked=dark;quickDark.Tag=dark?"Active":null;
        ApplyTitleTheme();RefreshMenuBarSkin();if(saveMenu.IsOpen)ApplySaveMenuTheme();
        RefreshSupplementalChrome(true);
    }
    [ThreadStatic] static ResourceDictionary lightPalette,darkPalette;
    ResourceDictionary windowPalette;
    static ResourceDictionary WindowPalette(bool dark){
        var palette=dark?darkPalette:lightPalette;
        if(palette!=null)return palette;
        palette=new ResourceDictionary();
        palette["OutlineCurrent"]=Ui.OutlineCurrentBrush(dark);
        Ui.ApplyDiffBrushes(palette,dark);
        for(int i=0;i<ThemeKeys.Length;i++)palette[ThemeKeys[i]]=Ui.Brush((dark?DarkTheme:LightTheme)[i]);
        Ui.ApplyThemeChromeBrushes(palette,dark);
        if(dark)darkPalette=palette;else lightPalette=palette;
        return palette;
    }
    void ApplyWindowPalette(){
        var palette=WindowPalette(dark);
        if(windowPalette!=palette){
            var merged=Resources.MergedDictionaries;
            if(windowPalette==null)merged.Add(palette);else merged[merged.IndexOf(windowPalette)]=palette;
            windowPalette=palette;
        }
        Ui.SetIconTheme(dark,this);
        Background=(Brush)Resources["Paper"];root.Background=Background;Foreground=(Brush)Resources["Ink"];status.Foreground=Foreground;
    }
    SolidColorBrush customSourceBrush;
    Brush SourceInk(){
        if(!customColor.HasValue)return Foreground;
        if(customSourceBrush==null||customSourceBrush.Color!=customColor.Value)customSourceBrush=FrozenBrush(customColor.Value);
        return customSourceBrush;
    }
    void ApplySourcePalette(){
        var ink=SourceInk();
        if(source.CaretBrush!=Foreground)source.CaretBrush=Foreground;
        if(source.Background!=Background)source.Background=Background;
        if(source.Foreground!=ink)source.Foreground=ink;
    }
    void SetGpuAcceleration(bool value){if(gpuAcceleration==value)return;gpuAcceleration=value;ApplyGpuAcceleration();SavePreferences();SyncOtherWindowBaselines(delegate(ViewPreferences baseline){baseline.GpuAcceleration=value;});}
    static void ApplyGpuAcceleration(){
        RenderMode mode=gpuAcceleration?RenderMode.Default:RenderMode.SoftwareOnly;
        RenderOptions.ProcessRenderMode=mode;
        var app=Application.Current;if(app==null)return;
        foreach(Window candidate in app.Windows){
            var window=candidate as MainWindow;
            if(window!=null&&window.gpuToggle!=null)window.gpuToggle.IsChecked=gpuAcceleration;
            var source=PresentationSource.FromVisual(candidate) as HwndSource;
            if(source!=null)source.CompositionTarget.RenderMode=mode;
        }
    }
    public void SetText(string value){viewTransition=false;viewTransitionVersion++;ClearTransitionMask();CancelEditorRefresh();DropReloadedSelection();History.Clear();if(source!=null)LineMarks.Clear(source.Document);savedTextMode=PlainText;text=value;Render();if(activeDocument!=null&&source!=null)ResetTabNavigationHistory(activeDocument,source.Document);}
    internal static SolidColorBrush FrozenBrush(Color value){var brush=new SolidColorBrush(value);brush.Freeze();return brush;}
    void Render(){RenderSurface(true);}
    FontFamily sourceFamily;
    FontFamily EditorFamily(){
        if(sourceFamily==null||sourceFamily.Source!=family)sourceFamily=new FontFamily(family);
        return sourceFamily;
    }
    bool CanPatchLiteral(){
        return activeDocument!=null&&!activeDocument.NavHistory.CanGoBack&&!activeDocument.NavHistory.CanGoForward&&
            livePreview==null&&searchScopeDocument==null&&(!searchBuilt||searchHost.Visibility!=Visibility.Visible)&&
            !LineMarks.HasAny(source.Document)&&!HeadingFold.HasAny(source.Document);
    }
    // AvalonEdit's Text setter resets the caret and selection even when the text is unchanged.
    void PrepareSource(bool replaceText,double editorSize,bool applyInsets=false,LiteralOutput prepared=null){
        bool previous=loading;loading=true;
        try{
            if(replaceText&&PlainText&&LivePreviewAttached&&source.Document.TextLength>=SavedBaseline.LargeThresholdChars)DetachLivePreview(false);
            source.TableRectangleGuard=!PlainText;source.FontSize=editorSize;source.Foreground=SourceInk();source.FontFamily=EditorFamily();
            if(replaceText||sourceMirrorOutdated||source.Document==null||(!sourceSnapshotDirty&&!bufferTextElided&&source.Document.TextLength!=documentText.Length)){
                bool patch=prepared!=null&&prepared.Replacement==null&&Object.ReferenceEquals(prepared.Version,source.Document.Version)&&CanPatchLiteral();
                if(!patch&&textGutter!=null&&source.Document!=null&&source.Document.TextLength>=SavedBaseline.LargeThresholdChars)
                    textGutter.ReleaseColumns(source.Document);
                if(patch||prepared!=null&&prepared.Replacement!=null){
                    if(patch){
                        DetailsFold.CaptureRemap(source.Document)(delegate(int line){return 0;});
                        prepared.Apply(source);
                    }else source.Document.Replace(0,source.Document.TextLength,prepared.Replacement);
                    source.CaretIndex=0;source.TextArea.ClearSelection();source.Document.UndoStack.ClearAll();
                }else source.Text=text;
            }
            sourceMirrorOutdated=false;if(applyingLoadedFile)MeasureFileOpen("render-source-done");
            ApplySourceLines();ApplyWrapSurfaceFlags();if(applyInsets)ApplyPageInsets();
        }finally{loading=previous;}
    }
    void RefreshSurfaceTools(bool syncSidebar=true){
        LiveUpdateTools();RefreshOutline();
        if(syncSidebar&&outlinePanelOpen){if(outlineFilesTab||outline.Visibility!=Visibility.Visible)SyncOutlineTabFont();SyncSidebarSearchSlot();}
    }
    WeakReference openingLayoutVersion;
    void RenderSurface(bool replaceText,LiteralOutput prepared=null){
        if(applyingLoadedFile)MeasureFileOpen("render-start");else FlushDocumentChanges();
        PrepareSource(replaceText,fontSize,!applyingLoadedFile,prepared);
        if(applyingLoadedFile){openingLayoutVersion=new WeakReference(source.Document.Version);return;}
        UpdateLivePreview();UpdateTitle();RefreshSurfaceTools();
        if(savedPreferences!=null){
            if(savedPreferences.Family!=family||savedPreferences.Color!=customColor||savedPreferences.Dark!=dark||shortcutSavePending||savedPreferences.ShortcutsMigrated)SavePreferences();
            else if(zooming)QueueZoomPreferences();
            else if(savedPreferences.Size!=fontSize)SavePreferences();
        }
    }
    string titlePath,titleUntitled,windowCaption;
    bool titleDirty;
    void UpdateTitle(){
        UpdateUndoRedoTools();bool dirty=HasUnsavedChanges;
        string untitled=path==""?(activeDocument!=null&&activeDocument.RecoveryName!=null?activeDocument.RecoveryName:T("새 문서")):null;
        if(windowCaption==null||titleDirty!=dirty||titlePath!=path||titleUntitled!=untitled){
            windowCaption=(dirty?"* ":"")+(untitled??System.IO.Path.GetFileName(path))+" — MDNote";
            titleDirty=dirty;titlePath=path;titleUntitled=untitled;
        }
        if(Title!=windowCaption)Title=windowCaption;
        UpdateStatusText();RefreshSearch();SetTabCaption(activeDocument,dirty,path);FolderTabPathChanged();NotifyDiffSourcesChanged();
    }
    WeakReference frontMatterCacheDoc;int frontMatterCacheOffset,frontMatterCacheWatchEnd=-1;
    int StatusFrontMatterLength(int documentLength){
        var doc=source==null?null:source.Document;
        if(doc==null)return MarkdownLivePreview.FrontMatterOffset(text);
        if(frontMatterCacheWatchEnd>=0&&frontMatterCacheDoc!=null&&Object.ReferenceEquals(frontMatterCacheDoc.Target,doc))return frontMatterCacheOffset;
        int offset;
        if(LivePreviewAttached){
            int endLine=livePreview.FrontMatterEnd;
            if(endLine<=0)offset=0;
            else if(endLine<=doc.LineCount){
                var line=doc.GetLineByNumber(endLine);
                offset=line.Length==3?line.EndOffset+line.DelimiterLength:MarkdownLivePreview.FrontMatterOffset(doc);
            }else offset=MarkdownLivePreview.FrontMatterOffset(doc);
        }else offset=MarkdownLivePreview.FrontMatterOffset(doc);
        int watchEnd;
        if(offset>0){
            watchEnd=(doc.GetCharAt(offset-1)=='\n'||doc.GetCharAt(offset-1)=='\r')?offset-1:offset;
        }else{
            bool opener=doc.TextLength>=3&&doc.GetCharAt(0)=='-'&&doc.GetCharAt(1)=='-'&&doc.GetCharAt(2)=='-'&&(doc.TextLength==3||doc.GetCharAt(3)=='\r'||doc.GetCharAt(3)=='\n');
            watchEnd=opener?doc.GetLineByNumber(Math.Min(200,doc.LineCount)).EndOffset:(doc.LineCount>=1?doc.GetLineByNumber(1).EndOffset:0);
        }
        frontMatterCacheDoc=new WeakReference(doc);
        frontMatterCacheOffset=offset;
        frontMatterCacheWatchEnd=watchEnd;
        return offset;
    }
    void BuildStatusControls(){
        var row=(DockPanel)status.Parent;
        newlineToggle.Focusable=false;newlineToggle.Padding=new Thickness(5,0,5,0);newlineToggle.VerticalAlignment=VerticalAlignment.Center;
        newlineToggle.ToolTip=T("줄바꿈 형식 전환");newlineToggle.Click+=delegate{ToggleDocumentNewline();};
        DockPanel.SetDock(newlineToggle,Dock.Right);row.Children.Insert(row.Children.IndexOf(status),newlineToggle);
        statusStats.Inlines.Add(statusCaret);statusStats.Inlines.Add(statusCount);
        status.Inlines.Add(statusLead);status.Inlines.Add(statusStats);status.Inlines.Add(statusEncoding);
        statusStats.ToolTip=new ToolTip();statusStats.ToolTipOpening+=OpenDocumentStats;
        ToolTipService.SetInitialShowDelay(statusStats,250);ToolTipService.SetBetweenShowDelay(statusStats,0);
    }
    void OpenDocumentStats(object sender,ToolTipEventArgs e){
        var doc=source==null?null:source.Document;if(doc==null){e.Handled=true;return;}
        int offset=PlainText?0:Math.Min(doc.TextLength,StatusFrontMatterLength(doc.TextLength));
        int frontLines=offset==0?0:doc.GetLineByOffset(offset).LineNumber-1;
        if(offset>0&&offset==doc.TextLength)frontLines=doc.LineCount;
        var stats=DocumentStats.Compute(doc,offset,frontLines,DocumentStats.MaxChars,!PlainText);
        string content=String.Format(T("공백 제외 글자 수: {0:N0}\n단어 수: {1:N0}\n줄 수: {2:N0}"),stats.NonWhitespaceChars,stats.Words,stats.Lines);
        bool hasChecklist=!PlainText&&stats.ChecklistTotal>0;
        if(hasChecklist)content+="\n"+String.Format(T("체크리스트: {0:N0}/{1:N0} ({2}%)"),stats.ChecklistDone,stats.ChecklistTotal,stats.ChecklistPercent);
        if(stats.Truncated)content+="\n"+T(hasChecklist?"글자 수·단어 수·체크리스트는 본문 앞 200만 자 기준":"글자 수와 단어 수는 본문 앞 200만 자 기준");
        ((ToolTip)statusStats.ToolTip).Content=content;
    }
    string statusMode,statusMessage,statusUnit;
    double statusZoom;
    int statusCharacters=-1;
    Encoding statusEncodingKey;
    CultureInfo statusCulture;
    static void SetLocalEnabled(UIElement control,bool enabled){
        object local=control.ReadLocalValue(IsEnabledProperty);
        if(!(local is bool)||(bool)local!=enabled)control.IsEnabled=enabled;
    }
    void UpdateStatusText(){
        int documentLength=source!=null&&source.Document!=null?source.Document.TextLength:text.Length;
        int frontMatterLength=PlainText?0:StatusFrontMatterLength(documentLength);
        if(frontMatterLength>documentLength)frontMatterLength=documentLength;
        statusFrontMatterLength=frontMatterLength;
        string newline=DocumentNewlineCaption;
        if(!Object.Equals(newlineToggle.Content,newline))newlineToggle.Content=newline;
        SetLocalEnabled(newlineToggle,NewlineToggleAvailable);
        if(historyResetNoticeTimer!=null&&historyResetNoticeTimer.IsEnabled){
            string reset=T("실행 취소 기록이 문서와 맞지 않아 초기화했습니다");
            if(statusLead.Text!=reset)statusLead.Text=reset;
            if(statusCaret.Text.Length!=0)statusCaret.Text=statusCount.Text=statusEncoding.Text="";
            statusMode=null;statusCharacters=-1;statusEncodingKey=null;return;
        }
        string mode=editing?(PlainText?T("TXT 편집"):!LivePreviewWanted?T("원문 편집"):T("수정")):T("읽기");
        double zoom=Math.Round(fontSize/16*100);
        var culture=CultureInfo.CurrentCulture;
        if(statusMode!=mode||statusMessage!=statusNotice||statusZoom!=zoom||statusCulture!=culture){
            statusLead.Text=(statusNotice==null?"":statusNotice+"   ·   ")+mode+"   ·   "+zoom+"%   ·   ";
            statusMode=mode;statusMessage=statusNotice;statusZoom=zoom;
        }
        WriteCaretStatus();
        int count=source!=null&&source.Document!=null?textGutter.DocumentCharacters(source.Document,frontMatterLength):TextCount.Characters(text.Substring(frontMatterLength));
        string unit=T("자");
        if(statusCharacters!=count||statusUnit!=unit||statusCulture!=culture){
            statusCount.Text=count.ToString("N0",culture)+unit;
            statusCharacters=count;statusUnit=unit;
        }
        statusCulture=culture;
        if(!Object.ReferenceEquals(statusEncodingKey,documentEncoding)){
            statusEncoding.Text="   ·   "+EncodingCaption(documentEncoding);
            statusEncodingKey=documentEncoding;
        }
    }
    string statusNotice;
    System.Windows.Threading.DispatcherTimer statusNoticeTimer;
    void ShowStatusNotice(string message){
        if(String.IsNullOrEmpty(message))return;
        statusNotice=message;
        if(statusNoticeTimer==null){
            statusNoticeTimer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(4)};
            statusNoticeTimer.Tick+=delegate{statusNoticeTimer.Stop();statusNotice=null;UpdateStatusText();};
            Closed+=delegate{statusNoticeTimer.Stop();};
        }
        statusNoticeTimer.Stop();statusNoticeTimer.Start();
        UpdateTitle();
    }
    void ClearStatusNotice(){if(statusNotice==null)return;statusNotice=null;if(statusNoticeTimer!=null)statusNoticeTimer.Stop();UpdateStatusText();}
    void SwitchSurface(){
        if(loading)return;
        if(HasQueuedEditorActions()){
            SetPreviewSilently(preview.IsChecked!=true);
            RunAfterEditorComposition("switch surface",delegate{if(editing&&!PlainText)preview.IsChecked=preview.IsChecked!=true;});
            return;
        }
        FinishComposition();var anchor=BeginSurfaceChange();LayoutMode();UpdateTitle();LiveUpdateTools();if(anchor!=null)RestoreSurfaceAnchor(anchor);QueueSourceBlockWarmup();
    }
    bool sourceBlockWarmupQueued;
    void QueueSourceBlockWarmup(){
        if(sourceBlockWarmupQueued||!editing||PlainText||preview.IsChecked!=true||source==null)return;
        sourceBlockWarmupQueued=true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
            sourceBlockWarmupQueued=false;
            if(!editing||PlainText||preview.IsChecked!=true||source==null||source.Document==null)return;
            var document=source.Document;
            var line=document.GetLineByOffset(Math.Min(source.CaretOffset,document.TextLength));
            MarkdownLivePreview.WarmDetachedBlocksThrough(document,line);
        }));
    }
    bool CaretLineOnScreen(){
        return ReadingSurfaceReady()&&RowShown(source.GetRectFromCharacterIndex(source.CaretIndex));
    }
    System.Windows.Threading.DispatcherOperation caretRowCheck;int caretRowRounds;
    void QueueCaretRowVisible(){
        caretRowRounds=0;QueueCaretRowVisibleRound();
    }
    void QueueCaretRowVisibleRound(){
        var editor=source;var surface=editor==null?null:editor.Document;var document=activeDocument;
        if(editor==null||surface==null)return;
        if(caretRowCheck!=null&&caretRowCheck.Status==System.Windows.Threading.DispatcherOperationStatus.Pending)return;
        caretRowCheck=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
            caretRowCheck=null;
            if(loading||applyingLoadedFile)return;
            if(!Object.ReferenceEquals(document,activeDocument)||!Object.ReferenceEquals(editor,source)||surface==null||!Object.ReferenceEquals(surface,source.Document))return;
            if(!CaretRowOnScreenNow()){MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);if(++caretRowRounds<3)QueueCaretRowVisibleRound();}
        }));
    }
    System.Windows.Threading.DispatcherOperation caretClearanceCheck;int caretClearanceTries;
    void QueueCaretClearance(){
        if(source==null||source.Document==null)return;
        if(caretClearanceCheck!=null&&caretClearanceCheck.Status==System.Windows.Threading.DispatcherOperationStatus.Pending)return;
        BeginCaretClearance(source);
    }
    void BeginCaretClearance(SourceEditor editor){
        caretClearanceCheck=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{
            caretClearanceCheck=null;
            if(loading||applyingLoadedFile||!Object.ReferenceEquals(editor,source)||editor.Document==null)return;
            if(EnsureCaretRowClear(editor)&&++caretClearanceTries<4)QueueCaretClearance();
        }));
    }
    static bool EnsureCaretRowClear(SourceEditor editor){
        if(!editor.IsLoaded||editor.ViewportHeight<=0||!SourceInsetGeometryReady(editor))return false;
        if(Mouse.LeftButton==MouseButtonState.Pressed||!editor.TextArea.IsKeyboardFocusWithin)return false;
        var view=editor.TextArea.TextView;
        double visible=view.ActualHeight,offset=view.ScrollOffset.Y,extent=editor.ExtentHeight;
        if(visible<=0||Math.Abs(visible-editor.ViewportHeight)>1.5||extent<=visible+0.5)return false;
        double remaining=extent-offset-visible;
        if(remaining<-1||remaining>25)return false;
        Rect caret;
        try{caret=editor.TextArea.Caret.CalculateCaretRectangle();}
        catch(InvalidOperationException){return false;}
        catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){return false;}
        if(caret.IsEmpty||Double.IsNaN(caret.Bottom)||Double.IsInfinity(caret.Bottom)||caret.Bottom>extent+1)return false;
        double clip=caret.Bottom-offset-visible;
        if(clip<=0.5)return false;
        ViewHold.ScrollVertical(editor,offset+Math.Ceiling(clip));ViewHold.Rebase(editor);
        return true;
    }
    bool CaretRowOnScreenNow(){
        if(source==null||source.Document==null||!IsLoaded||source.ViewportHeight<=0)return true;
        var view=source.TextArea.TextView;
        try{view.EnsureVisualLines();}
        catch(InvalidOperationException){return true;}
        catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){return true;}
        int caret=Math.Max(0,Math.Min(source.CaretOffset,source.Document.TextLength));
        ICSharpCode.AvalonEdit.Document.DocumentLine line=source.Document.GetLineByOffset(caret);
        ICSharpCode.AvalonEdit.Rendering.VisualLine visual=view.GetVisualLine(line.LineNumber);
        if(visual==null||visual.IsDisposed){try{visual=view.GetOrConstructVisualLine(line);}catch(InvalidOperationException){return true;}catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){return true;}}
        if(visual==null||visual.IsDisposed)return true;
        int relative=caret-line.Offset;
        int column=Math.Max(0,Math.Min(visual.GetVisualColumn(Math.Min(relative,line.Length)),visual.VisualLength));
        double y=visual.GetVisualPosition(column,ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle).Y;
        double top=view.VerticalOffset,bottom=top+source.ViewportHeight;
        return y>=top-1&&y<=bottom+1;
    }
    static readonly char[] LineBreakChars=new char[]{'\r','\n','\u2028','\u2029'};
    internal static bool LineStructureChanged(ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change,int documentLength){
        if(change.Offset==0&&change.RemovalLength>0&&change.InsertionLength>0&&change.InsertionLength==documentLength)return true;
        if(change.InsertionLength==0&&documentLength==0)return false;
        return HasLineBreak(change.InsertedText)||HasLineBreak(change.RemovedText);
    }
    static bool HasLineBreak(ICSharpCode.AvalonEdit.Document.ITextSource text){
        return text!=null&&text.TextLength>0&&text.IndexOfAny(LineBreakChars,0,text.TextLength)>=0;
    }
    internal void SetMode(bool value){SetModeRestoring(value,false);}
    internal void SetModeRestoring(bool value,bool restoreSourceView){SetModeCore(value,restoreSourceView,!applyingLoadedFile);}
    void SyncEditCaption(){
        if(Object.Equals(editButton.Tag,"Active")==editing)return;
        editButton.Tag=editing?"Active":null;
        var row=editButton.Content as StackPanel;
        var label=row==null||row.Children.Count!=2?null:row.Children[1] as TextBlock;
        if(label==null){UpdateEditCaption();return;}
        label.Text=T(editing?"수정 중":"수정");
        System.Windows.Automation.AutomationProperties.SetName(editButton,T(editing?"수정 종료":"수정 시작"));
    }
    void SetModeCore(bool value,bool restoreSourceView,bool keepPlace){
        FinishComposition();
        if(!value&&!applyingLoadedFile)SyncCleanFromSource();
        if(keepPlace&&openingLayoutVersion!=null&&!viewTransition&&source!=null&&source.Document!=null&&
            Object.ReferenceEquals(openingLayoutVersion.Target,source.Document.Version)&&source.CaretIndex==0&&source.SelectionLength==0&&
            source.VerticalOffset==0&&source.HorizontalOffset==0&&!source.TextArea.TextView.VisualLinesValid)keepPlace=false;
        var anchor=keepPlace?BeginSurfaceChange():null;
        var bookmark=!keepPlace||anchor!=null?null:CaptureView();if(bookmark!=null)BeginViewTransition();
        editing=value;if(value){SetPreviewSilently(restoreSourceView&&!PlainText);}else{sizes.IsDropDownOpen=false;colorPopup.IsOpen=false;}
        if(applyingLoadedFile)ResetImmersionEditForLoadedFile();
        SyncEditCaption();SyncImmersionEditToggle();
        LayoutMode();if(editing)source.Focus();
        if(applyingLoadedFile){RefreshSurfaceTools();MeasureFileOpen("render-done");}else UpdateTitle();
        if(anchor!=null)RestoreSurfaceAnchor(anchor);else if(bookmark!=null)RestoreView(bookmark);else if(applyingLoadedFile)MeasureFileOpen("set-mode-done");
    }
    void LayoutMode(){
        if(fileOpenClosed||source==null){UpdateGutter();UpdateLivePreview();return;}
        editButton.ToolTip=EditToggleTip();preview.ToolTip=SourceToggleTip();UpdateTextModeMenu();UpdateGutter();UpdateOutlineMode();
        source.IsReadOnly=!editing||documentOperationBusy;source.TableRectangleGuard=!PlainText;SetLocalEnabled(preview,!PlainText);
        if(source.Visibility!=Visibility.Visible)source.Visibility=Visibility.Visible;
        bool editable=LiveFormat;foreach(UIElement c in formatControls)SetLocalEnabled(c,editable);
        UpdateCodeAvailability();UpdateTableTools();
        var ribbon=editing&&!PlainText?Visibility.Visible:Visibility.Collapsed;
        if(ribbonHost.Visibility!=ribbon)ribbonHost.Visibility=ribbon;
        if(!LiveFormat||ribbonHost.Visibility!=Visibility.Visible)CloseRibbonPopups();
        HideImmersionChrome();UpdateLivePreview();ApplyPageInsets();RefreshReplaceButtonState();
        SetLocalEnabled(newlineToggle,NewlineToggleAvailable);UpdateUnderlineTool();UpdateUndoRedoTools();
    }
    void Toggle(){
        if(DocumentActionBlocked)return;
        RunAfterEditorComposition("toggle editing",ToggleAfterComposition);
    }
    async void ToggleAfterComposition(){
        if(DocumentActionBlocked||EditorOwnsComposition())return;
        if(!editing)SetMode(true);
        else await ConfirmAndExitEditingAsync();
    }
    bool DiscardEditExitChanges(){
        if(savedBaseline!=null&&(savedBaseline.Snapshot==null||source==null||source.Document==null)){
            ShowStatusNotice(T("마지막 저장 상태를 복원할 수 없어 편집 상태를 유지합니다."));
            return false;
        }
        bool keepRecovered=recoveredDocument;
        recoveredDocument=keepRecovered;
        bool formatChanged=PlainText!=savedTextMode;
        if(formatChanged)textMode=savedTextMode;
        string targetNewline=String.IsNullOrEmpty(savedNewline)?"\n":savedNewline;
        if(documentNewline!=targetNewline)documentNewline=targetNewline;
        int caret=source==null?0:source.CaretIndex;
        CancelEditorRefresh();
        DropReloadedSelection();
        History.Clear();
        if(savedBaseline!=null){
            loading=true;
            try{source.Document.Replace(0,source.Document.TextLength,savedBaseline.Snapshot);}
            finally{loading=false;}
            source.BreakTypingRun();
            documentText="";sourceSnapshotDirty=false;sourceMirrorOutdated=false;bufferTextElided=true;
            savedBaseline.DirtyVersion=null;
            savedBaseline.CleanVersion=new WeakReference(source.Document.Version);
            RenderSurface(false);
        }else{
            text=saved;
            Render();
            if(saved.Length>=SavedBaseline.LargeThresholdChars&&source!=null&&source.Document!=null&&source.Document.TextLength==saved.Length){documentText="";sourceSnapshotDirty=false;sourceMirrorOutdated=false;bufferTextElided=true;}
        }
        if(!keepRecovered)History.MarkSaved();
        if(formatChanged){LayoutMode();UpdateTextModeMenu();}
        if(source!=null&&source.Document!=null)RunWithoutNavigationHistory(delegate{SelectClamped(source,caret,0);});
        if(!keepRecovered)ForgetRecovery(activeDocument);
        CaptureTab();
        return true;
    }
    internal bool ApplyEditExit(SaveChoice choice){if(SaveAlreadyPending)return false;if(!HasConfirmedUnsavedChanges()){SetMode(false);return true;}if(choice==SaveChoice.Cancel)return false;if(choice==SaveChoice.Save&&(!Save(false)||CompositionOwnsStore()||HasConfirmedUnsavedChanges()))return false;if(choice==SaveChoice.Discard&&!DiscardEditExitChanges())return false;SetMode(false);return true;}
    internal async System.Threading.Tasks.Task<bool> ConfirmAndExitEditingAsync(){
        if(DocumentActionBlocked)return false;
        var tab=activeDocument;var doc=source==null?null:source.Document;
        return await RunModalDialogAsync(async delegate{
            Func<bool> current=delegate{return !fileOpenClosed&&!documentOperationBusy&&!SaveAlreadyPending&&Object.ReferenceEquals(tab,activeDocument)&&(doc==null||(source!=null&&Object.ReferenceEquals(doc,source.Document)));};
            while(current()){
                if(!editing)return true;
                if(!HasConfirmedUnsavedChanges()){SetMode(false);return true;}
                var choice=AskSave();
                if(!current()||choice==SaveChoice.Cancel)return false;
                if(choice==SaveChoice.Discard){if(!DiscardEditExitChanges())return false;SetMode(false);return true;}
                if(!await SaveTaskOnDispatcher(false)){ReportUnreportedSaveFailure();return false;}
                if(!current()||CompositionOwnsStore())return false;
            }
            return false;
        });
    }
    void Undo(){RunAfterEditorComposition("undo",delegate{RestoreEditorHistory(false);});}
    void Redo(){RunAfterEditorComposition("redo",delegate{RestoreEditorHistory(true);});}
    void ToggleFormat(string kind){if(LiveInline(kind))return;}
    bool committingSize;
    void FontSizeItemMouseUp(object sender,MouseButtonEventArgs args){if(!sizes.IsDropDownOpen||args.ChangedButton!=MouseButton.Left)return;var item=ItemsControl.ContainerFromElement(sizes,args.OriginalSource as DependencyObject) as ComboBoxItem;string choice=item==null?null:item.Content as string;if(choice!=null&&sizes.Items.IndexOf(choice)>0){args.Handled=true;FinishFontSize(choice,true,false,true);}}
    void FontSizeDropStateChanged(object sender,EventArgs args){if(!sizes.IsDropDownOpen)CommitFontSize(false);}
    void CommitFontSize(bool explicitCommit){
        if(explicitCommit)FinishFontSize(sizes.Text,true,false,sizes.IsDropDownOpen);
        else RestoreFontSizeCaption();
    }
    void RestoreFontSizeCaption(){
        if(committingSize||sizes.Text==sizeText)return;
        committingSize=true;try{ShowSizeCaption(sizeText);}finally{committingSize=false;}
    }
    void FontSizeKeyDown(object sender,KeyEventArgs args){
        Key key=SearchKey(args.Key,args.ImeProcessedKey);
        if(key==Key.Enter){CommitFontSize(true);args.Handled=true;}
        else if(key==Key.Escape){FinishFontSize(null,false,true,sizes.IsDropDownOpen);args.Handled=true;}
        else if(sizes.IsDropDownOpen&&(key==Key.Up||key==Key.Down)){
            int selected=sizes.SelectedIndex;
            sizes.SelectedIndex=selected<=0?(key==Key.Up?sizes.Items.Count-1:1):Math.Max(1,Math.Min(sizes.Items.Count-1,selected+(key==Key.Up?-1:1)));
            args.Handled=true;
        }
    }
    void FinishFontSize(string entry,bool explicitCommit,bool cancel,bool fromDrop){
        if(updatingTools||committingSize||(!cancel&&!CanRunFormatCommand))return;
        double value=0;string input=(entry??"").Trim();
        if(input.EndsWith("px",StringComparison.OrdinalIgnoreCase))input=input.Substring(0,input.Length-2).TrimEnd();
        bool valid=!cancel&&(Double.TryParse(input,NumberStyles.Float,CultureInfo.CurrentCulture,out value)||Double.TryParse(input,NumberStyles.Float,CultureInfo.InvariantCulture,out value))&&value>=6&&value<=120;
        committingSize=true;
        try{
            sizes.IsDropDownOpen=false;
            if(valid){sizeText=value.ToString("0.##",CultureInfo.InvariantCulture)+" px";SetFontSize(value);}
            ShowSizeCaption(sizeText);
            if(cancel||valid&&explicitCommit){
                if(fromDrop)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{if((cancel?LiveFormat:CanRunFormatCommand)&&source!=null&&(sizes.IsKeyboardFocusWithin||Keyboard.FocusedElement==null)){source.Focus();UpdateTools();}}));
                else if(source!=null)source.Focus();
            }
        }finally{committingSize=false;}
        UpdateTools();
        if(!cancel&&!valid&&explicitCommit)ShowDocumentNotice(T("글자 크기는 6~120 사이의 숫자로 입력해 주세요."),"MDNote");
    }
    void ShowSizeCaption(string caption){
        int index=sizes.Items.IndexOf(caption);
        if(sizes.SelectedIndex!=index)sizes.SelectedIndex=index;
        if(sizes.Text!=caption)sizes.Text=caption;
    }
#if PROBES
    internal void SetFontSizeForProbe(double value){SetFontSize(value);}
#endif
    void SetFontSize(double value){
        if(!CanRunFormatCommand)return;
        double baseSize=LivePreviewAttached&&livePreview!=null&&livePreview.Options!=null&&livePreview.Options.FontSize>0?livePreview.Options.FontSize:fontSize;
        int pixels=(int)Math.Round(value);
        if(value<=0||pixels==(int)Math.Round(baseSize))pixels=0;
        RunLiveCommand(delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){
            return l==0?MarkdownCommands.SetTypingSize(d,InlineCaret(s,l),pixels):MarkdownCommands.SetSpanSize(d,s,l,pixels);
        });
    }
    void SetTextColor(Color value){LiveColor(value);}
    void UpdateTools(){UpdateUndoRedoTools();LiveUpdateTools();}
    void UpdateUnderlineTool(){
        bool enabled=LiveFormat,active=enabled&&LiveUnderlineArmed();
        if(enabled&&!active&&LivePreviewAttached&&livePreview!=null){
            bool bold,italic,strike,code,highlight;int heading;
            livePreview.FormatAt(source.CaretIndex,out bold,out italic,out strike,out code,out highlight,out active,out heading);
        }
        Active(underlineButton,active);
    }
    sealed class SizeChoice {
        internal double Pixels,Width,Dpi;
        internal int Index;
        internal string Caption;
        internal Typeface Face;
    }
    readonly SizeChoice[] sizeChoices=new SizeChoice[HeadingMenuSizes.Length+1];
    SizeChoice displayedSize;
    bool changingSizeCaption;
    TextBox captionField;
    ControlTemplate captionTemplate;
    Typeface captionFace;
    string measuredCaption;
    double measuredCaptionDpi,measuredCaptionWidth;
    void RefreshSizeBox(){
        if(updatingTools||committingSize||sizes.IsDropDownOpen||sizes.IsKeyboardFocusWithin)return;
        double pending=PendingTypingSize();
        DisplaySizeCaption(pending>0?pending:LiveDrawnSize(),liveHeadingLevel);
    }
    void DisplaySizeCaption(double pixels,int level){
        var choice=sizeChoices[level];
        if(choice==null)sizeChoices[level]=choice=new SizeChoice();
        if(choice.Caption==null||pixels!=choice.Pixels){
            choice.Pixels=pixels;
            choice.Caption=pixels.ToString("0.##",CultureInfo.InvariantCulture)+" px";
            choice.Index=sizes.Items.IndexOf(choice.Caption);
            choice.Face=null;
        }
        displayedSize=choice;
        if(sizes.SelectedIndex!=choice.Index||sizes.Text!=choice.Caption){
            changingSizeCaption=updatingTools=true;
            try{
                if(sizes.SelectedIndex!=choice.Index)sizes.SelectedIndex=choice.Index;
                if(sizes.Text!=choice.Caption)sizes.Text=choice.Caption;
            }finally{changingSizeCaption=updatingTools=false;}
        }
        sizeText=choice.Caption;
        FitSizeCaption();
    }
    TextBox SizeCaptionField(){
        if(captionField!=null&&captionTemplate==sizes.Template&&captionField.TemplatedParent==sizes)return captionField;
        if(sizes.Template==null){if(sizes.IsLoaded)sizes.ApplyTemplate();if(sizes.Template==null)return null;}
        captionTemplate=sizes.Template;
        return captionField=captionTemplate.FindName("PART_EditableTextBox",sizes) as TextBox;
    }
    double MeasureSizeCaption(TextBox field,string text){
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if(captionFace==null||captionFace.FontFamily!=field.FontFamily||captionFace.Style!=field.FontStyle||
           captionFace.Weight!=field.FontWeight||captionFace.Stretch!=field.FontStretch){
            captionFace=new Typeface(field.FontFamily,field.FontStyle,field.FontWeight,field.FontStretch);
            measuredCaption=null;
        }
        if(measuredCaption==text&&measuredCaptionDpi==dpi)return measuredCaptionWidth;
        var choice=displayedSize;
        if(choice!=null&&choice.Caption==text&&choice.Face==captionFace&&choice.Dpi==dpi)return choice.Width;
        if(!Ui.ChromeInkConverter.CanMeasureCaption(text))return 0;
        var formatted=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,captionFace,Ui.LabelSize,Brushes.Black,null,TextFormattingMode.Display,dpi);
        measuredCaptionWidth=formatted.WidthIncludingTrailingWhitespace;
        measuredCaption=text;measuredCaptionDpi=dpi;
        if(choice!=null&&choice.Caption==text){choice.Face=captionFace;choice.Dpi=dpi;choice.Width=measuredCaptionWidth;}
        return measuredCaptionWidth;
    }
    void FitSizeCaption(){
        if(changingSizeCaption||sizes.ActualWidth<=0)return;
        var field=SizeCaptionField();
        if(field==null)return;
        double available=field.ActualWidth-field.Padding.Left-field.Padding.Right;
        if(available<=1)return;
        double width=MeasureSizeCaption(field,sizes.Text??"");
        double target=Ui.LabelSize;
        if(width>available-1&&width>0)target=Math.Floor((Ui.LabelSize-0.25)*available/width*2)/2;
        if(target<9)target=9;
        if(target>Ui.LabelSize)target=Ui.LabelSize;
        if(Math.Abs(field.FontSize-target)>.01)field.FontSize=target;
    }
    double LiveDrawnSize(){
        if(!LivePreviewAttached||source==null)return fontSize;
        int offset=Math.Max(0,Math.Min(source.CaretIndex,source.Document.TextLength));
        var line=source.Document.GetLineByOffset(offset);
        var info=livePreview.Info(line);
        if(info==null)return fontSize;
        return DrawnSizeOnLine(offset,info,livePreview.TypingStyleRelative(line,info,offset));
    }
    double DrawnSizeOnLine(int offset,MarkdownLivePreview.LineInfo info,int relative){
        double baseSize=livePreview.Options==null||livePreview.Options.FontSize<=0?fontSize:livePreview.Options.FontSize;
        double drawn=info.Heading>0&&relative>=(info.List!=null?info.ListBody:0)?baseSize*Markdown.HeadingScale(info.Heading):baseSize;
        bool sizeEnded=livePreview.IsStyleEndedAt(offset,"font-size");
        foreach(MarkdownLivePreview.StyledPart part in info.Styles){
            if(relative<part.Start||relative>part.Start+part.Length)continue;
            if(!sizeEnded){
                if(part.Size>0)drawn=part.Size;
                else if(part.SizeEm>0)drawn=Math.Max(6,Math.Min(120,baseSize*part.SizeEm));
            }
            if((part.Style&MarkdownLivePreview.Style.Small)!=0)drawn=baseSize*0.9;
            if((part.Style&(MarkdownLivePreview.Style.Superscript|MarkdownLivePreview.Style.Subscript))!=0)drawn=baseSize*0.75;
        }
        return drawn;
    }
    void Heading(){LiveHeading(2);}
    void Bullets(){ToggleListStyle(false);}
    void Quote(){LiveQuote();}
    sealed class FormsDialogOwner : Forms.IWin32Window {
        readonly IntPtr handle;
        internal FormsDialogOwner(Window window){handle=new WindowInteropHelper(window).Handle;}
        public IntPtr Handle {get{return handle;}}
    }
    void InsertLink(){if(!DocumentActionBlocked)LiveLink();}
    string Input(string title,string initial){var dialog=new Window {Owner=this,Title=title,Width=400,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)Resources["Paper"],Foreground=(Brush)Resources["Ink"]};dialog.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape){dialog.Close();e.Handled=true;}};dialog.Resources.MergedDictionaries.Add(Resources);var panel=new StackPanel {Margin=new Thickness(20)};dialog.Content=panel;var box=new TextBox {Text=initial,Padding=new Thickness(8),Margin=new Thickness(0,0,0,16)};panel.Children.Add(box);var okay=new Button {Content=T("확인"),IsDefault=true,HorizontalAlignment=HorizontalAlignment.Right};okay.Click+=delegate{dialog.DialogResult=true;};panel.Children.Add(okay);dialog.Loaded+=delegate{box.Focus();box.SelectAll();};TranslateTree(dialog);return RunModalDialog(delegate{return dialog.ShowDialog()==true?box.Text:null;});}
    void SetWrap(bool value){SetWrapNow(value);}
    void ApplyWrap(){ApplyWrapSurfaceFlags();}
    void ApplyWrapSurfaceFlags(){
        if(source.WordWrap!=wordWrap)source.TextWrapping=wordWrap?TextWrapping.Wrap:TextWrapping.NoWrap;
        var bar=wordWrap?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto;
        if(source.HorizontalScrollBarVisibility!=bar)source.HorizontalScrollBarVisibility=bar;
    }
    void SurfaceShown(){
        if(loading||documentOperationBusy||fileOpenClosed)return;
        ApplyWrapSurfaceFlags();
    }
    internal static double SourceInset(SourceEditor editor){return Math.Max(0,24-editor.VerticalOffset);}
    int insetBucket=-1;double insetDpi;SourceEditor insetSurface;ICSharpCode.AvalonEdit.Document.TextDocument insetDocument;
    void ApplyPageInsets(){if(readingImmersion){ApplyImmersionInsets();return;}SetSourceScrollBarTop(0);double side=ActualWidth>0&&ActualWidth<600?20:32;double numbers=textGutter.WidthForLines(source.Document.LineCount,VisualTreeHelper.GetDpi(this).PixelsPerDip),left=Math.Max(side,numbers+8);var inner=new Thickness(textGutter.Visibility==Visibility.Visible?left-numbers:left,0,side,0);if(source.Padding!=inner)source.Padding=inner;}
    static FrameworkElement SourceTextView(DependencyObject parent){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child.GetType().Name=="TextBoxView")return child as FrameworkElement;var found=SourceTextView(child);if(found!=null)return found;}return null;}
    static double WholePixels(SourceEditor editor,double value){double scale=VisualTreeHelper.GetDpi(editor).PixelsPerDip;return scale>0?Math.Round(value*scale)/scale:value;}
    static void ApplySourceInset(SourceEditor editor){var view=editor.TextArea.TextView;if(view==null)return;double inset=WholePixels(editor,SourceInset(editor));bool fits=editor.ExtentHeight<=editor.ViewportHeight+view.Margin.Bottom&&editor.VerticalOffset<=0;if(fits){if(Math.Abs(view.Margin.Top-inset)>.1||Math.Abs(view.Margin.Bottom)>.1)view.Margin=new Thickness(0,inset,0,0);return;}double remaining=editor.ExtentHeight-(editor.ViewportHeight+view.Margin.Bottom)-editor.VerticalOffset;double bottom=WholePixels(editor,Math.Max(0,Math.Min(24,24-remaining)));bool grewAtEnd=bottom>view.Margin.Bottom+.1&&remaining<=.5;if(Math.Abs(view.Margin.Top-inset)>.1||Math.Abs(view.Margin.Bottom-bottom)>.1)view.Margin=new Thickness(0,inset,0,bottom);if(grewAtEnd)editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{ViewHold.ScrollVertical(editor,editor.ExtentHeight);ViewHold.Rebase(editor);}));}
    static bool SourceInsetGeometryReady(SourceEditor editor){
        if(editor==null||editor.TextArea==null)return false;
        var view=editor.TextArea.TextView;
        return view!=null&&view.VisualLinesValid&&view.IsMeasureValid&&view.IsArrangeValid;
    }
    bool insetRecheckPending,insetRecheckSpent;
    void QueueSourceInsetRecheck(SourceEditor editor){
        if(insetRecheckSpent||insetRecheckPending)return;
        insetRecheckPending=true;
        editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{
            insetRecheckPending=false;
            if(!Object.ReferenceEquals(editor,source))return;
            if(!SourceInsetGeometryReady(editor))return;
            insetRecheckSpent=true;
            ApplySourceInset(editor);
        }));
    }
    static void FollowDocumentEnd(SourceEditor editor,ScrollChangedEventArgs args){
        if(args.ExtentHeightChange<=0||ViewHeld(editor))return;
        double oldExtent=args.ExtentHeight-args.ExtentHeightChange,oldViewport=args.ViewportHeight-args.ViewportHeightChange;
        if(args.ViewportHeight<=0||oldViewport<=0||args.VerticalOffset+oldViewport<oldExtent-0.5)return;
        if(editor.Document==null||editor.TextArea.Caret.Line!=editor.Document.LineCount)return;
        editor.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{if(editor.Document!=null&&!ViewHeld(editor))MarkdownLivePreview.Session.SafeBringCaretToView(editor.TextArea);}));
    }
    static readonly TimeSpan EditorIdleDelay=TimeSpan.FromMilliseconds(200);
    bool zooming;
    void Zoom(double delta){
        if(DeferViewSettings){QueueViewSettings(delegate(PendingViewSettings pending){pending.Size=Math.Max(8,Math.Min(48,pending.Size+delta));pending.Font=true;});return;}
        bool previous=zooming;zooming=true;
        try{SetBaseFontNow(family,fontSize+delta,false);}finally{zooming=previous;}
    }
    SaveChoice AskSave(){return AskSaveCore(null,false);}
    string DocumentPromptName(DocumentTab state){
        string file=state==null?path:state.Path;
        var named=state??activeDocument;string recovery=named==null?null:named.RecoveryName;
        return file==""?(recovery==null?T("새 문서"):recovery):System.IO.Path.GetFileName(file);
    }
    Window BuildSaveDialog(string documentName,Action<SaveChoice> choose,bool minimized){
        var dialog=new Window {Title=T("변경 내용 저장"),Width=480,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,FontFamily=FontFamily,FontSize=13,Background=(Brush)Resources["Paper"],Foreground=(Brush)Resources["Ink"]};
        if(minimized){dialog.ShowInTaskbar=true;dialog.WindowStartupLocation=WindowStartupLocation.Manual;}
        else{dialog.Owner=this;dialog.ShowInTaskbar=false;dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
        dialog.Resources.MergedDictionaries.Add(Resources);
        var stack=new StackPanel {Margin=new Thickness(24)};dialog.Content=stack;
        stack.Children.Add(new TextBlock {Text=T("변경 내용을 저장할까요?"),FontSize=19,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,16)});
        stack.Children.Add(new Border {Background=(Brush)Resources["Ribbon"],BorderBrush=(Brush)Resources["Line"],BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,0,0,12),Child=new FileSystemLabel {Text=documentName,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,LineHeight=21}});
        stack.Children.Add(new TextBlock {Text=T("저장하지 않은 변경 내용이 있습니다."),TextWrapping=TextWrapping.Wrap,LineHeight=21,Margin=new Thickness(0,0,0,5)});
        stack.Children.Add(new TextBlock {Text=T("버리기를 누르면 마지막 저장 상태로 돌아갑니다."),TextWrapping=TextWrapping.Wrap,LineHeight=20,Foreground=(Brush)Resources["Muted"],FontSize=12});
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,20,-4,0)};stack.Children.Add(buttons);
        var cancel=new Button {Content=T("취소"),IsCancel=true};cancel.Click+=delegate{choose(SaveChoice.Cancel);dialog.Close();};buttons.Children.Add(cancel);
        var discard=new Button {Content=T("버리기")};discard.Click+=delegate{choose(SaveChoice.Discard);dialog.Close();};buttons.Children.Add(discard);
        var save=new Button {Content=T("저장"),IsDefault=true};save.Click+=delegate{choose(SaveChoice.Save);dialog.Close();};buttons.Children.Add(save);
        foreach(Button button in buttons.Children){button.Width=92;button.Height=30;button.Padding=new Thickness(8,2,8,2);button.Margin=new Thickness(4,0,4,0);button.SetResourceReference(Control.BorderBrushProperty,"ButtonLine");}
        TranslateTree(dialog);return dialog;
    }
    SaveChoice AskSaveCore(string documentName,bool minimized){
        if(!minimized)PrepareSaveOwner();
#if PROBES
        if(Program.IsSelfTest&&queuedSaveChoices.Count>0)return queuedSaveChoices.Dequeue();
#endif
        SaveChoice choice=SaveChoice.Cancel;
        var dialog=BuildSaveDialog(documentName==null?DocumentPromptName(null):documentName,delegate(SaveChoice value){choice=value;},minimized);
        if(!minimized)return RunModalDialog(delegate{dialog.Loaded+=delegate{dialog.Activate();SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(dialog).Handle);};ShowSaveConfirmation(dialog);return choice;});
        return RunOwnerlessModalDialog(delegate{
            Rect restore=RestoreBounds;Rect work=UsablePlacement(restore)?WorkAreaFor(restore):SystemParameters.WorkArea;
            if(!(work.Width>0)||!(work.Height>0))work=new Rect(0,0,SystemParameters.PrimaryScreenWidth,SystemParameters.PrimaryScreenHeight);
            var content=(FrameworkElement)dialog.Content;content.Measure(new Size(480,double.PositiveInfinity));
            Rect start=CenteredPlacement(work,new Size(480,content.DesiredSize.Height+40));dialog.Left=start.Left;dialog.Top=start.Top;dialog.Topmost=true;
            dialog.Loaded+=delegate{
                dialog.Activate();IntPtr handle=new System.Windows.Interop.WindowInteropHelper(dialog).Handle;if(handle!=IntPtr.Zero)SetForegroundWindow(handle);
                dialog.Topmost=false;
            };
#if PROBES
            dialog.ContentRendered+=delegate{closeTraceRendered=System.Diagnostics.Stopwatch.GetTimestamp();};
#endif
            var previous=saveConfirmationDialog;saveConfirmationDialog=dialog;
#if PROBES
            closeTraceShow=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            try{dialog.ShowDialog();}finally{saveConfirmationDialog=previous;if(saveConfirmationDialog==null)NotifyDocumentDialogClosed();}
            return choice;
        });
    }
    async System.Threading.Tasks.Task<bool> ConfirmTabsMinimized(){
        if(TryCloseWithSession())return true;
        return await RunModalDialogAsync(async delegate{
            CaptureTab();var previous=activeDocument;
            try{
                foreach(var state in new List<DocumentTab>(documents)){
                    if(!documents.Contains(state))continue;
                    if(!PrepareTabForDestructiveClose(state))return false;
                    bool current=Object.ReferenceEquals(state,activeDocument);
                    bool dirty=TabHasUnsavedChanges(state);
                    if(!dirty)continue;
                    var expectedDoc=current?(source==null?null:source.Document):(state.Source==null?null:state.Source.Document);
                    SaveChoice answer=AskSaveCore(DocumentPromptName(state),WindowState==WindowState.Minimized);
                    if(!documents.Contains(state))return false;
                    if(answer==SaveChoice.Cancel)return false;
                    if(answer==SaveChoice.Discard)continue;
                    if(!Object.ReferenceEquals(state,activeDocument)){switchingTabs=true;documentTabs.SelectedItem=state.Item;switchingTabs=false;SwitchTab(state);}
                    if(!Object.ReferenceEquals(state,activeDocument)||(expectedDoc!=null&&(source==null||!Object.ReferenceEquals(expectedDoc,source.Document))))return false;
                    if(!await SaveTaskOnDispatcher(false)){ReportUnreportedSaveFailure();return false;}
                    if(!Object.ReferenceEquals(state,activeDocument)||CompositionOwnsStore())return false;
                    if(HasConfirmedUnsavedChanges()&&!await ConfirmAsync())return false;
                }
                return true;
            }finally{
                if(previous!=null&&!Object.ReferenceEquals(activeDocument,previous)&&documents.Contains(previous)){switchingTabs=true;documentTabs.SelectedItem=previous.Item;switchingTabs=false;SwitchTab(previous);}
            }
        });
    }
    bool Confirm(){
        var previous=System.Threading.SynchronizationContext.Current;
        bool set=Dispatcher.CheckAccess()&&previous==null;
        if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
        try{return WaitForSaveTask(ConfirmAsync());}
        finally{if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
    }
    System.Threading.Tasks.Task<bool> ConfirmAsync(){return ConfirmDocumentAsync(delegate{return SaveTaskOnDispatcher(false);});}
    async System.Threading.Tasks.Task<bool> ConfirmDocumentAsync(Func<System.Threading.Tasks.Task<bool>> save){
        if(SaveAlreadyPending)return false;
        if(!HasConfirmedUnsavedChanges())return true;
        return await RunModalDialogAsync(async delegate{
            var tab=activeDocument;var doc=source==null?null:source.Document;
            Func<bool> current=delegate{return !SaveAlreadyPending&&Object.ReferenceEquals(tab,activeDocument)&&(doc==null||source!=null&&Object.ReferenceEquals(doc,source.Document));};
            while(current()){
                var answer=AskSave();
                if(!current())return false;
                if(answer==SaveChoice.Discard)return true;
                if(answer!=SaveChoice.Save)return false;
                if(!await save()){
                    ReportUnreportedSaveFailure();
                    return false;
                }
                if(!current()||CompositionOwnsStore())return false;
                if(!HasConfirmedUnsavedChanges())return true;
            }
            return false;
        });
    }
    async System.Threading.Tasks.Task<bool> ConfirmTabsAsync(){if(TryCloseWithSession())return true;return await RunModalDialogAsync(async delegate{CaptureTab();var previous=activeDocument;try{foreach(var state in new List<DocumentTab>(documents)){if(!documents.Contains(state))continue;if(!PrepareTabForDestructiveClose(state))return false;bool current=Object.ReferenceEquals(state,activeDocument);if(!current&&!TabHasUnsavedChanges(state))continue;if(!current){switchingTabs=true;documentTabs.SelectedItem=state.Item;switchingTabs=false;SwitchTab(state);}if(!Object.ReferenceEquals(state,activeDocument)||!(await ConfirmAsync()))return false;}return true;}finally{if(previous!=null&&documents.Contains(previous)&&!Object.ReferenceEquals(activeDocument,previous)){switchingTabs=true;documentTabs.SelectedItem=previous.Item;switchingTabs=false;SwitchTab(previous);}}});}
    void NewFile(){if(CanRunTabAction())RunAfterEditorComposition("new tab",NewFileAfterComposition);}
    void NewFileAfterComposition(){
        if(!CanRunTabAction())return;
        if(!openInTabs){
            if(CanReuseUntouchedBlankTab()){
                documentText="";sourceSnapshotDirty=false;bufferTextElided=false;ClearSavedState();
                textMode=newDocumentsText?(bool?)true:null;savedTextMode=newDocumentsText;SetMode(true);CaptureTab();return;
            }
            var window=new MainWindow();window.SetOpenInTabs(false);window.Show();window.EnsureVisibleForeground();window.source.Focus();return;
        }
        CreateTab();if(!source.IsKeyboardFocusWithin)source.Focus();
    }
    void SelectAllFromMenu(){RunAfterEditorComposition("select all",delegate{if(source!=null)source.SelectAll();});}
    void CopyFromMenu(){RunAfterEditorComposition("copy",delegate{if(source!=null)source.Copy();});}
    void CopyPlainFromMenu(){RunAfterEditorComposition("copy plain",delegate{CopyReadable();});}
    void CutFromMenu(){RunAfterEditorComposition("cut",delegate{if(editing&&!DocumentActionBlocked&&source!=null)source.Cut();});}
    void OpenDialog(){if(DocumentActionBlocked)return;var d=new Microsoft.Win32.OpenFileDialog {Multiselect=true,Filter=T("Markdown / 텍스트|*.md;*.markdown;*.txt|모든 파일|*.*")};bool? opened=RunModalDialog(delegate{return d.ShowDialog(this);});if(opened==true&&!DocumentActionBlocked)foreach(string selected in d.FileNames)LoadFile(selected);}
    void LoadFileCore(string name){
        string full=System.IO.Path.GetFullPath(name);
        var loaded=ReadOpenCandidate(full,null,T("폴더는 열 수 없습니다. MDNote는 파일만 열 수 있습니다."),System.Threading.CancellationToken.None);
        if(loaded.Error!=null){if(Program.IsSelfTest)throw loaded.Error;ReportFileOpenError(loaded.Error);return;}
        ApplyLoadedFile(full,loaded.Text,loaded.Encoding,loaded.Fingerprint,loaded.Bytes,loaded.Buffer,loaded.Newline,null,loaded.Stamp);
    }
    bool Save(bool saveAs){System.Threading.Tasks.Task<bool> task=SaveTaskOnDispatcher(saveAs);if(task.IsCompleted)return task.GetAwaiter().GetResult();return WaitForSaveTask(task);}
#if PROBES
    internal static MessageBoxResult? ConflictAnswer;
    internal static Func<string,string> SaveTargetPicker;
    internal static NativeSaveDialog.HtmlExportMode SaveTargetHtmlMode;
    internal int LastHtmlExportSkipped;
    internal static Func<DiskFile.Target,string,bool> SaveDestinationConsent;
    internal static Action<string> SaveTargetInUseNotice;
    internal static bool ConflictRetrySawBusy;
    internal static int ConflictPrompts;
    internal static bool AsyncSaveDiskCheckForProbe;
#endif
    internal string LastSaveFailure;
    internal bool LastSaveCancelled,LastSaveReported;
    bool saveWaitingForIme,saveCommandPending,saveAttemptCancelled;
    static System.Threading.Tasks.Task<T> RunSaveDiskCheckAsync<T>(Func<T> check){
#if PROBES
        if(AsyncSaveDiskCheckForProbe)return YieldSaveDiskCheckForProbe(check);
#endif
        return Program.IsSelfTest?System.Threading.Tasks.Task.FromResult(check()):System.Threading.Tasks.Task.Run(check);
    }
#if PROBES
    static async System.Threading.Tasks.Task<T> YieldSaveDiskCheckForProbe<T>(Func<T> check){
        await System.Threading.Tasks.Task.Yield();
        return await System.Threading.Tasks.Task.Run(check);
    }
#endif
    static System.Threading.Tasks.Task<DiskFile.Target> ResolveSaveTargetAsync(string target,DiskFile.Target approved){
        return RunSaveDiskCheckAsync(delegate{return DiskFile.Resolve(target,approved);});
    }
    bool ConfirmSaveDestination(DiskFile.Target target,string version){
        if(!target.Exists)return true;
#if PROBES
        if(Program.IsSelfTest){var consent=SaveDestinationConsent;return consent!=null?consent(target,version):SaveTargetPicker!=null;}
#endif
        EnsureVisibleForeground();
        return ShowDocumentNotice(String.Format(T("이 파일이 이미 있습니다.\n{0}\n\n덮어쓸까요?"),target.Name),"MDNote",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    async System.Threading.Tasks.Task<bool> SaveReservedDocumentAsync(SaveTargetReservation reservation,Encoding encoding,bool choose,string approved,string approvedVersion,string expectedPath,string expectedVersion,SaveCapture capture,Func<bool> current){
        var target=reservation.Target;
        string sourceAssetBase=DocumentAssetBasePath(target);
        bool folderChanged=FolderChangedTo(NormalizedFolder(sourceAssetBase),target.AssetBase);
        bool committed=false,published=false,saved=false;
        bool stale=choose&&FormatMismatch(target.Name,PlainText)&&!SaveCaptureCurrent(capture);
        var move=stale?null:PlanPastedImagesForSave(target,sourceAssetBase,capture);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo failure=null;
        try{
            if(move!=null){
                string copyError=T("문서 이미지 폴더를 만들거나 이미지를 복사할 수 없습니다.");
                await System.Threading.Tasks.Task.Run(delegate{StagePastedImagesForSave(reservation,move,copyError);});
                bool rewrites=move.Edits.Count>0;
                stale=!current()||rewrites&&!SaveCaptureCurrent(capture);
                if(!stale){
                    ApplyPastedImagesForSave(move);
                    if(rewrites)capture=CaptureForSave();
                }
            }
            if(!stale){
                saved=await SaveToPathAsyncCore(target.Name,encoding,choose,approved,approvedVersion,expectedPath,expectedVersion,delegate(bool written){
                    committed=written;
                    if(!written)return;
                    if(!folderChanged)CommitPastedImageHistory(move);
                    if(choose||move!=null||folderChanged)RefreshLiveDocumentPath();
                },reservation,move!=null&&move.Edits.Count>0,capture);
            }
        }catch(Exception error){
            var conflict=error as SaveConflictException;
            published=conflict!=null&&conflict.Published;
            failure=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);
        }
        try{
            if(!committed&&move!=null){
                try{RestorePastedImageLinksAfterFailedSave(move);}
                catch(Exception error){if(failure==null)failure=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);}
                if(!published)await System.Threading.Tasks.Task.Run(delegate{DiscardPastedImageCopies(move);});
            }
            if(failure!=null)failure.Throw();
            if(stale)return InterruptSaveAttempt();
            if(!saved)LastSaveFailure=SaveInterruptedMessage();
            return saved;
        }finally{SetSaveRewriteLock(false);}
    }
    string SaveInterruptedMessage(){return T("문서가 저장되지 않았습니다.")+Environment.NewLine+T("저장이 취소되었거나 다른 작업 때문에 중단되었습니다.");}
    bool SaveAlreadyPending {get{return saveCommandPending||saveInProgress;}}
    bool CancelSaveAttempt(){saveAttemptCancelled=true;return false;}
    bool InterruptSaveAttempt(){
        LastSaveFailure=T("문서가 저장되지 않았습니다.");
        if(!fileOpenClosed&&!placementClosed){ShowStatusNotice(LastSaveFailure);LastSaveReported=true;}
        return false;
    }
    async System.Threading.Tasks.Task<bool> SaveAsync(bool saveAs,string approvedPath=null,string approvedVersion=null,DiskFile.Target approvedTarget=null){
        if(SaveAlreadyPending){LastSaveCancelled=true;return false;}
        if(HasQueuedEditorActions()){
            var pending=new System.Threading.Tasks.TaskCompletionSource<System.Threading.Tasks.Task<bool>>();
            RunAfterEditorComposition("save",delegate{pending.SetResult(SaveAsync(saveAs,approvedPath,approvedVersion,approvedTarget));},
                onDropped:delegate{pending.SetResult(System.Threading.Tasks.Task.FromResult(false));});
            return await System.Threading.Tasks.TaskExtensions.Unwrap(pending.Task);
        }
        LastSaveFailure=null;LastSaveCancelled=false;LastSaveReported=false;saveAttemptCancelled=false;
        if(documentOperationBusy||(fileOpenRunning&&!confirmedReopenSaveCancellation.HasValue)){LastSaveFailure=SaveInterruptedMessage();return false;}
        bool saveSucceeded=false;
        saveCommandPending=true;
        try{
            newlineToggle.IsEnabled=NewlineToggleAvailable;
            saveSucceeded=await RunModalDialogAsync(delegate{return SaveAttemptAsync(saveAs,approvedPath,approvedVersion,approvedTarget);});
            return saveSucceeded;
        }finally{
            LastSaveCancelled=saveAttemptCancelled;
            saveCommandPending=false;
            RefreshDiffAfterDialog();
            RefreshReplaceButtonState();
            newlineToggle.IsEnabled=NewlineToggleAvailable;
            StartFileOpenDrain();
            ScheduleDiskCompare();
            FinishPendingPostSaveTabSwitch(saveSucceeded);
        }
    }
    async System.Threading.Tasks.Task<bool> SaveAttemptAsync(bool saveAs,string approvedPath,string approvedVersion,DiskFile.Target approvedTarget){
        FinishComposition();string target=path;string sourcePath=DocumentBasePath();bool mismatch=FormatMismatch(sourcePath,PlainText);bool choose=saveAs||target==""||mismatch;string approved=approvedPath;string approvedVer=approvedVersion;
        DocumentTab saveTab=activeDocument;
        var saveEditor=source;
        var saveDoc=saveEditor==null?null:saveEditor.Document;
        bool saveEditing=editing,savePlain=PlainText;string savePath=path,saveNewline=documentNewline;
        Func<bool> sameDocument=delegate{return !fileOpenClosed&&!placementClosed&&Object.ReferenceEquals(saveTab,activeDocument)&&Object.ReferenceEquals(saveEditor,source)&&Object.ReferenceEquals(saveDoc,source==null?null:source.Document);};
        if(MustQueueEditorAction()){
            saveWaitingForIme=true;
            try{
                var ready=new System.Threading.Tasks.TaskCompletionSource<bool>();
                var fallback=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(700)};
                fallback.Tick+=delegate{fallback.Stop();ready.TrySetResult(!MustQueueEditorAction());};
                fallback.Start();
                RunAfterEditorComposition("save",delegate{fallback.Stop();ready.TrySetResult(!CompositionOwnsStore());},
                    onDropped:delegate{fallback.Stop();ready.TrySetResult(false);});
                if(!await ready.Task)return InterruptSaveAttempt();
            }finally{saveWaitingForIme=false;}
        }
        Func<bool> saveCurrent=delegate{return sameDocument()&&!documentOperationBusy&&editing==saveEditing&&PlainText==savePlain&&path==savePath&&documentNewline==saveNewline;};
        if(!saveCurrent()||CompositionOwnsStore())return InterruptSaveAttempt();
        SyncCleanFromSource();
        var capture=CaptureForSave();
        bool writeStarted=false;
        string retryPath,retryVersion;
        DiskFile.Target retryTarget;
        try{
            Encoding encoding=documentEncoding;
            var htmlMode=NativeSaveDialog.HtmlExportMode.None;
            bool exportHtml=false,destinationConsent=false;
            string destPath=null,destVersion=null;
            DiskFile.Target resolvedTarget=null;
            if(choose){
                EnsureVisibleForeground();
                string recoveredOriginal=recoveredDocument&&activeDocument!=null?activeDocument.RecoveryOriginalPath:null;
                string name=SaveAsDefaultPath(path,recoveredOriginal,mismatch,PlainText);
                if(name==null)name=activeDocument!=null&&activeDocument.RecoveryName!=null?activeDocument.RecoveryName:PlainText?T("문서.txt"):T("문서.md");
#if PROBES
                Func<string,string> picker=SaveTargetPicker;
                if(picker!=null){
                    string picked=RunModalDialog(delegate{return picker(name);});
                    if(picked==null)return CancelSaveAttempt();
                    target=picked;
                    htmlMode=SaveTargetHtmlMode!=NativeSaveDialog.HtmlExportMode.None?SaveTargetHtmlMode:(IsHtmlFileName(picked)?NativeSaveDialog.HtmlExportMode.Linked:NativeSaveDialog.HtmlExportMode.None);
                    exportHtml=htmlMode!=NativeSaveDialog.HtmlExportMode.None;
                }else
#endif
                {
                    var selected=RunModalDialog(delegate{return NativeSaveDialog.Show(new System.Windows.Interop.WindowInteropHelper(this).Handle,name,PlainText,T("현재 인코딩 유지")+" ("+EncodingCaption(encoding)+")",T("인코딩:"),T("텍스트 (*.txt)"),T("모든 파일"),T("HTML 파일 (*.html)"),T("HTML 파일 (이미지 포함) (*.html)"));});
                    if(selected==null)return CancelSaveAttempt();
                    target=selected.Path;
                    htmlMode=selected.HtmlMode;
                    exportHtml=selected.Html;
                    if(!exportHtml&&selected.Encoding!=NativeSaveDialog.KeepEncoding)encoding=StrictEncoding(selected.Encoding);
                }
                if(!saveCurrent())return InterruptSaveAttempt();
                if(exportHtml){
                    target=System.IO.Path.GetFullPath(target);
                    if(!IsHtmlFileName(target))target+=".html";
                }
                resolvedTarget=await ResolveSaveTargetAsync(target,approvedTarget);
                if(!saveCurrent())return InterruptSaveAttempt();
                EnsureSaveTargetAvailable(resolvedTarget,exportHtml);
                target=destPath=resolvedTarget.Name;
                destVersion=await RunSaveDiskCheckAsync<string>(resolvedTarget.ReadVersion);
                if(!saveCurrent())return InterruptSaveAttempt();
                if(approvedVer!=null&&resolvedTarget.Matches(approved,approvedTarget)&&!String.Equals(approvedVer,destVersion,StringComparison.Ordinal))
                    throw DiskFile.Changed(destVersion,resolvedTarget);
                destinationConsent=resolvedTarget.Exists&&(!DiskFile.SamePath(resolvedTarget.Name,path)||OverwriteBaseline(resolvedTarget)==null);
                if(destinationConsent&&!ConfirmSaveDestination(resolvedTarget,destVersion))return CancelSaveAttempt();
                if(!saveCurrent())return InterruptSaveAttempt();
                approved=null;approvedVer=null;
                if(exportHtml){
                    EnsureSaveTargetAvailable(resolvedTarget,true);
                    writeStarted=true;
                    using(var reservation=ReserveSaveTarget(resolvedTarget))
                        await ExportHtmlToAsync(reservation.Target,destVersion,htmlMode==NativeSaveDialog.HtmlExportMode.Embedded);
                    return CancelSaveAttempt();
                }
            }
            if(resolvedTarget==null){
                resolvedTarget=await ResolveSaveTargetAsync(target,null);
                if(!saveCurrent())return InterruptSaveAttempt();
                EnsureSaveTargetAvailable(resolvedTarget,false);
            }
            DiskStamp overwriteBaseline=OverwriteBaseline(resolvedTarget);
            if(!choose||overwriteBaseline!=null){
                DiskStamp overwriteObserved=overwriteBaseline==null?null:await RunSaveDiskCheckAsync(delegate{return ObserveOverwrite(resolvedTarget,overwriteBaseline);});
                if(!saveCurrent())return InterruptSaveAttempt();
                if(destinationConsent&&overwriteObserved!=null&&destVersion!=overwriteObserved.Fingerprint)
                    throw DiskFile.Changed(overwriteObserved.Fingerprint,resolvedTarget);
                string observedPath,observedVersion;
                if(!ConfirmObservedOverwrite(resolvedTarget,overwriteObserved,out observedPath,out observedVersion,approved,approvedVer))return CancelSaveAttempt();
                bool verifiedRetry=overwriteObserved==null&&resolvedTarget.MatchesVersion(approvedPath,approvedTarget,approvedVersion,destVersion);
                if(!destinationConsent&&!verifiedRetry){destPath=observedPath;destVersion=observedVersion;}
                if(!saveCurrent())return InterruptSaveAttempt();
            }
            await RunSaveDiskCheckAsync(delegate{resolvedTarget.VerifyCurrent();return true;});
            if(!saveCurrent())return InterruptSaveAttempt();
            writeStarted=true;
            using(var reservation=ReserveSaveTarget(resolvedTarget))
                return await SaveReservedDocumentAsync(reservation,encoding,choose,approved,approvedVer,destPath,destVersion,capture,saveCurrent);
        }catch(SaveTargetInUseException ex){
            LastSaveReported=true;
#if PROBES
            Action<string> notice=SaveTargetInUseNotice;
            if(notice!=null){try{notice(ex.Message);}catch(Exception){}return false;}
#endif
            if(Program.IsSelfTest)throw;
            ShowDocumentNotice(ex.Message,"MDNote");return false;
        }catch(SaveConflictException ex){
            if(!sameDocument()||(!writeStarted&&!saveCurrent()))return InterruptSaveAttempt();
#if PROBES
            if(Program.IsSelfTest&&!ConflictAnswer.HasValue)throw;ConflictPrompts++;
            MessageBoxResult answer=ConflictAnswer.HasValue?ConflictAnswer.Value:MessageBoxResult.No;
            if(!ConflictAnswer.HasValue)
#else
            MessageBoxResult answer=MessageBoxResult.No;
#endif
            {answer=ShowDocumentNotice(ex.Message+"\n\n"+T("다른 이름으로 저장하시겠습니까?"),"MDNote",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No);}if(answer==MessageBoxResult.Yes){
            if(!sameDocument()||editing!=saveEditing||PlainText!=savePlain||path!=savePath||documentNewline!=saveNewline)return InterruptSaveAttempt();
            var observed=ex.ObservedTarget;
            string conflictPath=observed==null?DiskFile.FullNameOrNull(target):observed.Name;
            string conflictVersion=ex.ObservedVersion;
            if(observed!=null&&observed.MatchesVersion(approvedPath,approvedTarget,approvedVersion,conflictVersion)){LastSaveFailure=ex.Message;return false;}
#if PROBES
            ConflictRetrySawBusy=documentOperationBusy||fileOpenRunning;
#endif
            retryPath=conflictPath;retryVersion=conflictVersion;retryTarget=observed;
            }else{LastSaveReported=true;return false;}
        }catch(EncoderFallbackException){
            if(Program.IsSelfTest)throw;
            LastSaveReported=true;ShowDocumentNotice(T("선택한 인코딩으로 저장할 수 없는 문자가 있습니다. UTF-8로 저장해 주세요."),"MDNote");return false;
        }catch(Exception ex){
            if(!writeStarted&&!saveCurrent())return CancelSaveAttempt();
            if(Program.IsSelfTest)throw;
            LastSaveReported=true;ShowDocumentNotice(T("저장할 수 없습니다.\n")+ex.Message,"MDNote");return false;
        }
        return await SaveAttemptAsync(true,retryPath,retryVersion,retryTarget);
    }
    void ReportUnreportedSaveFailure(){
        if(!Program.IsSelfTest&&!LastSaveCancelled&&!LastSaveReported){
            LastSaveReported=true;
            EnsureVisibleForeground();
            ShowDocumentNotice(LastSaveFailure??T("저장할 수 없습니다.\n"),"MDNote");
        }
    }
    async void SaveFromUi(bool saveAs){
        if(SaveAlreadyPending)return;
        try{
            if(MustQueueEditorAction()){
                bool choose=saveAs||path==""||FormatMismatch(DocumentBasePath(),PlainText);
                RunAfterEditorComposition("save",delegate{SaveFromUi(saveAs);},expectedTabIntent:choose?(int?)tabSelectionIntent:null);
                return;
            }
            bool saved=await SaveTaskOnDispatcher(saveAs);
            if(!saved)ReportUnreportedSaveFailure();
        }catch(Exception error){
            if(!Program.IsSelfTest){EnsureVisibleForeground();ShowDocumentNotice(T("저장할 수 없습니다.\n")+error.Message,"MDNote");}
        }
    }
    void ChooseFont(){if(DocumentActionBlocked)return;using(var d=new Forms.FontDialog()){try{d.Font=new System.Drawing.Font(family,(float)(fontSize*72/96));}catch(ArgumentException){}if(RunModalDialog(delegate{return d.ShowDialog(new FormsDialogOwner(this))==Forms.DialogResult.OK;})){if(fileOpenClosed||placementClosed)return;SetBaseFont(d.Font.Name,d.Font.SizeInPoints*96/72);}}}
    void ChooseColor(){if(DocumentActionBlocked)return;using(var d=new Forms.ColorDialog()){if(RunModalDialog(delegate{return d.ShowDialog(new FormsDialogOwner(this))==Forms.DialogResult.OK;})){if(fileOpenClosed||placementClosed)return;customColor=Color.FromRgb(d.Color.R,d.Color.G,d.Color.B);RenderPreservingView();}}}
    // AvalonEdit cancels active IME composition on LostKeyboardFocus, before the new control can receive it.
#if PROBES
    internal static Func<bool> KeyboardCommandFocus=null;
    internal static ModifierKeys? ShortcutModifiersProbe=null;
#endif
    bool EditorOwnsKeyboard(){
#if PROBES
        if(KeyboardCommandFocus!=null)return KeyboardCommandFocus();
#endif
        return source!=null&&source.TextArea.IsKeyboardFocusWithin;
    }
    static ModifierKeys CommandModifiers(){
#if PROBES
        if(ShortcutModifiersProbe.HasValue)return ShortcutModifiersProbe.Value;
#endif
        return Keyboard.Modifiers;
    }
    void CommitCompositionForKeyboardCommand(){
        if(EditorOwnsKeyboard())BeginEditorCommit("keyboard command");
    }
    void BeginEditorCommit(string reason){
        if(source==null||source.Visibility!=Visibility.Visible)return;
        source.RefreshCompositionState(reason);
        if(!source.OwnsActiveComposition)return;
        if(ImeTrace.Enabled)ImeTrace.Write("editor commit reason="+reason+" "+source.CompositionState()+" focus="+FocusName());
        source.BeginCompositionCommit();
    }
    Action GuardActiveSurface(Action action,Action onDropped=null){
        SourceEditor owner=source;
        DocumentTab expectedTab=activeDocument;
        int expectedSwitch=tabSwitchGeneration;
        var expectedDoc=owner==null?null:owner.Document;
        return delegate{
            if(fileOpenClosed||placementClosed||tabSwitchGeneration!=expectedSwitch||expectedTab==null||!documents.Contains(expectedTab)||
               !Object.ReferenceEquals(expectedTab,activeDocument)||!Object.ReferenceEquals(owner,source)||
               !Object.ReferenceEquals(expectedDoc,owner==null?null:owner.Document)){
                if(onDropped!=null)onDropped();
                return;
            }
            action();
        };
    }
    void RunAfterCompositionOrNow(Action action){
        RunAfterEditorComposition("editor command",action);
    }
    // A modal dialog owns the TextInput route, so the editor window cannot intercept a late IME commit once it opens.
    void RunAfterModalComposition(Action action,Action onDropped=null){
        RunAfterEditorComposition("editor dialog",action,onDropped:onDropped,expectedTabIntent:tabSelectionIntent);
    }
    internal void RunAfterEditorComposition(string reason,Action action,bool captureCommitTarget=true,Action onDropped=null,int? expectedTabIntent=null){
        if(expectedTabIntent.HasValue){
            var run=action;
            action=delegate{if(expectedTabIntent.Value==tabSelectionIntent)run();else if(onDropped!=null)onDropped();};
        }
        if(!MustQueueEditorAction()){action();return;}
        var owner=source;
        Action drop=null;
        if(onDropped!=null){
            bool dropped=false;
            drop=delegate{if(dropped)return;dropped=true;onDropped();};
        }
        var guarded=GuardActiveSurface(action,drop);
        if(ImeTrace.Enabled)ImeTrace.Write("defer editor command: "+reason);
        owner.RunAfterComposition(guarded,captureCommitTarget,drop);
    }
    void Keys(object sender,KeyEventArgs e){
        long probe=BenchProbeStart();try{
            if(e.Handled)return;
            if(sizes.IsKeyboardFocusWithin&&SearchKey(e.Key,e.ImeProcessedKey)==Key.Escape){FontSizeKeyDown(sizes,e);return;}
            if(e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
            ModifierKeys modifiers=CommandModifiers();
            if(modifiers==ModifierKeys.None&&TryNavigateToolbar(e.Key)){e.Handled=true;return;}
            if(e.Key==Key.Escape){
                if(SidebarSearchOwnsEscape())return;
                if(CompositionOwnsEscape(e.Key))return;
                if(searchHost.Visibility==Visibility.Visible){if(SearchBarEscape())e.Handled=true;}
                else if(modifiers==ModifierKeys.None&&ReadingImmersionEscape())e.Handled=true;
                return;
            }
            if(!TryOpenToolbarOverflow(e,modifiers)&&!DispatchShortcut(e,modifiers)&&TryReadingPageKey(e.Key,modifiers))e.Handled=true;
        }finally{BenchProbeEnd("key",probe);}
    }
    void SourceFixedShortcutKeys(object sender,KeyEventArgs e){
        if(e.Handled||source==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        Key key=ShortcutGesture.EventKey(e,captureIme:false);
        if(key!=Key.Up&&key!=Key.Down)return;
        ModifierKeys modifiers=CommandModifiers();
        if(modifiers==(ModifierKeys.Control|ModifierKeys.Shift|ModifierKeys.Alt))LineMoveKeys(sender,e);
        else if(modifiers==(ModifierKeys.Shift|ModifierKeys.Alt))e.Handled=true;
    }
}
}


