using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
    internal sealed class DiffSourceOption {
        internal const string ClipboardId="clip:",SelectionPrefix="sel:";
        internal bool IsClipboard {get{return string.Equals(Id,ClipboardId,StringComparison.Ordinal);}}
        internal bool IsSelection {get{return Id!=null&&Id.StartsWith(SelectionPrefix,StringComparison.Ordinal);}}
        internal string Id;
        internal string Label;
        internal string FullPath;
        internal bool IsTab;
        internal bool IsEditable;
        internal object TabToken;
    }
    internal sealed class DiffSnapshotData {
        internal ITextSource Text;
        internal ITextSourceVersion Version;
        internal string DiskPath;
        internal int? CodePage;
        internal int? InferredCodePage;
        internal string ExpectedFingerprint;
        internal bool NeedsDiskRead;
        internal DateTime LastWriteTimeUtc;
        internal long FileLength;
        internal int FirstLine=1;
        internal bool SurroundingsChanged;
        internal string DisplayTitle;
        internal string ErrorMessage;
        internal string ErrorKey;
    }
    internal interface IDiffHost {
        string Translate(string key);
        string EditorFontFamily {get;}
        double EditorFontSize {get;}
        bool MineOnLeft {get;set;}
        List<DiffSourceOption> GetSourceOptions();
        DiffSnapshotData CaptureSnapshot(DiffSourceOption option,DiffSourceOption counterpart=null);
        void ReadClipboard();
        DiffSnapshotData ResolveDiskSnapshot(DiffSnapshotData descriptor,CancellationToken token);
        DiffSourceOption PickExternalFile(Window dialogOwner);
        DiffSourceOption CreateFileOption(string fullPath);
        bool CanApplyHunkTo(DiffSourceOption target,DiffSourceOption source);
        void CancelPendingApply();
        bool IsApplyParked {get;}
        void BeginApplyHunk(DiffSourceOption target,ITextSourceVersion expectedTargetVersion,
            DiffSourceOption source,ITextSourceVersion expectedSourceVersion,
            int targetStartLine,int targetLineCount,string[] sourceLines,int sourceStartLine,int sourceLineCount,Action<bool,string> completed);
        event EventHandler SourcesChanged;
    }

    internal sealed class DiffWindow : Window {
        const double RowHeight=22, FoldRowHeight=24, NumberWidth=46, GutterWidth=34, UnifiedNumberWidth=42, DetailNumberWidth=36, PrefixWidth=18, OverviewWidth=14,
            TextSize=13, CaptionSize=12, ControlHeight=28, ToggleHeight=22, BarHeight=38, StatusHeight=24, ItemGap=4, SegmentInset=2, NavGap=12, DebounceMs=250, BusyDelayMs=150;
        const int DefaultContextLines=3, ReserveCount=999;
        const byte MarkAdd=0, MarkDel=1, MarkMod=2;
        const string DefaultCodeFont="Consolas, Malgun Gothic";
        internal const string SurroundingsKey="선택한 부분 바깥이 바뀌어 화살표를 껐습니다. 되돌리거나 다시 비교하세요.";
        const string UpGlyph="M 3.5,10.25 L 8,5.75 L 12.5,10.25";
        const string DownGlyph="M 3.5,5.75 L 8,10.25 L 12.5,5.75";
        const string SwapGlyph="M 2.5,5.5 H 13.5 M 10.5,2.5 L 13.5,5.5 L 10.5,8.5 M 13.5,10.5 H 2.5 M 5.5,7.5 L 2.5,10.5 L 5.5,13.5";
        const string RefreshGlyph="M 13,8 A 5,5 0 1 1 11.54,4.46 M 11.75,1.75 V 4.75 H 8.75";
        const string ToRightGlyph="M 1.5,6 L 10.5,6 M 6.5,2 L 10.5,6 L 6.5,10";
        const string ToLeftGlyph="M 10.5,6 L 1.5,6 M 5.5,2 L 1.5,6 L 5.5,10";

        readonly IDiffHost host;
        FontFamily codeFont;
        readonly DispatcherTimer sourcesTimer, busyTimer;
        readonly HashSet<int> expandedFoldIds=new HashSet<int>();
        readonly List<DiffSourceOption> extraOptions=new List<DiffSourceOption>();
        readonly ControlTemplate quietTemplate, segmentTemplate, foldTemplate, rowItemTemplate, toRightTemplate, toLeftTemplate;
        string foldFormat;
        int chromeVersion;
        string emptyKey, noticeKey;
        bool emptyIsError, noticeIsError;
        ComboBox leftCombo, rightCombo;
        Button leftOpenButton, rightOpenButton, swapButton, refreshButton, pinButton;
        System.Windows.Shapes.Path pinBody;
        Button prevButton, nextButton, diffOnlyButton, ignoreSpaceButton, ignoreCaseButton, wordWrapButton, sideModeButton, unifiedModeButton;
        TextBlock leftRoleText, rightRoleText, counterText, busyText, noticeText, emptyText, detailLeftRole, detailRightRole, detailLeftNo, detailRightNo, detailLeftText, detailRightText, approxBadgeText, truncatedBadgeText, statusText, statusHint, leftDropText, rightDropText;
        Border approxBadge, truncatedBadge, detailPanel, detailLeftLine, detailRightLine, statRule, addStat, delStat, leftZone, rightZone, emptyDivider;
        Grid navGrid, statusGrid, bodyGrid, emptySplit, dropLayer, leftDropMark, rightDropMark;
        StackPanel navRight;
        CheckBox mineLeftBox;
        ColumnDefinition paneSpacer, emptySpacer, dropSpacer, emptyGutter, dropGutter, leftRoleCol, rightRoleCol, detailNoCol;
        ScrollViewer detailScroll, listScroll;
        System.Windows.Controls.Primitives.ScrollBar hScrollBar;
        readonly TranslateTransform hTransform=new TranslateTransform();
        double hOffset, maxLineWidth, sideNumberWidth=NumberWidth, unifiedNumberWidth=UnifiedNumberWidth, detailNumberWidth=DetailNumberWidth, viewTop, keepTop=-1;
        DiffListBox list;
        DiffOverview overview;
        DiffSourceOption leftOption, rightOption;
        sealed class PublishedComparison {
            internal int Generation;
            internal DiffSourceOption LeftOption,RightOption;
            internal DiffSnapshotData LeftSnapshot,RightSnapshot;
            internal DiffResult Result;
        }
        PublishedComparison published;
        bool publishedCopyLocked,applyPending,refreshAfterDiff,surroundingsChanged;
        int applyGeneration;
        DiffResult result;
        DiffOptions resultOptions;
        IList<DiffRow> displayRows, previewRows;
        bool previewTruncated;
        IList<DiffHunk> hunks;
        int[] hunkStartRow, hunkEndRow;
        Dictionary<int,int> hunkPosition=new Dictionary<int,int>();
        CancellationTokenSource diffCts;
        int currentHunk=-1, diffGeneration;
        bool unified, diffOnly, ignoreWhitespace, ignoreCase, wordWrap=true, updatingCombos, closed, canApplyLeft, canApplyRight, dragLeaving, statsVisible;
        bool ShowGutter {get{return canApplyLeft||canApplyRight;}}

        internal DiffWindow(MainWindow owner,IDiffHost host,DiffSourceOption initialLeft,DiffSourceOption initialRight){
            if(owner==null)throw new ArgumentNullException("owner");
            if(host==null)throw new ArgumentNullException("host");
            this.host=host;leftOption=initialLeft;rightOption=initialRight;PlaceMine();
            Rect ownerBounds;
            Rect workArea=owner.DiffWorkArea(out ownerBounds);
            Title=T("문서 비교");ShowInTaskbar=!Program.IsSelfTest;WindowStartupLocation=WindowStartupLocation.Manual;
            Width=Math.Min(1180,Math.Max(1,workArea.Width-48));Height=Math.Min(760,Math.Max(1,workArea.Height-48));
            MinWidth=Math.Min(640,Width);MinHeight=Math.Min(400,Height);
            double cx=ownerBounds.IsEmpty?workArea.Left+workArea.Width/2:ownerBounds.Left+ownerBounds.Width/2;
            double cy=ownerBounds.IsEmpty?workArea.Top+workArea.Height/2:ownerBounds.Top+ownerBounds.Height/2;
            Left=Math.Max(workArea.Left,Math.Min(workArea.Right-Width,cx-Width/2));
            Top=Math.Max(workArea.Top,Math.Min(workArea.Bottom-Height,cy-Height/2));
            Resources.MergedDictionaries.Add(owner.Resources);
            SetResourceReference(BackgroundProperty,"Paper");
            SetResourceReference(ForegroundProperty,"Ink");
            SetResourceReference(FontFamilyProperty,"ChromeFont");
            FontSize=Ui.LabelSize;
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(this,ClearTypeHint.Enabled);
            var tipStyle=new Style(typeof(ToolTip),TryFindResource(typeof(ToolTip)) as Style);
            tipStyle.Setters.Add(new Setter(Control.FontFamilyProperty,new DynamicResourceExtension("ChromeFont")));
            Resources[typeof(ToolTip)]=tipStyle;
            codeFont=ResolveCodeFont(host.EditorFontFamily);
            foldFormat=T("⋯ {0}줄 같음 (클릭하여 펼치기)");
            quietTemplate=BuildSurfaceTemplate(6);
            segmentTemplate=BuildSurfaceTemplate(4);
            foldTemplate=BuildFoldTemplate();
            rowItemTemplate=BuildRowItemTemplate();
            toRightTemplate=BuildGutterTemplate(ToRightGlyph);
            toLeftTemplate=BuildGutterTemplate(ToLeftGlyph);
            Content=BuildLayout();
            sourcesTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher) {Interval=TimeSpan.FromMilliseconds(DebounceMs)};
            sourcesTimer.Tick+=SourcesTimerTick;
            busyTimer=new DispatcherTimer(DispatcherPriority.Normal,Dispatcher) {Interval=TimeSpan.FromMilliseconds(BusyDelayMs)};
            busyTimer.Tick+=BusyTimerTick;
            host.SourcesChanged+=HostSourcesChanged;
            PreviewKeyDown+=WindowPreviewKeyDown;
            AllowDrop=true;DragEnter+=WindowDragOver;DragOver+=WindowDragOver;DragLeave+=WindowDragLeave;Drop+=WindowDrop;
            Deactivated+=delegate{ShowDropMarks(false,false);};
            RefreshSourceLists();
            UpdateNavState();
            Loaded+=delegate{StartDiff(false,false);list.Focus();};
        }

        internal DiffResult CurrentResult {get{return result;}}
        internal int CurrentHunkIndex {get{return currentHunk;}}
        internal void RefreshTheme(bool dark){
            if(closed)return;
            MainWindow.ApplyDiffTitleTheme(this,dark);
            Ui.SetIconTheme(dark,this);
        }
        internal void ReloadWithSelection(DiffSourceOption left,DiffSourceOption right){
            if(closed)return;
            var all=BuildAllOptions();
            leftOption=Rebase(all,leftOption);rightOption=Rebase(all,rightOption);
            var oldLeft=leftOption;var oldRight=rightOption;
            if(left!=null&&right!=null){leftOption=left;rightOption=right;}
            else if(left!=null){
                leftOption=left;
                if(!IsOtherDocument(rightOption,left))rightOption=IsOtherDocument(oldLeft,left)?oldLeft:PickPartner(all,left);
            }else if(right!=null){
                rightOption=right;
                if(!IsOtherDocument(leftOption,right))leftOption=IsOtherDocument(oldRight,right)?oldRight:PickPartner(all,right);
            }
            PlaceMine();
            bool changed=!SameSource(oldLeft,leftOption)||!SameSource(oldRight,rightOption)||left!=null&&left.IsClipboard||right!=null&&right.IsClipboard;
            RefreshSourceLists();
            if(changed)SourcesPicked();else StartDiff(true,false);
        }
        static bool IsMineBeside(DiffSourceOption mine,DiffSourceOption other){
            return mine!=null&&other!=null&&mine.IsTab&&
                (other.IsClipboard||string.Equals(SourceKind(other.Id),"saved",StringComparison.Ordinal)&&ReferenceEquals(mine.TabToken,other.TabToken));
        }
        bool PlaceMine(){
            bool onLeft=IsMineBeside(leftOption,rightOption);
            if(!onLeft&&!IsMineBeside(rightOption,leftOption)||onLeft==host.MineOnLeft)return false;
            var swap=leftOption;leftOption=rightOption;rightOption=swap;
            return true;
        }
        internal void RefreshMineSide(){
            if(closed)return;
            UpdateMineBox();
            if(PlaceMine()){RefreshSourceLists();SourcesPicked();}
        }
        void UpdateMineBox(){
            mineLeftBox.IsChecked=host.MineOnLeft;
            mineLeftBox.Visibility=IsMineBeside(leftOption,rightOption)||IsMineBeside(rightOption,leftOption)?Visibility.Visible:Visibility.Collapsed;
        }
        static bool IsOtherDocument(DiffSourceOption option,DiffSourceOption chosen){
            return option!=null&&!option.IsClipboard&&!option.IsSelection&&!SameSource(option,chosen);
        }
        static DiffSourceOption PickPartner(List<DiffSourceOption> all,DiffSourceOption chosen){
            if(all==null||chosen==null)return null;
            foreach(var option in all)if(option.IsTab&&!option.IsSelection&&!SameSource(option,chosen))return option;
            if(chosen.TabToken!=null)foreach(var option in all)if(!option.IsTab&&ReferenceEquals(option.TabToken,chosen.TabToken)&&!SameSource(option,chosen))return option;
            return null;
        }
        internal void RefreshChrome(bool languageChanged,bool fontChanged){
            if(closed)return;
            if(languageChanged){
                foldFormat=T("⋯ {0}줄 같음 (클릭하여 펼치기)");
                leftRoleText.Text=T("원본");rightRoleText.Text=T("비교");
                detailLeftRole.Text=T("원본");detailRightRole.Text=T("비교");
                leftOpenButton.ToolTip=T("열기…");AutomationProperties.SetName(leftOpenButton,T("왼쪽 파일 열기"));
                rightOpenButton.ToolTip=T("열기…");AutomationProperties.SetName(rightOpenButton,T("오른쪽 파일 열기"));
                SetTipAndName(swapButton,T("좌우 바꾸기"));
                AutomationProperties.SetName(leftCombo,T("왼쪽 문서"));
                AutomationProperties.SetName(rightCombo,T("오른쪽 문서"));
                AutomationProperties.SetName(list,T("문서 비교"));
                SetTipAndName(prevButton,T("이전 (Shift+F7)"));
                SetTipAndName(nextButton,T("다음 (F7)"));
                SetTipAndName(refreshButton,T("새로 고침 (F5)"));
                SetTipAndName(pinButton,T("항상 위"));
                approxBadgeText.Text=T("근사 비교");
                approxBadge.ToolTip=T("문서가 커서 일부 구간은 근사로 비교했습니다. 이 상태에서는 변경 복사를 쓸 수 없습니다.");
                truncatedBadgeText.Text=T("일부만 비교");
                truncatedBadge.ToolTip=T("문서가 너무 커서 앞부분만 비교했습니다.");
                busyText.Text=T("비교 중…");statusHint.Text=T("F7 다음 · Shift+F7 이전");
                mineLeftBox.Content=T("작성본 왼쪽 표시");mineLeftBox.ToolTip=T("클립보드나 저장본과 비교할 때 적용됩니다.");
                leftDropText.Text=T("원본에 열기");rightDropText.Text=T("비교에 열기");
                diffOnlyButton.Content=T("차이만 보기");diffOnlyButton.ToolTip=T("같은 구간은 접고 바뀐 부분과 앞뒤 3줄만 봅니다.");
                ignoreSpaceButton.Content=T("공백 무시");ignoreSpaceButton.ToolTip=T("줄 앞뒤 공백과 연속 띄어쓰기·탭 차이는 무시합니다.");
                ignoreCaseButton.Content=T("대소문자 무시");ignoreCaseButton.ToolTip=T("영어 대문자·소문자 차이를 무시하고 비교합니다.");
                wordWrapButton.Content=T("자동 줄바꿈");wordWrapButton.ToolTip=T("긴 줄을 창 너비에 맞춰 자동으로 줄바꿈합니다. 끄면 가로 스크롤로 봅니다.");
                string sideCap=T("좌우"),uniCap=T("통합");
                sideModeButton.Content=sideCap;sideModeButton.ToolTip=T("두 문서를 나란히 비교합니다.");MeasureSegment(sideModeButton,sideCap);
                unifiedModeButton.Content=uniCap;unifiedModeButton.ToolTip=T("두 문서의 차이를 한 화면에 위아래로 모아 봅니다.");MeasureSegment(unifiedModeButton,uniCap);
                RefreshSourceLists();UpdateSummary();UpdateNavState();UpdateTitle();UpdateNavWrap();
                if(emptyText.Visibility==Visibility.Visible&&!string.IsNullOrEmpty(emptyKey))emptyText.Text=T(emptyKey);
                if(emptySplit.Visibility==Visibility.Visible)RefreshDropZones();
                if(!string.IsNullOrEmpty(noticeKey))noticeText.Text=T(noticeKey);
            }
            if(fontChanged){
                KeepTop();
                codeFont=ResolveCodeFont(host.EditorFontFamily);
                detailLeftNo.FontFamily=codeFont;detailRightNo.FontFamily=codeFont;
                detailLeftText.FontFamily=codeFont;detailRightText.FontFamily=codeFont;
                UpdateNumberWidths();
                if(!wordWrap)RecalcHorizontalExtent();
            }
            if(languageChanged||fontChanged){
                chromeVersion++;
                var panel=FindDescendant<VirtualizingStackPanel>(list);
                if(panel!=null)foreach(UIElement child in panel.Children){
                    var item=child as DiffRowItem;
                    if(item!=null)item.SyncChrome();
                }
            }
        }
        static void SetTipAndName(FrameworkElement element,string text){
            element.ToolTip=text;AutomationProperties.SetName(element,text);
        }
        internal void SetAlwaysOnTop(bool on){
            Topmost=on;SetActive(pinButton,on);
            if(pinBody!=null){
                if(on)pinBody.SetBinding(System.Windows.Shapes.Shape.FillProperty,new Binding("Stroke"){Source=pinBody});
                else pinBody.Fill=Brushes.Transparent;
            }
        }
        internal void ToggleUnified(bool on){
            SetSegment(sideModeButton,!on);SetSegment(unifiedModeButton,on);
            if(unified==on)return;
            unified=on;
            UpdateSplitBackdrop();
            if(result==null&&previewRows==null)return;
            int keep=currentHunk;RebindRows(-1,-1);RestoreHunk(keep);
        }
        internal string T(string key){var text=host.Translate(key);return string.IsNullOrEmpty(text)?key:text;}

        static FontFamily ResolveCodeFont(string family){
            if(string.IsNullOrWhiteSpace(family))return new FontFamily(DefaultCodeFont);
            try{return new FontFamily(family);}catch(ArgumentException){return new FontFamily(DefaultCodeFont);}
        }

        FrameworkElement BuildLayout(){
            var root=new DockPanel();
            var toolbar=BuildToolbar();DockPanel.SetDock(toolbar,Dock.Top);root.Children.Add(toolbar);
            var paneHeader=BuildPaneHeader();DockPanel.SetDock(paneHeader,Dock.Top);root.Children.Add(paneHeader);
            var statusStrip=BuildStatusStrip();DockPanel.SetDock(statusStrip,Dock.Bottom);root.Children.Add(statusStrip);
            detailPanel=BuildDetailPanel();DockPanel.SetDock(detailPanel,Dock.Bottom);root.Children.Add(detailPanel);
            root.Children.Add(BuildBody());
            return root;
        }
        static Border Bar(FrameworkElement child,double minHeight,Thickness padding,string background,Thickness border){
            var bar=new Border {Child=child,MinHeight=minHeight,Padding=padding,BorderThickness=border};
            bar.SetResourceReference(Border.BackgroundProperty,background);
            bar.SetResourceReference(Border.BorderBrushProperty,"Line");
            return bar;
        }
        static void AddColumn(Grid grid,double width){
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=width>0?new GridLength(width):new GridLength(1,GridUnitType.Star)});
        }
        static void AddAutoColumn(Grid grid){grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});}
        static void Place(Grid grid,UIElement element,int column){Grid.SetColumn(element,column);grid.Children.Add(element);}

        Border BuildPaneHeader(){
            var grid=new Grid {VerticalAlignment=VerticalAlignment.Center};
            AddColumn(grid,0);AddColumn(grid,GutterWidth);AddColumn(grid,0);
            paneSpacer=new ColumnDefinition {Width=new GridLength(OverviewWidth+SystemParameters.VerticalScrollBarWidth)};grid.ColumnDefinitions.Add(paneSpacer);
            var leftGroup=BuildSourceGroup(true,out leftRoleText,out leftCombo,out leftOpenButton,out leftRoleCol);leftGroup.Margin=new Thickness(0,4,6,4);Place(grid,leftGroup,0);
            swapButton=IconButton(SwapGlyph,T("좌우 바꾸기"),SwapSides,new Thickness(0));swapButton.HorizontalAlignment=HorizontalAlignment.Center;Place(grid,swapButton,1);
            var rightGroup=BuildSourceGroup(false,out rightRoleText,out rightCombo,out rightOpenButton,out rightRoleCol);rightGroup.Margin=new Thickness(0,4,10,4);
            Grid.SetColumnSpan(rightGroup,2);Place(grid,rightGroup,2);
            return Bar(grid,BarHeight,new Thickness(0),"Paper",new Thickness(0,0,0,1));
        }
        void AlignPaneHeader(){
            var view=EnsureScroll();
            if(view==null||view.Template==null)return;
            var bar=view.Template.FindName("PART_VerticalScrollBar",view) as System.Windows.Controls.Primitives.ScrollBar;
            if(bar==null||bar.ActualWidth<=0)return;
            double width=bar.ActualWidth;
            if(paneSpacer.Width.Value!=OverviewWidth+width)paneSpacer.Width=new GridLength(OverviewWidth+width);
            if(emptySpacer.Width.Value!=width){emptySpacer.Width=new GridLength(width);dropSpacer.Width=new GridLength(width);}
        }
        Grid BuildSourceGroup(bool left,out TextBlock role,out ComboBox combo,out Button open,out ColumnDefinition roleCol){
            var grid=new Grid();
            roleCol=new ColumnDefinition {Width=GridLength.Auto,MinWidth=left?sideNumberWidth:Math.Max(0,sideNumberWidth-16)};
            grid.ColumnDefinitions.Add(roleCol);AddColumn(grid,0);AddAutoColumn(grid);
            role=Caption(CaptionSize,"Muted",new Thickness(0,0,8,0));role.HorizontalAlignment=HorizontalAlignment.Right;role.Text=left?T("원본"):T("비교");Place(grid,role,0);
            combo=NewSourceCombo(left);Place(grid,combo,1);
            open=IconButton(Ui.Icon("open"),T("열기…"),delegate{PickFile(left);},new Thickness(4,0,0,0));
            AutomationProperties.SetName(open,left?T("왼쪽 파일 열기"):T("오른쪽 파일 열기"));
            Place(grid,open,2);
            return grid;
        }
        ComboBox NewSourceCombo(bool left){
            var combo=new ComboBox {Height=ControlHeight,MinWidth=130,FontSize=Ui.LabelSize,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(combo,left?T("왼쪽 문서"):T("오른쪽 문서"));
            combo.SelectionChanged+=delegate{ComboPicked(left);};
            return combo;
        }

        Border BuildToolbar(){
            var left=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,ClipToBounds=true};
            prevButton=IconButton(UpGlyph,T("이전 (Shift+F7)"),delegate{MoveHunk(-1);},new Thickness(0));left.Children.Add(prevButton);
            nextButton=IconButton(DownGlyph,T("다음 (F7)"),delegate{MoveHunk(1);},new Thickness(2,0,0,0));left.Children.Add(nextButton);
            counterText=Caption(Ui.LabelSize,"Ink",new Thickness(6,0,0,2));left.Children.Add(counterText);
            approxBadge=Badge(T("근사 비교"),T("문서가 커서 일부 구간은 근사로 비교했습니다. 이 상태에서는 변경 복사를 쓸 수 없습니다."),out approxBadgeText);left.Children.Add(approxBadge);
            truncatedBadge=Badge(T("일부만 비교"),T("문서가 너무 커서 앞부분만 비교했습니다."),out truncatedBadgeText);left.Children.Add(truncatedBadge);
            statRule=VerticalRule(14,new Thickness(10,0,10,0));statRule.Visibility=Visibility.Collapsed;left.Children.Add(statRule);
            delStat=StatPill("DiffDelBg","DiffStatDel");left.Children.Add(delStat);
            addStat=StatPill("DiffAddBg","DiffStatAdd");left.Children.Add(addStat);
            busyText=Caption(CaptionSize,"Muted",new Thickness(10,0,0,0));busyText.Text=T("비교 중…");busyText.Visibility=Visibility.Collapsed;left.Children.Add(busyText);
            navRight=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(NavGap,0,0,0)};
            diffOnlyButton=OptionToggle(T("차이만 보기"),ToggleDiffOnly,new Thickness(0));diffOnlyButton.ToolTip=T("같은 구간은 접고 바뀐 부분과 앞뒤 3줄만 봅니다.");navRight.Children.Add(diffOnlyButton);
            ignoreSpaceButton=OptionToggle(T("공백 무시"),ToggleIgnoreWhitespace,new Thickness(ItemGap,0,0,0));ignoreSpaceButton.ToolTip=T("줄 앞뒤 공백과 연속 띄어쓰기·탭 차이는 무시합니다.");navRight.Children.Add(ignoreSpaceButton);
            ignoreCaseButton=OptionToggle(T("대소문자 무시"),ToggleIgnoreCase,new Thickness(ItemGap,0,0,0));ignoreCaseButton.ToolTip=T("영어 대문자·소문자 차이를 무시하고 비교합니다.");navRight.Children.Add(ignoreCaseButton);
            wordWrapButton=OptionToggle(T("자동 줄바꿈"),ToggleWordWrap,new Thickness(ItemGap,0,0,0));wordWrapButton.ToolTip=T("긴 줄을 창 너비에 맞춰 자동으로 줄바꿈합니다. 끄면 가로 스크롤로 봅니다.");SetActive(wordWrapButton,true);navRight.Children.Add(wordWrapButton);
            navRight.Children.Add(VerticalRule(16,new Thickness(6,0,6,0)));
            navRight.Children.Add(BuildModeSegment());
            refreshButton=IconButton(RefreshGlyph,T("새로 고침 (F5)"),RefreshAll,new Thickness(ItemGap,0,0,0));navRight.Children.Add(refreshButton);
            pinButton=IconButton(Ui.PinIcon(Ui.TopIconScale,out pinBody),T("항상 위"),delegate{SetAlwaysOnTop(!Topmost);},new Thickness(ItemGap,0,0,0));navRight.Children.Add(pinButton);
            SetAlwaysOnTop(false);
            navGrid=new Grid();
            AddColumn(navGrid,0);AddAutoColumn(navGrid);
            navGrid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            navGrid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            Place(navGrid,left,0);Place(navGrid,navRight,1);
            navGrid.SizeChanged+=delegate{UpdateNavWrap();};
            navRight.SizeChanged+=delegate{UpdateNavWrap();};

            noticeText=new TextBlock {FontSize=CaptionSize,Margin=new Thickness(0,4,0,0),VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
            noticeText.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            var barContent=new StackPanel {Orientation=Orientation.Vertical};
            barContent.Children.Add(navGrid);barContent.Children.Add(noticeText);
            return Bar(barContent,BarHeight,new Thickness(10,5,10,5),"Ribbon",new Thickness(0,0,0,1));
        }
        Border BuildStatusStrip(){
            statusGrid=new Grid {VerticalAlignment=VerticalAlignment.Center};
            AddAutoColumn(statusGrid);AddColumn(statusGrid,0);AddAutoColumn(statusGrid);
            mineLeftBox=new CheckBox {Content=T("작성본 왼쪽 표시"),ToolTip=T("클립보드나 저장본과 비교할 때 적용됩니다."),FontSize=CaptionSize,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,NavGap,0)};
            UpdateMineBox();
            mineLeftBox.Checked+=delegate{host.MineOnLeft=true;};
            mineLeftBox.Unchecked+=delegate{host.MineOnLeft=false;};
            mineLeftBox.SizeChanged+=delegate{UpdateStatusHint();};
            Place(statusGrid,mineLeftBox,0);
            statusText=Caption(CaptionSize,"Muted",new Thickness(0));statusText.TextTrimming=TextTrimming.CharacterEllipsis;Place(statusGrid,statusText,1);
            statusHint=Caption(CaptionSize,"Muted",new Thickness(NavGap,0,0,0));statusHint.Text=T("F7 다음 · Shift+F7 이전");statusHint.Visibility=Visibility.Collapsed;Place(statusGrid,statusHint,2);
            statusGrid.SizeChanged+=delegate{UpdateStatusHint();};
            return Bar(statusGrid,StatusHeight,new Thickness(12,2,12,2),"Ribbon",new Thickness(0,1,0,0));
        }
        void UpdateStatusHint(){
            if(closed||statusGrid==null)return;
            double width=statusGrid.ActualWidth-mineLeftBox.DesiredSize.Width;
            bool show=hunks!=null&&hunks.Count>0&&width>0&&
                TextWidth(statusText.Text,CaptionSize,FontWeights.Normal)+NavGap+TextWidth(statusHint.Text,CaptionSize,FontWeights.Normal)<=width;
            statusHint.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        }
        void UpdateNavWrap(){
            if(closed||navGrid==null)return;
            double width=navGrid.ActualWidth;
            if(width<=0)return;
            double right=navRight.DesiredSize.Width-navRight.Margin.Left-navRight.Margin.Right;
            bool wrap=width<NavLeftReserve()+NavGap+right;
            if(wrap!=(Grid.GetRow(navRight)==1)){
                Grid.SetRow(navRight,wrap?1:0);Grid.SetColumn(navRight,wrap?0:1);
                navRight.HorizontalAlignment=wrap?HorizontalAlignment.Left:HorizontalAlignment.Right;
                navRight.Margin=wrap?new Thickness(0,ItemGap,0,0):new Thickness(NavGap,0,0,0);
            }
            UpdateStats();
        }
        double NavLeftReserve(){
            double counter=Math.Max(
                TextWidth(string.Format(CultureInfo.InvariantCulture,"{0} / {1}",ReserveCount,ReserveCount),Ui.LabelSize,FontWeights.Normal),
                Math.Max(TextWidth(T("차이 없음"),Ui.LabelSize,FontWeights.Normal),
                    TextWidth(string.Format(CultureInfo.CurrentCulture,T("차이 {0}개"),ReserveCount),Ui.LabelSize,FontWeights.Normal)));
            double total=Outer(prevButton,prevButton.Width)+Outer(nextButton,nextButton.Width)+Outer(counterText,counter);
            if(approxBadge!=null&&approxBadge.Visibility==Visibility.Visible)total+=Outer(approxBadge,TextWidth(approxBadgeText.Text,CaptionSize,FontWeights.Normal)+14);
            if(truncatedBadge!=null&&truncatedBadge.Visibility==Visibility.Visible)total+=Outer(truncatedBadge,TextWidth(truncatedBadgeText.Text,CaptionSize,FontWeights.Normal)+14);
            return total;
        }
        static double Outer(FrameworkElement element,double width){return width+element.Margin.Left+element.Margin.Right;}
        static Border VerticalRule(double height,Thickness margin){
            var rule=new Border {Width=1,Height=height,Margin=margin,VerticalAlignment=VerticalAlignment.Center};
            rule.SetResourceReference(Border.BackgroundProperty,"Line");
            return rule;
        }
        FrameworkElement BuildModeSegment(){
            var panel=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            sideModeButton=SegmentButton(T("좌우"),delegate{ToggleUnified(false);});sideModeButton.ToolTip=T("두 문서를 나란히 비교합니다.");panel.Children.Add(sideModeButton);
            unifiedModeButton=SegmentButton(T("통합"),delegate{ToggleUnified(true);});unifiedModeButton.ToolTip=T("두 문서의 차이를 한 화면에 위아래로 모아 봅니다.");panel.Children.Add(unifiedModeButton);
            SetSegment(sideModeButton,true);SetSegment(unifiedModeButton,false);
            var frame=new Border {Child=panel,Height=ControlHeight,CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),Padding=new Thickness(SegmentInset),VerticalAlignment=VerticalAlignment.Center};
            frame.SetResourceReference(Border.BorderBrushProperty,"Line");
            frame.SetResourceReference(Border.BackgroundProperty,"Paper");
            return frame;
        }

        FrameworkElement BuildBody(){
            var outer=new Grid();
            outer.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
            outer.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            var grid=bodyGrid=new Grid();
            grid.SetResourceReference(Panel.BackgroundProperty,"Paper");
            AddColumn(grid,0);AddColumn(grid,OverviewWidth);
            emptySplit=SplitGrid(out emptyGutter,out emptySpacer);emptySplit.IsHitTestVisible=false;
            leftZone=new Border();Place(emptySplit,leftZone,0);
            emptyDivider=new Border {BorderThickness=new Thickness(1,0,0,0)};
            emptyDivider.SetResourceReference(Border.BorderBrushProperty,"Line");Place(emptySplit,emptyDivider,1);
            rightZone=new Border();Place(emptySplit,rightZone,2);
            grid.Children.Add(emptySplit);
            list=new DiffListBox(this) {Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),FocusVisualStyle=null,SelectionMode=SelectionMode.Single,HorizontalContentAlignment=HorizontalAlignment.Stretch,IsTextSearchEnabled=false};
            list.SetResourceReference(Control.ForegroundProperty,"Ink");
            ScrollViewer.SetCanContentScroll(list,true);
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Visible);
            VirtualizingPanel.SetIsVirtualizing(list,true);
            VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
            AutomationProperties.SetName(list,T("문서 비교"));
            list.SelectionChanged+=ListSelectionChanged;
            list.PreviewMouseWheel+=ListPreviewMouseWheel;
            list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(ListScrollChanged));
            list.Loaded+=delegate{EnsureScroll();AlignPaneHeader();UpdateHorizontalScrollBar();};
            list.SizeChanged+=delegate(object sender,SizeChangedEventArgs e){if(e.WidthChanged&&wordWrap)KeepTop();};
            grid.Children.Add(list);
            emptyText=new TextBlock {FontSize=CaptionSize,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(24),IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            emptyText.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            grid.Children.Add(emptyText);
            dropLayer=SplitGrid(out dropGutter,out dropSpacer);dropLayer.IsHitTestVisible=false;dropLayer.Visibility=Visibility.Collapsed;
            leftDropMark=DropMark(T("원본에 열기"),out leftDropText);Place(dropLayer,leftDropMark,0);
            rightDropMark=DropMark(T("비교에 열기"),out rightDropText);Place(dropLayer,rightDropMark,2);
            grid.Children.Add(dropLayer);
            overview=new DiffOverview();overview.Jumped=JumpToFraction;
            var strip=new Border {Child=overview,BorderThickness=new Thickness(1,0,0,0)};
            strip.SetResourceReference(Border.BorderBrushProperty,"Line");
            strip.SetResourceReference(Border.BackgroundProperty,"Paper");
            Place(grid,strip,1);
            outer.Children.Add(grid);
            hScrollBar=new System.Windows.Controls.Primitives.ScrollBar {Orientation=Orientation.Horizontal,Minimum=0,Maximum=0,SmallChange=24,LargeChange=120,Visibility=Visibility.Collapsed,Focusable=false};
            hScrollBar.ValueChanged+=delegate{if(!closed)SetHorizontalOffset(hScrollBar.Value,false);};
            Grid.SetRow(hScrollBar,1);
            outer.Children.Add(hScrollBar);
            bodyGrid.SizeChanged+=delegate{UpdateHorizontalScrollBar();};
            return outer;
        }
        void UpdateSplitBackdrop(){
            if(emptySplit==null)return;
            bool show=!unified&&emptyText.Visibility!=Visibility.Visible;
            emptySplit.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        }
        static Grid SplitGrid(out ColumnDefinition gutter,out ColumnDefinition spacer){
            var grid=new Grid();
            AddColumn(grid,0);
            gutter=new ColumnDefinition {Width=new GridLength(1)};grid.ColumnDefinitions.Add(gutter);
            AddColumn(grid,0);
            spacer=new ColumnDefinition {Width=new GridLength(SystemParameters.VerticalScrollBarWidth)};grid.ColumnDefinitions.Add(spacer);
            return grid;
        }
        void UpdateGutterWidth(){
            if(emptyGutter==null)return;
            bool show=ShowGutter;
            double width=show?GutterWidth:1;
            if(emptyGutter.Width.Value!=width){emptyGutter.Width=new GridLength(width);dropGutter.Width=new GridLength(width);if(wordWrap)KeepTop();}
            emptyDivider.BorderThickness=show?new Thickness(1,0,1,0):new Thickness(1,0,0,0);
            if(rightRoleCol!=null)rightRoleCol.MinWidth=show?sideNumberWidth:Math.Max(0,sideNumberWidth-16);
            var panel=FindDescendant<VirtualizingStackPanel>(list);
            if(panel!=null)foreach(UIElement child in panel.Children){
                var item=child as DiffRowItem;
                if(item!=null)item.SyncGutter();
            }
            UpdateHorizontalScrollBar();
        }
        int MaxLineCount(){
            if(result!=null)return Math.Max(result.LeftTotalLines,result.RightTotalLines);
            return previewRows!=null?previewRows.Count:0;
        }
        double MeasureNumberTextWidth(int digits,FontWeight weight){
            if(digits<=0)return 0;
            double dpi=1.0;
            try{var scale=VisualTreeHelper.GetDpi(this);if(scale.PixelsPerDip>0)dpi=scale.PixelsPerDip;}catch(InvalidOperationException){}
            var formatted=new FormattedText(new string('8',digits),CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                new Typeface(codeFont,FontStyles.Normal,weight,FontStretches.Normal),CaptionSize,Foreground??Brushes.Transparent,null,TextFormattingMode.Display,dpi);
            return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
        }
        void UpdateNumberWidths(){
            int maxLines=MaxLineCount();
            int digits=maxLines>0?maxLines.ToString(CultureInfo.InvariantCulture).Length:0;
            double boldW=MeasureNumberTextWidth(digits,FontWeights.Bold);
            double normalW=MeasureNumberTextWidth(digits,FontWeights.Normal);
            double nextSide=Math.Max(NumberWidth,boldW+14);
            double nextUnified=Math.Max(UnifiedNumberWidth,boldW+14);
            double nextDetail=Math.Max(DetailNumberWidth,normalW+10);
            bool changed=sideNumberWidth!=nextSide||unifiedNumberWidth!=nextUnified||detailNumberWidth!=nextDetail;
            sideNumberWidth=nextSide;unifiedNumberWidth=nextUnified;detailNumberWidth=nextDetail;
            if(leftRoleCol!=null)leftRoleCol.MinWidth=sideNumberWidth;
            if(rightRoleCol!=null)rightRoleCol.MinWidth=ShowGutter?sideNumberWidth:Math.Max(0,sideNumberWidth-16);
            if(detailNoCol!=null&&detailNoCol.Width.Value!=detailNumberWidth)detailNoCol.Width=new GridLength(detailNumberWidth);
            if(!changed)return;
            var panel=FindDescendant<VirtualizingStackPanel>(list);
            if(panel!=null)foreach(UIElement child in panel.Children){
                var item=child as DiffRowItem;
                if(item!=null)item.SyncNumberWidths();
            }
            UpdateHorizontalScrollBar();
        }
        static Grid DropMark(string caption,out TextBlock label){
            var tint=new Border {CornerRadius=new CornerRadius(6),Opacity=0.35};
            tint.SetResourceReference(Border.BackgroundProperty,"OutlineCurrent");
            var frame=new Border {CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1.5)};
            frame.SetResourceReference(Border.BorderBrushProperty,"Accent");
            label=new TextBlock {Text=caption,FontSize=Ui.LabelSize,FontWeight=FontWeights.Bold,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap};
            label.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
            var pill=new Border {Child=label,CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),Padding=new Thickness(16,8,16,8),Margin=new Thickness(16),
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            pill.SetResourceReference(Border.BackgroundProperty,"Paper");
            pill.SetResourceReference(Border.BorderBrushProperty,"Accent");
            var mark=new Grid {Margin=new Thickness(8),Visibility=Visibility.Collapsed};
            mark.Children.Add(tint);mark.Children.Add(frame);mark.Children.Add(pill);
            return mark;
        }
        void RefreshDropZones(){
            leftZone.Child=null;
            rightZone.Child=null;
        }
        void ShowDropMarks(bool left,bool right){
            if(dropLayer==null)return;
            leftDropMark.Visibility=left?Visibility.Visible:Visibility.Collapsed;
            rightDropMark.Visibility=right?Visibility.Visible:Visibility.Collapsed;
            dropLayer.Visibility=left||right?Visibility.Visible:Visibility.Collapsed;
        }
        static Border StatPill(string background,string ink){
            var text=new TextBlock {FontSize=Ui.LabelSize,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,0)};
            text.SetResourceReference(TextBlock.ForegroundProperty,ink);
            var pill=new Border {Child=text,Height=ToggleHeight,Padding=new Thickness(8,0,8,0),BorderThickness=new Thickness(1),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
            pill.SetResourceReference(Border.BackgroundProperty,background);
            pill.SetResourceReference(Border.BorderBrushProperty,"Line");
            return pill;
        }
        void UpdateStats(){
            bool any=result!=null&&hunks!=null&&hunks.Count>0;
            int add=any?result.AddedLines+result.ModifiedLines:0,del=any?result.DeletedLines+result.ModifiedLines:0;
            double needed=0;
            Border first=null,last=null;
            SetStat(delStat,del,T("삭제 {0}"),T("삭제 1줄"),T("삭제 {0}줄"),ref first,ref last,ref needed);
            SetStat(addStat,add,T("추가 {0}"),T("추가 1줄"),T("추가 {0}줄"),ref first,ref last,ref needed);
            bool show=first!=null;
            if(show){
                foreach(var pill in new[]{delStat,addStat}){
                    if(pill.Visibility!=Visibility.Visible)continue;
                    double l=pill==first?6:0,r=pill==last?6:0;
                    pill.CornerRadius=new CornerRadius(l,r,r,l);
                    pill.BorderThickness=new Thickness(pill==first?1:0,1,1,1);
                }
                if(navGrid!=null&&navGrid.ActualWidth>0){
                    bool wrapped=Grid.GetRow(navRight)==1;
                    double right=navRight.DesiredSize.Width-navRight.Margin.Left-navRight.Margin.Right;
                    double avail=wrapped?navGrid.ActualWidth:navGrid.ActualWidth-right-NavGap;
                    double used=Outer(prevButton,prevButton.Width)+Outer(nextButton,nextButton.Width)+Outer(counterText,TextWidth(counterText.Text??"",Ui.LabelSize,FontWeights.Normal));
                    if(approxBadge.Visibility==Visibility.Visible)used+=Outer(approxBadge,TextWidth(approxBadgeText.Text,CaptionSize,FontWeights.Normal)+14);
                    if(truncatedBadge.Visibility==Visibility.Visible)used+=Outer(truncatedBadge,TextWidth(truncatedBadgeText.Text,CaptionSize,FontWeights.Normal)+14);
                    used=Math.Max(used,NavLeftReserve());
                    if(used+Outer(statRule,statRule.Width)+needed+4>avail){
                        show=false;
                        addStat.Visibility=Visibility.Collapsed;delStat.Visibility=Visibility.Collapsed;
                    }
                }
            }
            statRule.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            statsVisible=show;
            if(statusText!=null){statusText.Text=StatusSummary();UpdateStatusHint();}
        }
        void SetStat(Border pill,int lines,string format,string one,string many,ref Border first,ref Border last,ref double needed){
            if(lines<=0){pill.Visibility=Visibility.Collapsed;return;}
            var text=(TextBlock)pill.Child;
            string caption=string.Format(CultureInfo.CurrentCulture,format,lines);
            text.Text=caption;
            pill.ToolTip=lines==1?one:string.Format(CultureInfo.CurrentCulture,many,lines);
            pill.Margin=new Thickness(0);
            pill.Visibility=Visibility.Visible;
            if(first==null)first=pill;
            last=pill;
            needed+=TextWidth(caption,Ui.LabelSize,FontWeights.Bold)+pill.Padding.Left+pill.Padding.Right;
        }

        Border BuildDetailPanel(){
            var outer=new Grid();
            AddAutoColumn(outer);detailNoCol=new ColumnDefinition {Width=new GridLength(detailNumberWidth)};outer.ColumnDefinitions.Add(detailNoCol);AddColumn(outer,0);
            var labels=new StackPanel {Orientation=Orientation.Vertical,VerticalAlignment=VerticalAlignment.Top};
            var leftLabelRow=new Grid {Height=24};
            detailLeftRole=Caption(CaptionSize,"Muted",new Thickness(0,0,6,1));detailLeftRole.Text=T("원본");leftLabelRow.Children.Add(detailLeftRole);
            var rightLabelRow=new Grid {Height=24,Margin=new Thickness(0,4,0,0)};
            detailRightRole=Caption(CaptionSize,"Muted",new Thickness(0,0,6,1));detailRightRole.Text=T("비교");rightLabelRow.Children.Add(detailRightRole);
            labels.Children.Add(leftLabelRow);labels.Children.Add(rightLabelRow);
            Place(outer,labels,0);

            var numbers=new StackPanel {Orientation=Orientation.Vertical,VerticalAlignment=VerticalAlignment.Top};
            var leftNoRow=new Grid {Height=24};
            detailLeftNo=NumberText();detailLeftNo.VerticalAlignment=VerticalAlignment.Center;detailLeftNo.Margin=new Thickness(0,0,8,1);leftNoRow.Children.Add(detailLeftNo);
            var rightNoRow=new Grid {Height=24,Margin=new Thickness(0,4,0,0)};
            detailRightNo=NumberText();detailRightNo.VerticalAlignment=VerticalAlignment.Center;detailRightNo.Margin=new Thickness(0,0,8,1);rightNoRow.Children.Add(detailRightNo);
            numbers.Children.Add(leftNoRow);numbers.Children.Add(rightNoRow);
            Place(outer,numbers,1);

            var lines=new StackPanel {Orientation=Orientation.Vertical,VerticalAlignment=VerticalAlignment.Top};
            detailLeftText=DetailText(out detailLeftLine,"Paper",new Thickness(0));
            detailRightText=DetailText(out detailRightLine,"Paper",new Thickness(0,4,0,0));
            lines.Children.Add(detailLeftLine);lines.Children.Add(detailRightLine);
            detailScroll=new ScrollViewer {Content=lines,Height=68,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false};
            lines.SetBinding(FrameworkElement.MinWidthProperty,new Binding("ViewportWidth") {Source=detailScroll});
            Place(outer,detailScroll,2);
            var panel=new Border {Child=outer,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(12,8,12,2)};
            panel.SetResourceReference(Border.BorderBrushProperty,"Line");
            panel.SetResourceReference(Border.BackgroundProperty,"Ribbon");
            return panel;
        }
        TextBlock DetailText(out Border line,string background,Thickness margin){
            var text=new TextBlock {FontFamily=codeFont,FontSize=TextSize,TextWrapping=TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center};
            line=new Border {Child=text,Height=24,CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(1),Padding=new Thickness(6,0,6,0),Margin=margin,HorizontalAlignment=HorizontalAlignment.Stretch};
            line.SetResourceReference(Border.BorderBrushProperty,"Line");
            line.SetResourceReference(Border.BackgroundProperty,background);
            return text;
        }

        const string XamlNs=" xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";
        static ControlTemplate ParseTemplate(string xaml){return (ControlTemplate)XamlReader.Parse(xaml);}
        static string Invariant(double value){return value.ToString("0.###",CultureInfo.InvariantCulture);}
        static ControlTemplate BuildSurfaceTemplate(double radius){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='"+Invariant(radius)+@"' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' Padding='{TemplateBinding Padding}'>
  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='False'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
  <Trigger Property='Tag' Value='Active'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildFoldTemplate(){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='4' Background='{DynamicResource DiffFoldBg}' Padding='{TemplateBinding Padding}'>
  <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center' RecognizesAccessKey='False'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildGutterTemplate(string glyph){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='4' Background='Transparent'>
  <Path x:Name='Glyph' Data='"+glyph+@"' Width='12' Height='12' Stroke='{DynamicResource Muted}' StrokeThickness='"+Invariant(Ui.IconLine)+@"' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' HorizontalAlignment='Center' VerticalAlignment='Center' SnapsToDevicePixels='False'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildRowItemTemplate(){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='ListBoxItem'><Border Background='Transparent'><ContentPresenter/></Border></ControlTemplate>");
        }

        static FrameworkElement Glyph(string data){
            var path=new System.Windows.Shapes.Path {Data=Geometry.Parse(data),Width=16,Height=16,StrokeThickness=Ui.IconLine,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                StrokeLineJoin=PenLineJoin.Round,SnapsToDevicePixels=false,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new Binding("Foreground") {RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(Button),1)});
            return path;
        }
        Button NewButton(ControlTemplate template,Thickness margin,Action action){
            var button=new Button {Template=template,Margin=margin,FocusVisualStyle=null,Cursor=Cursors.Hand,FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal,
                BorderThickness=new Thickness(1),VerticalAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
            button.SetResourceReference(Control.ForegroundProperty,"Ink");
            if(action!=null)button.Click+=delegate{action();};
            return button;
        }
        Button IconButton(string glyph,string tip,Action action,Thickness margin){return IconButton(Glyph(glyph),tip,action,margin);}
        Button IconButton(FrameworkElement content,string tip,Action action,Thickness margin){
            var button=NewButton(quietTemplate,margin,action);
            button.Width=ControlHeight;button.Height=ControlHeight;button.Padding=new Thickness(0);button.Content=content;button.ToolTip=tip;
            AutomationProperties.SetName(button,tip);
            return button;
        }
        Button OptionToggle(string caption,Action action,Thickness margin){
            var button=NewButton(quietTemplate,margin,action);
            button.Height=ControlHeight;button.Padding=new Thickness(10,0,10,0);button.Content=caption;
            return button;
        }
        Button SegmentButton(string caption,Action action){
            var button=NewButton(segmentTemplate,new Thickness(0),action);
            button.Height=ToggleHeight;button.Padding=new Thickness(10,0,10,0);button.Content=caption;
            MeasureSegment(button,caption);
            return button;
        }
        void MeasureSegment(Button button,string caption){
            button.Width=TextWidth(caption,Ui.LabelSize,FontWeights.Bold)+button.Padding.Left+button.Padding.Right+2;
        }
        double TextWidth(string text,double size,FontWeight weight){
            var font=TryFindResource("ChromeFont") as FontFamily??Ui.LabelFamily;
            double dpi=1.0;
            try{var scale=VisualTreeHelper.GetDpi(this);if(scale.PixelsPerDip>0)dpi=scale.PixelsPerDip;}catch(InvalidOperationException){}
            var formatted=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface(font,FontStyles.Normal,weight,FontStretches.Normal),
                size,Foreground??Brushes.Transparent,null,TextFormattingMode.Display,dpi);
            return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
        }
        static void SetActive(Button button,bool on){button.Tag=on?"Active":null;}
        static void SetSegment(Button button,bool on){SetActive(button,on);button.FontWeight=on?FontWeights.Bold:FontWeights.Normal;}
        static TextBlock Caption(double size,string brush,Thickness margin){
            var text=new TextBlock {FontSize=size,Margin=margin,VerticalAlignment=VerticalAlignment.Center};
            text.SetResourceReference(TextBlock.ForegroundProperty,brush);
            return text;
        }
        static Border Badge(string caption,string tip,out TextBlock label){
            label=Caption(CaptionSize,"Muted",new Thickness(0));label.Text=caption;
            var badge=new Border {Child=label,CornerRadius=new CornerRadius(3),BorderThickness=new Thickness(1),Padding=new Thickness(6,0,6,1),Margin=new Thickness(8,0,0,0),
                VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed,ToolTip=tip};
            badge.SetResourceReference(Border.BorderBrushProperty,"ButtonLine");
            return badge;
        }
        TextBlock NumberText(){
            var text=new TextBlock {FontFamily=codeFont,FontSize=CaptionSize,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,3,8,0)};
            text.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            return text;
        }
        Border NumberCell(out TextBlock text){text=NumberText();return new Border {Child=text};}
        Border TextCell(out TextBlock text,out DiffTextHost host){
            text=new TextBlock {FontFamily=codeFont,FontSize=TextSize,TextWrapping=wordWrap?TextWrapping.Wrap:TextWrapping.NoWrap,TextTrimming=TextTrimming.None,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(6,2,6,2)};
            if(!wordWrap)text.RenderTransform=hTransform;
            host=new DiffTextHost(this) {Child=text};
            return new Border {Child=host,ClipToBounds=true};
        }
        Button GutterButton(bool toRight){
            var tip=toRight?T("오른쪽 문서에 복사"):T("왼쪽 문서에 복사");
            var button=new Button {Template=toRight?toRightTemplate:toLeftTemplate,Width=16,Height=RowHeight-2,Margin=new Thickness(0),Focusable=false,Cursor=Cursors.Hand,ToolTip=tip,Visibility=Visibility.Collapsed};
            AutomationProperties.SetName(button,tip);
            return button;
        }
        static void SetBackground(Border border,string key){
            var current=border.Tag as string;
            if(string.Equals(current,key,StringComparison.Ordinal))return;
            border.Tag=key;
            if(key==null)border.Background=null;else border.SetResourceReference(Border.BackgroundProperty,key);
        }
        static string LineNumber(int number){return number>0?number.ToString(CultureInfo.InvariantCulture):"";}
        static bool IsChange(DiffRowKind kind){return kind==DiffRowKind.Added||kind==DiffRowKind.Deleted||kind==DiffRowKind.Modified;}

        void FillRuns(TextBlock block,string text,DiffSpan[] spans,string wordBrush){
            if(string.IsNullOrEmpty(text)){block.Text="";return;}
            if(spans==null||spans.Length==0){block.Text=text;return;}
            block.Inlines.Clear();
            int pos=0;
            foreach(var span in spans){
                int start=Math.Max(pos,Math.Min(text.Length,span.Start)),end=Math.Min(text.Length,span.Start+span.Length);
                if(end<=start)continue;
                if(start>pos)block.Inlines.Add(new Run(text.Substring(pos,start-pos)));
                var run=new Run(text.Substring(start,end-start));
                run.SetResourceReference(TextElement.BackgroundProperty,wordBrush);
                block.Inlines.Add(run);
                pos=end;
            }
            if(pos<text.Length)block.Inlines.Add(new Run(text.Substring(pos)));
        }
        void GetIntraSpans(DiffRow row,out DiffSpan[] left,out DiffSpan[] right){
            var target=row.SourceRow??row;
            if(!target.IntraComputed&&target.Kind==DiffRowKind.Modified&&result!=null){
                DocumentDiff.ComputeIntraLine(target.LeftText??"",target.RightText??"",resultOptions,out target.LeftSpans,out target.RightSpans);
                target.IntraComputed=true;
            }
            left=target.LeftSpans;right=target.RightSpans;
        }

        List<DiffSourceOption> BuildAllOptions(){
            var all=new List<DiffSourceOption>();
            var options=host.GetSourceOptions();
            if(options!=null)foreach(var option in options)if(option!=null)all.Add(option);
            foreach(var extra in extraOptions)if(FindMatch(all,extra)==null)all.Add(extra);
            return all;
        }
        void RefreshSourceLists(){
            var all=BuildAllOptions();
            leftOption=Rebase(all,leftOption);rightOption=Rebase(all,rightOption);
            updatingCombos=true;
            try{FillCombo(leftCombo,all,leftOption);FillCombo(rightCombo,all,rightOption);}
            finally{updatingCombos=false;}
        }
        DiffSourceOption Rebase(List<DiffSourceOption> all,DiffSourceOption current){
            if(current==null)return null;
            var match=FindMatch(all,current);
            if(match!=null)return match;
            if(string.IsNullOrEmpty(current.FullPath))return null;
            if(IsFileOption(current)){AddExtra(current);all.Add(current);return current;}
            var file=host.CreateFileOption(current.FullPath);
            if(file==null)return null;
            var existing=FindMatch(all,file);
            if(existing!=null)return existing;
            AddExtra(file);all.Add(file);
            return file;
        }
        void FillCombo(ComboBox combo,List<DiffSourceOption> all,DiffSourceOption current){
            combo.Items.Clear();
            ComboBoxItem selected=null;
            foreach(var option in all){
                var item=new ComboBoxItem {Content=option.Label??option.FullPath??option.Id,Tag=option};
                if(!string.IsNullOrEmpty(option.FullPath))item.ToolTip=option.FullPath;
                combo.Items.Add(item);
                if(option==current)selected=item;
            }
            combo.SelectedItem=selected;
            combo.ToolTip=current!=null&&!string.IsNullOrEmpty(current.FullPath)?current.FullPath:null;
        }
        static DiffSourceOption FindMatch(List<DiffSourceOption> all,DiffSourceOption option){
            foreach(var candidate in all)if(SameSource(candidate,option))return candidate;
            return null;
        }
        static bool SameSource(DiffSourceOption a,DiffSourceOption b){
            if(a==null||b==null)return a==b;
            if(a==b)return true;
            if(!string.Equals(SourceKind(a.Id),SourceKind(b.Id),StringComparison.Ordinal))return false;
            if(a.IsClipboard||a.IsSelection)return string.Equals(a.Id,b.Id,StringComparison.Ordinal);
            if(a.TabToken!=null||b.TabToken!=null)return ReferenceEquals(a.TabToken,b.TabToken);
            if(!string.IsNullOrEmpty(a.FullPath)||!string.IsNullOrEmpty(b.FullPath))return string.Equals(a.FullPath,b.FullPath,StringComparison.OrdinalIgnoreCase);
            return string.Equals(a.Id,b.Id,StringComparison.Ordinal);
        }
        static string SourceKind(string id){
            if(id==null)return "";
            int colon=id.IndexOf(':');
            return colon<0?id:id.Substring(0,colon);
        }
        static bool IsFileOption(DiffSourceOption option){return option!=null&&string.Equals(SourceKind(option.Id),"file",StringComparison.Ordinal);}
        void AddExtra(DiffSourceOption option){
            if(option!=null&&IsFileOption(option)&&FindMatch(extraOptions,option)==null)extraOptions.Add(option);
        }

        void ComboPicked(bool left){
            if(updatingCombos)return;
            var combo=left?leftCombo:rightCombo;
            var item=combo.SelectedItem as ComboBoxItem;
            var option=item==null?null:item.Tag as DiffSourceOption;
            if(SameSource(option,left?leftOption:rightOption))return;
            if(option!=null&&option.IsClipboard)host.ReadClipboard();
            if(left)leftOption=option;else rightOption=option;
            combo.ToolTip=option!=null&&!string.IsNullOrEmpty(option.FullPath)?option.FullPath:null;
            SourcesPicked();
        }
        void PickFile(bool left){
            var option=host.PickExternalFile(this);
            if(option!=null)SetSide(left,option);
        }
        void SetSide(bool left,DiffSourceOption option){
            AddExtra(option);
            if(left)leftOption=option;else rightOption=option;
            RefreshSourceLists();SourcesPicked();
        }
        void SwapSides(){
            var swap=leftOption;leftOption=rightOption;rightOption=swap;
            RefreshSourceLists();SourcesPicked();
        }
        void SourcesPicked(){
            expandedFoldIds.Clear();currentHunk=-1;SetNotice(null,false);
            StartDiff(false,false);
        }
        void RefreshAll(){
            if(leftOption!=null&&leftOption.IsClipboard||rightOption!=null&&rightOption.IsClipboard)host.ReadClipboard();
            RefreshSourceLists();
            StartDiff(true,false,true);
        }

        static List<string> DroppedFiles(IDataObject data){
            var files=new List<string>();
            var paths=data.GetDataPresent(DataFormats.FileDrop)?data.GetData(DataFormats.FileDrop) as string[]:null;
            if(paths!=null)foreach(var path in paths)if(!string.IsNullOrEmpty(path))files.Add(path);
            return files;
        }
        bool DropOnLeft(DragEventArgs e){
            return e.GetPosition(bodyGrid).X<(bodyGrid.ActualWidth-OverviewWidth-emptySpacer.Width.Value)/2;
        }
        void WindowDragOver(object sender,DragEventArgs e){
            dragLeaving=false;
            int count=DroppedFiles(e.Data).Count;
            e.Effects=count>0?DragDropEffects.Copy:DragDropEffects.None;
            e.Handled=true;
            if(count>=2)ShowDropMarks(true,true);
            else if(count==1){bool left=DropOnLeft(e);ShowDropMarks(left,!left);}
            else ShowDropMarks(false,false);
        }
        void WindowDragLeave(object sender,DragEventArgs e){
            if(dragLeaving)return;
            dragLeaving=true;
            Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                if(!closed&&dragLeaving){dragLeaving=false;ShowDropMarks(false,false);}
            }));
        }
        void WindowDrop(object sender,DragEventArgs e){
            dragLeaving=false;
            ShowDropMarks(false,false);
            var files=DroppedFiles(e.Data);
            if(files.Count==0)return;
            e.Handled=true;
            if(files.Count>=2){
                var first=host.CreateFileOption(files[0]);var second=host.CreateFileOption(files[1]);
                if(first==null||second==null)return;
                AddExtra(first);AddExtra(second);leftOption=first;rightOption=second;
                RefreshSourceLists();SourcesPicked();
                return;
            }
            var option=host.CreateFileOption(files[0]);
            if(option!=null)SetSide(DropOnLeft(e),option);
        }
        void WindowPreviewKeyDown(object sender,KeyEventArgs e){
            Key key=e.Key==Key.System?e.SystemKey:e.Key;
            ModifierKeys modifiers=Keyboard.Modifiers;
            if(key==Key.F7&&(modifiers==ModifierKeys.None||modifiers==ModifierKeys.Shift)){MoveHunk(modifiers==ModifierKeys.Shift?-1:1);e.Handled=true;}
            else if(modifiers==ModifierKeys.Alt&&(key==Key.Down||key==Key.Up)){MoveHunk(key==Key.Down?1:-1);e.Handled=true;}
            else if(key==Key.F5&&modifiers==ModifierKeys.None){RefreshAll();e.Handled=true;}
            else if(key==Key.Escape&&modifiers==ModifierKeys.None&&!leftCombo.IsDropDownOpen&&!rightCombo.IsDropDownOpen){e.Handled=true;Close();}
            else if(!wordWrap&&modifiers==ModifierKeys.None&&(key==Key.Left||key==Key.Right)&&!leftCombo.IsDropDownOpen&&!rightCombo.IsDropDownOpen&&hScrollBar!=null&&hScrollBar.Visibility==Visibility.Visible){
                SetHorizontalOffset(hOffset+(key==Key.Right?48:-48),true);e.Handled=true;
            }
        }
        void ListPreviewMouseWheel(object sender,MouseWheelEventArgs e){
            if(wordWrap||Keyboard.Modifiers!=ModifierKeys.Shift||hScrollBar==null||hScrollBar.Visibility!=Visibility.Visible)return;
            SetHorizontalOffset(hOffset-e.Delta*0.6,true);
            e.Handled=true;
        }
        void ToggleWordWrap(){
            wordWrap=!wordWrap;SetActive(wordWrapButton,wordWrap);KeepTop();
            SetHorizontalOffset(0,true);
            var panel=FindDescendant<VirtualizingStackPanel>(list);
            if(panel!=null)foreach(UIElement child in panel.Children){
                var item=child as DiffRowItem;
                if(item!=null)item.SyncWrap();
            }
            if(!wordWrap)RecalcHorizontalExtent();
            else UpdateHorizontalScrollBar();
            if(list!=null)list.InvalidateMeasure();
        }
        double TextViewportWidth(){
            if(bodyGrid==null||bodyGrid.ActualWidth<=0)return 0;
            double scrollW=emptySpacer!=null&&emptySpacer.Width.Value>0?emptySpacer.Width.Value:SystemParameters.VerticalScrollBarWidth;
            double usable=bodyGrid.ActualWidth-OverviewWidth-scrollW;
            if(unified)return Math.Max(0,usable-unifiedNumberWidth*2-PrefixWidth-12);
            double gutterW=ShowGutter?GutterWidth:1;
            return Math.Max(0,(usable-gutterW)/2-sideNumberWidth-12);
        }
        void RecalcHorizontalExtent(){
            maxLineWidth=0;
            if(wordWrap||displayRows==null||displayRows.Count==0){UpdateHorizontalScrollBar();return;}
            string longest="";
            int limit=Math.Min(displayRows.Count,10000);
            for(int i=0;i<limit;i++){
                var r=displayRows[i];
                if(r==null||r.Kind==DiffRowKind.FoldedContext)continue;
                if(r.LeftText!=null&&r.LeftText.Length>longest.Length)longest=r.LeftText;
                if(r.RightText!=null&&r.RightText.Length>longest.Length)longest=r.RightText;
            }
            if(longest.Length>0)maxLineWidth=MeasureCodeWidth(longest)+16;
            UpdateHorizontalScrollBar();
        }
        double MeasureCodeWidth(string text){
            double dpi=1.0;
            try{var scale=VisualTreeHelper.GetDpi(this);if(scale.PixelsPerDip>0)dpi=scale.PixelsPerDip;}catch(InvalidOperationException){}
            var formatted=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface(codeFont,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),
                TextSize,Foreground??Brushes.Transparent,null,TextFormattingMode.Display,dpi);
            return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
        }
        void UpdateHorizontalScrollBar(){
            if(hScrollBar==null)return;
            if(wordWrap||displayRows==null||displayRows.Count==0){
                hScrollBar.Visibility=Visibility.Collapsed;
                SetHorizontalOffset(0,true);
                return;
            }
            double viewport=TextViewportWidth();
            double max=Math.Max(0,maxLineWidth-viewport);
            if(max<=1){
                hScrollBar.Visibility=Visibility.Collapsed;
                SetHorizontalOffset(0,true);
                return;
            }
            hScrollBar.Maximum=max;
            hScrollBar.ViewportSize=Math.Max(24,viewport);
            hScrollBar.LargeChange=Math.Max(48,viewport*0.8);
            hScrollBar.Visibility=Visibility.Visible;
            if(hOffset>max)SetHorizontalOffset(max,true);
        }
        void SetHorizontalOffset(double value,bool syncBar){
            double max=hScrollBar!=null&&hScrollBar.Visibility==Visibility.Visible?hScrollBar.Maximum:0;
            double clamped=Math.Max(0,Math.Min(max,value));
            hOffset=clamped;
            hTransform.X=wordWrap?0:-clamped;
            if(syncBar&&hScrollBar!=null&&Math.Abs(hScrollBar.Value-clamped)>0.1)hScrollBar.Value=clamped;
        }
        internal void NoteLineWidth(double width){
            if(wordWrap||width<=maxLineWidth)return;
            maxLineWidth=width+16;
            UpdateHorizontalScrollBar();
        }
        void HostSourcesChanged(object sender,EventArgs e){
            if(closed)return;
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(delegate{HostSourcesChanged(sender,e);}));return;}
            if(applyPending&&host.IsApplyParked){
                InvalidateApply();SetNoticeKey("문서가 변경되어 비교 결과를 새로 고칩니다.",true);
            }
            if(!publishedCopyLocked){publishedCopyLocked=true;RefreshArrows();}
            sourcesTimer.Stop();sourcesTimer.Start();
        }
        void SourcesTimerTick(object sender,EventArgs e){
            StartDiff(true,true);
        }
        protected override void OnClosed(EventArgs e){
            closed=true;
            InvalidateApply();
            host.SourcesChanged-=HostSourcesChanged;
            sourcesTimer.Stop();sourcesTimer.Tick-=SourcesTimerTick;
            busyTimer.Stop();busyTimer.Tick-=BusyTimerTick;
            CancelDiff();diffGeneration++;
            base.OnClosed(e);
        }

        void CancelDiff(){if(diffCts!=null){diffCts.Cancel();diffCts=null;}}
        static DiffOptions BuildOptions(bool whitespace,bool caseless,bool only){
            var options=new DiffOptions();
            options.IgnoreWhitespace=whitespace;options.IgnoreCase=caseless;options.DiffOnly=only;options.ContextLines=DefaultContextLines;
            return options;
        }
        void StartDiff(bool keepView,bool onlyIfChanged,bool force=false){
            if(closed)return;
            if(sourcesTimer.IsEnabled){sourcesTimer.Stop();RefreshSourceLists();}
            UpdateMineBox();
            if(!onlyIfChanged)InvalidateApply();
            if(onlyIfChanged&&diffCts!=null){refreshAfterDiff=true;return;}
            refreshAfterDiff=false;
            if(leftOption==null&&rightOption==null){
                CancelDiff();diffGeneration++;SetBusy(false);NoteSurroundings(false);
                ShowEmptyKey("비교할 두 문서를 고르세요",false);return;
            }
            if(leftOption==null||rightOption==null){
                StartSinglePreview(leftOption!=null,leftOption??rightOption,keepView,onlyIfChanged,force);
                return;
            }
            var leftData=host.CaptureSnapshot(leftOption,rightOption);
            var rightData=host.CaptureSnapshot(rightOption,leftOption);
            string errKey=leftData==null||rightData==null?"문서를 읽지 못했습니다":leftData.ErrorKey??rightData.ErrorKey;
            string error=leftData==null||rightData==null?T("문서를 읽지 못했습니다"):leftData.ErrorMessage??rightData.ErrorMessage;
            NoteSurroundings(error==null&&(leftData.SurroundingsChanged||rightData.SurroundingsChanged));
            if(error!=null){
                CancelDiff();diffGeneration++;SetBusy(false);
                if(errKey!=null)ShowEmptyKey(errKey,true);else ShowEmpty(error,true);
                return;
            }
            var prior=published;
            bool samePair=onlyIfChanged&&prior!=null&&prior.Generation==diffGeneration&&
                SameSource(leftOption,prior.LeftOption)&&SameSource(rightOption,prior.RightOption);
            if(samePair&&leftData.Version!=null&&rightData.Version!=null&&
                SameContent(leftData,prior.LeftSnapshot)&&SameContent(rightData,prior.RightSnapshot)){
                publishedCopyLocked=false;RefreshArrows();UpdateTitle();return;
            }
            publishedCopyLocked=true;RefreshArrows();
            CancelDiff();
            var cts=new CancellationTokenSource();diffCts=cts;
            int generation=++diffGeneration;
            var options=BuildOptions(ignoreWhitespace,ignoreCase,diffOnly);
            var folds=new HashSet<int>(expandedFoldIds);
            var token=cts.Token;
            SetBusy(true);
            var next=new PublishedComparison{Generation=generation,LeftOption=leftOption,RightOption=rightOption};
            PublishedComparison diskCache=(force||!onlyIfChanged)?null:prior;
            Task.Run(delegate{
                next.LeftSnapshot=ResolveSnapshot(leftData,diskCache,token);
                next.RightSnapshot=ResolveSnapshot(rightData,diskCache,token);
                if(next.LeftOption.IsClipboard!=next.RightOption.IsClipboard){
                    if(next.LeftOption.IsClipboard)next.LeftSnapshot=AlignLastNewline(next.LeftSnapshot,next.RightSnapshot.Text);
                    else next.RightSnapshot=AlignLastNewline(next.RightSnapshot,next.LeftSnapshot.Text);
                }
                if(samePair&&SameContent(next.LeftSnapshot,prior.LeftSnapshot)&&SameContent(next.RightSnapshot,prior.RightSnapshot)){
                    next.Result=prior.Result;
                }else{
                    next.Result=DocumentDiff.Compute(next.LeftSnapshot.Text,next.RightSnapshot.Text,options,token,folds);
                }
            },token).ContinueWith(delegate(Task task){
                Exception failure=task.IsFaulted?task.Exception.GetBaseException():null;
                Dispatcher.BeginInvoke(new Action(delegate{FinishDiff(task,failure,next,options,folds,keepView);}));
            },TaskScheduler.Default);
        }
        void StartSinglePreview(bool isLeft,DiffSourceOption option,bool keepView,bool onlyIfChanged,bool force){
            var data=host.CaptureSnapshot(option);
            NoteSurroundings(data!=null&&data.SurroundingsChanged);
            if(data==null||data.ErrorMessage!=null){
                CancelDiff();diffGeneration++;SetBusy(false);
                if(data!=null&&data.ErrorKey!=null)ShowEmptyKey(data.ErrorKey,true);
                else ShowEmpty(data==null?T("문서를 읽지 못했습니다"):data.ErrorMessage,true);
                return;
            }
            var prior=published;
            bool sameSide=onlyIfChanged&&prior!=null&&prior.Generation==diffGeneration&&
                SameSource(leftOption,prior.LeftOption)&&SameSource(rightOption,prior.RightOption);
            var priorSnap=prior==null?null:(isLeft?prior.LeftSnapshot:prior.RightSnapshot);
            if(sameSide&&data.Version!=null&&SameContent(data,priorSnap)){
                UpdateTitle();return;
            }
            publishedCopyLocked=true;RefreshArrows();
            CancelDiff();
            var cts=new CancellationTokenSource();diffCts=cts;
            int generation=++diffGeneration;
            var token=cts.Token;
            SetBusy(true);
            var next=new PublishedComparison{Generation=generation,LeftOption=leftOption,RightOption=rightOption};
            PublishedComparison diskCache=(force||!onlyIfChanged)?null:prior;
            IList<DiffRow> built=null;bool truncated=false;bool unchanged=false;
            Task.Run(delegate{
                var snap=ResolveSnapshot(data,diskCache,token);
                if(isLeft)next.LeftSnapshot=snap;else next.RightSnapshot=snap;
                if(sameSide&&SameContent(snap,priorSnap)){unchanged=true;return;}
                int total;
                string[] lines=DocumentDiff.SplitLines(snap.Text,token,out total);
                truncated=total>lines.Length;
                built=new SingleSideRowList(lines,isLeft);
            },token).ContinueWith(delegate(Task task){
                Exception failure=task.IsFaulted?task.Exception.GetBaseException():null;
                Dispatcher.BeginInvoke(new Action(delegate{FinishSinglePreview(task,failure,next,built,truncated,unchanged,keepView);}));
            },TaskScheduler.Default);
        }
        void FinishSinglePreview(Task task,Exception failure,PublishedComparison next,IList<DiffRow> built,bool truncated,bool unchanged,bool keepView){
            if(closed||next.Generation!=diffGeneration)return;
            diffCts=null;SetBusy(false);
            if(refreshAfterDiff){sourcesTimer.Stop();sourcesTimer.Start();}
            if(task.IsCanceled||failure is OperationCanceledException)return;
            if(failure!=null||(!unchanged&&built==null)){
                if(failure==null)ShowEmptyKey("문서를 읽지 못했습니다",true);else ShowEmpty(failure.Message,true);
                return;
            }
            published=next;publishedCopyLocked=true;
            if(unchanged){UpdateTitle();return;}
            double offset=keepView?CurrentTopPosition():-1;
            int keepRow=keepView?list.SelectedIndex:-1;
            result=null;resultOptions=default(DiffOptions);hunks=null;currentHunk=-1;
            canApplyLeft=false;canApplyRight=false;
            previewRows=built;previewTruncated=truncated;
            UpdateGutterWidth();UpdateNumberWidths();
            RebindRows(offset,keepRow);
            UpdateSummary();UpdateNavState();UpdateTitle();
        }
        DiffSnapshotData ResolveSnapshot(DiffSnapshotData data,PublishedComparison cache,CancellationToken token){
            if(!data.NeedsDiskRead)return data;
            if(cache!=null){
                var file=new System.IO.FileInfo(data.DiskPath);
                if(file.Exists)foreach(var old in new[]{cache.LeftSnapshot,cache.RightSnapshot}){
                    if(old==null)continue;
                    if(string.Equals(old.DiskPath,data.DiskPath,StringComparison.OrdinalIgnoreCase)&&old.CodePage==data.CodePage&&old.InferredCodePage==data.InferredCodePage&&
                        string.Equals(old.ExpectedFingerprint,data.ExpectedFingerprint,StringComparison.Ordinal)&&
                        old.LastWriteTimeUtc==file.LastWriteTimeUtc&&old.FileLength==file.Length)return old;
                }
            }
            return host.ResolveDiskSnapshot(data,token);
        }
        internal static DiffSnapshotData AlignLastNewline(DiffSnapshotData clip,ITextSource other){
            int have=TrailingNewlines(clip.Text),want=TrailingNewlines(other);
            if(have==want)return clip;
            string text=clip.Text.Text;
            text=have>want?text.Substring(0,text.Length-(text.EndsWith("\r\n",StringComparison.Ordinal)?2:1)):text+(text.EndsWith("\r",StringComparison.Ordinal)?"\r":"\n");
            return new DiffSnapshotData {Text=new StringTextSource(text),DisplayTitle=clip.DisplayTitle};
        }
        static int TrailingNewlines(ITextSource text){
            int count=0;
            for(int i=text.TextLength;i>0;count++){
                char c=text.GetCharAt(i-1);
                if(c!='\n'&&c!='\r'&&c!='\u2028'&&c!='\u2029')break;
                i-=c=='\n'&&i>1&&text.GetCharAt(i-2)=='\r'?2:1;
            }
            return count;
        }
        void FinishDiff(Task task,Exception failure,PublishedComparison next,DiffOptions options,HashSet<int> folds,bool keepView){
            if(closed||next.Generation!=diffGeneration)return;
            diffCts=null;SetBusy(false);
            if(refreshAfterDiff){sourcesTimer.Stop();sourcesTimer.Start();}
            if(task.IsCanceled||failure is OperationCanceledException)return;
            if(failure!=null||next.Result==null){
                if(failure==null)ShowEmptyKey("비교하지 못했습니다",true);else ShowEmpty(failure.Message,true);
                return;
            }
            published=next;publishedCopyLocked=refreshAfterDiff||sourcesTimer.IsEnabled;
            var computed=next.Result;
            if(computed==result){RefreshArrows();UpdateTitle();return;}
            if(options.DiffOnly!=diffOnly||!folds.SetEquals(expandedFoldIds)){
                options=BuildOptions(options.IgnoreWhitespace,options.IgnoreCase,diffOnly);
                DocumentDiff.RebuildDisplayRows(computed,options,expandedFoldIds);
            }
            ApplyResult(computed,options,keepView);
        }
        void ApplyResult(DiffResult computed,DiffOptions options,bool keepView){
            double offset=keepView?CurrentTopPosition():-1;
            int keepHunk=keepView?currentHunk:-1,keepRow=keepView?list.SelectedIndex:-1;
            result=computed;resultOptions=options;previewRows=null;previewTruncated=false;
            canApplyLeft=CanApply(leftOption,rightOption);canApplyRight=CanApply(rightOption,leftOption);
            hunks=AsList(computed.Hunks);
            UpdateGutterWidth();UpdateNumberWidths();
            RebindRows(offset,keepRow);
            UpdateSummary();UpdateNavState();UpdateTitle();
            if(!keepView)RestoreHunk(hunks.Count>0?0:-1);
            else if(keepRow<0||keepRow>=displayRows.Count)RestoreHunk(keepHunk);
        }
        bool CanApply(DiffSourceOption target,DiffSourceOption source){return !publishedCopyLocked&&!applyPending&&!surroundingsChanged&&result!=null&&!result.IsApproximate&&target!=null&&target.IsEditable&&host.CanApplyHunkTo(target,source);}
        void RefreshArrows(){
            bool left=CanApply(leftOption,rightOption),right=CanApply(rightOption,leftOption);
            if(left==canApplyLeft&&right==canApplyRight)return;
            canApplyLeft=left;canApplyRight=right;
            UpdateGutterWidth();
            var panel=FindDescendant<VirtualizingStackPanel>(list);
            if(panel!=null)foreach(UIElement child in panel.Children){
                var item=child as DiffRowItem;
                if(item!=null)item.UpdateArrows();
            }
        }
        void InvalidateApply(){
            applyGeneration++;applyPending=false;host.CancelPendingApply();
            publishedCopyLocked=true;RefreshArrows();
        }

        void RebindRows(double offset,int selectIndex){
            keepTop=-1;
            displayRows=result!=null?(unified?AsList(result.UnifiedRows):AsList(result.SideBySideRows)):previewRows;
            BuildHunkMap();
            if(selectIndex<0)currentHunk=-1;
            list.ItemsSource=null;
            list.ItemsSource=displayRows;
            emptyText.Visibility=Visibility.Collapsed;
            UpdateSplitBackdrop();
            UpdateDetail(null);
            bool keep=offset>=0;
            double left=keep?hOffset:0;
            if(!keep)SetHorizontalOffset(0,true);
            if(!wordWrap)RecalcHorizontalExtent();else UpdateHorizontalScrollBar();
            if(!keep){var top=EnsureScroll();if(top!=null)top.ScrollToVerticalOffset(0);}
            if(!keep&&selectIndex<0)return;
            var rows=displayRows;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                if(closed||rows==null||rows!=displayRows)return;
                if(keep){PlaceRow(offset,0);SetHorizontalOffset(left,true);}
                if(selectIndex>=0&&selectIndex<rows.Count)list.SelectedIndex=selectIndex;
            }));
        }
        void BuildHunkMap(){
            hunkPosition.Clear();
            int count=hunks==null?0:hunks.Count,rows=displayRows==null?0:displayRows.Count;
            hunkStartRow=new int[count];hunkEndRow=new int[count];
            var kinds=new byte[count];
            for(int i=0;i<count;i++){
                var hunk=hunks[i];
                hunkPosition[hunk.Index]=i;
                int first=unified?hunk.FirstUnifiedRowIndex:hunk.FirstRowIndex;
                int span=unified?(hunk.LeftLineCount+hunk.RightLineCount):hunk.SideRowCount;
                if(first>=0&&first<rows&&span>0){hunkStartRow[i]=first;hunkEndRow[i]=Math.Min(rows-1,first+span-1);}
                else{hunkStartRow[i]=-1;hunkEndRow[i]=-1;}
                kinds[i]=hunk.LeftLineCount==0?MarkAdd:hunk.RightLineCount==0?MarkDel:MarkMod;
            }
            overview.SetData(rows,hunkStartRow,hunkEndRow,kinds);
        }
        void ShowEmptyKey(string key,bool error){
            emptyKey=key;emptyIsError=error;
            ShowEmptyCore(key==null?"":T(key),error);
        }
        void ShowEmpty(string message,bool error){
            emptyKey=null;emptyIsError=error;
            ShowEmptyCore(message,error);
        }
        void ShowEmptyCore(string message,bool error){
            result=null;resultOptions=default(DiffOptions);displayRows=null;previewRows=null;previewTruncated=false;hunks=null;currentHunk=-1;
            published=null;canApplyLeft=false;canApplyRight=false;NoteSurroundings(false);
            UpdateGutterWidth();UpdateNumberWidths();
            list.ItemsSource=null;BuildHunkMap();
            emptyText.Text=error?(message??""):"";
            emptyText.FontSize=Ui.LabelSize;
            emptyText.SetResourceReference(TextBlock.ForegroundProperty,"Danger");
            emptyText.Visibility=error?Visibility.Visible:Visibility.Collapsed;
            UpdateSplitBackdrop();
            if(!error)RefreshDropZones();
            UpdateSummary();UpdateNavState();UpdateDetail(null);UpdateTitle();
        }
        void SetBusy(bool on){
            if(!on){busyTimer.Stop();busyText.Visibility=Visibility.Collapsed;return;}
            if(busyText.Visibility!=Visibility.Visible&&!busyTimer.IsEnabled)busyTimer.Start();
        }
        void BusyTimerTick(object sender,EventArgs e){
            busyTimer.Stop();
            if(!closed)busyText.Visibility=Visibility.Visible;
        }
        void SetNoticeKey(string key,bool error){
            noticeKey=key;noticeIsError=error;
            SetNoticeCore(key==null?"":T(key),error);
        }
        void NoteSurroundings(bool changed){
            surroundingsChanged=changed;
            if(changed)SetNoticeKey(SurroundingsKey,true);
            else if(noticeKey==SurroundingsKey)SetNoticeKey(null,false);
        }
        void SetNotice(string message,bool error){
            noticeKey=null;noticeIsError=error;
            SetNoticeCore(message,error);
        }
        void SetNoticeCore(string message,bool error){
            noticeText.Text=message??"";
            noticeText.Visibility=String.IsNullOrEmpty(noticeText.Text)?Visibility.Collapsed:Visibility.Visible;
            noticeText.FontSize=error?Ui.LabelSize:CaptionSize;
            noticeText.SetResourceReference(TextBlock.ForegroundProperty,error?"Danger":"Muted");
        }
        void UpdateSummary(){
            approxBadge.Visibility=result!=null&&result.IsApproximate?Visibility.Visible:Visibility.Collapsed;
            truncatedBadge.Visibility=(result!=null&&result.Truncated)||previewTruncated?Visibility.Visible:Visibility.Collapsed;
            string lineSummary=LineSummary();
            counterText.ToolTip=string.IsNullOrEmpty(lineSummary)?null:lineSummary;
            UpdateStats();
            UpdateNavWrap();
        }
        string LineSummary(){
            if(result==null)return "";
            int add=result.AddedLines+result.ModifiedLines,del=result.DeletedLines+result.ModifiedLines;
            var parts=new List<string>();
            AddLineCount(parts,del,T("삭제 1줄"),T("삭제 {0}줄"));
            AddLineCount(parts,add,T("추가 1줄"),T("추가 {0}줄"));
            return string.Join(" · ",parts);
        }
        string StatusSummary(){
            if(result==null||statsVisible)return "";
            int count=hunks==null?0:hunks.Count;
            if(count==0)return "";
            return LineSummary();
        }
        static void AddLineCount(List<string> parts,int lines,string one,string many){
            if(lines>0)parts.Add(lines==1?one:string.Format(CultureInfo.CurrentCulture,many,lines));
        }
        void UpdateNavState(){
            int count=hunks==null?0:hunks.Count;
            if(result==null)counterText.Text="";
            else if(count==0){counterText.Text=T("차이 없음");counterText.SetResourceReference(TextBlock.ForegroundProperty,"Muted");}
            else{
                counterText.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
                counterText.Text=currentHunk>=0
                    ?string.Format(CultureInfo.InvariantCulture,"{0} / {1}",currentHunk+1,count)
                    :count==1?T("차이 1개"):string.Format(CultureInfo.CurrentCulture,T("차이 {0}개"),count);
            }
            prevButton.IsEnabled=count>0;nextButton.IsEnabled=count>0;
            UpdateStats();
        }
        void UpdateTitle(){
            string left=leftOption==null?null:leftOption.Label,right=rightOption==null?null:rightOption.Label;
            if(!string.IsNullOrEmpty(left)&&!string.IsNullOrEmpty(right))Title=left+"  ↔  "+right+" - "+T("문서 비교");
            else if(!string.IsNullOrEmpty(left)||!string.IsNullOrEmpty(right))Title=(string.IsNullOrEmpty(left)?right:left)+" - "+T("문서 비교");
            else Title=T("문서 비교");
        }

        internal void SelectHunk(int position){
            if(hunks==null||position<0||position>=hunks.Count)return;
            int row=hunkStartRow[position];
            if(row>=0){
                list.SelectedIndex=row;
                ScrollRowIntoView(row);
                if(list.IsKeyboardFocusWithin)Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                    var container=list.ItemContainerGenerator.ContainerFromIndex(row) as ListBoxItem;
                    if(container!=null&&list.SelectedIndex==row)container.Focus();
                }));
            }
            currentHunk=position;
            UpdateNavState();
        }
        void ScrollRowIntoView(int row){
            var view=EnsureScroll();
            if(view==null||view.ViewportHeight<=0){if(displayRows!=null&&row<displayRows.Count)list.ScrollIntoView(displayRows[row]);return;}
            double height=view.ViewportHeight;
            var item=list.ItemContainerGenerator.ContainerFromIndex(row) as FrameworkElement;
            if(item!=null&&item.ActualHeight>0){
                double top=item.TranslatePoint(new Point(),view).Y;
                if(top>-0.5&&top+Math.Min(item.ActualHeight,height)<=height+0.5)return;
            }
            PlaceRow(row,Math.Floor(height/3));
        }
        void MoveHunk(int delta){
            int count=hunks==null?0:hunks.Count;
            if(count==0)return;
            int target=-1;
            if(currentHunk>=0)target=currentHunk+delta;
            else{
                int selected=list.SelectedIndex,anchor=selected>=0?selected:(int)Math.Ceiling(TopPosition());
                if(delta>0){for(int i=0;i<count;i++)if(hunkStartRow[i]>anchor||selected<0&&hunkStartRow[i]>=anchor){target=i;break;}}
                else{for(int i=count-1;i>=0;i--)if(hunkStartRow[i]>=0&&hunkStartRow[i]<anchor){target=i;break;}}
            }
            if(target>=0&&target<count)SelectHunk(target);
        }
        void RestoreHunk(int position){
            if(position<0)return;
            var current=result;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                if(!closed&&result==current&&hunks!=null&&position<hunks.Count)SelectHunk(position);
            }));
        }

        void ToggleDiffOnly(){
            diffOnly=!diffOnly;SetActive(diffOnlyButton,diffOnly);expandedFoldIds.Clear();
            if(result==null)return;
            resultOptions=BuildOptions(resultOptions.IgnoreWhitespace,resultOptions.IgnoreCase,diffOnly);
            DocumentDiff.RebuildDisplayRows(result,resultOptions,expandedFoldIds);
            int keep=currentHunk;RebindRows(-1,-1);RestoreHunk(keep);
        }
        void ToggleIgnoreWhitespace(){
            ignoreWhitespace=!ignoreWhitespace;SetActive(ignoreSpaceButton,ignoreWhitespace);
            expandedFoldIds.Clear();SetNotice(null,false);StartDiff(true,false);
        }
        void ToggleIgnoreCase(){
            ignoreCase=!ignoreCase;SetActive(ignoreCaseButton,ignoreCase);
            expandedFoldIds.Clear();SetNotice(null,false);StartDiff(true,false);
        }
        void ExpandFold(int foldId){
            if(result==null||!expandedFoldIds.Add(foldId))return;
            double offset=CurrentTopPosition();
            DocumentDiff.RebuildDisplayRows(result,resultOptions,expandedFoldIds);
            RebindRows(offset,-1);UpdateNavState();
        }
        void CopyHunk(int hunkIndex,bool toRight){
            int position;
            if(publishedCopyLocked||applyPending||published==null||published.Generation!=diffGeneration||
                published.Result.IsApproximate||!hunkPosition.TryGetValue(hunkIndex,out position))return;
            var target=toRight?published.RightOption:published.LeftOption;var source=toRight?published.LeftOption:published.RightOption;
            var targetData=toRight?published.RightSnapshot:published.LeftSnapshot;var sourceData=toRight?published.LeftSnapshot:published.RightSnapshot;
            if(target==null||source==null||targetData==null||sourceData==null||!(toRight?canApplyRight:canApplyLeft))return;
            var hunk=published.Result.Hunks[position];
            int sourceStart=toRight?hunk.LeftStartLine:hunk.RightStartLine;
            int sourceCount=toRight?hunk.LeftLineCount:hunk.RightLineCount;
            string[] sourceLines=published.Result.SliceLines(toRight,sourceStart,sourceCount);
            int token=++applyGeneration;applyPending=true;RefreshArrows();
            Action<bool,string> completed=delegate(bool ok,string message){
                if(closed||token!=applyGeneration)return;
                applyPending=false;SetNoticeKey(ok?null:(message??"변경을 적용하지 못했습니다"),!ok);
                currentHunk=position;StartDiff(true,false);
            };
            try{host.BeginApplyHunk(target,targetData.Version,source,sourceData.Version,
                (toRight?hunk.RightStartLine:hunk.LeftStartLine)+targetData.FirstLine-1,toRight?hunk.RightLineCount:hunk.LeftLineCount,
                sourceLines,1,sourceCount,completed);}
            catch(Exception ex){applyPending=false;SetNotice(ex.Message,true);currentHunk=position;StartDiff(true,false);}
        }

        void ListSelectionChanged(object sender,SelectionChangedEventArgs e){
            var row=list.SelectedItem as DiffRow;
            int position;
            currentHunk=row!=null&&IsChange(row.Kind)&&hunkPosition.TryGetValue(row.HunkIndex,out position)?position:-1;
            UpdateNavState();UpdateDetail(row);
        }
        void UpdateDetail(DiffRow row){
            var target=row==null?null:(row.SourceRow??row);
            if(target==null||target.Kind==DiffRowKind.FoldedContext){
                detailLeftNo.Text="";detailRightNo.Text="";
                SetBackground(detailLeftLine,"Paper");SetBackground(detailRightLine,"Paper");
                FillRuns(detailLeftText,null,null,"DiffDelWordBg");
                FillRuns(detailRightText,null,null,"DiffAddWordBg");
                detailScroll.ScrollToHorizontalOffset(0);
                return;
            }
            DiffSpan[] left=null,right=null;
            if(target.Kind==DiffRowKind.Modified)GetIntraSpans(target,out left,out right);
            bool hasLeft=target.Kind!=DiffRowKind.Added&&(target.Kind!=DiffRowKind.Equal||target.LeftLineNumber>0);
            bool hasRight=target.Kind!=DiffRowKind.Deleted&&(target.Kind!=DiffRowKind.Equal||target.RightLineNumber>0);
            string leftBg=target.Kind==DiffRowKind.Deleted||target.Kind==DiffRowKind.Modified?"DiffDelBg":"Paper";
            string rightBg=target.Kind==DiffRowKind.Added||target.Kind==DiffRowKind.Modified?"DiffAddBg":"Paper";
            SetBackground(detailLeftLine,leftBg);
            SetBackground(detailRightLine,rightBg);
            detailLeftNo.Text=hasLeft?LineNumber(target.LeftLineNumber):"";
            detailRightNo.Text=hasRight?LineNumber(target.RightLineNumber):"";
            FillRuns(detailLeftText,hasLeft?target.LeftText:null,left,"DiffDelWordBg");
            FillRuns(detailRightText,hasRight?target.RightText:null,right,"DiffAddWordBg");
            detailScroll.ScrollToHorizontalOffset(0);
        }
        void ListScrollChanged(object sender,ScrollChangedEventArgs e){
            if(e.OriginalSource!=EnsureScroll())return;
            double bottom;
            VisibleRows(out viewTop,out bottom);
            overview.SetViewport(viewTop,bottom-viewTop,displayRows==null?0:displayRows.Count);
            if(e.ViewportWidthChange!=0)AlignPaneHeader();
        }
        void JumpToFraction(double fraction){
            var view=EnsureScroll();
            if(view==null||displayRows==null||displayRows.Count==0)return;
            PlaceRow(fraction*displayRows.Count,view.ViewportHeight/2);
        }
        /* Pixel scrolling estimates the height of rows it has not built, so a place is kept as row number + part of that row. */
        bool VisibleRows(out double top,out double bottom){
            top=bottom=0;
            var panel=list==null?null:FindDescendant<VirtualizingStackPanel>(list);
            if(panel==null)return false;
            bool found=false;
            foreach(UIElement child in panel.Children){
                var item=child as DiffRowItem;
                int index=item==null||item.ActualHeight<=0?-1:list.ItemContainerGenerator.IndexFromContainer(item);
                if(index<0)continue;
                double y=item.TranslatePoint(new Point(),panel).Y,height=item.ActualHeight;
                if(y+height<=0.5||y>=panel.ActualHeight-0.5)continue;
                double from=y<-0.5?index-y/height:index,to=index+Math.Min(1,(panel.ActualHeight-y)/height);
                if(!found||from<top)top=from;
                if(!found||to>bottom)bottom=to;
                found=true;
            }
            return found;
        }
        double TopPosition(){double top,bottom;VisibleRows(out top,out bottom);return top;}
        double CurrentTopPosition(){return keepTop>=0?keepTop:TopPosition();}
        void PlaceRow(double position,double y){
            var view=EnsureScroll();
            var panel=list==null?null:FindDescendant<VirtualizingStackPanel>(list);
            int count=displayRows==null?0:displayRows.Count;
            if(view==null||panel==null||count==0||view.ViewportHeight<=0)return;
            int row=Math.Max(0,Math.Min(count-1,(int)position));
            double part=Math.Max(0,Math.Min(1,position-row));
            list.UpdateLayout();
            panel.BringIndexIntoViewPublic(row);
            bool settled=false;
            for(int pass=0;pass<6;pass++){
                list.UpdateLayout();
                var item=list.ItemContainerGenerator.ContainerFromIndex(row) as FrameworkElement;
                if(item==null){
                    panel.BringIndexIntoViewPublic(row);
                    list.UpdateLayout();
                    item=list.ItemContainerGenerator.ContainerFromIndex(row) as FrameworkElement;
                    if(item==null)break;
                }
                double gap=item.TranslatePoint(new Point(),panel).Y+part*item.ActualHeight-y;
                if(Math.Abs(gap)<1){settled=true;break;}
                double maxOffset=Math.Max(0,view.ScrollableHeight);
                double target=Math.Max(0,Math.Min(maxOffset,panel.VerticalOffset+gap));
                if(Math.Abs(target-panel.VerticalOffset)<0.5){settled=true;break;}
                view.ScrollToVerticalOffset(target);
            }
            if(!settled){
                var item=list.ItemContainerGenerator.ContainerFromIndex(row) as FrameworkElement;
                double point=item==null?double.NaN:item.TranslatePoint(new Point(),panel).Y+part*item.ActualHeight;
                if(item==null||point<-1||point>view.ViewportHeight+1){
                    panel.BringIndexIntoViewPublic(row);
                    list.UpdateLayout();
                }
            }
            if(keepTop>=0)keepTop=TopPosition();
        }
        void KeepTop(){
            if(keepTop>=0)return;
            keepTop=viewTop;
            var rows=displayRows;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
                if(closed||rows!=displayRows)return;
                double top=keepTop;keepTop=-1;
                if(top>=0)PlaceRow(top,0);
            }));
        }
        ScrollViewer EnsureScroll(){
            if(listScroll==null&&list!=null)listScroll=FindDescendant<ScrollViewer>(list);
            return listScroll;
        }
        static T FindDescendant<T>(DependencyObject root) where T:DependencyObject{
            int count=VisualTreeHelper.GetChildrenCount(root);
            for(int i=0;i<count;i++){
                var child=VisualTreeHelper.GetChild(root,i);
                var match=child as T??FindDescendant<T>(child);
                if(match!=null)return match;
            }
            return null;
        }
        static IList<T> AsList<T>(IEnumerable<T> items){
            if(items==null)return new List<T>();
            var indexed=items as IList<T>;
            return indexed??new List<T>(items);
        }
        static bool SameContent(DiffSnapshotData a,DiffSnapshotData b){
            if(a==null||b==null||a.ErrorMessage!=null||b.ErrorMessage!=null)return false;
            if(a.Version!=null||b.Version!=null)
                return a.Version!=null&&b.Version!=null&&a.Version.BelongsToSameDocumentAs(b.Version)&&a.Version.CompareAge(b.Version)==0;
            if(a.Text==null||b.Text==null)return a.Text==b.Text;
            return ReferenceEquals(a.Text,b.Text)||a.Text.TextLength==b.Text.TextLength&&string.Equals(a.Text.Text,b.Text.Text,StringComparison.Ordinal);
        }

        sealed class SingleSideRowList : IList<DiffRow>, IList {
            readonly string[] lines;
            readonly bool isLeft;
            internal SingleSideRowList(string[] lines,bool isLeft){this.lines=lines??new string[0];this.isLeft=isLeft;}
            public int Count{get{return lines.Length;}}
            public bool IsReadOnly{get{return true;}}
            public bool IsFixedSize{get{return true;}}
            public bool IsSynchronized{get{return false;}}
            public object SyncRoot{get{return this;}}
            public DiffRow this[int index]{
                get{
                    string text=lines[index];
                    return new DiffRow{
                        Kind=DiffRowKind.Equal,
                        LeftLineNumber=isLeft?index+1:0,
                        RightLineNumber=isLeft?0:index+1,
                        LeftText=isLeft?text:"",
                        RightText=isLeft?"":text,
                        ViewKey=this,
                        ViewIndex=index
                    };
                }
                set{throw new NotSupportedException();}
            }
            object IList.this[int index]{get{return this[index];}set{throw new NotSupportedException();}}
            public int IndexOf(DiffRow item){return item!=null&&ReferenceEquals(item.ViewKey,this)&&item.ViewIndex>=0&&item.ViewIndex<lines.Length?item.ViewIndex:-1;}
            int IList.IndexOf(object value){return IndexOf(value as DiffRow);}
            public bool Contains(DiffRow item){return IndexOf(item)>=0;}
            bool IList.Contains(object value){return Contains(value as DiffRow);}
            public void CopyTo(DiffRow[] array,int arrayIndex){for(int i=0;i<lines.Length;i++)array[arrayIndex+i]=this[i];}
            void ICollection.CopyTo(Array array,int index){for(int i=0;i<lines.Length;i++)array.SetValue(this[i],index+i);}
            public IEnumerator<DiffRow> GetEnumerator(){for(int i=0;i<lines.Length;i++)yield return this[i];}
            IEnumerator IEnumerable.GetEnumerator(){return GetEnumerator();}
            public void Add(DiffRow item){throw new NotSupportedException();}
            int IList.Add(object value){throw new NotSupportedException();}
            public void Insert(int index,DiffRow item){throw new NotSupportedException();}
            void IList.Insert(int index,object value){throw new NotSupportedException();}
            public bool Remove(DiffRow item){throw new NotSupportedException();}
            void IList.Remove(object value){throw new NotSupportedException();}
            public void RemoveAt(int index){throw new NotSupportedException();}
            public void Clear(){throw new NotSupportedException();}
        }

        sealed class DiffListBox : ListBox {
            readonly DiffWindow window;
            internal DiffListBox(DiffWindow window){this.window=window;}
            protected override DependencyObject GetContainerForItemOverride(){return new DiffRowItem(window);}
            protected override bool IsItemItsOwnContainerOverride(object item){return item is DiffRowItem;}
            protected override void PrepareContainerForItemOverride(DependencyObject element,object item){
                base.PrepareContainerForItemOverride(element,item);
                var container=element as DiffRowItem;
                if(container!=null)container.Bind(item as DiffRow);
            }
        }

        sealed class DiffTextHost : Decorator {
            readonly DiffWindow window;
            internal DiffTextHost(DiffWindow window){this.window=window;}
            protected override Size MeasureOverride(Size constraint){
                var child=Child;
                if(child==null)return new Size();
                if(window.wordWrap){child.Measure(constraint);return child.DesiredSize;}
                child.Measure(new Size(double.PositiveInfinity,constraint.Height));
                double w=child.DesiredSize.Width;
                if(w>window.maxLineWidth)window.NoteLineWidth(w);
                return new Size(Math.Min(constraint.Width,w),child.DesiredSize.Height);
            }
            protected override Size ArrangeOverride(Size arrangeSize){
                var child=Child;
                if(child==null)return arrangeSize;
                if(window.wordWrap){child.Arrange(new Rect(arrangeSize));return arrangeSize;}
                child.Arrange(new Rect(0,0,Math.Max(arrangeSize.Width,child.DesiredSize.Width),arrangeSize.Height));
                return arrangeSize;
            }
        }

        sealed class DiffRowItem : ListBoxItem {
            readonly DiffWindow window;
            Grid sideGrid, unifiedGrid;
            ColumnDefinition sideLeftNoCol, sideRightNoCol, sideGutterCol, uniLeftNoCol, uniRightNoCol;
            StackPanel sideArrows;
            Button foldBar, toLeft, toRight;
            Border leftNoCell, rightNoCell, leftCell, rightCell, sideGutter, unifiedLeftNoCell, unifiedRightNoCell, unifiedCell;
            DiffTextHost leftHost, rightHost, unifiedHost;
            TextBlock leftNo, rightNo, leftText, rightText, unifiedLeftNo, unifiedRightNo, unifiedPrefix, unifiedText;
            DiffRow row;
            int rowChromeVersion;
            string leftNoBg, rightNoBg, unifiedNoBg;
            internal DiffRowItem(DiffWindow window){
                this.window=window;
                rowChromeVersion=window.chromeVersion;
                Template=window.rowItemTemplate;FocusVisualStyle=null;Padding=new Thickness(0);Margin=new Thickness(0);BorderThickness=new Thickness(0);
                HorizontalContentAlignment=HorizontalAlignment.Stretch;
                SetResourceReference(ForegroundProperty,"Ink");
            }
            internal void SyncChrome(){
                rowChromeVersion=window.chromeVersion;
                if(foldBar!=null&&row!=null&&row.Kind==DiffRowKind.FoldedContext)
                    foldBar.Content=string.Format(CultureInfo.CurrentCulture,window.foldFormat,row.FoldedCount);
                if(sideGrid!=null){
                    leftNo.FontFamily=window.codeFont;rightNo.FontFamily=window.codeFont;
                    leftText.FontFamily=window.codeFont;rightText.FontFamily=window.codeFont;
                    SetTipAndName(toRight,window.T("오른쪽 문서에 복사"));
                    SetTipAndName(toLeft,window.T("왼쪽 문서에 복사"));
                }
                if(unifiedGrid!=null){
                    unifiedLeftNo.FontFamily=window.codeFont;unifiedRightNo.FontFamily=window.codeFont;
                    unifiedPrefix.FontFamily=window.codeFont;unifiedText.FontFamily=window.codeFont;
                }
            }
            internal void SyncNumberWidths(){
                if(sideLeftNoCol!=null){
                    double w=window.sideNumberWidth;
                    if(sideLeftNoCol.Width.Value!=w)sideLeftNoCol.Width=new GridLength(w);
                    if(sideRightNoCol.Width.Value!=w)sideRightNoCol.Width=new GridLength(w);
                }
                if(uniLeftNoCol!=null){
                    double w=window.unifiedNumberWidth;
                    if(uniLeftNoCol.Width.Value!=w)uniLeftNoCol.Width=new GridLength(w);
                    if(uniRightNoCol.Width.Value!=w)uniRightNoCol.Width=new GridLength(w);
                }
            }
            internal void SyncGutter(){
                if(sideGutterCol==null)return;
                bool show=window.ShowGutter;
                double width=show?GutterWidth:1;
                if(sideGutterCol.Width.Value!=width)sideGutterCol.Width=new GridLength(width);
                sideGutter.BorderThickness=show?new Thickness(1,0,1,0):new Thickness(1,0,0,0);
                sideArrows.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            }
            internal void SyncWrap(){
                bool wrap=window.wordWrap;
                var mode=wrap?TextWrapping.Wrap:TextWrapping.NoWrap;
                Transform tf=wrap?null:window.hTransform;
                if(leftText!=null){leftText.TextWrapping=mode;leftText.RenderTransform=tf;leftHost.InvalidateMeasure();}
                if(rightText!=null){rightText.TextWrapping=mode;rightText.RenderTransform=tf;rightHost.InvalidateMeasure();}
                if(unifiedText!=null){unifiedText.TextWrapping=mode;unifiedText.RenderTransform=tf;unifiedHost.InvalidateMeasure();}
            }
            internal void Bind(DiffRow value){
                row=value;
                if(row==null){Content=null;return;}
                if(rowChromeVersion!=window.chromeVersion)SyncChrome();
                if(row.Kind==DiffRowKind.FoldedContext)BindFold();
                else if(window.unified)BindUnified();
                else BindSide();
                UpdateSelection();
            }
            void BindFold(){
                if(foldBar==null){
                    foldBar=new Button {Template=window.foldTemplate,Height=FoldRowHeight-2,Margin=new Thickness(4,1,4,1),Padding=new Thickness(12,0,12,0),FontSize=CaptionSize,
                        Focusable=false,Cursor=Cursors.Hand,HorizontalAlignment=HorizontalAlignment.Stretch};
                    foldBar.SetResourceReference(ForegroundProperty,"Muted");
                    foldBar.Click+=delegate{if(row!=null&&row.Kind==DiffRowKind.FoldedContext)window.ExpandFold(row.FoldId);};
                }
                foldBar.Content=string.Format(CultureInfo.CurrentCulture,window.foldFormat,row.FoldedCount);
                Content=foldBar;
            }
            void EnsureSide(){
                if(sideGrid!=null)return;
                sideGrid=new Grid {MinHeight=RowHeight};
                sideLeftNoCol=new ColumnDefinition {Width=new GridLength(window.sideNumberWidth)};sideGrid.ColumnDefinitions.Add(sideLeftNoCol);
                AddColumn(sideGrid,0);
                sideGutterCol=new ColumnDefinition {Width=new GridLength(window.ShowGutter?GutterWidth:1)};sideGrid.ColumnDefinitions.Add(sideGutterCol);
                sideRightNoCol=new ColumnDefinition {Width=new GridLength(window.sideNumberWidth)};sideGrid.ColumnDefinitions.Add(sideRightNoCol);
                AddColumn(sideGrid,0);
                leftNoCell=window.NumberCell(out leftNo);leftNoCell.SetResourceReference(Border.BorderBrushProperty,"Ink");Place(sideGrid,leftNoCell,0);
                leftCell=window.TextCell(out leftText,out leftHost);Place(sideGrid,leftCell,1);
                toLeft=window.GutterButton(false);toRight=window.GutterButton(true);
                toLeft.Click+=delegate{if(row!=null)window.CopyHunk(row.HunkIndex,false);};
                toRight.Click+=delegate{if(row!=null)window.CopyHunk(row.HunkIndex,true);};
                sideArrows=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,2,0,0)};
                sideArrows.Children.Add(toLeft);sideArrows.Children.Add(toRight);
                sideGutter=new Border {Child=sideArrows,BorderThickness=new Thickness(1,0,0,0)};
                sideGutter.SetResourceReference(Border.BorderBrushProperty,"Line");
                Place(sideGrid,sideGutter,2);
                rightNoCell=window.NumberCell(out rightNo);Place(sideGrid,rightNoCell,3);
                rightCell=window.TextCell(out rightText,out rightHost);Place(sideGrid,rightCell,4);
            }
            void BindSide(){
                EnsureSide();
                SyncGutter();
                SyncNumberWidths();
                SyncWrap();
                var kind=row.Kind;
                bool hasLeft=kind!=DiffRowKind.Added&&(kind!=DiffRowKind.Equal||row.LeftLineNumber>0);
                bool hasRight=kind!=DiffRowKind.Deleted&&(kind!=DiffRowKind.Equal||row.RightLineNumber>0);
                leftNo.Text=hasLeft?LineNumber(row.LeftLineNumber):"";
                rightNo.Text=hasRight?LineNumber(row.RightLineNumber):"";
                leftNoBg=kind==DiffRowKind.Deleted||kind==DiffRowKind.Modified?"DiffDelBg":kind==DiffRowKind.Added?"DiffPadBg":null;
                rightNoBg=kind==DiffRowKind.Added||kind==DiffRowKind.Modified?"DiffAddBg":kind==DiffRowKind.Deleted?"DiffPadBg":null;
                SetBackground(leftCell,leftNoBg);
                SetBackground(rightCell,rightNoBg);
                DiffSpan[] leftSpans=null,rightSpans=null;
                if(kind==DiffRowKind.Modified)window.GetIntraSpans(row,out leftSpans,out rightSpans);
                window.FillRuns(leftText,hasLeft?row.LeftText:null,leftSpans,"DiffDelWordBg");
                window.FillRuns(rightText,hasRight?row.RightText:null,rightSpans,"DiffAddWordBg");
                UpdateArrows();
                Content=sideGrid;
            }
            internal void UpdateArrows(){
                if(toLeft==null)return;
                bool first=row!=null&&row.IsHunkFirstRow&&IsChange(row.Kind);
                toRight.Visibility=first&&window.canApplyRight?Visibility.Visible:Visibility.Collapsed;
                toLeft.Visibility=first&&window.canApplyLeft?Visibility.Visible:Visibility.Collapsed;
            }
            void EnsureUnified(){
                if(unifiedGrid!=null)return;
                unifiedGrid=new Grid {MinHeight=RowHeight};
                uniLeftNoCol=new ColumnDefinition {Width=new GridLength(window.unifiedNumberWidth)};unifiedGrid.ColumnDefinitions.Add(uniLeftNoCol);
                uniRightNoCol=new ColumnDefinition {Width=new GridLength(window.unifiedNumberWidth)};unifiedGrid.ColumnDefinitions.Add(uniRightNoCol);
                AddColumn(unifiedGrid,PrefixWidth);AddColumn(unifiedGrid,0);
                unifiedLeftNoCell=window.NumberCell(out unifiedLeftNo);unifiedLeftNoCell.SetResourceReference(Border.BorderBrushProperty,"Ink");Place(unifiedGrid,unifiedLeftNoCell,0);
                unifiedRightNoCell=window.NumberCell(out unifiedRightNo);Place(unifiedGrid,unifiedRightNoCell,1);
                unifiedCell=new Border();Grid.SetColumnSpan(unifiedCell,2);Place(unifiedGrid,unifiedCell,2);
                unifiedPrefix=new TextBlock {FontFamily=window.codeFont,FontSize=TextSize,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,2,0,0)};
                Place(unifiedGrid,unifiedPrefix,2);
                TextBlock text;
                var textCell=window.TextCell(out text,out unifiedHost);unifiedText=text;
                Place(unifiedGrid,textCell,3);
            }
            void BindUnified(){
                EnsureUnified();
                SyncNumberWidths();
                SyncWrap();
                string prefix=" ",background=null,wordBrush=null,prefixBrush="Muted",text;
                DiffSpan[] spans=null,unused;
                switch(row.Kind){
                    case DiffRowKind.Added:prefix="+";background="DiffAddBg";wordBrush="DiffAddWordBg";prefixBrush="DiffStatAdd";text=row.RightText;window.GetIntraSpans(row,out unused,out spans);break;
                    case DiffRowKind.Deleted:prefix="-";background="DiffDelBg";wordBrush="DiffDelWordBg";prefixBrush="DiffStatDel";text=row.LeftText;window.GetIntraSpans(row,out spans,out unused);break;
                    case DiffRowKind.Modified:prefix="~";background="DiffAddBg";wordBrush="DiffAddWordBg";prefixBrush="Muted";text=row.RightText;window.GetIntraSpans(row,out unused,out spans);break;
                    default:text=row.RightLineNumber>0?row.RightText:row.LeftText;break;
                }
                unifiedLeftNo.Text=row.Kind==DiffRowKind.Added?"":LineNumber(row.LeftLineNumber);
                unifiedRightNo.Text=row.Kind==DiffRowKind.Deleted?"":LineNumber(row.RightLineNumber);
                unifiedPrefix.Text=prefix;
                unifiedPrefix.SetResourceReference(TextBlock.ForegroundProperty,prefixBrush);
                unifiedNoBg=background;
                SetBackground(unifiedCell,background);
                window.FillRuns(unifiedText,text,spans,wordBrush);
                Content=unifiedGrid;
            }
            void UpdateSelection(){
                bool selected=IsSelected;
                MarkNumber(leftNoCell,leftNo,selected,leftNoBg,true);MarkNumber(rightNoCell,rightNo,selected,rightNoBg,false);
                MarkNumber(unifiedLeftNoCell,unifiedLeftNo,selected,unifiedNoBg,true);MarkNumber(unifiedRightNoCell,unifiedRightNo,selected,unifiedNoBg,false);
            }
            static void MarkNumber(Border cell,TextBlock number,bool selected,string normalBg,bool edgeBar){
                if(cell==null)return;
                SetBackground(cell,normalBg);
                if(edgeBar){
                    cell.BorderThickness=selected?new Thickness(2,0,0,0):new Thickness(0);
                    cell.Padding=selected?new Thickness(0):new Thickness(2,0,0,0);
                }
                number.FontWeight=selected?FontWeights.Bold:FontWeights.Normal;
                number.SetResourceReference(TextBlock.ForegroundProperty,selected?"Ink":"Muted");
            }
            protected override void OnSelected(RoutedEventArgs e){base.OnSelected(e);UpdateSelection();}
            protected override void OnUnselected(RoutedEventArgs e){base.OnUnselected(e);UpdateSelection();}
        }

        sealed class DiffOverview : FrameworkElement {
            internal static readonly DependencyProperty AddBrushProperty=RegisterBrush("AddBrush");
            internal static readonly DependencyProperty DeleteBrushProperty=RegisterBrush("DeleteBrush");
            internal static readonly DependencyProperty ViewportBrushProperty=RegisterBrush("ViewportBrush");
            const double MinMarkHeight=2, MarkInset=2;
            internal Action<double> Jumped;
            int total;
            int[] starts, ends;
            byte[] kinds;
            double viewTop, viewSize, viewExtent;
            static DependencyProperty RegisterBrush(string name){
                return DependencyProperty.Register(name,typeof(Brush),typeof(DiffOverview),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
            }
            internal DiffOverview(){
                SetResourceReference(AddBrushProperty,"DiffMarkAdd");
                SetResourceReference(DeleteBrushProperty,"DiffMarkDel");
                SetResourceReference(ViewportBrushProperty,"Hover");
                Cursor=Cursors.Hand;
            }
            internal void SetData(int rowCount,int[] rowStarts,int[] rowEnds,byte[] markKinds){
                total=rowCount;starts=rowStarts;ends=rowEnds;kinds=markKinds;InvalidateVisual();
            }
            internal void SetViewport(double top,double size,double extent){
                if(top==viewTop&&size==viewSize&&extent==viewExtent)return;
                viewTop=top;viewSize=size;viewExtent=extent;InvalidateVisual();
            }
            protected override void OnRender(DrawingContext dc){
                double width=ActualWidth,height=ActualHeight;
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,width,height));
                if(height<=0||width<=0)return;
                var viewport=(Brush)GetValue(ViewportBrushProperty);
                if(viewport!=null&&viewExtent>0&&viewSize<viewExtent){
                    double y=viewTop/viewExtent*height,h=Math.Max(MinMarkHeight,viewSize/viewExtent*height);
                    dc.DrawRectangle(viewport,null,new Rect(0,Math.Max(0,Math.Min(y,height-h)),width,h));
                }
                if(total<=0||starts==null)return;
                var add=(Brush)GetValue(AddBrushProperty);var del=(Brush)GetValue(DeleteBrushProperty);
                double markWidth=Math.Max(1,width-MarkInset*2);
                double half=markWidth/2;
                for(int i=0;i<starts.Length;i++){
                    if(starts[i]<0)continue;
                    double y=Math.Max(0,Math.Min(starts[i]/(double)total*height,height-MinMarkHeight));
                    double h=Math.Max(MinMarkHeight,(ends[i]-starts[i]+1)/(double)total*height);
                    if(y+h>height)h=Math.Max(1,height-y);
                    if(kinds[i]==MarkAdd){if(add!=null)dc.DrawRectangle(add,null,new Rect(MarkInset,y,markWidth,h));}
                    else if(kinds[i]==MarkDel){if(del!=null)dc.DrawRectangle(del,null,new Rect(MarkInset,y,markWidth,h));}
                    else{
                        if(del!=null)dc.DrawRectangle(del,null,new Rect(MarkInset,y,half,h));
                        if(add!=null)dc.DrawRectangle(add,null,new Rect(MarkInset+half,y,markWidth-half,h));
                    }
                }
            }
            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
                base.OnMouseLeftButtonDown(e);
                if(total<=0)return;
                CaptureMouse();Jump(e);e.Handled=true;
            }
            protected override void OnMouseMove(MouseEventArgs e){
                base.OnMouseMove(e);
                if(IsMouseCaptured)Jump(e);
            }
            protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){
                base.OnMouseLeftButtonUp(e);
                if(IsMouseCaptured){ReleaseMouseCapture();e.Handled=true;}
            }
            void Jump(MouseEventArgs e){
                double height=ActualHeight;
                if(height<=0||Jumped==null)return;
                Jumped(Math.Max(0,Math.Min(1,e.GetPosition(this).Y/height)));
            }
        }
    }
}
