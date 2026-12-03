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
/* 보기 > 몰입형 읽기 모드 (2.6.1, issue #7 item 1, user 12-01). The menu, toolbar, tabs, format and table
   rows, status bar, update strip and side panel are collapsed; the window goes borderless and covers its
   whole monitor (Normal state at rcMonitor, never Topmost, never Maximized: a maximized borderless window
   is clamped to the work area); the text sits in a centred column made of the editor's own left/right
   padding, so the scroll bar stays at the screen edge and the wheel works over the side margins. Esc or
   the menu item ends it and puts back the window's state, bounds, style and chrome. No default key
   (user 12-01: F11 stays "previous tab"; a key comes with the 2.7.0 shortcut list).
   Reading and editing both work inside it (user 12-01 "수정 가능하게 하지 뭐"): Ctrl+E keeps the mode and
   the line numbers move to the column's left edge. Kept apart from FocusMode.cs, which hides no chrome
   (it dims text and centres the caret row); both can be on together.
   Nothing here runs or allocates before the first use: the saved state is built on entry.
   Placement: an immersed window saves and lends (cascade anchor) the bounds it had before immersion
   (WindowPlacement.cs PlacementToSave / TryActualPlacement / TryPlacementBounds, Editor.cs StateChanged);
   the mode itself is never saved in the settings or the session, so a new window is always normal.
   Chrome that other code shows again while immersed (a tab switch, Ctrl+E, a table caret, the outline
   key, an update notice) is collapsed again by HideImmersionChrome from those owners; on exit every row
   is recomputed from live state rather than from flags captured at entry. */
public partial class MainWindow {
    bool readingImmersion,changingImmersionBounds;int immersionFadeVersion;
    ImmersionState immersionSaved;
    MenuItem readingImmersionToggle;
    /* Probe seam: the monitor rectangle (DIPs) used instead of the real one. Under Program.IsSelfTest
       without it the window stays off screen (see TryImmersionMonitor). */
    internal static Rect? ImmersionMonitorProbe=null;
    sealed class ImmersionState {
        internal WindowState State;internal Rect Bounds;internal WindowStyle Style;internal ResizeMode Resize;
        internal Visibility TopBar,Status,OutlineHost;internal bool UpdateStripShown;
        // The tab that was being edited when the mode came on (it switched to reading); the exit puts it back to editing.
        internal DocumentTab EditTab;
    }
    internal bool ReadingImmersed {get{return readingImmersion;}}

    void BuildReadingImmersionItem(MenuItem view){
        var item=readingImmersionToggle=new MenuItem {Header="몰입형 읽기 모드",IsCheckable=true,IsChecked=false};
        /* The menu is still in menu mode while Click runs: collapsing it now would leave keyboard focus on
           a hidden item, so the switch runs once the menu has closed and given focus back. */
        item.Click+=delegate{bool on=item.IsChecked;Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{SetReadingImmersion(on);}));};
        view.Items.Add(item);
    }
    void SyncImmersionToggle(){if(readingImmersionToggle!=null&&readingImmersionToggle.IsChecked!=readingImmersion)readingImmersionToggle.IsChecked=readingImmersion;}
    internal void SetReadingImmersion(bool on){
        if(on&&!readingImmersion&&editing&&!fileOpenClosed&&IsLoaded){EnterImmersionFromEditing();SyncImmersionToggle();return;}
        if(on!=readingImmersion&&!fileOpenClosed&&IsLoaded){if(on)EnterReadingImmersion();else ExitReadingImmersion();}
        SyncImmersionToggle();
    }

    /* 12-03 user test ("일기 몰입 모드 들어가면 이전 상태가 어땠든 일단 읽기모드로 … 나오면 이전 상태로 복구"): the mode
       starts in reading. Leaving editing is the 수정 button's own exit (Toggle): unsaved changes ask to save first, and
       Cancel (or a failed save) leaves the window as it was, not immersed. */
    async void EnterImmersionFromEditing(){
        if(documentOperationBusy)return;
        CommitCompositionBeforeViewChange();
        var tab=activeDocument;
        if(!HasUnsavedChanges)SetMode(false);
        else{
            var choice=AskSave();
            if(!Object.ReferenceEquals(tab,activeDocument)){SyncImmersionToggle();return;}
            if(!(await ApplyEditExitAsync(choice))){SyncImmersionToggle();return;}
        }
        if(editing||readingImmersion||fileOpenClosed||!IsLoaded||!Object.ReferenceEquals(tab,activeDocument)){SyncImmersionToggle();return;}
        EnterReadingImmersion();
        if(readingImmersion&&immersionSaved!=null)immersionSaved.EditTab=tab;
        else SetMode(true);
        SyncImmersionToggle();
    }
    void EnterReadingImmersion(){
        CommitCompositionBeforeViewChange();
        Rect monitor;if(!TryImmersionMonitor(out monitor))return;
        /* Same place-keeping as a wrap change (InteractionLayout ApplyWrapNow), but the caret only counts
           while editing: a reading view keeps its first visible character. */
        bool keepCaret=editing&&CaretLineOnScreen();var anchor=keepCaret?null:CaptureReadingAnchor();
        var saved=new ImmersionState();
        saved.State=WindowState==WindowState.Minimized?lastRestorableState:WindowState;
        Rect bounds=WindowState==WindowState.Normal?new Rect(Left,Top,ActualWidth,ActualHeight):RestoreBounds;
        if(!UsablePlacement(bounds))bounds=UsablePlacement(RestoreBounds)?RestoreBounds:requestedPlacement;
        saved.Bounds=bounds;saved.Style=WindowStyle;saved.Resize=ResizeMode;
        saved.TopBar=topBarHost==null?Visibility.Visible:topBarHost.Visibility;saved.Status=statusBar.Visibility;saved.OutlineHost=outlineHost.Visibility;
        saved.UpdateStripShown=updateStrip!=null&&updateStrip.Visibility==Visibility.Visible;
        /* The ribbon folds away below: a size list or palette left open would sit over nothing and the
           open size list would keep Esc from ending the mode (Neon r1 #2). */
        CloseRibbonPopups();
        immersionSaved=saved;readingImmersion=true;
        /* 12-03 user video 210537 ("처음 들어갈 때 순간적으로 화면 왼쪽 위쪽으로 본문이 달라붙는데"): the window grew to the
           monitor before WPF drew the new layout, so the screen showed the old frame's text at the top-left for a
           frame. The content goes blank first and that blank frame reaches the screen (render, then DwmFlush) before
           the bounds change; the centred column then fades in. */
        HideContentForImmersionSwitch();
        changingImmersionBounds=true;
        try{
            /* Through Normal first: WindowStyle.None on a maximized window keeps the work-area clamp
               and leaves the taskbar showing. */
            if(WindowState!=WindowState.Normal)WindowState=WindowState.Normal;
            ResizeMode=ResizeMode.NoResize;WindowStyle=WindowStyle.None;
            Left=monitor.Left;Top=monitor.Top;Width=monitor.Width;Height=monitor.Height;
            /* A minimize and restore while immersed must come back as this Normal window, not maximized
               (EnsureVisibleForeground, the second-instance activation); the real state is in saved. */
            lastRestorableState=WindowState.Normal;
        }finally{changingImmersionBounds=false;}
        HideImmersionChrome();HookImmersionHover();
        UpdateLayout();ApplyPageInsets();KeepReadingPlace(keepCaret,anchor);
        if(IsActive&&source!=null)source.Focus();
        if(immersionBarPinned)ShowImmersionBar();
        ShowContentAfterImmersionSwitch();
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]static extern int DwmFlush();
    void HideContentForImmersionSwitch(){
        immersionFadeVersion++;
        /* Neon 12-03: SetMode(false) on entry from editing leaves an old-view snapshot in transitionMask whose
           clear was queued behind the fade below, so it faded in at the top-left. Drop it and its queued
           restores here, before KeepReadingPlace takes the new viewTransitionVersion. */
        viewTransition=false;viewTransitionVersion++;ClearTransitionMask();
        /* the window behind the hidden content shows the page colour (a white flash in 다크 모드 otherwise) */
        SetResourceReference(BackgroundProperty,"Canvas");
        root.BeginAnimation(UIElement.OpacityProperty,null);root.Opacity=0;
        if(Program.IsSelfTest||!IsVisible||WindowState==WindowState.Minimized)return;
        UpdateLayout();
        /* runs the queued render (Render and higher only: no input is handled in this nested pump) */
        Dispatcher.Invoke(DispatcherPriority.Render,new Action(delegate{}));
        try{DwmFlush();DwmFlush();}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
    /* 12-03 user video 211405 ("몰입형 모드가 뜬 다음에도 왼쪽 위에 본문이 순간적으로 뜬다"): fading in right after the
       bounds change showed the column before its final layout (the size-driven passes that re-centre it run after this
       method), faint at the top-left for about 0.2 s. The fade now waits for ContextIdle: layout, the size-changed
       work and the render queued at higher priorities have all run by then. */
    void ShowContentAfterImmersionSwitch(){
        if(Program.IsSelfTest){root.BeginAnimation(UIElement.OpacityProperty,null);root.Opacity=1;return;}
        int fadeVersion=immersionFadeVersion;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate{
            if(fadeVersion!=immersionFadeVersion)return;
            if(viewTransition){viewTransition=false;viewTransitionVersion++;}
            ClearTransitionMask();
            if(readingImmersion){UpdateLayout();var anchor=editing?null:CaptureReadingAnchor();ApplyPageInsets();UpdateLayout();if(anchor!=null)RestoreReadingAnchor(anchor);}
            root.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,new Duration(TimeSpan.FromMilliseconds(120))));
        }));
    }
    /* Neon r1 #4: with 타자기 모드 on, the resize above reached FocusSurface.AreaSizeChanged, which queues a
       caret-row centring at Loaded; it ran after the anchor was restored and threw a scrolled reading
       view back to the caret. A kept reading place drops that queued centring, as Replace All does; the
       next key or edit centres again. A kept caret keeps it (the caret row is what the mode centres). */
    void KeepReadingPlace(bool keepCaret,ReadingAnchor anchor){
        if(keepCaret){PositionCaretInView();return;}
        RestoreReadingAnchor(anchor);
        var focus=FocusSurface.Of(source);if(focus!=null)focus.KeepViewAfterBulkEdit();
    }
    // sizeChoice first, as SetMode does: closing the list must not apply a size the pointer only hovered.
    void CloseRibbonPopups(){
        sizeChoice=null;if(sizes!=null&&sizes.IsDropDownOpen)sizes.IsDropDownOpen=false;
        if(colorPopup!=null&&colorPopup.IsOpen)colorPopup.IsOpen=false;
    }

    void ExitReadingImmersion(){
        CommitReadingWidth(false);
        HideImmersionBar();
        var saved=immersionSaved;
        if(saved==null){readingImmersion=false;return;}
        CommitCompositionBeforeViewChange();
        /* an entry fade still queued, or a view snapshot taken while immersed, must not reach the restored window */
        immersionFadeVersion++;
        root.BeginAnimation(UIElement.OpacityProperty,null);root.Opacity=1;
        viewTransition=false;viewTransitionVersion++;ClearTransitionMask();
        /* a caret low on the monitor-sized view must not end up below the smaller restored window */
        bool keepCaret=editing&&CaretLineOnScreen();var anchor=keepCaret?null:CaptureReadingAnchor();
        changingImmersionBounds=true;
        try{
            if(WindowState!=WindowState.Normal)WindowState=WindowState.Normal;
            /* Style and normal bounds before Maximized, so RestoreBounds is the pre-immersion rectangle. */
            WindowStyle=saved.Style;ResizeMode=saved.Resize;
            Rect bounds=saved.Bounds;
            /* A monitor unplugged while immersed: bring the rectangle onto the nearest work area. */
            if(!Program.IsSelfTest&&UsablePlacement(bounds)){Rect work=WorkAreaFor(bounds);if(work.Width>0&&work.Height>0&&!work.IntersectsWith(bounds))bounds=ClampPlacement(bounds,work);}
            if(UsablePlacement(bounds)){Left=bounds.Left;Top=bounds.Top;Width=Math.Max(MinWidth,bounds.Width);Height=Math.Max(MinHeight,bounds.Height);}
            readingImmersion=false;immersionSaved=null;
            lastRestorableState=saved.State==WindowState.Maximized?WindowState.Maximized:WindowState.Normal;
            if(saved.State==WindowState.Maximized)WindowState=WindowState.Maximized;
        }finally{changingImmersionBounds=false;readingImmersion=false;immersionSaved=null;}
        // a list opened on the collapsed box must not drop open when the ribbon comes back
        CloseRibbonPopups();
        ShowImmersionChrome(saved);
        /* Leaving WindowStyle.None rebuilds the frame and drops the dark caption attribute. */
        ApplyTitleTheme();
        if(WindowState==WindowState.Normal)RefreshReservedPlacement();
        UpdateLayout();ApplyPageInsets();KeepReadingPlace(keepCaret,anchor);
        /* The tab edited before the mode is edited again (the same tab only: one shown in another tab meanwhile
           keeps the state it has now). */
        var editTab=saved.EditTab;
        if(editTab!=null&&Object.ReferenceEquals(editTab,activeDocument)&&!editing)SetMode(true);
        if(IsActive&&source!=null)source.Focus();
    }

    // The monitor that holds the window, in this window's DIPs (rcMonitor, not the work area).
    bool TryImmersionMonitor(out Rect monitor){
        if(ImmersionMonitorProbe.HasValue){monitor=ImmersionMonitorProbe.Value;return monitor.Width>0&&monitor.Height>0;}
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

    // The placement an immersed window stands for: the one it had before immersion.
    bool TryImmersionPlacement(out Rect bounds,out WindowState state){
        bounds=Rect.Empty;state=WindowState.Normal;
        if(!readingImmersion||immersionSaved==null||!UsablePlacement(immersionSaved.Bounds))return false;
        bounds=immersionSaved.Bounds;state=immersionSaved.State==WindowState.Maximized?WindowState.Maximized:WindowState.Normal;return true;
    }

    /* Called by the owners that show chrome rows (LayoutMode, SetOutlinePanel, the outline's visibility
       hook, ShowUpdateStrip, Workspace's tab strip); a no-op unless immersed. Collapsing the outline host
       before its grip matters: the outline's IsVisibleChanged handler copies the panel state to the grip. */
    internal void HideImmersionChrome(){
        if(!readingImmersion)return;
        CollapseChrome(topBarHost);CollapseChrome(documentTabs);CollapseChrome(ribbonHost);CollapseChrome(tableToolsHost);
        CollapseChrome(statusBar);CollapseChrome(updateStrip);CollapseChrome(outlineHost);CollapseChrome(outlineGrip);
    }
    static void CollapseChrome(UIElement element){if(element!=null&&element.Visibility!=Visibility.Collapsed)element.Visibility=Visibility.Collapsed;}
    // Live state, not the entry snapshot, for every row another owner may have changed while immersed.
    void ShowImmersionChrome(ImmersionState saved){
        if(topBarHost!=null)topBarHost.Visibility=saved.TopBar;
        statusBar.Visibility=saved.Status;
        outlineHost.Visibility=saved.OutlineHost;
        outlineGrip.Visibility=outline.Visibility;
        /* Workspace's rule (CreateTab / CloseTab / SetOpenInTabs): the strip shows with the option on or
           with two or more documents. */
        documentTabs.Visibility=openInTabs||documents.Count>1?Visibility.Visible:Visibility.Collapsed;
        if(updateStrip!=null)updateStrip.Visibility=saved.UpdateStripShown?Visibility.Visible:Visibility.Collapsed;
        textGutter.ClearValue(FrameworkElement.MarginProperty);area.ClearValue(FrameworkElement.MarginProperty);
        /* ribbon (editing && !PlainText), insets, the table row's pending check */
        LayoutMode();
        if(tableToolsBuilt)ApplyTableToolsVisibility();
    }
    // UpdateCheck.cs: an update notice that arrives (or is dismissed) while immersed waits for the exit.
    void NoteImmersionUpdateStrip(bool shown){
        if(!readingImmersion||immersionSaved==null)return;
        immersionSaved.UpdateStripShown=shown;CollapseChrome(updateStrip);
    }

    /* The centred column: the same source.Padding every view already uses (basic, live, 원문, TXT), so
       wrapping, tables, pictures and the focus dim layer follow it. The width grows with the base font
       (Ctrl++ re-runs this through RenderSurface) and stays inside the monitor. With line numbers on
       (editing) the gutter is moved to just left of the column; the editor keeps the full width so
       clicks and the wheel work over the side margins. */
    void ApplyImmersionInsets(){
        double available=area.ActualWidth>0?area.ActualWidth:ActualWidth;
        double numbers=textGutter.WidthForLines(source.Document.LineCount,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        bool gutter=textGutter.Visibility==Visibility.Visible;
        double column=ImmersionColumnWidth(fontSize,available,readingWidth);
        double start=WholePixels(source,Math.Max(Math.Floor((available-column)/2),gutter?numbers+8:20));
        double right=WholePixels(source,Math.Max(16,Math.Floor(available-start-column)));
        var inner=new Thickness(gutter?start-numbers:start,0,right,0);
        if(source.Padding!=inner)source.Padding=inner;
        var margin=new Thickness(gutter?Math.Max(0,start-8-numbers):0,0,0,0);
        if(textGutter.Margin!=margin)textGutter.Margin=margin;
        // a pinned title strip covers the top: the text area starts below it
        var top=new Thickness(0,immersionBarPinned?ImmersionBarHeight:0,0,0);
        if(area.Margin!=top)area.Margin=top;
        /* 12-03 user "오른쪽 스크롤바 영역을 상단바 아래로 내려": unpinned, the text still runs under the strip but the
           scrollbar starts below it, so the strip never covers the thumb at the top (pinned, the whole area is below) */
        SetSourceScrollBarTop(immersionBarPinned?0:ImmersionBarHeight);
    }
    // The editor's vertical scrollbar (the default ScrollViewer template's part inside AvalonEdit's PART_ScrollViewer).
    void SetSourceScrollBarTop(double top){
        var viewer=source==null||source.Template==null?null:source.Template.FindName("PART_ScrollViewer",source) as ScrollViewer;
        if(viewer==null)return;
        if(viewer.Template==null)viewer.ApplyTemplate();
        var bar=viewer.Template==null?null:viewer.Template.FindName("PART_VerticalScrollBar",viewer) as ScrollBar;
        if(bar==null)return;
        var margin=new Thickness(bar.Margin.Left,top,bar.Margin.Right,bar.Margin.Bottom);
        if(bar.Margin!=margin)bar.Margin=margin;
    }
    internal double ImmersionProbeScrollBarTop {get{
        var viewer=source.Template==null?null:source.Template.FindName("PART_ScrollViewer",source) as ScrollViewer;
        var bar=viewer==null||viewer.Template==null?null:viewer.Template.FindName("PART_VerticalScrollBar",viewer) as ScrollBar;
        return bar==null?-1:bar.Margin.Top;}}
    internal static double ImmersionColumnWidth(double baseFont,double available){return ImmersionColumnWidth(baseFont,available,ViewPreferences.ReadingWidthDefault);}
    /* em: the 읽기 폭 setting. The default 46 keeps the 2.6.1 column (680..920 px); every other width scales that band. */
    internal static double ImmersionColumnWidth(double baseFont,double available,int em){
        double scale=em/(double)ViewPreferences.ReadingWidthDefault;
        double column=Math.Max(680*scale,Math.Min(920*scale,baseFont*em));
        return Math.Max(Math.Min(320,Math.Max(0,available)),Math.Min(column,available-64));
    }

    /* Space / Shift+Space in every reading view (decisions r1: the user's rule covers reading, immersed or
       not): one screen down / up by the viewport, keeping about 1.5 lines of overlap. It scrolls the
       view, not the caret (MoveDownByPage starts from the caret, so after wheel scrolling it jumped back).
       Editing keeps Space as a space; another modifier (Alt+Space is the system menu, Ctrl+Space) or a
       key the IME owns never pages, and neither does a key aimed at the find box, a tree or a dialog. */
    bool TryReadingPageKey(Key key,ModifierKeys modifiers){
        if(key!=Key.Space||editing||loading||documentOperationBusy||source==null)return false;
        if((modifiers&~ModifierKeys.Shift)!=ModifierKeys.None)return false;
        bool focused=KeyboardCommandFocus!=null?KeyboardCommandFocus():source.TextArea.IsKeyboardFocusWithin;
        if(!focused||source.ImeBusy||source.ImeCompositionActive())return false;
        /* Space also activates the highlighted item of an open menu (the body's right-click menu) */
        if(ImmersionPopupOpen())return false;
        PageReadingView((modifiers&ModifierKeys.Shift)!=0?-1:1);
        return true;
    }
    internal void PageReadingView(int direction){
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

    /* Esc, last in the window's order (Editor.cs Keys): an IME composition (Search.cs CompositionOwnsEscape,
       asked before this), an open popup or menu and the find bar (Keys closes it first) each take the key
       before immersion ends. The composition test below stays as the window-wide backstop. */
    bool ReadingImmersionEscape(){
        if(!readingImmersion)return false;
        /* ImeCompositionActive reads this window's IMM context, so it also covers a composition in a
           focused field (the find box shares the window; Sol r1 #4). */
        if(source!=null&&(source.ImeBusy||source.ImeCompositionActive()))return false;
        if(ImmersionPopupOpen())return false;
        SetReadingImmersion(false);
        return true;
    }
    bool ImmersionPopupOpen(){
        if(colorPopup!=null&&colorPopup.IsOpen)return true;
        if(tablePickerMenu!=null&&tablePickerMenu.IsOpen)return true;
        if(headingMenu!=null&&headingMenu.IsOpen)return true;
        /* Only a size list on screen: one opened on the collapsed ribbon shows nothing and took every Esc
           (Neon r1 #2). The palette is a real popup on screen even when its button is hidden. */
        if(saveMenu.IsOpen||sizes.IsDropDownOpen&&sizes.IsVisible)return true;
        var focused=Keyboard.FocusedElement as DependencyObject;
        for(var at=focused;at!=null;at=ImmersionParent(at))if(at is MenuItem||at is MenuBase||at is Popup)return true;
        var visual=focused as Visual;
        /* focus inside any other popup window (its root is not a Window) */
        if(visual!=null){var owner=PresentationSource.FromVisual(visual);if(owner!=null&&owner.RootVisual!=null&&!(owner.RootVisual is Window))return true;}
        return false;
    }
    static DependencyObject ImmersionParent(DependencyObject at){
        DependencyObject parent=null;
        if(at is Visual||at is System.Windows.Media.Media3D.Visual3D)parent=VisualTreeHelper.GetParent(at);
        return parent??LogicalTreeHelper.GetParent(at);
    }

    /* 12-03 user test ("화면 상단에 마우스 가져가면 프로그램 제목 … 닫기버튼 있는 그거는 나오게"): while immersed, the
       pointer at the screen's top edge shows a caption strip over the text (title, the 읽기 폭 slider, 최소화, end the
       mode, 닫기), as a full-screen browser does; it hides when the pointer leaves it (not while the slider is held),
       the window deactivates or the mode ends. A Popup, so the text does not move; built on the first hover only.
       본문 폭 (user "사용자가 조절할 수 있게 … 슬라이더", renamed from 읽기 폭 12-03 "'본문 폭'으로 바꿔"): the column in em
       of the base font (ImmersionColumnWidth), applied live while dragging and saved when the drag ends or the
       strip hides. The slider tops out where the column fills the screen less 32 px a side (user "최대 폭은 화면
       비율로 … 울트라 와이드한테는 너무 낭비"), recomputed at every show (font size, monitor).
       12-03 user "상단바가 … 확나타났다 확 사라지니까 적당히 페이드인아웃": 150 ms fades on show and on leaving the
       strip; the mode ending, a deactivation or 닫기 hide it at once.
       압정 (user "슬라이더 오른쪽에 … 압정 아이콘처럼 토글버튼 … 상단바 계속 고정"): pinned, the strip stays while the
       window is active and the text area starts below it (area's top margin) so no line sits under it; saved. */
    Popup immersionBar;Border immersionBarBack;Button immersionBarPin,immersionBarEdit;TextBlock immersionBarTitle,immersionBarWidthLabel;Slider immersionBarWidth;
    Border[] immersionBarButtons;bool immersionHoverHooked,readingWidthDirty,immersionBarPinned,immersionBarSyncing,immersionBarFading;
    bool readingWidthPending,readingWidthFrameHooked,readingWidthMoved;
    int readingWidth=ViewPreferences.ReadingWidthDefault,pendingReadingWidth,readingWidthSettleVersion;
    DispatcherOperation readingWidthFrameOp;
    ReadingAnchor readingWidthAnchor;
    ICSharpCode.AvalonEdit.Document.TextDocument readingWidthAnchorDocument;
#if PROBES
    int readingWidthApplies;
#endif
    /* ImmersionBarEdge: 3 px was too thin (12-03 user "상단바 나오는 마우스 영역이 너무 좁아 상단바 크기쯤 올렸을 때"): the
       pointer anywhere in the strip's own height shows it. */
    const double ImmersionBarHeight=32,ImmersionBarEdge=ImmersionBarHeight,ImmersionBarFadeMs=150;
    System.Windows.Shapes.Path immersionPinBody,immersionPinLines;
    void HookImmersionHover(){
        if(immersionHoverHooked)return;
        immersionHoverHooked=true;
        /* The strip covers the top ImmersionBarHeight, so the window sees the pointer only off the strip (or while it
           is still transparent at the start of a fade, when a layered popup lets the pointer through). Below the
           strip it leaves even if the pointer never entered it (12-03 user video 210842: a pointer that moved on
           before the strip appeared got no MouseLeave and the strip stayed). */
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
    /* Theme colours and captions read at every show: 다크 모드 and the language can change while immersed. */
    void PrepareImmersionBar(double width){
        Brush ink=Resources["Ink"] as Brush??Brushes.Black;
        immersionBarBack.Background=Resources["Ribbon"] as Brush??Brushes.White;immersionBarBack.Width=width;
        immersionBarTitle.Text=Title;immersionBarTitle.Foreground=ink;immersionBarTitle.FontFamily=FontFamily;
        immersionBarWidthLabel.Text=T("본문 폭");immersionBarWidthLabel.Foreground=ink;immersionBarWidthLabel.FontFamily=FontFamily;
        immersionBarWidth.Resources["ImmersionThumbLine"]=Resources["ButtonLine"] as Brush??Brushes.Gray;
        // the toggles' surface is transparent over the strip: the thumb is filled with the strip's own colour
        immersionBarWidth.Resources["ImmersionThumbFill"]=Resources["Ribbon"] as Brush??Brushes.White;
        immersionBarWidth.Resources["ImmersionThumbHover"]=Resources["Hover"] as Brush??Brushes.LightGray;
        immersionBarWidth.Resources["ImmersionThumbPressed"]=Resources["Pressed"] as Brush??Brushes.Silver;
        SyncImmersionWidthSlider();immersionBarWidth.ToolTip=T("본문 폭");
        string[] tips={T("최소화"),T("몰입형 읽기 모드 끝내기 (Esc)")};
        for(int i=0;i<immersionBarButtons.Length;i++){var button=immersionBarButtons[i];button.Background=Brushes.Transparent;((TextBlock)button.Child).Foreground=ink;button.ToolTip=tips[i];}
        immersionBarPin.ToolTip=T("제목 띠 고정");
        SyncImmersionPin();SyncImmersionEditToggle();
        /* the top bar's text treatment (Editor.cs Ui.ToolbarText(topHost)): chrome font and size, Display/ClearType
           text and the caption-centring TextBlock style, so the 수정 toggle's caption sits as it does up there
           (12-03 user "정렬도 가운데 정렬이 아닌데?"); run at every show so a language switch is followed */
        Ui.ToolbarText(immersionBarBack);
    }
    // The pointer left the strip: fade out, then close (a show during the fade turns it back).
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
    /* The slider's top for this screen and font; moving Maximum or Value here must not change the saved width
       (a width saved on a wider monitor stays for that monitor). */
    void SyncImmersionWidthSlider(){
        double available=area.ActualWidth>0?area.ActualWidth:ActualWidth;
        int limit=ImmersionWidthLimit(fontSize,available);
        immersionBarSyncing=true;
        try{immersionBarWidth.Maximum=limit;immersionBarWidth.Value=Math.Min(readingWidth,limit);}finally{immersionBarSyncing=false;}
    }
    // The smallest even em whose column reaches the screen less 32 px a side (ImmersionColumnWidth's own clamp).
    internal static int ImmersionWidthLimit(double baseFont,double available){
        int em=ViewPreferences.ReadingWidthMin;
        while(em<ViewPreferences.ReadingWidthMax&&ImmersionColumnWidth(baseFont,available,em)<available-64-.5)em+=2;
        return em;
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
    /* 12-03 user "슬라이더 핸들도 저 토글 박스 같은 모서리로" → "슬라이더 핸들 모서리도 같은 곡률로", then "슬라이더 핸들
       색이랑 두께랑 테두리가 왜 아직도 네모낳냐?": the system Slider template puts its own Template and size on the
       Thumb element itself, which outranks any Thumb style (the implicit style this replaced never reached it), so
       the face is set here as local values at every template application. Size picked from the design sheet
       (work\validation\2.6.1\pin-design\thumb-options.png) "A에서 높이만 22로": 11 x 22, the toggles' corner 6 (it
       meets itself on 11 px, a vertical pill) and their 1 px ButtonLine; strip colour inside, the toggles' Hover and
       Pressed. The brushes are the slider's resources, refreshed at every show (PrepareImmersionBar). */
    sealed class ImmersionWidthSlider : Slider {
        static ControlTemplate face;
        public override void OnApplyTemplate(){
            base.OnApplyTemplate();
            var track=GetTemplateChild("PART_Track") as Track;
            if(track==null||track.Thumb==null)return;
            if(face==null)face=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Thumb'>"+
                "<Border x:Name='Face' CornerRadius='6' BorderThickness='1' BorderBrush='{DynamicResource ImmersionThumbLine}' Background='{DynamicResource ImmersionThumbFill}'/><ControlTemplate.Triggers>"+
                "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Face' Property='Background' Value='{DynamicResource ImmersionThumbHover}'/></Trigger>"+
                "<Trigger Property='IsDragging' Value='True'><Setter TargetName='Face' Property='Background' Value='{DynamicResource ImmersionThumbPressed}'/></Trigger>"+
                "</ControlTemplate.Triggers></ControlTemplate>");
            track.Thumb.Template=face;track.Thumb.Width=11;track.Thumb.Height=22;
        }
    }
    void BuildImmersionBar(){
        immersionBarBack=new Border {Height=ImmersionBarHeight};
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        immersionBarTitle=new TextBlock {Margin=new Thickness(12,0,12,0),VerticalAlignment=VerticalAlignment.Center,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis};
        grid.Children.Add(immersionBarTitle);
        var widthRow=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,16,0),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(widthRow,1);grid.Children.Add(widthRow);
        // 12-03 user "몰입형 모드 수정모드 들어가는 거 상단바 … 기본 프로그램에 쓰던 토글 버튼": Ctrl+E's toggle, left of 본문 폭
        immersionBarEdit=ImmersionEditButton();
        widthRow.Children.Add(immersionBarEdit);
        immersionBarWidthLabel=new TextBlock {FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};widthRow.Children.Add(immersionBarWidthLabel);
        // IsMoveToPointEnabled: a click on the track puts the thumb there (12-03 user "핸들이 클릭한 부분으로 한번에")
        immersionBarWidth=new ImmersionWidthSlider {IsMoveToPointEnabled=true,Width=180,Minimum=ViewPreferences.ReadingWidthMin,Maximum=ViewPreferences.ReadingWidthMax,SmallChange=2,LargeChange=10,TickFrequency=2,IsSnapToTickEnabled=true,Focusable=false,VerticalAlignment=VerticalAlignment.Center,Value=readingWidth};
        immersionBarWidth.ValueChanged+=delegate{if(!immersionBarSyncing)QueueReadingWidth((int)Math.Round(immersionBarWidth.Value));};
        immersionBarWidth.LostMouseCapture+=delegate{CommitReadingWidth(true);};
        immersionBarWidth.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler(delegate{CommitReadingWidth(true);}));
        // 12-03 user "본문 폭 슬라이더 부분 … 더블클릭하면 기본값으로": a double click on the slider or its label restores 46
        immersionBarWidth.PreviewMouseLeftButtonDown+=ResetReadingWidthOnDoubleClick;
        // handledEventsToo: the slider's own move-to-point marks the press handled before this runs
        immersionBarWidth.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new MouseButtonEventHandler(DragThumbFromTrack),true);
        immersionBarWidthLabel.MouseLeftButtonDown+=ResetReadingWidthOnDoubleClick;
        widthRow.Children.Add(immersionBarWidth);
        immersionBarPin=ImmersionPinButton();
        widthRow.Children.Add(immersionBarPin);
        var buttons=new StackPanel {Orientation=Orientation.Horizontal};Grid.SetColumn(buttons,2);grid.Children.Add(buttons);
        immersionBarButtons=new[]{
            ImmersionCaptionButton("\uE921",false,delegate{HideImmersionBar();WindowState=WindowState.Minimized;}),
            /* 12-03 user "\uCC3D \uC791\uAC8C \uB9CC\uB4DC\uB294 \uBC84\uD2BC\uC744 \uBE7C\uACE0 x\uBC84\uD2BC\uC744 \uBAB0\uC785\uD615 \uBAA8\uB4DC \uB098\uAC00\uB294 \uBC84\uD2BC\uC73C\uB85C": X ends the mode, as a
               browser's full-screen X does; closing the app is one more step, so a reader never closes it by mistake. */
            ImmersionCaptionButton("\uE8BB",false,delegate{HideImmersionBar();SetReadingImmersion(false);})};
        foreach(var button in immersionBarButtons)buttons.Children.Add(button);
        immersionBarBack.Child=grid;
        /* a Popup is outside the window's resource tree: the window's dictionary (styles, theme brushes) is merged
           in, as ColorControls' colour popup does, so the toggles are the real top-bar buttons and follow 다크 모드 */
        immersionBarBack.Resources.MergedDictionaries.Add(Resources);
        /* A slider drag holds the mouse capture; the strip stays until it is released off the strip. */
        immersionBarBack.MouseLeave+=delegate{if(!immersionBarBack.IsMouseCaptureWithin)LeaveImmersionBar();};
        immersionBarBack.LostMouseCapture+=delegate{if(!immersionBarBack.IsMouseOver)LeaveImmersionBar();};
        /* AllowsTransparency: the fades need a layered popup window. */
        immersionBar=new Popup {Child=immersionBarBack,AllowsTransparency=true,StaysOpen=true,Focusable=false,PopupAnimation=PopupAnimation.None};
    }
    /* 12-03 user "빈 곳 클릭하면 바로 선택되는건 확인했는데 그 상태에서 마우스 안 떼고 드래그 하면 슬라이더 움직이게도":
       IsMoveToPointEnabled moves the value to a track click but starts no drag, so the press is handed to the thumb,
       now laid out under the pointer, which captures the mouse and drags from there. A press on the thumb itself
       drags as before; the second press of a double click is ResetReadingWidthOnDoubleClick's. */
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
    /* Coalesce slider ValueChanged bursts to at most once per rendered frame (CompositionTarget.Rendering;
       Render priority under Program.IsSelfTest so an ApplicationIdle probe pump sees it deterministically).
       Keeping one drag-start ReadingAnchor and updating scroll without RestoreReadingAnchor's ScrollToLine
       or uncancelled Loaded/ContextIdle passes lets the thumb follow the pointer without layout pile-up. */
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
        if(!apply||fileOpenClosed||!readingImmersion){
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
        if(!changed&&!needSettle){
            if(settle){readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;}
            return;
        }
        readingWidthSettleVersion++;
        ReadingAnchor anchor=null;
        if(readingImmersion&&source!=null&&source.Document!=null&&source.Document.LineCount>0){
            if(readingWidthAnchor!=null&&Object.ReferenceEquals(readingWidthAnchorDocument,source.Document))anchor=readingWidthAnchor;
            else{anchor=CaptureReadingAnchor();if(!settle){readingWidthAnchor=anchor;readingWidthAnchorDocument=source.Document;}}
        }
        if(changed){
            readingWidth=value;readingWidthDirty=true;
            if(readingImmersion){
                ApplyPageInsets();
                readingWidthMoved=true;
#if PROBES
                readingWidthApplies++;
#endif
            }
        }
        if(readingImmersion&&anchor!=null){
            bool scrolled=AdjustReadingAnchorNow(anchor);
            if(settle){
                readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;
                if(changed||scrolled)QueueReadingWidthAnchorSettle(anchor);
            }
        }else if(settle){readingWidthAnchor=null;readingWidthAnchorDocument=null;readingWidthMoved=false;}
    }
    bool AdjustReadingAnchorNow(ReadingAnchor anchor){
        if(anchor==null||source==null||source.Document==null||source.Document.LineCount==0)return false;
        UpdateLayout();
        var view=source.TextArea.TextView;
        if(view==null)return false;
        double top;
        try{
            view.EnsureVisualLines();
            var targetDocument=source.Document;
            int offset=Math.Max(0,Math.Min(anchor.Offset,targetDocument.TextLength));
            top=view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(targetDocument.GetLocation(offset)),ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineTop).Y+source.Padding.Top;
        }catch(InvalidOperationException){return false;}
        catch(ICSharpCode.AvalonEdit.Rendering.VisualLinesInvalidException){return false;}
        double target=top-anchor.Top;
        if(target<24){double inset=(top+24-anchor.Top)/2;target=inset<0?0:inset;}
        target=Math.Max(0,target);
        bool scrolled=Math.Abs(target-source.VerticalOffset)>0.5;
        if(scrolled)source.ScrollToVerticalOffset(target);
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
    /* The 압정 toggle: a line pushpin tilted 45 degrees like the other line icons (outline = off, filled = on;
       design shown to the user 12-03, work\validation\2.6.1\pin-design). */
    /* 12-03 user "압정 버튼도 다른 토글처럼 박스로" → "A로 가자", then "테두리도 기본 앱이랑 다르고 정렬도 가운데
       정렬이 아닌데? 너 같은 박스 쓴 거 맞아?": the strip's toggles are the top bar's own buttons — a Button with the
       window's Button style, Ui.ToggleChrome and Tag "Active" when on — not a look-alike. The strip reaches the
       window's styles through immersionBarBack.Resources (BuildImmersionBar), as the colour popup does. */
    Button ImmersionPinButton(){
        var icon=new Grid {Width=16,Height=16,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,RenderTransform=new RotateTransform(45,8,8)};
        immersionPinBody=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 6.5,2 H 9.5 V 6.5 L 12,9.5 H 4 L 6.5,6.5 Z"),StrokeThickness=1.1,StrokeLineJoin=PenLineJoin.Round,Fill=Brushes.Transparent};
        immersionPinLines=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 5,2 H 11 M 8,9.5 V 15"),StrokeThickness=1.1,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        // inked like every top-bar icon: the Button's Foreground (Ink, ActiveInk when on)
        var ink=new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(System.Windows.Controls.Primitives.ButtonBase),1)};
        immersionPinBody.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,ink);immersionPinLines.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,ink);
        icon.Children.Add(immersionPinBody);icon.Children.Add(immersionPinLines);
        var button=new Button();
        SetupButton(button,"",delegate{SetImmersionBarPinned(!immersionBarPinned);});
        button.Content=icon;Ui.TopSquare(button);Ui.ToggleChrome(button,true);
        button.Margin=new Thickness(8,0,4,0);
        return button;
    }
    // 수정 toggle: the top bar's 수정 button (Editor.cs editButton) built the same way, caption sized by UpdateEditCaption.
    Button ImmersionEditButton(){
        var button=new Button();
        SetupCommandIcon(button,"edit","수정 시작/종료 · Ctrl+E",Toggle);
        Ui.ToggleChrome(button,false);button.MinWidth=78;button.Padding=new Thickness(6,0,10,0);
        button.Margin=new Thickness(0,0,14,0);
        return button;
    }
    void SyncImmersionEditToggle(){
        if(immersionBarEdit==null)return;
        immersionBarEdit.Tag=editing?"Active":null;UpdateEditCaption(immersionBarEdit);immersionBarEdit.ToolTip=EditToggleTip();
        /* the top button's width, not a re-measure: UpdateEditCaption's DesiredSize carries the strip button's margin
           (the strip one came out 93 px against the top's 78 at the same font, 12-03 probe) */
        immersionBarEdit.MinWidth=editButton.MinWidth;
    }
    // A caption button drawn like the system's (46 x 32, Segoe MDL2 glyph; 닫기 turns red on hover).
    Border ImmersionCaptionButton(string glyph,bool close,Action click){
        var label=new TextBlock {Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=10,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        // a glyph, not a caption: Ui.ToolbarText (PrepareImmersionBar) keeps its font (KeepFontTag) and the empty
        // explicit style keeps the strip's caption-centring TextBlock style off it
        label.Tag=Ui.KeepFontTag;label.Style=new Style(typeof(TextBlock));
        var button=new Border {Width=46,Height=ImmersionBarHeight,Background=Brushes.Transparent,Child=label};
        Brush rest=null;
        button.MouseEnter+=delegate{rest=label.Foreground;if(close){button.Background=new SolidColorBrush(Color.FromRgb(0xE8,0x11,0x23));label.Foreground=Brushes.White;}else button.Background=Resources["Hover"] as Brush??new SolidColorBrush(Color.FromArgb(0x22,0x80,0x80,0x80));};
        button.MouseLeave+=delegate{button.Background=Brushes.Transparent;if(rest!=null)label.Foreground=rest;};
        button.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){args.Handled=true;};
        button.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs args){args.Handled=true;click();};
        return button;
    }
#if PROBES
    // Probe access (ReadingImmersionProbe.cs, which also holds ImmersionChromeSnapshot).
    internal SourceEditor ImmersionProbeEditor {get{return source;}}
    internal bool ImmersionProbeEditing {get{return editing;}}
    internal bool ImmersionProbePinned {get{return immersionBarPinned;}set{SetImmersionBarPinned(value);}}
    internal double ImmersionProbeAreaTop {get{return area.Margin.Top;}}
    internal int ImmersionProbeReadingWidth {get{return readingWidth;}set{SetReadingWidth(value);}}
    internal Slider ImmersionProbeWidthSlider {get{if(immersionBar==null)BuildImmersionBar();SyncImmersionWidthSlider();return immersionBarWidth;}}
    internal int ImmersionProbeWidthApplies {get{return readingWidthApplies;}}
    /* 12-03 user "너 같은 박스 쓴 거 맞아?": draws the strip (not opened) and the top bar's command row to PNGs so the
       수정 toggles can be compared pixel for pixel; returns "edit WxH / strip edit WxH" for the report. */
    internal string ImmersionProbeRenderBar(string stripPath,string topPath,bool pinned){
        if(immersionBar==null)BuildImmersionBar();
        bool was=immersionBarPinned;immersionBarPinned=pinned;
        try{return ImmersionProbeRenderBarCore(stripPath,topPath);}finally{immersionBarPinned=was;SyncImmersionPin();}
    }
    string ImmersionProbeRenderBarCore(string stripPath,string topPath){
        PrepareImmersionBar(980);
        /* opened as ShowImmersionBar opens it: content replaced while the popup is closed has no visual parent until the
           open popup lays it out (a closed-popup render showed an empty 수정 box, content 0x0, no parent) */
        bool wasOpen=immersionBar.IsOpen;
        immersionBar.PlacementTarget=this;immersionBar.Placement=PlacementMode.Relative;immersionBar.HorizontalOffset=0;immersionBar.VerticalOffset=0;
        immersionBar.IsOpen=true;
        // a strip shown and hidden earlier keeps the 0 its fade started from
        immersionBarBack.BeginAnimation(UIElement.OpacityProperty,null);immersionBarBack.Opacity=1;
        immersionBarBack.UpdateLayout();
        try{return ImmersionProbeRenderOpenBar(stripPath,topPath);}finally{if(!wasOpen)immersionBar.IsOpen=false;}
    }
    string ImmersionProbeRenderOpenBar(string stripPath,string topPath){
        ProbeSavePng(immersionBarBack,stripPath);
        var row=editButton.Parent as FrameworkElement;
        if(row!=null)ProbeSavePng(row,topPath);
        // the two 수정 buttons alone, for a side-by-side look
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
    // the 본문 폭 handle as drawn: size, the root of its visual tree and that root's corner, line and brushes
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
        // through a VisualBrush: rendering a child directly would carry its offset inside the parent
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
    // review r1 cases (Neon #2/#4/#5, Sol #4)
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
