using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
namespace MDNote {
public partial class MainWindow {
    Button undoButton,redoButton;
    void UpdateUndoRedoTools(){bool allowed=!documentOperationBusy&&(editing||(!PlainText&&!CodeMode));if(undoButton!=null)SetLocalEnabled(undoButton,allowed&&History.CanUndo);if(redoButton!=null)SetLocalEnabled(redoButton,allowed&&History.CanRedo);}
    readonly List<MenuItem> headingButtons=new List<MenuItem>();
    readonly Button headingButton=new Button(),listButton=new Button(),quoteButton=new Button(),linkButton=new Button(),codeButton=new Button();
    static T Ancestor<T>(DependencyObject element) where T:DependencyObject {while(element!=null){var result=element as T;if(result!=null)return result;var content=element as FrameworkContentElement;element=content==null?LogicalTreeHelper.GetParent(element):content.Parent;}return null;}
    static void Active(Control button,bool active){string tag=active?"Active":null;if(!Object.Equals(button.Tag,tag))button.Tag=tag;}
    void UpdateStructuralTools(){LiveUpdateTools();}

    readonly TreeView outline=new TreeView {Width=220,Visibility=Visibility.Collapsed};
    readonly Border outlineHost=new Border {Width=0,ClipToBounds=true};
    readonly Grid outlineBody=new Grid();
    TextBlock outlineTabText,filesTabText;
    bool outlinePanelOpen,outlineFilesTab;
    Button outlineTabButton,filesTabButton;
    Button outlineButton;MenuItem outlineMenuToggle;TextBlock outlineButtonLabel;
    readonly System.Windows.Controls.Primitives.Thumb outlineGrip=new System.Windows.Controls.Primitives.Thumb {Width=5,Cursor=System.Windows.Input.Cursors.SizeWE,Visibility=Visibility.Collapsed};
    double outlineDragOrigin,outlineDragWidth,outlineDragMouseX,pendingOutlineDragWidth;bool outlineDragMoved,outlineDragUseWindowMouse,outlineDragPending,outlineDragFrameHooked;System.Windows.Threading.DispatcherOperation outlineDragFrameOp;
    [ThreadStatic] static Style outlineRowStyle,outlineHeadingRowStyle;
    [ThreadStatic] static ControlTemplate outlineGripTemplate;
    Grid outlineHostGrid;
    Button sidebarSearchButton,sidebarSearchClear;
    Border sidebarSearchSlot,sidebarSearchFrame;
    TextBox sidebarSearchBox;
    string sidebarSearchComposing="";
    TextBlock sidebarSearchHint,sidebarSearchCount;
    bool outlineSearchOpen,folderSearchOpen,sidebarSearchSyncing;
    string outlineSearchQuery=String.Empty,folderSearchQuery=String.Empty,outlineSearchStatus=String.Empty,folderSearchStatus=String.Empty;
    void BeginOutlineDrag(){
        outlineDragOrigin=outlineDragWidth=ClampedPanelWidth();outlineDragMoved=false;
        outlineDragUseWindowMouse=outlineGrip.IsMouseCaptured;
        outlineDragMouseX=outlineDragUseWindowMouse?System.Windows.Input.Mouse.GetPosition(this).X:0;
    }
    void HookOutlineDragFrame(){
        if(Program.IsSelfTest){
            if(outlineDragFrameOp!=null)return;
            outlineDragFrameOp=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render,new Action(ApplyQueuedOutlineDragWidth));
            return;
        }
        if(outlineDragFrameHooked)return;
        outlineDragFrameHooked=true;
        CompositionTarget.Rendering+=OnOutlineDragFrame;
    }
    void UnhookOutlineDragFrame(){
        if(outlineDragFrameHooked){
            outlineDragFrameHooked=false;
            CompositionTarget.Rendering-=OnOutlineDragFrame;
        }
        if(outlineDragFrameOp!=null){
            outlineDragFrameOp.Abort();
            outlineDragFrameOp=null;
        }
    }
    void OnOutlineDragFrame(object sender,EventArgs args){
        UnhookOutlineDragFrame();
        ApplyQueuedOutlineDragWidth();
    }
    void ApplyQueuedOutlineDragWidth(){
        outlineDragFrameOp=null;
        if(!outlineDragPending)return;
        double width=pendingOutlineDragWidth;outlineDragPending=false;
        ApplyOutlineDragWidthNow(width);
    }
    void QueueOutlineDragWidth(double width){
        pendingOutlineDragWidth=width;outlineDragPending=true;
        HookOutlineDragFrame();
    }
    void ApplyOutlineDragWidthNow(double width){
        if(!outlinePanelOpen)return;
        double clamped=Math.Max(180,Math.Min(OutlineWidthLimit(),width));
        if(Math.Abs(outline.Width-clamped)<0.5&&Math.Abs(outlineHost.Width-clamped)<0.5)return;
        if(!readingImmersion&&LivePreviewAttached)livePreview.HoldTableWidthScroll();
        if(outline.Width!=clamped)outline.Width=clamped;
        ApplyOutlinePanelWidth();
    }
    void BuildOutline(DockPanel top){
        outlineButton=CommandIcon("find","목차 열기/닫기",delegate{SetOutlinePanel(outline.Visibility!=Visibility.Visible);});
        outlineButton.Style=(Style)Resources["FormatViewButton"];
        outlineButton.ClearValue(FrameworkElement.WidthProperty);outlineButton.ClearValue(FrameworkElement.MinWidthProperty);outlineButton.ClearValue(FrameworkElement.HeightProperty);outlineButton.ClearValue(FrameworkElement.MinHeightProperty);outlineButton.ClearValue(Control.PaddingProperty);
        var outlineGlyph=Ui.OutlineIcon();outlineGlyph.Margin=new Thickness(0,0,5,0);outlineGlyph.Tag=outlineGlyph.Margin;outlineButton.UseLayoutRounding=true;outlineButton.SnapsToDevicePixels=true;outlineGlyph.VerticalAlignment=VerticalAlignment.Center;
        var outlineRow=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};outlineRow.Children.Add(outlineGlyph);outlineButtonLabel=new TextBlock {Text="목차",VerticalAlignment=VerticalAlignment.Center};outlineRow.Children.Add(outlineButtonLabel);
        outlineButton.Content=outlineRow;outlineButton.Margin=new Thickness(1,0,1,0);outlineButton.VerticalAlignment=VerticalAlignment.Center;outlineButton.HorizontalAlignment=HorizontalAlignment.Right;DockPanel.SetDock(outlineButton,Dock.Right);top.Children.Insert(0,outlineButton);
        outline.SetResourceReference(Control.BackgroundProperty,"Ribbon");outline.SetResourceReference(Control.ForegroundProperty,"Ink");outline.SetResourceReference(Control.BorderBrushProperty,"Line");outline.BorderThickness=new Thickness(0);outline.HorizontalAlignment=HorizontalAlignment.Left;
        var tabHeader=new Grid();tabHeader.ColumnDefinitions.Add(new ColumnDefinition());tabHeader.ColumnDefinitions.Add(new ColumnDefinition());tabHeader.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        outlineTabButton=PanelTabButton("목차",false);filesTabButton=PanelTabButton("파일",true);Grid.SetColumn(filesTabButton,1);tabHeader.Children.Add(outlineTabButton);tabHeader.Children.Add(filesTabButton);
        sidebarSearchButton=CreateSidebarSearchButton();Grid.SetColumn(sidebarSearchButton,2);tabHeader.Children.Add(sidebarSearchButton);
        var tabFrame=new Border {Child=tabHeader,BorderThickness=new Thickness(0,0,0,1)};tabFrame.SetResourceReference(Border.BorderBrushProperty,"Line");
        var hostGrid=new Grid();hostGrid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});hostGrid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});hostGrid.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});hostGrid.Children.Add(tabFrame);Grid.SetRow(outlineBody,2);outlineBody.Children.Add(outline);hostGrid.Children.Add(outlineBody);outlineHostGrid=hostGrid;
        outlineHost.Child=hostGrid;outlineHost.SetResourceReference(Border.BackgroundProperty,"Ribbon");outlineHost.SetResourceReference(Border.BorderBrushProperty,"Line");outlineHost.BorderThickness=new Thickness(1,0,0,0);DockPanel.SetDock(outlineHost,Dock.Right);root.Children.Add(outlineHost);UpdateOutlineTabChrome();System.Windows.Input.KeyboardNavigation.SetTabNavigation(outlineHost,outline.Visibility==Visibility.Visible?System.Windows.Input.KeyboardNavigationMode.Continue:System.Windows.Input.KeyboardNavigationMode.None);
        if(outlineGripTemplate==null)outlineGripTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Thumb'><Border Background='{TemplateBinding Background}'/></ControlTemplate>");
        outlineGrip.Template=outlineGripTemplate;outlineGrip.SetResourceReference(Control.BackgroundProperty,"Line");DockPanel.SetDock(outlineGrip,Dock.Right);root.Children.Add(outlineGrip);outline.IsVisibleChanged+=delegate{bool shown=outline.Visibility==Visibility.Visible;outlinePanelOpen=shown;if(shown)ApplyOutlinePanelWidth();else{UnhookOutlineDragFrame();outlineDragPending=false;if(outlineHost.Width!=0)outlineHost.Width=0;}outlineGrip.Visibility=outline.Visibility;if(folderPanel!=null)folderPanel.Visibility=shown&&outlineFilesTab?Visibility.Visible:Visibility.Collapsed;Active(outlineButton,shown);outlineButton.ToolTip=OutlineToggleTip();if(outlineMenuToggle!=null)outlineMenuToggle.IsChecked=shown;System.Windows.Input.KeyboardNavigation.SetTabNavigation(outlineHost,shown?System.Windows.Input.KeyboardNavigationMode.Continue:System.Windows.Input.KeyboardNavigationMode.None);if(!shown&&outlineHost.IsKeyboardFocusWithin&&source!=null&&IsActive)source.Focus();if(!shown)SyncFolderSearch();HideImmersionChrome();};
        Closed+=delegate{UnhookOutlineDragFrame();outlineDragPending=false;};
        outlineGrip.DragStarted+=delegate{BeginOutlineDrag();};
        outlineGrip.DragDelta+=delegate(object sender,System.Windows.Controls.Primitives.DragDeltaEventArgs args){
            if(outlineDragWidth<=0)BeginOutlineDrag();
            double maxWidth=ActualWidth>0?OutlineWidthLimit():Math.Max(180,outlineDragOrigin+Math.Abs(args.HorizontalChange));
            double raw=outlineDragUseWindowMouse&&outlineGrip.IsMouseCaptured?outlineDragOrigin-(System.Windows.Input.Mouse.GetPosition(this).X-outlineDragMouseX):outlineDragWidth-args.HorizontalChange;
            double next=Math.Max(180,Math.Min(maxWidth,Math.Round(raw)));
            if(Math.Abs(next-outlineDragWidth)<0.5)return;
            outlineDragWidth=next;
            outlineDragMoved=Math.Abs(outlineDragWidth-outlineDragOrigin)>=0.5;
            QueueOutlineDragWidth(outlineDragWidth);
        };
        outlineGrip.DragCompleted+=delegate{
            UnhookOutlineDragFrame();
            if(outlineDragPending){double w=pendingOutlineDragWidth;outlineDragPending=false;ApplyOutlineDragWidthNow(w);}
            else if(outlineDragMoved&&outlinePanelOpen)ApplyOutlineDragWidthNow(outlineDragWidth);
            if(LivePreviewAttached)livePreview.ReleaseTableWidthScroll();
            outlineGrip.RenderTransform=Transform.Identity;outlineDragWidth=0;outlineDragMoved=false;outlineDragUseWindowMouse=false;
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(outline,ScrollBarVisibility.Auto);outline.Padding=new Thickness(5,7,5,7);
        documentTabs.SelectionChanged+=delegate{if(switchingTabs)return;if(outlinePanelOpen&&outlineFilesTab)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(FolderTabPathChanged));};
    }
    void SetOutlinePanel(bool show){
        if(!show&&!readingImmersion&&LivePreviewAttached)livePreview.ReleaseTableWidthScroll();
        if(show&&PlainText)ForceFilesTabForText();
        outlinePanelOpen=show;
        if(show)ApplyOutlinePanelWidth();else outlineHost.Width=0;
        bool closeWhileHidden=!show&&!outline.IsVisible&&outline.Visibility==Visibility.Visible;
        outline.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(closeWhileHidden)ClearClosedOutline();
        if(show){
            if(outlineFilesTab){EnsureFolderTabContent();if(folderPanel!=null)folderPanel.Visibility=Visibility.Visible;FolderTabPathChanged();SelectCurrentFolderFile();}
            else RefreshOutline();
        }else if(folderPanel!=null)folderPanel.Visibility=Visibility.Collapsed;
        Active(outlineButton,show);
        outlineButton.ToolTip=OutlineToggleTip();
        if(outlineMenuToggle!=null)outlineMenuToggle.IsChecked=show;
        SyncSidebarSearchSlot();
        HideImmersionChrome();
    }
    double PanelWidth(){double width=outline.Width;return Double.IsNaN(width)||width<=0?220:width;}
    double OutlineWidthLimit(){return ActualWidth>0?Math.Max(180,ActualWidth-340):Double.PositiveInfinity;}
    double ClampedPanelWidth(){return Math.Min(PanelWidth(),OutlineWidthLimit());}
    void ApplyOutlinePanelWidth(){
        if(!outlinePanelOpen)return;
        double width=ClampedPanelWidth(),limit=OutlineWidthLimit();
        if(outline.MaxWidth!=limit)outline.MaxWidth=limit;
        if(outlineHost.Width==width)return;
        if(!readingImmersion&&LivePreviewAttached)livePreview.PrepareTableWidthChange();
        outlineHost.Width=width;
    }
    Button PanelTabButton(string text,bool files){
        var label=new TextBlock {Text=T(text),FontFamily=EditorFamily(),FontSize=Math.Max(12,Math.Min(14,fontSize)),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,5,0,5)};
        label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        if(files)filesTabText=label;else outlineTabText=label;
        var button=new Button {Content=label,Height=30,Padding=new Thickness(0),Margin=new Thickness(0),BorderThickness=new Thickness(0),Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center};
        button.Template=PanelTabTemplate();button.Click+=delegate{ShowOutlineTab(files);};System.Windows.Automation.AutomationProperties.SetName(button,T(text));return button;
    }
    [ThreadStatic] static ControlTemplate panelTabTemplate;
    static ControlTemplate PanelTabTemplate(){
        if(panelTabTemplate==null){string xaml=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='Surface' Background='Transparent'><ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Pressed}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";panelTabTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);}
        return panelTabTemplate;
    }
    void UpdateOutlineTabChrome(){
        if(outlineFilesTab){
            outline.IsTabStop=false;
            System.Windows.Input.KeyboardNavigation.SetTabNavigation(outline,System.Windows.Input.KeyboardNavigationMode.None);
        }else{
            outline.ClearValue(Control.IsTabStopProperty);
            outline.ClearValue(System.Windows.Input.KeyboardNavigation.TabNavigationProperty);
        }
        StyleOutlineTab(outlineTabText,!outlineFilesTab);StyleOutlineTab(filesTabText,outlineFilesTab);
    }
    static void StyleOutlineTab(TextBlock label,bool selected){
        if(label==null)return;
        if(selected){label.SetResourceReference(TextBlock.ForegroundProperty,"Ink");label.FontWeight=FontWeights.SemiBold;}
        else{label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");label.FontWeight=FontWeights.Normal;}
    }
    void SyncOutlineTabFont(){
        if(outlineTabText==null)return;double size=Math.Max(12,Math.Min(14,fontSize));
        if(outlineTabText.FontFamily.Source!=family){var tabFont=EditorFamily();outlineTabText.FontFamily=tabFont;if(filesTabText!=null)filesTabText.FontFamily=tabFont;}
        if(outlineTabText.FontSize!=size){outlineTabText.FontSize=size;if(filesTabText!=null)filesTabText.FontSize=size;}
    }
    void ShowOutlineTab(bool files){
        outlineFilesTab=files;HookOutlineCaret();UpdateOutlineTabChrome();SyncOutlineTabFont();
        if(files){HandOffSmallOutlineRefresh();EnsureFolderTabContent();if(folderPanel!=null)folderPanel.Visibility=outlinePanelOpen?Visibility.Visible:Visibility.Collapsed;FolderTabPathChanged();SelectCurrentFolderFile();}
        else{if(folderPanel!=null)folderPanel.Visibility=Visibility.Collapsed;if(outlinePanelOpen)RefreshOutline();}
        SyncSidebarSearchSlot();
    }
    Button CreateSidebarSearchButton(){
        const string tip="사이드바 검색";
        var button=new Button {Content=Ui.SizedIcon("find",0.75),Width=24,Height=24,MinWidth=24,MinHeight=24,Padding=new Thickness(0),Margin=new Thickness(2,0,4,0),VerticalAlignment=VerticalAlignment.Center,Focusable=false,ToolTip=T(tip)};
        button.Template=SidebarSearchButtonTemplate();button.Click+=delegate{ToggleSidebarSearch();};
        System.Windows.Automation.AutomationProperties.SetName(button,T(tip));
        originalTips.Add(button,tip);originalNames.Add(button,tip);
        return button;
    }
    [ThreadStatic] static ControlTemplate sidebarSearchButtonTemplate;
    static ControlTemplate SidebarSearchButtonTemplate(){
        if(sidebarSearchButtonTemplate==null){string xaml=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='Surface' Background='Transparent' CornerRadius='4'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Pressed}'/></Trigger><Trigger Property='Tag' Value='Active'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger><MultiTrigger><MultiTrigger.Conditions><Condition Property='Tag' Value='Active'/><Condition Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveHover}'/></MultiTrigger></ControlTemplate.Triggers></ControlTemplate>";sidebarSearchButtonTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);}
        return sidebarSearchButtonTemplate;
    }
    void EnsureSidebarSearchSlot(){
        if(sidebarSearchSlot!=null)return;
        var box=new TextBox {BorderThickness=new Thickness(0),Background=Brushes.Transparent,Padding=new Thickness(0),VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        box.SetResourceReference(Control.ForegroundProperty,"Ink");box.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty,"Ink");
        var hint=new TextBlock {IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};hint.SetResourceReference(TextBlock.ForegroundProperty,"SearchMuted");
        var count=new FileSystemLabel {VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,2,0),Visibility=Visibility.Collapsed};count.SetResourceReference(TextBlock.ForegroundProperty,"SearchMuted");Grid.SetColumn(count,1);
        var clear=new Button {Content=Ui.SizedIcon("close",0.6),Width=20,Height=20,MinWidth=20,MinHeight=20,Padding=new Thickness(0),Margin=new Thickness(2,0,0,0),Focusable=false,Visibility=Visibility.Collapsed,Template=FolderTree.IconButtonTemplate()};Grid.SetColumn(clear,2);
        var inner=new Grid();inner.ColumnDefinitions.Add(new ColumnDefinition());inner.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});inner.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        inner.Children.Add(box);inner.Children.Add(hint);inner.Children.Add(count);inner.Children.Add(clear);
        var frame=new Border {Height=28,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Padding=new Thickness(8,0,3,0),Child=inner};
        frame.SetResourceReference(Border.BackgroundProperty,"Paper");frame.SetResourceReference(Border.BorderBrushProperty,"ButtonLine");
        var slot=new Border {Child=frame,Padding=new Thickness(8,6,8,6),BorderThickness=new Thickness(0,0,0,1),Visibility=Visibility.Collapsed};
        slot.SetResourceReference(Border.BackgroundProperty,"Ribbon");slot.SetResourceReference(Border.BorderBrushProperty,"Line");Grid.SetRow(slot,1);
        box.GotKeyboardFocus+=delegate{frame.SetResourceReference(Border.BorderBrushProperty,"Accent");};
        box.LostKeyboardFocus+=delegate{sidebarSearchComposing="";frame.SetResourceReference(Border.BorderBrushProperty,"ButtonLine");};
        System.Windows.Input.TextCompositionEventHandler trackComposition=delegate(object sender,System.Windows.Input.TextCompositionEventArgs e){
            sidebarSearchComposing=e.TextComposition==null?"":(e.TextComposition.CompositionText??"");
        };
        System.Windows.Input.TextCompositionManager.AddPreviewTextInputStartHandler(box,trackComposition);
        System.Windows.Input.TextCompositionManager.AddPreviewTextInputUpdateHandler(box,trackComposition);
        System.Windows.Input.TextCompositionManager.AddPreviewTextInputHandler(box,delegate{sidebarSearchComposing="";});
        box.TextChanged+=delegate{
            if(sidebarSearchSyncing||!ActiveSidebarSearchOpen())return;
            if(outlineFilesTab)SetFolderSearchQuery(box.Text);else SetOutlineSearchQuery(box.Text);
            UpdateSidebarSearchChrome();
        };
        box.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs args){
            bool koreanEscape=args.Key==System.Windows.Input.Key.ImeProcessed&&args.ImeProcessedKey==System.Windows.Input.Key.Escape&&FindEscapeKorean();
            if(args.Key==System.Windows.Input.Key.Escape||koreanEscape){args.Handled=true;CloseSidebarSearch();}
            else if(args.Key==System.Windows.Input.Key.Enter){args.Handled=true;SidebarSearchEnter();}
            else if(args.Key==System.Windows.Input.Key.Down){args.Handled=true;SidebarSearchFocusList();}
        };
        clear.Click+=delegate{box.Clear();box.Focus();};
        sidebarSearchBox=box;sidebarSearchHint=hint;sidebarSearchCount=count;sidebarSearchClear=clear;sidebarSearchFrame=frame;sidebarSearchSlot=slot;
        outlineHostGrid.Children.Add(slot);
    }
    void SyncSidebarSearchSlot(){
        if(sidebarSearchButton==null)return;
        bool files=outlineFilesTab;bool open=files?folderSearchOpen:outlineSearchOpen;
        Active(sidebarSearchButton,open);
        if(open)EnsureSidebarSearchSlot();
        if(sidebarSearchSlot!=null){
            sidebarSearchSlot.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            if(open){
                string query=files?folderSearchQuery:outlineSearchQuery;
                sidebarSearchSyncing=true;
                try{if(sidebarSearchBox.Text!=query)sidebarSearchBox.Text=query;}finally{sidebarSearchSyncing=false;}
                sidebarSearchHint.Text=T(files?"파일 이름 검색":"제목 검색");
                double size=Math.Max(12,Math.Min(14,fontSize));
                if(sidebarSearchBox.FontFamily.Source!=family){var searchFont=EditorFamily();sidebarSearchBox.FontFamily=searchFont;sidebarSearchHint.FontFamily=searchFont;sidebarSearchCount.FontFamily=searchFont;}
                sidebarSearchBox.FontSize=sidebarSearchHint.FontSize=sidebarSearchCount.FontSize=size;
                UpdateSidebarSearchChrome();
            }
        }
        RefreshOutlineSearchView();SyncFolderSearch();
    }
    void SetSidebarSearchStatus(bool files,string text){
        if(files)folderSearchStatus=text;else outlineSearchStatus=text;
        if(files==outlineFilesTab)UpdateSidebarSearchChrome();
    }
    void UpdateSidebarSearchChrome(){
        if(sidebarSearchBox==null)return;
        bool has=sidebarSearchBox.Text.Length>0;string status=outlineFilesTab?folderSearchStatus:outlineSearchStatus;
        sidebarSearchHint.Visibility=has?Visibility.Collapsed:Visibility.Visible;
        sidebarSearchCount.Text=status;sidebarSearchCount.Visibility=has&&status.Length>0?Visibility.Visible:Visibility.Collapsed;
        sidebarSearchClear.Visibility=has?Visibility.Visible:Visibility.Collapsed;
    }
    bool ActiveSidebarSearchOpen(){return outlineFilesTab?folderSearchOpen:outlineSearchOpen;}
    void FocusSidebarSearchBox(){
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{
            if(sidebarSearchBox==null||!ActiveSidebarSearchOpen())return;
            sidebarSearchBox.Focus();sidebarSearchBox.SelectAll();
        }));
    }
    void SetSidebarSearchOpen(bool open){
        if(outlineFilesTab){folderSearchOpen=open;if(!open)folderSearchQuery=String.Empty;}
        else{outlineSearchOpen=open;if(!open)outlineSearchQuery=String.Empty;}
        SyncSidebarSearchSlot();
        if(open)FocusSidebarSearchBox();
    }
    void ToggleSidebarSearch(){
        if(ActiveSidebarSearchOpen())CloseSidebarSearch();
        else RunAfterEditorComposition("sidebar search",delegate{if(!ActiveSidebarSearchOpen())SetSidebarSearchOpen(true);});
    }
    void CloseSidebarSearch(){
        bool files=outlineFilesTab;
        SetSidebarSearchOpen(false);
        if(files){if(folderTree!=null&&folderTree.IsVisible)folderTree.Focus();}
        else if(source!=null&&IsActive)source.Focus();
    }
    bool SidebarSearchOwnsEscape(){
        if(sidebarSearchBox!=null&&sidebarSearchSlot!=null&&sidebarSearchSlot.Visibility==Visibility.Visible&&sidebarSearchBox.IsKeyboardFocusWithin)return true;
        if(folderSearchList!=null&&folderSearchHost.Visibility==Visibility.Visible&&folderSearchList.IsKeyboardFocusWithin)return true;
        return outlineFilterTree!=null&&outlineFilterHost.Visibility==Visibility.Visible&&outlineFilterTree.IsKeyboardFocusWithin;
    }
    void FocusSidebarSearchList(ListBox list,UIElement host){
        if(list==null||host==null||host.Visibility!=Visibility.Visible||list.Items.Count==0)return;
        list.SelectedIndex=0;list.UpdateLayout();list.ScrollIntoView(list.Items[0]);list.UpdateLayout();
        var item=list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
        if(item!=null)item.Focus();else list.Focus();
    }
    void OpenSidebarSearch(){
        if(readingImmersion)return;
        if(outline.Visibility!=Visibility.Visible)SetOutlinePanel(true);
        if(ActiveSidebarSearchOpen())FocusSidebarSearchBox();else SetSidebarSearchOpen(true);
    }
    void SidebarSearchEnter(){
        if(outlineFilesTab)OpenFirstFolderSearchHit();else JumpFirstOutlineMatch();
    }
    void SidebarSearchFocusList(){
        if(outlineFilesTab)FocusFolderSearchList();else FocusOutlineFilterList();
    }
    TreeViewItem OutlineItem(string title,int level){
        var row=new StackPanel {Orientation=Orientation.Horizontal};var mark=new OutlineLevelMark {Level=Math.Max(1,Math.Min(6,level)),Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};mark.SetResourceReference(OutlineLevelMark.InkProperty,"Muted");row.Children.Add(mark);
        var label=new TextBlock {Text=title,VerticalAlignment=VerticalAlignment.Center};if(level==1)label.FontWeight=FontWeights.SemiBold;row.Children.Add(label);
        var item=new TreeViewItem {Header=row,ToolTip=title,IsExpanded=true,Padding=new Thickness(0),Style=OutlineHeadingRowStyle()};System.Windows.Automation.AutomationProperties.SetName(item,"H"+level+" "+title);return item;
    }
    Style OutlineRowStyle(){if(outlineRowStyle==null)outlineRowStyle=CreateOutlineRowStyle(false);return outlineRowStyle;}
    Style OutlineHeadingRowStyle(){if(outlineHeadingRowStyle==null)outlineHeadingRowStyle=CreateOutlineRowStyle(true);return outlineHeadingRowStyle;}
    static Style CreateOutlineRowStyle(bool outlineMode){
        string selectedTriggers=outlineMode
            ? @"<MultiTrigger><MultiTrigger.Conditions><Condition Property='IsSelected' Value='True'/><Condition Property='IsKeyboardFocusWithin' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Row' Property='Background' Value='{DynamicResource ActiveFill}'/></MultiTrigger>
  <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsSelected' Value='True'/><Condition Property='IsKeyboardFocusWithin' Value='True'/><Condition SourceName='Row' Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Row' Property='Background' Value='{DynamicResource ActiveHover}'/></MultiTrigger>"
            : @"<Trigger Property='IsSelected' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>
  <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsSelected' Value='True'/><Condition SourceName='Row' Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Row' Property='Background' Value='{DynamicResource ActiveHover}'/></MultiTrigger>";
        string rowBody=outlineMode
            ? @"<Border x:Name='Row' Grid.Column='1' Margin='0,2' Padding='9,3,4,3' CornerRadius='4' Background='{TemplateBinding Background}'><Grid><Border x:Name='CurrentBar' Width='3' CornerRadius='1.5' HorizontalAlignment='Left' Margin='-9,1,0,1' Background='{DynamicResource Accent}' Visibility='Collapsed'/><ContentPresenter x:Name='PART_Header' ContentSource='Header' HorizontalAlignment='Stretch' VerticalAlignment='Center'/></Grid></Border>"
            : @"<Border x:Name='Row' Grid.Column='1' Margin='0,2' Padding='4,3' CornerRadius='4' Background='{TemplateBinding Background}'><ContentPresenter x:Name='PART_Header' ContentSource='Header' HorizontalAlignment='Stretch' VerticalAlignment='Center'/></Border>";
        string xaml=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='TreeViewItem'>
 <Grid>
  <Grid.ColumnDefinitions><ColumnDefinition Width='10'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
  <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
  <ToggleButton x:Name='Expander' Width='10' Height='16' ClickMode='Press' Focusable='False' HorizontalAlignment='Left' VerticalAlignment='Center' IsChecked='{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
   <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
    <Border Background='Transparent'><Path x:Name='Chevron' Data='M 3,4 L 7,8 L 3,12' Stroke='{DynamicResource Muted}' StrokeThickness='1.2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' HorizontalAlignment='Center' VerticalAlignment='Center' RenderTransformOrigin='0.5,0.5'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='Chevron' Property='RenderTransform'><Setter.Value><RotateTransform Angle='90'/></Setter.Value></Setter></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></ToggleButton.Template>
  </ToggleButton>
  " + rowBody + @"
  <ItemsPresenter x:Name='ItemsHost' Grid.Row='1' Grid.Column='1'/>
 </Grid>
 <ControlTemplate.Triggers>
  <Trigger Property='HasItems' Value='False'><Setter TargetName='Expander' Property='Visibility' Value='Hidden'/></Trigger>
  <Trigger Property='IsExpanded' Value='False'><Setter TargetName='ItemsHost' Property='Visibility' Value='Collapsed'/></Trigger>
  <Trigger SourceName='Row' Property='IsMouseOver' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
  " + selectedTriggers + @"
 </ControlTemplate.Triggers>
</ControlTemplate>";
        var template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        if(outlineMode){
            var barTrigger=new Trigger {Property=OutlineHighlight.IsCurrentProperty,Value=true};
            barTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Visible,"CurrentBar"));
            template.Triggers.Add(barTrigger);
        }
        var style=new Style(typeof(TreeViewItem));style.Setters.Add(new Setter(Control.TemplateProperty,template));
        style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
        style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Ink")));
        style.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.Normal));
        var current=new Trigger {Property=OutlineHighlight.IsCurrentProperty,Value=true};
        current.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("OutlineCurrent")));
        if(outlineMode){
            current.Setters.Add(new Setter(Control.FontWeightProperty,FontWeights.SemiBold));
        }
        style.Triggers.Add(current);
        return style;
    }
    void RefreshOutline(){
        bool pending=CancelSmallOutlineRefresh();
        if(pending&&(outline.Visibility!=Visibility.Visible||outlineFilesTab))ResumeDeferredToc();
        RefreshOutlineCore();
    }
    void RefreshOutlineCore(){
        SyncOutlineDocumentHook();HookOutlineCaret();
        if(outline.Visibility!=Visibility.Visible||outlineFilesTab)return;
        SyncOutlineTabFont();sourceOutlineDirty=false;if(outline.FontFamily.Source!=family)outline.FontFamily=EditorFamily();if(PlainText){CancelSourceOutline();ClearOutlineItems();return;}
        double size=FolderTree.RowFontSize(fontSize);
        if(outline.FontSize!=size)outline.FontSize=size;
        var document=source.Document;outlineStateDocument=document;
        CancelOutlineDrag();
        if(displayedOutlineDocument==document&&outlinePublishedDocument==document&&ReferenceEquals(displayedOutlineVersion,document.Version)){
            if(HasPendingLargeOutlineBuild())CancelSourceOutlineBuild();
            outlinePublishedGeneration=outlineStructuralGeneration;
            if(outlineSearchOpen)RefreshOutlineSearchView();
            if(!TocHeadingsCurrent())PublishOutlineHeadings(publishedOutlineModel,document,displayedOutlineVersion);
            else if(LivePreviewAttached&&livePreview.TocSeen&&!ReferenceEquals(livePreview.Toc,tocData))livePreview.Update(LiveSettings());
            UpdateOutlineCurrentNow();
            return;
        }
        if(RestoreTabOutline(document)||RefreshLargeSourceOutline())return;
        RefreshSmallSourceOutline();
    }
    object outlineStateDocument;
    bool outlineTabForcedByTextMode;
    void ForceFilesTabForText(){
        if(outlineTabButton!=null&&outlineTabButton.Visibility!=Visibility.Collapsed){outlineTabButton.Visibility=Visibility.Collapsed;if(filesTabButton!=null){Grid.SetColumn(filesTabButton,0);Grid.SetColumnSpan(filesTabButton,2);}}
        if(outlineFilesTab)return;
        outlineTabForcedByTextMode=true;
        if(outlinePanelOpen)ShowOutlineTab(true);
        else{outlineFilesTab=true;UpdateOutlineTabChrome();}
    }
    void RestoreOutlineTabForMarkdown(){
        if(outlineTabButton!=null&&outlineTabButton.Visibility==Visibility.Collapsed){outlineTabButton.Visibility=Visibility.Visible;if(filesTabButton!=null){Grid.SetColumnSpan(filesTabButton,1);Grid.SetColumn(filesTabButton,1);}}
        if(!outlineTabForcedByTextMode)return;
        outlineTabForcedByTextMode=false;
        if(!outlineFilesTab)return;
        if(outlinePanelOpen)ShowOutlineTab(false);
        else{outlineFilesTab=false;UpdateOutlineTabChrome();}
    }
    void UpdateOutlineMode(){
        if(outlineButton==null)return;
        if(PlainText){
            ForceFilesTabForText();
            CancelSourceOutline();
            if(outline.HasItems||outline.ItemsSource!=null)ClearOutlineItems();
        }else RestoreOutlineTabForMarkdown();
        if(outlineMenuToggle!=null){outlineMenuToggle.IsEnabled=true;outlineMenuToggle.IsChecked=outline.Visibility==Visibility.Visible;}
        SyncOutlineButtonLabel();
        outlineButton.ToolTip=OutlineToggleTip();
        outlineButton.IsEnabled=true;
        Active(outlineButton,outline.Visibility==Visibility.Visible);
    }
    static IEnumerable<Paragraph> EnumerateParagraphs(BlockCollection blocks){foreach(Block block in blocks){var paragraph=block as Paragraph;if(paragraph!=null)yield return paragraph;else if(block is Section){foreach(var child in EnumerateParagraphs(((Section)block).Blocks))yield return child;}else if(block is System.Windows.Documents.List){foreach(ListItem item in ((System.Windows.Documents.List)block).ListItems)foreach(var child in EnumerateParagraphs(item.Blocks))yield return child;}else if(block is System.Windows.Documents.Table){foreach(TableRowGroup group in ((System.Windows.Documents.Table)block).RowGroups)foreach(TableRow row in group.Rows)foreach(TableCell cell in row.Cells)foreach(var child in EnumerateParagraphs(cell.Blocks))yield return child;}}}
    static BlockCollection ParentBlocks(Block block){var parent=block.Parent;if(parent is FlowDocument)return ((FlowDocument)parent).Blocks;if(parent is Section)return ((Section)parent).Blocks;if(parent is ListItem)return ((ListItem)parent).Blocks;if(parent is TableCell)return ((TableCell)parent).Blocks;return null;}
    void SetHeading(int level){LiveHeading(level);}
    void ClearTextColor(){LiveColor(null);}

    string EditToggleTip(){return T(editing?"수정 모드 끄기: 읽기 모드로 전환합니다. (Ctrl+E)":"수정 모드 켜기: 본문을 편집할 수 있습니다. (Ctrl+E)");}
    string SourceToggleTip(){return T(preview.IsChecked==true?"원문 보기 끄기: 서식 기호를 숨깁니다.":"원문 보기 켜기: 서식 기호(#, ** 등)를 표시합니다.");}
    string OutlineToggleTip(){string shortcut=FunctionKeyText("outline");bool open=outline.Visibility==Visibility.Visible;return T(PlainText?(open?"파일 목록 닫기: 파일 목록을 숨깁니다.":"파일 목록 열기: 파일 목록을 표시합니다."):(open?"목차 닫기: 제목 목록을 숨깁니다.":"목차 열기: 제목 목록을 표시합니다."))+(shortcut.Length==0?"":" ("+shortcut+")");}
    void SyncOutlineButtonLabel(){
        if(outlineButtonLabel==null)return;
        string key=PlainText?"파일":"목차";
        string original;
        if(!originalLabels.TryGetValue(outlineButtonLabel,out original)||original!=key){
            if(original!=null)originalLabels.Remove(outlineButtonLabel);
            originalLabels.Add(outlineButtonLabel,key);
        }
        string text=T(key);if(outlineButtonLabel.Text!=text){outlineButtonLabel.Text=text;SyncViewButtonWidths();}
    }
    string TextToggleTip(){return T(PlainText?"TXT 모드 끄기: .md 파일 형식으로 전환합니다.":"TXT 모드 켜기: .txt 파일 형식으로 전환합니다.");}
    bool stateTooltipsReady;
    void SetupStateTooltips(){
        if(stateTooltipsReady)return;stateTooltipsReady=true;
        editButton.ToolTipOpening+=delegate{editButton.ToolTip=EditToggleTip();};
        preview.ToolTipOpening+=delegate{preview.ToolTip=SourceToggleTip();};
        if(outlineButton!=null)outlineButton.ToolTipOpening+=delegate{outlineButton.ToolTip=OutlineToggleTip();};
        preview.IsVisibleChanged+=delegate{SyncViewButtonWidths();};
    }
    bool viewWidthSyncQueued=true;
    bool? compactPreview,compactOutline;
    void SyncViewButtonWidths(){
        viewWidthSyncQueued=true;
        if(ribbonOverflow!=null)ScheduleToolbarOverflow();
    }
    void ApplyViewButtonWidths(){
        double top=topBarHost==null?0:topBarHost.ActualWidth;
        double ribbon=ribbonHost.Visibility==Visibility.Visible?ribbonHost.ActualWidth:top;
        bool smallPreview=ribbon<Ui.CompactToggleHostWidth,smallOutline=top<Ui.CompactToggleHostWidth;
        if(!viewWidthSyncQueued&&compactPreview==smallPreview&&compactOutline==smallOutline)return;
        viewWidthSyncQueued=false;
        if(compactPreview!=smallPreview){Ui.CompactToggleLabel(preview,smallPreview);compactPreview=smallPreview;}
        if(compactOutline!=smallOutline){Ui.CompactToggleLabel(outlineButton,smallOutline);compactOutline=smallOutline;}
        if(!smallPreview&&!smallOutline&&!quickTextCompact&&quickText!=null&&outlineButton!=null){
            Control[] buttons={preview,outlineButton,quickText};
            double widest=0;
            foreach(var b in buttons){b.ClearValue(FrameworkElement.MinWidthProperty);b.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));widest=Math.Max(widest,b.DesiredSize.Width);}
            widest=Math.Ceiling(widest);
            foreach(var b in buttons)b.MinWidth=widest;
        }
        ribbonPreviewHost.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        if(outlineButton!=null)outlineButton.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
    }
    public sealed class OutlineLevelMark : FrameworkElement {
        internal static readonly DependencyProperty LevelProperty=DependencyProperty.Register("Level",typeof(int),typeof(OutlineLevelMark),new FrameworkPropertyMetadata(0,FrameworkPropertyMetadataOptions.AffectsMeasure|FrameworkPropertyMetadataOptions.AffectsRender));
        internal static readonly DependencyProperty InkProperty=DependencyProperty.Register("Ink",typeof(Brush),typeof(OutlineLevelMark),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
        const double Pitch=4.0,BarWidth=2.5,BarHeight=10.0,BoxHeight=12.0,SlantDegrees=18.0;
        internal int Level {get{return (int)GetValue(LevelProperty);}set{SetValue(LevelProperty,value);}}
        internal Brush Ink {get{return (Brush)GetValue(InkProperty);}set{SetValue(InkProperty,value);}}
        static double Lean(){return BarHeight*Math.Tan(SlantDegrees*Math.PI/180.0);}
        protected override Size MeasureOverride(Size availableSize){
            int level=Math.Max(0,Math.Min(6,Level));
            return new Size(level<=0?0:level*Pitch+Lean(),BoxHeight);
        }
        protected override void OnRender(DrawingContext drawingContext){
            int level=Math.Max(0,Math.Min(6,Level));Brush ink=Ink;if(level<=0||ink==null)return;
            drawingContext.PushOpacity(0.5);drawingContext.DrawGeometry(ink,null,LevelGeometry(level));drawingContext.Pop();
        }
        static readonly StreamGeometry[] levelGeometries=new StreamGeometry[7];
        static StreamGeometry LevelGeometry(int level){
            StreamGeometry geometry=levelGeometries[level];if(geometry!=null)return geometry;
            double lean=Lean(),top=(BoxHeight-BarHeight)/2.0,bottom=top+BarHeight;
            geometry=new StreamGeometry();
            using(StreamGeometryContext context=geometry.Open()){
                for(int i=0;i<level;i++){double x=i*Pitch;context.BeginFigure(new Point(x,bottom),true,true);context.LineTo(new Point(x+BarWidth,bottom),true,false);context.LineTo(new Point(x+BarWidth+lean,top),true,false);context.LineTo(new Point(x+lean,top),true,false);}
            }
            geometry.Freeze();levelGeometries[level]=geometry;return geometry;
        }
    }
}
}
