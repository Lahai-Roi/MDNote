using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MDNote {
public partial class MainWindow {
    bool readingImmersion,changingImmersionBounds;int immersionFadeVersion;
    bool immersionTransitioning;
    bool? immersionPendingTarget;
    ImmersionState immersionSaved;
    MenuItem readingImmersionToggle;
#if PROBES
    internal static Rect? ImmersionMonitorProbe=null;
#endif
    sealed class ImmersionState {
        internal WindowState State;internal Rect Bounds;internal WindowStyle Style;internal ResizeMode Resize;
        internal Visibility TopBar,Status,OutlineHost;internal bool UpdateStripShown;
        internal DocumentTab EditTab;internal bool EditSourceView,EditBlank;internal bool? ChosenSourceView;
    }
    internal bool ReadingImmersed {get{return readingImmersion;}}

    void BuildReadingImmersionItem(MenuItem view){
        var item=readingImmersionToggle=new MenuItem {Header="몰입형 읽기 모드",IsCheckable=true,IsChecked=false};
        item.Click+=delegate{bool on=item.IsChecked;Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{SetReadingImmersion(on);}));};
        view.Items.Add(item);
    }
    void SyncImmersionToggle(){if(readingImmersionToggle!=null&&readingImmersionToggle.IsChecked!=readingImmersion)readingImmersionToggle.IsChecked=readingImmersion;}
    internal async void SetReadingImmersion(bool on){
        if(immersionTransitioning){immersionPendingTarget=on;return;}
        if(EditorOwnsComposition()){
            RunAfterEditorComposition("reading immersion",delegate{
                if(!EditorOwnsComposition())SetReadingImmersion(on);
                else SyncImmersionToggle();
            });
            return;
        }
        immersionTransitioning=true;
        try{
            do{
                immersionPendingTarget=null;
                if(fileOpenClosed||!IsLoaded||DocumentActionBlocked||on==readingImmersion)break;
                if(!on)ExitReadingImmersion();
                else if(editing)await EnterImmersionFromEditing();
                else EnterReadingImmersion();
                if(!immersionPendingTarget.HasValue)break;
                on=immersionPendingTarget.Value;
            }while(!fileOpenClosed);
        }finally{
            immersionPendingTarget=null;immersionTransitioning=false;
            if(!fileOpenClosed)SyncImmersionToggle();
        }
    }

    async System.Threading.Tasks.Task EnterImmersionFromEditing(){
        var tab=activeDocument;
        var editor=source;
        var document=editor==null?null:editor.Document;
        bool editSourceView=preview!=null&&preview.IsChecked==true;
        ReadingAnchor anchor=null;
        if(!HasUnsavedChanges&&ReadingSurfaceReady()){
            if(fileOpenClosed||DocumentActionBlocked||!editing||!Object.ReferenceEquals(tab,activeDocument)||
                !Object.ReferenceEquals(editor,source)||!Object.ReferenceEquals(document,editor.Document)||EditorOwnsComposition())return;
            anchor=CaptureReadingAnchor();
            bool clean=await RunModalDialogAsync(delegate{
                if(fileOpenClosed||documentOperationBusy||SaveAlreadyPending||!editing||!Object.ReferenceEquals(tab,activeDocument)||
                    !Object.ReferenceEquals(editor,source)||!Object.ReferenceEquals(document,editor.Document)||EditorOwnsComposition()||
                    HasConfirmedUnsavedChanges())return System.Threading.Tasks.Task.FromResult(false);
                ViewHold.End(editor);
                SetModeCore(false,false,false);
                return System.Threading.Tasks.Task.FromResult(true);
            });
            if(!clean)anchor=null;
        }
        if(anchor==null){
            if(fileOpenClosed||DocumentActionBlocked||!editing||!Object.ReferenceEquals(tab,activeDocument)||
                !Object.ReferenceEquals(editor,source)||editor!=null&&!Object.ReferenceEquals(document,editor.Document)||EditorOwnsComposition())return;
            if(!(await ConfirmAndExitEditingAsync()))return;
        }
        if(fileOpenClosed||DocumentActionBlocked||editing||readingImmersion||!IsLoaded||!Object.ReferenceEquals(tab,activeDocument))return;
        if(anchor!=null&&(!Object.ReferenceEquals(editor,source)||!Object.ReferenceEquals(document,source.Document)))anchor=null;
        EnterReadingImmersion(anchor);
        if(fileOpenClosed)return;
        if(readingImmersion&&immersionSaved!=null){
            immersionSaved.EditTab=tab;immersionSaved.EditSourceView=editSourceView;
            immersionSaved.EditBlank=CanReuseUntouchedBlankTab();
            preview.Checked+=NoteImmersionSourceView;preview.Unchecked+=NoteImmersionSourceView;
        }else SetModeRestoring(true,editSourceView);
    }
    void NoteImmersionSourceView(object sender,RoutedEventArgs e){
        var saved=immersionSaved;
        if(!loading&&readingImmersion&&editing&&!PlainText&&saved!=null&&Object.ReferenceEquals(saved.EditTab,activeDocument))
            saved.ChosenSourceView=preview.IsChecked==true;
    }
    void EnterReadingImmersion(ReadingAnchor prepared=null){
        CommitCompositionBeforeViewChange();
        Rect monitor;if(!TryImmersionMonitor(out monitor))return;
        if(LivePreviewAttached)livePreview.ReleaseTableWidthScroll();
        bool keepCaret=editing&&CaretLineOnScreen();var anchor=keepCaret?null:(prepared??CaptureReadingAnchor());
        var saved=new ImmersionState();
        saved.State=WindowState==WindowState.Minimized?lastRestorableState:WindowState;
        Rect bounds=WindowState==WindowState.Normal?new Rect(Left,Top,ActualWidth,ActualHeight):RestoreBounds;
        if(!UsablePlacement(bounds))bounds=UsablePlacement(RestoreBounds)?RestoreBounds:requestedPlacement;
        saved.Bounds=bounds;saved.Style=WindowStyle;saved.Resize=ResizeMode;
        saved.TopBar=topBarHost==null?Visibility.Visible:topBarHost.Visibility;saved.Status=statusBar.Visibility;saved.OutlineHost=outlineHost.Visibility;
        saved.UpdateStripShown=updateStrip!=null&&updateStrip.Visibility==Visibility.Visible;
        CloseRibbonPopups();
        immersionSaved=saved;readingImmersion=true;
        HideContentForImmersionSwitch();
        if(fileOpenClosed)return;
        changingImmersionBounds=true;
        try{
            /* WindowStyle.None on a maximized window keeps the work-area clamp and leaves the taskbar visible. */
            if(WindowState!=WindowState.Normal)WindowState=WindowState.Normal;
            ResizeMode=ResizeMode.NoResize;WindowStyle=WindowStyle.None;
            Left=monitor.Left;Top=monitor.Top;Width=monitor.Width;Height=monitor.Height;
            lastRestorableState=WindowState.Normal;
        }finally{changingImmersionBounds=false;}
        HideImmersionChrome();HookImmersionHover();
        SetImmersionInsets(monitor.Width);
        if(prepared!=null&&LivePreviewAttached&&HeadingFold.HasAny(source.Document))livePreview.ReapplyHeadingFolds();
        UpdateLayout();
        if(area.ActualWidth!=monitor.Width)ApplyPageInsets();
        KeepReadingPlace(keepCaret,anchor);
        if(IsActive&&source!=null)source.Focus();
        if(immersionBarPinned)ShowImmersionBar();
        ShowContentAfterImmersionSwitch();
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]static extern int DwmFlush();
    void HideContentForImmersionSwitch(){
        immersionFadeVersion++;
        viewTransition=false;viewTransitionVersion++;ClearTransitionMask();
        SetResourceReference(BackgroundProperty,"Canvas");
        root.BeginAnimation(UIElement.OpacityProperty,null);root.Opacity=0;
        if(Program.IsSelfTest||!IsVisible||WindowState==WindowState.Minimized)return;
        UpdateLayout();
        Dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate{}));
        if(fileOpenClosed)return;
        try{DwmFlush();DwmFlush();}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
    void ShowContentAfterImmersionSwitch(){
        if(Program.IsSelfTest){root.BeginAnimation(UIElement.OpacityProperty,null);root.Opacity=1;return;}
        int fadeVersion=immersionFadeVersion;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate{
            if(fileOpenClosed||fadeVersion!=immersionFadeVersion)return;
            if(viewTransition){viewTransition=false;viewTransitionVersion++;}
            ClearTransitionMask();
            if(readingImmersion){
                UpdateLayout();
                Thickness inner,margin;
                GetReadingColumn(ReadingAreaWidth(),readingWidth,out inner,out margin);
                var anchor=editing||!ReadingColumnReflows(inner)?null:CaptureReadingAnchor();
                ApplyPageInsets();
                if(anchor!=null)RestoreReadingAnchor(anchor);
            }
            root.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,new Duration(TimeSpan.FromMilliseconds(120))));
        }));
    }
    void KeepReadingPlace(bool keepCaret,ReadingAnchor anchor){
        if(keepCaret){PositionCaretInView();return;}
        RestoreReadingAnchor(anchor);
        var focus=FocusSurface.Of(source);if(focus!=null)focus.KeepViewAfterBulkEdit();
    }
    void CloseRibbonPopups(){
        if(sizes!=null&&sizes.IsDropDownOpen)sizes.IsDropDownOpen=false;
        if(colorPopup!=null&&colorPopup.IsOpen)colorPopup.IsOpen=false;
        if(headingMenu!=null&&headingMenu.IsOpen)headingMenu.IsOpen=false;
        if(tablePickerMenu!=null&&tablePickerMenu.IsOpen)tablePickerMenu.IsOpen=false;
        if(ribbonOverflowMenu!=null&&ribbonOverflowMenu.IsOpen)ribbonOverflowMenu.IsOpen=false;
    }

    void ExitReadingImmersion(){
        CommitReadingWidth(false);
        HideImmersionBar();
        var saved=immersionSaved;
        if(saved==null){readingImmersion=false;return;}
        StopTrackingImmersionEdit(saved);
        CommitCompositionBeforeViewChange();
        immersionFadeVersion++;
        root.BeginAnimation(UIElement.OpacityProperty,null);root.Opacity=1;
        viewTransition=false;viewTransitionVersion++;ClearTransitionMask();
        bool keepCaret=editing&&CaretLineOnScreen();var anchor=keepCaret?null:CaptureReadingAnchor();
        changingImmersionBounds=true;
        try{
            if(WindowState!=WindowState.Normal)WindowState=WindowState.Normal;
            WindowStyle=saved.Style;ResizeMode=saved.Resize;
            Rect bounds=saved.Bounds;
            if(!Program.IsSelfTest&&UsablePlacement(bounds)){Rect work=WorkAreaFor(bounds);if(work.Width>0&&work.Height>0&&!work.IntersectsWith(bounds))bounds=ClampPlacement(bounds,work);}
            if(UsablePlacement(bounds)){Left=bounds.Left;Top=bounds.Top;Width=Math.Max(MinWidth,bounds.Width);Height=Math.Max(MinHeight,bounds.Height);}
            readingImmersion=false;immersionSaved=null;
            lastRestorableState=saved.State==WindowState.Maximized?WindowState.Maximized:WindowState.Normal;
            if(saved.State==WindowState.Maximized)WindowState=WindowState.Maximized;
        }finally{changingImmersionBounds=false;readingImmersion=false;immersionSaved=null;}
        CloseRibbonPopups();
        var editTab=saved.EditTab;
        bool? resume=editTab!=null&&Object.ReferenceEquals(editTab,activeDocument)&&!editing&&anchor!=null
            ?(bool?)((saved.ChosenSourceView??saved.EditSourceView)&&!PlainText):null;
        ShowImmersionChrome(saved,resume);
        ApplyTitleTheme();
        if(WindowState==WindowState.Normal)RefreshReservedPlacement();
        if(resume.HasValue)RestoreSurfaceAnchor(anchor);
        else{UpdateLayout();ApplyPageInsets();KeepReadingPlace(keepCaret,anchor);}
        if(editTab!=null&&!resume.HasValue){
            bool requestedSourceView=saved.ChosenSourceView??saved.EditSourceView;
            if(Object.ReferenceEquals(editTab,activeDocument)){
                bool sourceView=requestedSourceView&&!PlainText;
                if(!editing)SetModeRestoring(true,sourceView);
                else if((preview.IsChecked==true)!=sourceView)preview.IsChecked=sourceView;
            }else if(documents.Contains(editTab)){
                editTab.Editing=true;
                editTab.Preview=requestedSourceView&&!editTab.PlainText;
            }
        }
        if(IsActive&&source!=null)source.Focus();
    }

    bool TryImmersionMonitor(out Rect monitor){
#if PROBES
        if(ImmersionMonitorProbe.HasValue){monitor=ImmersionMonitorProbe.Value;return monitor.Width>0&&monitor.Height>0;}
#endif
        if(Program.IsSelfTest){monitor=new Rect(-20000,-20000,1600,1000);return true;}
        monitor=Rect.Empty;
        IntPtr handle=new WindowInteropHelper(this).Handle;if(handle==IntPtr.Zero)return false;
        MonitorArea.PixelRect pixels;if(!MonitorArea.TryMonitorFromWindow(handle,out pixels)||pixels.Width<=0||pixels.Height<=0)return false;
        var presentation=PresentationSource.FromVisual(this);
        Matrix toDip=presentation!=null&&presentation.CompositionTarget!=null?presentation.CompositionTarget.TransformFromDevice:Matrix.Identity;
        Point first=toDip.Transform(new Point(pixels.Left,pixels.Top)),last=toDip.Transform(new Point(pixels.Left+pixels.Width,pixels.Top+pixels.Height));
        monitor=new Rect(first,last);
        return monitor.Width>0&&monitor.Height>0;
    }

    bool TryImmersionPlacement(out Rect bounds,out WindowState state){
        bounds=Rect.Empty;state=WindowState.Normal;
        if(!readingImmersion||immersionSaved==null||!UsablePlacement(immersionSaved.Bounds))return false;
        bounds=immersionSaved.Bounds;state=immersionSaved.State==WindowState.Maximized?WindowState.Maximized:WindowState.Normal;return true;
    }

    internal void HideImmersionChrome(){
        if(!readingImmersion)return;
        CollapseChrome(topBarHost);CollapseChrome(documentTabs);CollapseChrome(ribbonHost);CollapseChrome(tableToolsHost);
        CollapseChrome(statusBar);CollapseChrome(updateStrip);CollapseChrome(outlineHost);CollapseChrome(outlineGrip);
        SyncFolderSearch();
    }
    static void CollapseChrome(UIElement element){if(element!=null&&element.Visibility!=Visibility.Collapsed)element.Visibility=Visibility.Collapsed;}
    void ShowImmersionChrome(ImmersionState saved,bool? resume){
        if(topBarHost!=null)topBarHost.Visibility=saved.TopBar;
        statusBar.Visibility=saved.Status;
        outlineHost.Visibility=saved.OutlineHost;
        outlineGrip.Visibility=outline.Visibility;
        documentTabs.Visibility=openInTabs||documents.Count>1?Visibility.Visible:Visibility.Collapsed;
        if(updateStrip!=null)updateStrip.Visibility=saved.UpdateStripShown?Visibility.Visible:Visibility.Collapsed;
        textGutter.ClearValue(FrameworkElement.MarginProperty);area.ClearValue(FrameworkElement.MarginProperty);searchHost.ClearValue(FrameworkElement.MarginProperty);
        if(resume.HasValue)SetModeCore(true,resume.Value,false);
        else LayoutMode();
        if(tableToolsBuilt)ApplyTableToolsVisibility();
        SyncFolderSearch();
    }
    void NoteImmersionUpdateStrip(bool shown){
        if(!readingImmersion||immersionSaved==null)return;
        immersionSaved.UpdateStripShown=shown;CollapseChrome(updateStrip);
    }

    double ReadingAreaWidth(){return area.ActualWidth>0?area.ActualWidth:ActualWidth;}
    void GetReadingColumn(double available,int value,out Thickness inner,out Thickness margin){
        bool gutter=textGutter.Visibility==Visibility.Visible;
        double numbers=gutter?textGutter.WidthForLines(source.Document.LineCount,VisualTreeHelper.GetDpi(this).PixelsPerDip):0;
        double column=ImmersionColumnWidth(fontSize,available,value);
        double start=WholePixels(source,Math.Max(Math.Floor((available-column)/2),gutter?numbers+8:20));
        double right=WholePixels(source,Math.Max(16,Math.Floor(available-start-column)));
        inner=new Thickness(start-numbers,0,right,0);
        margin=new Thickness(gutter?Math.Max(0,start-8-numbers):0,0,0,0);
    }
    bool ReadingColumnReflows(Thickness inner){
        var old=source.Padding;
        return old.Left+old.Right!=inner.Left+inner.Right;
    }
    void SetReadingColumn(Thickness inner,Thickness margin){
        if(source.Padding!=inner){
            if(LivePreviewAttached&&ReadingColumnReflows(inner))livePreview.PrepareTableWidthChange();
            source.Padding=inner;
        }
        if(textGutter.Margin!=margin)textGutter.Margin=margin;
        if(immersionBar!=null&&immersionBar.IsOpen){
            if(immersionBarBack.Width!=ActualWidth)immersionBarBack.Width=ActualWidth;
            if(immersionBarWidth!=null&&!immersionBarWidth.IsMouseCaptureWithin)SyncImmersionWidthSlider();
        }
    }
    void ApplyImmersionInsets(){SetImmersionInsets(ReadingAreaWidth());}
    void SetImmersionInsets(double available){
        Thickness inner,margin;
        GetReadingColumn(available,readingWidth,out inner,out margin);
        SetReadingColumn(inner,margin);
        bool searchOpen=searchHost.Visibility==Visibility.Visible;
        var areaTop=new Thickness(0,immersionBarPinned&&!searchOpen?ImmersionBarHeight:0,0,0);
        var searchTop=new Thickness(0,searchOpen?ImmersionBarHeight:0,0,0);
        if(area.Margin!=areaTop)area.Margin=areaTop;
        if(searchHost.Margin!=searchTop)searchHost.Margin=searchTop;
        SetSourceScrollBarTop(immersionBarPinned||searchOpen?0:ImmersionBarHeight);
    }
    void SetSourceScrollBarTop(double top){
        var viewer=source==null||source.Template==null?null:source.Template.FindName("PART_ScrollViewer",source) as ScrollViewer;
        if(viewer==null)return;
        if(viewer.Template==null)viewer.ApplyTemplate();
        var bar=viewer.Template==null?null:viewer.Template.FindName("PART_VerticalScrollBar",viewer) as ScrollBar;
        if(bar==null)return;
        var margin=new Thickness(bar.Margin.Left,top,bar.Margin.Right,bar.Margin.Bottom);
        if(bar.Margin!=margin)bar.Margin=margin;
    }
#if PROBES
    internal double ImmersionProbeScrollBarTop {get{
        var viewer=source.Template==null?null:source.Template.FindName("PART_ScrollViewer",source) as ScrollViewer;
        var bar=viewer==null||viewer.Template==null?null:viewer.Template.FindName("PART_VerticalScrollBar",viewer) as ScrollBar;
        return bar==null?-1:bar.Margin.Top;}}
#endif
    internal static double ImmersionColumnWidth(double baseFont,double available){return ImmersionColumnWidth(baseFont,available,ViewPreferences.ReadingWidthDefault);}
    internal static double ImmersionColumnWidth(double baseFont,double available,int em){
        double scale=em/(double)ViewPreferences.ReadingWidthDefault;
        double column=Math.Max(680*scale,Math.Min(920*scale,baseFont*em));
        return Math.Max(Math.Min(320,Math.Max(0,available)),Math.Min(column,available-64));
    }

    bool TryReadingPageKey(Key key,ModifierKeys modifiers){
        if(key!=Key.Space||editing||loading||documentOperationBusy||source==null)return false;
        if((modifiers&~ModifierKeys.Shift)!=ModifierKeys.None)return false;
        bool focused=EditorOwnsKeyboard();
        if(!focused||source.OwnsActiveComposition)return false;
        if(ImmersionPopupOpen())return false;
        PageReadingView((modifiers&ModifierKeys.Shift)!=0?-1:1);
        return true;
    }
    internal void PageReadingView(int direction){
        ViewHold.End(source);
        double line=ReadingLineHeight();
        double step=ReadingPageStep(source.ViewportHeight,line);
        double max=Math.Max(0,source.ExtentHeight-source.ViewportHeight);
        double target=Math.Max(0,Math.Min(max,source.VerticalOffset+direction*step));
        if(Math.Abs(target-source.VerticalOffset)>.01)source.ScrollToVerticalOffset(target);
    }
    internal double ReadingLineHeight(){
        double line=TextBlock.GetLineHeight(source);
        if(Double.IsNaN(line)||line<=0){var view=source.TextArea.TextView;line=view!=null&&view.DefaultLineHeight>0?view.DefaultLineHeight:source.FontSize*1.5;}
        return line;
    }
    internal static double ReadingPageStep(double viewport,double line){return Math.Max(line,viewport-1.5*line);}

    bool ReadingImmersionEscape(){
        if(!readingImmersion)return false;
        if(source!=null&&source.OwnsActiveComposition)return false;
        if(ImmersionPopupOpen())return false;
        if(DocumentActionBlocked){SyncImmersionToggle();return true;}
        SetReadingImmersion(false);
        return true;
    }
    bool ImmersionPopupOpen(){
        if(colorPopup!=null&&colorPopup.IsOpen)return true;
        if(tablePickerMenu!=null&&tablePickerMenu.IsOpen)return true;
        if(headingMenu!=null&&headingMenu.IsOpen)return true;
        if(saveMenu.IsOpen||sizes.IsDropDownOpen&&sizes.IsVisible)return true;
        var focused=Keyboard.FocusedElement as DependencyObject;
        for(var at=focused;at!=null;at=ImmersionParent(at))if(at is MenuItem||at is MenuBase||at is Popup)return true;
        var visual=focused as Visual;
        if(visual!=null){var owner=PresentationSource.FromVisual(visual);if(owner!=null&&owner.RootVisual!=null&&!(owner.RootVisual is Window))return true;}
        return false;
    }
    static DependencyObject ImmersionParent(DependencyObject at){
        DependencyObject parent=null;
        if(at is Visual||at is System.Windows.Media.Media3D.Visual3D)parent=VisualTreeHelper.GetParent(at);
        return parent??LogicalTreeHelper.GetParent(at);
    }

    Popup immersionBar;Border immersionBarBack;Button immersionBarPin,immersionBarEdit;TextBlock immersionBarTitle,immersionBarWidthLabel;Slider immersionBarWidth;
    Border[] immersionBarButtons;bool immersionHoverHooked,readingWidthDirty,immersionBarPinned,immersionBarSyncing,immersionBarFading;
    bool readingWidthPending,readingWidthFrameHooked,readingWidthMoved,readingWidthLayoutHooked;
    int readingWidthLayoutTransition;
    int readingWidth=ViewPreferences.ReadingWidthDefault,pendingReadingWidth,readingWidthSettleVersion;
    DispatcherOperation readingWidthFrameOp;
    ReadingAnchor readingWidthAnchor;
    ICSharpCode.AvalonEdit.Document.TextDocument readingWidthAnchorDocument;
#if PROBES
    int readingWidthApplies;
#endif
    const double ImmersionBarHeight=32,ImmersionBarEdge=ImmersionBarHeight,ImmersionBarFadeMs=150;
    System.Windows.Shapes.Path immersionPinBody;
    void HookImmersionHover(){
        if(immersionHoverHooked)return;
        immersionHoverHooked=true;
        PreviewMouseMove+=delegate(object sender,MouseEventArgs args){
            if(!readingImmersion)return;
            if(args.GetPosition(this).Y<=ImmersionBarEdge)ShowImmersionBar();
            else if(immersionBar!=null&&immersionBar.IsOpen&&!immersionBarBack.IsMouseCaptureWithin)LeaveImmersionBar();
        };        Activated+=delegate{if(readingImmersion&&immersionBarPinned)ShowImmersionBar();};
        Deactivated+=delegate{HideImmersionBar();};
        Closed+=delegate{HideImmersionBar();};
    }
    void ShowImmersionBar(){
        if(!readingImmersion||!IsActive||IsDocumentDialogOpen)return;
        if(immersionBar==null)BuildImmersionBar();
        if(immersionBar.IsOpen&&!immersionBarFading)return;
        if(!immersionBar.IsOpen){
            PrepareImmersionBar(ActualWidth);
            immersionBar.PlacementTarget=this;immersionBar.Placement=PlacementMode.Relative;immersionBar.HorizontalOffset=0;immersionBar.VerticalOffset=0;
            immersionBarBack.BeginAnimation(UIElement.OpacityProperty,null);immersionBarBack.Opacity=0;
            immersionBar.IsOpen=true;
        }
        FadeImmersionBar(1);
    }
    void RefreshSupplementalChrome(bool themeChanged){
        if(themeChanged){
            var focus=FocusSurface.Of(source);if(focus!=null)focus.RefreshTheme();
            if(diffWindow!=null)diffWindow.RefreshTheme(dark);
            return;
        }
        if(immersionBar!=null&&immersionBar.IsOpen)RefreshImmersionBarLanguage();
        RefreshUpdateStripLanguage();
        if(diffWindow!=null&&diffWindow.IsLoaded)diffWindow.RefreshChrome(true,false);
    }
    void PrepareImmersionBar(double width){
        immersionBarBack.Width=width;
        SyncImmersionWidthSlider();SyncImmersionPin();RefreshImmersionBarLanguage();
    }
    void RefreshImmersionBarLanguage(){
        immersionBarWidthLabel.Text=T("본문 폭");immersionBarWidth.ToolTip=immersionBarWidthLabel.Text;
        immersionBarButtons[0].ToolTip=T("최소화");
        immersionBarButtons[1].ToolTip=T("몰입형 읽기 모드 끝내기 (Esc)");
        immersionBarPin.ToolTip=T("제목 띠 고정");
        SyncImmersionEditToggle();
        System.Windows.Automation.AutomationProperties.SetName(immersionBarEdit,editing?T("수정 종료"):T("수정 시작"));
        Ui.ToolbarText(immersionBarBack,FontFamily);
    }
    void LeaveImmersionBar(){
        if(immersionBar==null||!immersionBar.IsOpen||immersionBarFading)return;
        CommitReadingWidth(true);
        if(immersionBarPinned&&readingImmersion)return;
        FadeImmersionBar(0);
    }
    void FadeImmersionBar(double to){
        immersionBarFading=to<1;
        var fade=new DoubleAnimation(to,new Duration(TimeSpan.FromMilliseconds(ImmersionBarFadeMs)));
        if(to<1)fade.Completed+=delegate{if(immersionBarFading&&immersionBar.IsOpen){immersionBarFading=false;immersionBar.IsOpen=false;}};
        immersionBarBack.BeginAnimation(UIElement.OpacityProperty,fade);
    }
    void HideImmersionBar(){
        immersionBarFading=false;
        if(immersionBar!=null&&immersionBar.IsOpen){immersionBarBack.BeginAnimation(UIElement.OpacityProperty,null);immersionBar.IsOpen=false;}
        CommitReadingWidth(!fileOpenClosed);
    }
    void FlushReadingWidth(){if(readingWidthDirty){readingWidthDirty=false;SavePreferences();}}
    void SyncImmersionWidthSlider(){
        int limit=ImmersionWidthLimit(fontSize,ReadingAreaWidth()),value=Math.Min(readingWidth,limit);
        immersionBarSyncing=true;
        try{
            if(immersionBarWidth.Maximum!=limit)immersionBarWidth.Maximum=limit;
            if(immersionBarWidth.Value!=value)immersionBarWidth.Value=value;
        }finally{immersionBarSyncing=false;}
    }
    internal static int ImmersionWidthLimit(double baseFont,double available){
        int low=ViewPreferences.ReadingWidthMin,high=ViewPreferences.ReadingWidthMax;
        while(low<high){
            int em=low+((high-low)/4)*2;
            if(ImmersionColumnWidth(baseFont,available,em)<available-64-.5)low=em+2;
            else high=em;
        }
        return low;
    }
    void SyncImmersionPin(){
        if(immersionBarPin==null)return;
        immersionBarPin.Tag=immersionBarPinned?"Active":null;
        if(immersionBarPinned)immersionPinBody.SetBinding(System.Windows.Shapes.Shape.FillProperty,new System.Windows.Data.Binding("Stroke"){Source=immersionPinBody});
        else{System.Windows.Data.BindingOperations.ClearBinding(immersionPinBody,System.Windows.Shapes.Shape.FillProperty);immersionPinBody.Fill=Brushes.Transparent;}
    }
    void SetImmersionBarPinned(bool pinned){
        if(pinned==immersionBarPinned)return;
        immersionBarPinned=pinned;SyncImmersionPin();SavePreferences();
        if(readingImmersion){var anchor=CaptureReadingAnchor();ApplyPageInsets();RestoreReadingAnchor(anchor);}
    }
    sealed class ImmersionWidthSlider : Slider {
        static ControlTemplate face;
        public override void OnApplyTemplate(){
            base.OnApplyTemplate();
            var track=GetTemplateChild("PART_Track") as Track;
            if(track==null||track.Thumb==null)return;
            if(face==null)face=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Thumb'>"+
                "<Border x:Name='Face' CornerRadius='6' BorderThickness='1' BorderBrush='{DynamicResource ButtonLine}' Background='{DynamicResource Ribbon}'/><ControlTemplate.Triggers>"+
                "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Face' Property='Background' Value='{DynamicResource Hover}'/></Trigger>"+
                "<Trigger Property='IsDragging' Value='True'><Setter TargetName='Face' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>"+
                "</ControlTemplate.Triggers></ControlTemplate>");
            track.Thumb.Template=face;track.Thumb.Width=11;track.Thumb.Height=22;
        }
    }
    void BuildImmersionBar(){
        immersionBarBack=new Border {Height=ImmersionBarHeight};
        immersionBarBack.SetResourceReference(Border.BackgroundProperty,"Ribbon");
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        immersionBarTitle=new TextBlock {Margin=new Thickness(12,0,12,0),VerticalAlignment=VerticalAlignment.Center,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis};
        immersionBarTitle.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Title"){Source=this,Mode=System.Windows.Data.BindingMode.OneWay});
        immersionBarTitle.SetResourceReference(TextBlock.ForegroundProperty,"Ink");grid.Children.Add(immersionBarTitle);
        var widthRow=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,16,0),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(widthRow,1);grid.Children.Add(widthRow);
        immersionBarEdit=ImmersionEditButton();
        widthRow.Children.Add(immersionBarEdit);
        immersionBarWidthLabel=new TextBlock {FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};immersionBarWidthLabel.SetResourceReference(TextBlock.ForegroundProperty,"Ink");widthRow.Children.Add(immersionBarWidthLabel);
        immersionBarWidth=new ImmersionWidthSlider {IsMoveToPointEnabled=true,Width=180,Minimum=ViewPreferences.ReadingWidthMin,Maximum=ViewPreferences.ReadingWidthMax,SmallChange=2,LargeChange=10,TickFrequency=2,IsSnapToTickEnabled=true,Focusable=false,VerticalAlignment=VerticalAlignment.Center,Value=readingWidth};
        immersionBarWidth.ValueChanged+=delegate{if(!immersionBarSyncing)QueueReadingWidth((int)Math.Round(immersionBarWidth.Value));};
        immersionBarWidth.LostMouseCapture+=delegate{CommitReadingWidth(true);};
        immersionBarWidth.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler(delegate{CommitReadingWidth(true);}));
        immersionBarWidth.PreviewMouseLeftButtonDown+=ResetReadingWidthOnDoubleClick;
        immersionBarWidth.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new MouseButtonEventHandler(DragThumbFromTrack),true);
        immersionBarWidthLabel.MouseLeftButtonDown+=ResetReadingWidthOnDoubleClick;
        widthRow.Children.Add(immersionBarWidth);
        immersionBarPin=ImmersionPinButton();
        widthRow.Children.Add(immersionBarPin);
        var buttons=new StackPanel {Orientation=Orientation.Horizontal};Grid.SetColumn(buttons,2);grid.Children.Add(buttons);
        immersionBarButtons=new[]{
            ImmersionCaptionButton("\uE921",false,delegate{HideImmersionBar();WindowState=WindowState.Minimized;}),
            ImmersionCaptionButton("\uE8BB",false,delegate{SetReadingImmersion(false);})};
        foreach(var button in immersionBarButtons)buttons.Children.Add(button);
        immersionBarBack.Child=grid;
        immersionBarBack.Resources.MergedDictionaries.Add(Resources);
        immersionBarBack.MouseLeave+=delegate{if(!immersionBarBack.IsMouseCaptureWithin)LeaveImmersionBar();};
        immersionBarBack.LostMouseCapture+=delegate{if(!immersionBarBack.IsMouseOver)LeaveImmersionBar();};
        immersionBar=new Popup {Child=immersionBarBack,AllowsTransparency=true,StaysOpen=true,Focusable=false,PopupAnimation=PopupAnimation.None};
    }
    void DragThumbFromTrack(object sender,MouseButtonEventArgs args){
        if(args.ClickCount!=1||immersionBarWidth==null)return;
        var track=immersionBarWidth.Template==null?null:immersionBarWidth.Template.FindName("PART_Track",immersionBarWidth) as Track;
        var thumb=track==null?null:track.Thumb;
        if(thumb==null||thumb.IsDragging)return;
        var origin=args.OriginalSource as DependencyObject;
        if(origin!=null&&(Object.ReferenceEquals(origin,thumb)||(origin is Visual&&thumb.IsAncestorOf(origin))))return;
        immersionBarWidth.UpdateLayout();
        thumb.RaiseEvent(new MouseButtonEventArgs(args.MouseDevice,args.Timestamp,MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonDownEvent,Source=thumb});
    }
    void ResetReadingWidthOnDoubleClick(object sender,MouseButtonEventArgs args){
        if(args.ClickCount!=2)return;
        args.Handled=true;ResetReadingWidth();
    }
    internal void ResetReadingWidth(){
        SetReadingWidth(ViewPreferences.ReadingWidthDefault);
        if(immersionBarWidth!=null){immersionBarSyncing=true;try{immersionBarWidth.Value=Math.Min(readingWidth,immersionBarWidth.Maximum);}finally{immersionBarSyncing=false;}}
        FlushReadingWidth();
    }
    void SetReadingWidth(int value){
        CancelPendingReadingWidth();
        ApplyReadingWidthNow(value,true);
    }
    void QueueReadingWidth(int value){
        value=ViewPreferences.ClampReadingWidth(value);
        if(!readingWidthPending&&value==readingWidth)return;
        readingWidthSettleVersion++;
        if(readingImmersion&&source!=null&&source.Document!=null&&source.Document.LineCount>0&&
            (readingWidthAnchor==null||!Object.ReferenceEquals(readingWidthAnchorDocument,source.Document))){
            readingWidthAnchor=CaptureReadingAnchor();
            readingWidthAnchorDocument=source.Document;
        }
        pendingReadingWidth=value;readingWidthPending=true;
        HookReadingWidthFrame();
    }
    void HookReadingWidthFrame(){
        if(Program.IsSelfTest){
            if(readingWidthFrameOp!=null)return;
            readingWidthFrameOp=Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(ApplyQueuedReadingWidth));
            return;
        }
        if(readingWidthFrameHooked)return;
        readingWidthFrameHooked=true;
        CompositionTarget.Rendering+=OnReadingWidthFrame;
    }
    void UnhookReadingWidthFrame(){
        if(readingWidthFrameHooked){
            readingWidthFrameHooked=false;
            CompositionTarget.Rendering-=OnReadingWidthFrame;
        }
        if(readingWidthFrameOp!=null){
            readingWidthFrameOp.Abort();
            readingWidthFrameOp=null;
        }
    }
    void CancelPendingReadingWidth(){
        UnhookReadingWidthFrame();
        UnhookReadingWidthLayout();
        if(readingImmersion&&LivePreviewAttached)livePreview.ReleaseTableWidthScroll();
        readingWidthPending=false;readingWidthMoved=false;
        readingWidthAnchor=null;readingWidthAnchorDocument=null;
        readingWidthSettleVersion++;
    }
    void OnReadingWidthFrame(object sender,EventArgs args){
        UnhookReadingWidthFrame();
        ApplyQueuedReadingWidth();
    }
    void ApplyQueuedReadingWidth(){
        readingWidthFrameOp=null;
        if(!readingWidthPending)return;
        int value=pendingReadingWidth;readingWidthPending=false;
        if(fileOpenClosed){
            if(value!=readingWidth){readingWidth=value;readingWidthDirty=true;}
            readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;
            return;
        }
        ApplyReadingWidthNow(value,!ImmersionSliderDragging());
    }
    void CommitReadingWidth(bool apply){
        UnhookReadingWidthFrame();
        if(readingImmersion&&LivePreviewAttached)livePreview.ReleaseTableWidthScroll();
        if(!apply||fileOpenClosed||!readingImmersion){
            UnhookReadingWidthLayout();
            readingWidthSettleVersion++;
            if(readingWidthPending){
                int value=ViewPreferences.ClampReadingWidth(pendingReadingWidth);readingWidthPending=false;
                if(value!=readingWidth){readingWidth=value;readingWidthDirty=true;}
            }
            readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;
            FlushReadingWidth();
            return;
        }
        if(readingWidthPending){
            int value=pendingReadingWidth;readingWidthPending=false;
            ApplyReadingWidthNow(value,true);
        }else if(readingWidthMoved){
            ApplyReadingWidthNow(readingWidth,true);
        }else{
            readingWidthAnchor=null;readingWidthAnchorDocument=null;
        }
        FlushReadingWidth();
    }
    bool ImmersionSliderDragging(){
        if(immersionBarWidth==null)return false;
        if(immersionBarWidth.IsMouseCaptureWithin)return true;
        var track=immersionBarWidth.Template==null?null:immersionBarWidth.Template.FindName("PART_Track",immersionBarWidth) as Track;
        return track!=null&&track.Thumb!=null&&track.Thumb.IsDragging;
    }
    void ApplyReadingWidthNow(int value,bool settle){
        value=ViewPreferences.ClampReadingWidth(value);
        bool changed=value!=readingWidth;
        bool needSettle=settle&&readingWidthMoved;
        bool pendingLayout=readingWidthLayoutHooked;
        if(settle){
            UnhookReadingWidthLayout();
            if(readingImmersion&&LivePreviewAttached)livePreview.ReleaseTableWidthScroll();
        }
        if(!changed&&!needSettle){
            if(settle){readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;}
            return;
        }
        readingWidthSettleVersion++;
        Thickness inner=new Thickness(),margin=new Thickness();
        bool resize=false;
        if(changed&&readingImmersion){
            GetReadingColumn(ReadingAreaWidth(),value,out inner,out margin);
            resize=ReadingColumnReflows(inner);
        }
        ReadingAnchor anchor=null;
        if((resize||needSettle)&&readingImmersion&&source!=null&&source.Document!=null&&source.Document.LineCount>0){
            if(readingWidthAnchor!=null&&Object.ReferenceEquals(readingWidthAnchorDocument,source.Document))anchor=readingWidthAnchor;
            else{anchor=CaptureReadingAnchor();if(!settle){readingWidthAnchor=anchor;readingWidthAnchorDocument=source.Document;}}
        }
        if(changed){
            readingWidth=value;readingWidthDirty=true;
            if(readingImmersion){
                if(resize&&!settle&&LivePreviewAttached)livePreview.HoldTableWidthScroll();
                SetReadingColumn(inner,margin);
                if(resize)readingWidthMoved=true;
#if PROBES
                readingWidthApplies++;
#endif
            }
        }
        if(readingImmersion&&anchor!=null){
            if(!settle){
                ViewHold.End(source);
                readingWidthLayoutTransition=viewTransitionVersion;
                if(!readingWidthLayoutHooked){readingWidthLayoutHooked=true;LayoutUpdated+=ReadingWidthLayout;}
                return;
            }
            bool scrolled=AdjustReadingAnchorNow(anchor,resize||pendingLayout);
            readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;
            if(scrolled||resize&&(anchor.Offset!=0||source.VerticalOffset!=0))QueueReadingWidthAnchorSettle(anchor);
        }else if(settle){readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;}
    }
    void UnhookReadingWidthLayout(){
        if(!readingWidthLayoutHooked)return;
        readingWidthLayoutHooked=false;LayoutUpdated-=ReadingWidthLayout;
    }
    void ReadingWidthLayout(object sender,EventArgs args){
        if(fileOpenClosed||!readingImmersion||source==null||readingWidthLayoutTransition!=viewTransitionVersion||
            !Object.ReferenceEquals(source.Document,readingWidthAnchorDocument)){UnhookReadingWidthLayout();return;}
        var view=source.TextArea.TextView;
        if(!source.IsMeasureValid||!source.IsArrangeValid||!view.IsMeasureValid||!view.IsArrangeValid||!view.VisualLinesValid)return;
        UnhookReadingWidthLayout();
        AdjustReadingAnchorNow(readingWidthAnchor);
    }
    bool AdjustReadingAnchorNow(ReadingAnchor anchor,bool layout=false){
        if(anchor==null||source==null||source.Document==null||source.Document.LineCount==0)return false;
        ViewHold.End(source);
        var view=source.TextArea.TextView;
        if(view==null)return false;
        if(layout||!source.IsArrangeValid||!source.IsMeasureValid||!view.IsMeasureValid||!view.IsArrangeValid||!view.VisualLinesValid)UpdateLayout();
        double target;
        try{
            if(!view.VisualLinesValid)view.EnsureVisualLines();
            target=ReadingAnchorTarget(anchor,false);
        }catch(InvalidOperationException){return false;}
        catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){return false;}
        bool scrolled=Math.Abs(target-source.VerticalOffset)>0.5;
        if(scrolled)ScrollToReadingAnchor(target);
        if(!editing){var focus=FocusSurface.Of(source);if(focus!=null)focus.KeepViewAfterBulkEdit();}
        return scrolled;
    }
    void QueueReadingWidthAnchorSettle(ReadingAnchor anchor){
        if(anchor==null)return;
        int settle=++readingWidthSettleVersion,transition=viewTransitionVersion;
        DocumentTab document=activeDocument;
        var targetSource=source;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
            if(fileOpenClosed||!readingImmersion||settle!=readingWidthSettleVersion||transition!=viewTransitionVersion)return;
            if(!Object.ReferenceEquals(activeDocument,document)||!Object.ReferenceEquals(source,targetSource))return;
            AdjustReadingAnchorNow(anchor);
        }));
    }
    Button ImmersionPinButton(){
        var icon=Ui.PinIcon(0.8,out immersionPinBody);
        var button=new Button();
        SetupButton(button,"",delegate{SetImmersionBarPinned(!immersionBarPinned);});
        button.Content=icon;Ui.TopSquare(button);Ui.ToggleChrome(button,true);
        button.Margin=new Thickness(8,0,4,0);
        return button;
    }
    Button ImmersionEditButton(){
        var button=new Button();
        SetupCommandIcon(button,"edit",ShortcutTip(T("수정 시작/종료"),"edit.toggleEdit"),Toggle);
        BindShortcutTip(button,"edit.toggleEdit",delegate{return WithoutShortcutSuffix(EditToggleTip());});
        Ui.ToggleChrome(button,false);button.MinWidth=78;button.Padding=new Thickness(6,0,10,0);
        button.Margin=new Thickness(0,0,14,0);
        return button;
    }
    void SyncImmersionForTabSwitch(){SyncImmersionEditToggle();}
    void StopTrackingImmersionEdit(ImmersionState saved){
        if(saved.EditTab==null)return;
        preview.Checked-=NoteImmersionSourceView;preview.Unchecked-=NoteImmersionSourceView;
    }
    void ResetImmersionEditForLoadedFile(){
        if(!alwaysEditing&&immersionSaved!=null&&immersionSaved.EditBlank&&
            immersionSaved.EditTab==activeDocument&&!String.IsNullOrEmpty(path)){
            StopTrackingImmersionEdit(immersionSaved);
            immersionSaved.EditTab=null;
        }
    }
    void SyncImmersionEditToggle(){
        if(immersionBarEdit==null)return;
        immersionBarEdit.Tag=editing?"Active":null;UpdateEditCaption(immersionBarEdit);immersionBarEdit.ToolTip=ShortcutTip(WithoutShortcutSuffix(EditToggleTip()),"edit.toggleEdit");
        immersionBarEdit.MinWidth=editButton.MinWidth;
    }
    Border ImmersionCaptionButton(string glyph,bool close,Action click){
        var label=new TextBlock {Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=10,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        label.Tag=Ui.KeepFontTag;label.Style=new Style(typeof(TextBlock));
        var button=new Border {Width=46,Height=ImmersionBarHeight,Background=Brushes.Transparent,Child=label};
        label.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        button.MouseEnter+=delegate{button.SetResourceReference(Border.BackgroundProperty,close?"CloseHover":"Hover");if(close)label.Foreground=Brushes.White;};
        button.MouseLeave+=delegate{button.Background=Brushes.Transparent;if(close)label.SetResourceReference(TextBlock.ForegroundProperty,"Ink");};
        bool pressed=false;
        button.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){args.Handled=true;pressed=button.CaptureMouse();};
        button.LostMouseCapture+=delegate{pressed=false;};
        button.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs args){
            args.Handled=true;
            Point point=args.GetPosition(button);
            bool activate=pressed&&new Rect(0,0,button.ActualWidth,button.ActualHeight).Contains(point);
            pressed=false;
            if(button.IsMouseCaptured)button.ReleaseMouseCapture();
            if(activate)click();
        };
        return button;
    }
#if PROBES
    internal SourceEditor ImmersionProbeEditor {get{return source;}}
    internal bool ImmersionProbeEditing {get{return editing;}}
    internal bool ImmersionProbeSourceView {get{return preview.IsChecked==true;}}
    internal bool ImmersionProbePreviewAttached {get{return LivePreviewAttached;}}
    internal string ImmersionProbeBarTitle {get{return immersionBarTitle.Text;}}
    internal bool ImmersionProbeBarEditing {get{return Object.Equals(immersionBarEdit.Tag,"Active");}}
    internal Popup ImmersionProbeOpenBar(){
        if(immersionBar==null)BuildImmersionBar();
        PrepareImmersionBar(ActualWidth);
        immersionBar.PlacementTarget=this;immersionBar.Placement=PlacementMode.Relative;
        immersionBarBack.BeginAnimation(UIElement.OpacityProperty,null);immersionBarBack.Opacity=1;
        immersionBar.IsOpen=true;
        return immersionBar;
    }
    internal bool ImmersionProbePinned {get{return immersionBarPinned;}set{SetImmersionBarPinned(value);}}
    internal double ImmersionProbeAreaTop {get{return area.Margin.Top;}}
    internal int ImmersionProbeReadingWidth {get{return readingWidth;}set{SetReadingWidth(value);}}
    internal Slider ImmersionProbeWidthSlider {get{if(immersionBar==null)BuildImmersionBar();SyncImmersionWidthSlider();return immersionBarWidth;}}
    internal int ImmersionProbeWidthApplies {get{return readingWidthApplies;}}
    internal string ImmersionProbeRenderBar(string stripPath,string topPath,bool pinned){
        if(immersionBar==null)BuildImmersionBar();
        bool was=immersionBarPinned;immersionBarPinned=pinned;
        try{return ImmersionProbeRenderBarCore(stripPath,topPath);}finally{immersionBarPinned=was;SyncImmersionPin();}
    }
    string ImmersionProbeRenderBarCore(string stripPath,string topPath){
        PrepareImmersionBar(980);
        bool wasOpen=immersionBar.IsOpen;
        immersionBar.PlacementTarget=this;immersionBar.Placement=PlacementMode.Relative;immersionBar.HorizontalOffset=0;immersionBar.VerticalOffset=0;
        immersionBar.IsOpen=true;
        immersionBarBack.BeginAnimation(UIElement.OpacityProperty,null);immersionBarBack.Opacity=1;
        immersionBarBack.UpdateLayout();
        try{return ImmersionProbeRenderOpenBar(stripPath,topPath);}finally{if(!wasOpen)immersionBar.IsOpen=false;}
    }
    string ImmersionProbeRenderOpenBar(string stripPath,string topPath){
        ProbeSavePng(immersionBarBack,stripPath);
        var row=editButton.Parent as FrameworkElement;
        if(row!=null)ProbeSavePng(row,topPath);
        ProbeSavePng(immersionBarEdit,System.IO.Path.ChangeExtension(stripPath,".edit.png"));ProbeSavePng(editButton,System.IO.Path.ChangeExtension(topPath,".edit.png"));
        if(immersionBarPin!=null)ProbeSavePng(immersionBarPin,System.IO.Path.ChangeExtension(stripPath,".pin.png"));
        var content=immersionBarEdit.Content as Panel;string inside="content="+(immersionBarEdit.Content==null?"null":immersionBarEdit.Content.GetType().Name);
        if(content!=null){inside+=" "+Math.Round(content.ActualWidth,1)+"x"+Math.Round(content.ActualHeight,1)+" children="+content.Children.Count+" visualParent="+(VisualTreeHelper.GetParent(content)==null?"none":VisualTreeHelper.GetParent(content).GetType().Name);
            foreach(UIElement child in content.Children){var fe=child as FrameworkElement;inside+=" ["+child.GetType().Name+" "+(fe==null?"":Math.Round(fe.ActualWidth,1)+"x"+Math.Round(fe.ActualHeight,1))+" vis="+child.Visibility+" op="+child.Opacity;var tb=child as TextBlock;if(tb!=null)inside+=" text="+tb.Text+" fg="+tb.Foreground+" rt="+tb.RenderTransform.Value;inside+="]";}}
        inside+=" fg="+immersionBarEdit.Foreground+" bg="+immersionBarEdit.Background+" tag="+immersionBarEdit.Tag;
        inside+=" FONT strip="+ProbeCaptionFont(immersionBarEdit)+" top="+ProbeCaptionFont(editButton)+" topHostScale="+ProbeScale(editButton);
        return inside+" || top edit "+Math.Round(editButton.ActualWidth,2)+"x"+Math.Round(editButton.ActualHeight,2)+" / strip edit "+Math.Round(immersionBarEdit.ActualWidth,2)+"x"+Math.Round(immersionBarEdit.ActualHeight,2)
            +" / top pad "+editButton.Padding+" strip pad "+immersionBarEdit.Padding+" / top style "+(editButton.Style==null?"implicit":"set")+" strip template "+(immersionBarEdit.Template!=null&&Object.ReferenceEquals(immersionBarEdit.Template,editButton.Template))
            +" / thumb "+ProbeThumb();
    }
    string ProbeThumb(){
        var track=immersionBarWidth.Template==null?null:immersionBarWidth.Template.FindName("PART_Track",immersionBarWidth) as Track;
        var thumb=track==null?null:track.Thumb;
        if(thumb==null)return "none";
        var root=VisualTreeHelper.GetChildrenCount(thumb)>0?VisualTreeHelper.GetChild(thumb,0):null;var face=root as Border;
        string size=Math.Round(thumb.ActualWidth,2)+"x"+Math.Round(thumb.ActualHeight,2);
        if(face==null)return size+" face="+(root==null?"none":root.GetType().Name);
        return size+" face=Border r="+face.CornerRadius.TopLeft+" line="+face.BorderThickness.Left+" sameLine="+Object.ReferenceEquals(face.BorderBrush,Resources["ButtonLine"])+" fill="+Object.ReferenceEquals(face.Background,Resources["Ribbon"]);
    }
    static string ProbeCaptionFont(Button button){
        var row=button.Content as Panel;TextBlock text=null;
        if(row!=null)foreach(UIElement child in row.Children){text=child as TextBlock;if(text!=null)break;}
        if(text==null)return "no caption";
        return text.FontFamily+"/"+text.FontSize+"/"+text.FontWeight+" "+Math.Round(text.ActualWidth,2)+"x"+Math.Round(text.ActualHeight,2)+" mode="+TextOptions.GetTextFormattingMode(text)+" btnFont="+button.FontFamily+"/"+button.FontSize;
    }
    static string ProbeScale(FrameworkElement element){
        string chain="";
        for(DependencyObject at=element;at!=null;at=VisualTreeHelper.GetParent(at)){var fe=at as FrameworkElement;if(fe==null)continue;if(fe.LayoutTransform!=null&&!fe.LayoutTransform.Value.IsIdentity)chain+=" "+fe.GetType().Name+":L"+fe.LayoutTransform.Value;if(fe.RenderTransform!=null&&!fe.RenderTransform.Value.IsIdentity)chain+=" "+fe.GetType().Name+":R"+fe.RenderTransform.Value;}
        return chain.Length==0?"none":chain;
    }
    static void ProbeSavePng(FrameworkElement element,string path){
        double scale=2;
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth*scale),(int)Math.Ceiling(element.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var context=drawing.RenderOpen()){context.DrawRectangle(Brushes.White,null,new Rect(0,0,element.ActualWidth,element.ActualHeight));context.DrawRectangle(new VisualBrush(element),null,new Rect(0,0,element.ActualWidth,element.ActualHeight));}
        bitmap.Render(drawing);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using(var stream=System.IO.File.Create(path))encoder.Save(stream);
    }
    internal ImmersionChromeSnapshot ImmersionProbeChrome(){
        var snapshot=new ImmersionChromeSnapshot();
        snapshot.TopBar=topBarHost==null?Visibility.Collapsed:topBarHost.Visibility;snapshot.Tabs=documentTabs.Visibility;snapshot.Ribbon=ribbonHost.Visibility;
        snapshot.TableTools=tableToolsHost==null?Visibility.Collapsed:tableToolsHost.Visibility;snapshot.Status=statusBar.Visibility;
        snapshot.OutlineHost=outlineHost.Visibility;snapshot.OutlineGrip=outlineGrip.Visibility;snapshot.OutlineOpen=outline.Visibility==Visibility.Visible;
        snapshot.Search=searchHost.Visibility;snapshot.GutterLeft=textGutter.Margin.Left;snapshot.Gutter=textGutter.Visibility;
        snapshot.PaddingLeft=source.Padding.Left;snapshot.PaddingRight=source.Padding.Right;snapshot.SourceMarginLeft=source.Margin.Left;snapshot.AreaWidth=area.ActualWidth;
        return snapshot;
    }
    internal void ImmersionProbePlacement(out Rect bounds,out WindowState state){PlacementToSave(out bounds,out state);}
    internal bool ImmersionProbeAnchorBounds(out Rect bounds){return TryPlacementBounds(this,null,out bounds);}
    internal void ImmersionProbeKeys(KeyEventArgs args){Keys(this,args);}
    internal void ImmersionProbeSetOutline(bool show){SetOutlinePanel(show);}
    internal void ImmersionProbeToggleEdit(){SetMode(!editing);}
    internal void ImmersionProbeOpenSearch(){ShowSearch();}
    internal bool ImmersionProbeSearchOpen {get{return searchHost.Visibility==Visibility.Visible;}}
    internal WindowState ImmersionProbeRestorableState {get{return lastRestorableState;}}
    internal void ImmersionProbeFunction(string id){ExecuteFunction(id);}
    internal bool ImmersionProbeSizesOpen {get{return sizes.IsDropDownOpen;}set{sizes.IsDropDownOpen=value;}}
    internal bool ImmersionProbeColorOpen {get{return colorPopup!=null&&colorPopup.IsOpen;}set{colorPopup.IsOpen=value;}}
    internal bool ImmersionProbeSizesShown {get{return sizes.IsVisible;}}
    internal void ImmersionProbeCloseOverflow(){if(ribbonOverflowMenu!=null&&ribbonOverflowMenu.IsOpen)ribbonOverflowMenu.IsOpen=false;}
    internal void ImmersionProbeOpenReplace(){ShowReplace();}
    internal TextBox ImmersionProbeQuery {get{return query;}}
    internal TextBox ImmersionProbeReplacement {get{return replacement;}}
    internal string ImmersionProbeQueryComposing {get{return searchComposing;}set{searchComposing=value??"";searchComposingStart=searchComposing.Length>0?0:-1;}}
#endif
}
}
