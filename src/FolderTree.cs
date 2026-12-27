using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
namespace MDNote {
public partial class MainWindow {
    Border folderPanel;
    TreeView folderTree;
    TextBlock folderName;
    Button folderNewButton;
    MenuItem folderNewMenu,folderRevealMenu,folderCopyMenu;
    const string FolderNewDocumentText="새 문서 만들기";
    string folderRootPath="",folderFollowPath,folderMenuPath,folderMenuCreateDir,folderCreatedOpenPath;
    bool folderManual,folderCreatingFile;
    int folderGeneration,folderFollowGeneration,folderRootRequest,pendingFolderPick;
    HashSet<string> folderExpandOnLoad;
    FontFamily folderItemFont;
    Style folderNodeStyle;
    HierarchicalDataTemplate folderNodeTemplate;
    FolderTreeEntry selectedFolderEntry;
    Action<FolderTreeEntry> openFolderNode;
    void EnsureFolderTabContent(){
        if(folderPanel!=null)return;
        var panel=new DockPanel {LastChildFill=true};
        var nameRow=new Grid {Height=28,Margin=new Thickness(6,4,6,2)};
        nameRow.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        nameRow.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        nameRow.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        var folderGlyph=FolderTree.Icon(FolderTreeIcon.Folder);folderGlyph.Margin=new Thickness(0,0,5,0);folderGlyph.VerticalAlignment=VerticalAlignment.Center;nameRow.Children.Add(folderGlyph);
        folderName=new FileSystemLabel {FontSize=FolderTree.RowFontSize(fontSize),TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,4,0)};
        folderName.SetResourceReference(TextBlock.ForegroundProperty,"Muted");Grid.SetColumn(folderName,1);nameRow.Children.Add(folderName);
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(buttons,2);nameRow.Children.Add(buttons);
        folderNewButton=FolderIconButton(FolderTreeIcon.NewFile,FolderNewDocumentText,delegate{CreateNewFileInFolder(folderRootPath);});
        folderNewButton.IsEnabled=false;buttons.Children.Add(folderNewButton);
        buttons.Children.Add(FolderIconButton(FolderTreeIcon.Refresh,"새로 고침",delegate{RefreshFolderTab();}));
        buttons.Children.Add(FolderIconButton(FolderTreeIcon.Folder,"다른 폴더 열기",delegate{RunAfterModalComposition(OpenFolderPicker);}));
        DockPanel.SetDock(nameRow,Dock.Top);panel.Children.Add(nameRow);
        folderTree=new TreeView {BorderThickness=new Thickness(0),Padding=new Thickness(5,2,5,7)};
        folderTree.SetResourceReference(Control.BackgroundProperty,"Ribbon");folderTree.SetResourceReference(Control.ForegroundProperty,"Ink");
        VirtualizingStackPanel.SetIsVirtualizing(folderTree,true);
        VirtualizingStackPanel.SetVirtualizationMode(folderTree,VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(folderTree,ScrollUnit.Pixel);
        ScrollViewer.SetCanContentScroll(folderTree,true);
        folderNodeStyle=new Style(typeof(TreeViewItem),OutlineRowStyle());
        folderNodeStyle.Setters.Add(new Setter(FrameworkElement.TagProperty,new Binding()));
        folderNodeStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding("PathText")));
        folderNodeStyle.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty,new Binding("EntryName")));
        folderNodeStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));
        folderNodeStyle.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty,new Binding("Expanded"){Mode=BindingMode.TwoWay}));
        folderNodeStyle.Setters.Add(new Setter(TreeViewItem.IsSelectedProperty,new Binding("Selected"){Mode=BindingMode.TwoWay}));
        folderNodeStyle.Setters.Add(new Setter(UIElement.FocusableProperty,new Binding("Interactive")));
        folderNodeStyle.Setters.Add(new Setter(UIElement.IsHitTestVisibleProperty,new Binding("Interactive")));
        folderNodeStyle.Setters.Add(new Setter(VirtualizingPanel.IsVirtualizingProperty,true));
        folderNodeStyle.Setters.Add(new Setter(VirtualizingPanel.VirtualizationModeProperty,VirtualizationMode.Recycling));
        folderNodeTemplate=new HierarchicalDataTemplate(typeof(FolderTreeEntry)){
            ItemsSource=new Binding("Children"),VisualTree=new FrameworkElementFactory(typeof(FolderHeader))
        };
        folderTree.ItemTemplate=folderNodeTemplate;
        folderTree.ItemContainerStyle=folderNodeStyle;
        openFolderNode=OpenFolderNode;
        folderTree.SelectedItemChanged+=delegate(object sender,RoutedPropertyChangedEventArgs<object> args){
            if(args.NewValue!=null)SetSelectedFolderEntry(FolderTreeEntry.FromRow(args.NewValue));
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(folderTree,ScrollBarVisibility.Disabled);
        folderTree.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){FolderTreeClicked(args);};
        folderTree.PreviewKeyDown+=delegate(object sender,KeyEventArgs args){FolderTreeKey(args);};
        folderTree.ContextMenuOpening+=delegate(object sender,ContextMenuEventArgs args){FolderTreeMenuOpening(args);};
        var menu=new ContextMenu();
        folderNewMenu=new MenuItem {Header=T(FolderNewDocumentText)};folderNewMenu.Click+=delegate{CreateNewFileInFolder(folderMenuCreateDir);};menu.Items.Add(folderNewMenu);
        folderRevealMenu=new MenuItem {Header=T("탐색기에서 보기")};folderRevealMenu.Click+=delegate{FolderTreeReveal(folderMenuPath);};menu.Items.Add(folderRevealMenu);
        folderCopyMenu=new MenuItem {Header=T("경로 복사")};folderCopyMenu.Click+=delegate{FolderTreeCopyPath(folderMenuPath);};menu.Items.Add(folderCopyMenu);
        menu.Opened+=delegate{folderNewMenu.Header=T(FolderNewDocumentText);folderRevealMenu.Header=T("탐색기에서 보기");folderCopyMenu.Header=T("경로 복사");};
        folderTree.ContextMenu=menu;
        panel.Children.Add(folderTree);
        folderPanel=new Border {Child=panel,Visibility=Visibility.Collapsed};
        folderPanel.SetResourceReference(Border.BackgroundProperty,"Ribbon");
        outlineBody.Children.Add(folderPanel);
    }
    Grid folderSearchHost;
    ListBox folderSearchList;
    TextBlock folderSearchEmpty,folderSearchNoticeText;
    Border folderSearchNotice;
    Button folderSearchMoreButton;
    MenuItem folderSearchRevealMenu,folderSearchCopyMenu;
    FolderSearchHit folderSearchMenuHit;
    System.Windows.Threading.DispatcherTimer folderSearchTimer;
    CancellationTokenSource folderSearchCancellation;
    FolderSearchResult folderSearchResult;
    bool folderSearchRunning,folderSearchCacheUsed;
    int folderSearchGeneration,folderSearchResultStep=FolderTree.FolderSearchResultStep,folderSearchVisitStep=FolderTree.FolderSearchVisitStep,folderSearchResultLimit=FolderTree.FolderSearchResultStep,folderSearchVisitLimit=FolderTree.FolderSearchVisitStep;
    const string FolderSearchMoreText="더보기";
    bool FolderSearchWanted(){return !readingImmersion&&outlinePanelOpen&&outline.Visibility==Visibility.Visible&&outlineFilesTab&&folderSearchOpen&&folderSearchQuery.Length>0;}
    FolderSearchResult CurrentFolderSearchResult(){
        var result=folderSearchResult;
        return result!=null&&result.Query==folderSearchQuery&&SameFolderPath(result.Root,folderRootPath)?result:null;
    }
    bool IsCurrentFolderSearchRow(object item){
        var hit=item as FolderSearchHit;var result=CurrentFolderSearchResult();
        return hit!=null&&result!=null&&FolderSearchWanted()&&result.Hits.Contains(hit);
    }
    void CloseFolderSearchMenu(){
        folderSearchMenuHit=null;
        if(folderSearchList!=null&&folderSearchList.ContextMenu!=null)folderSearchList.ContextMenu.IsOpen=false;
    }
    void RefreshFolderSearchAfterNewFile(string fullPath){
        if(String.IsNullOrEmpty(fullPath)||!FolderTree.IsShownFile(System.IO.Path.GetFileName(fullPath)))return;
        bool alreadyIndexed;
        FolderTree.InvalidateSearchCacheForNewFile(fullPath,out alreadyIndexed);
        if(alreadyIndexed||Application.Current==null)return;
        foreach(Window candidate in Application.Current.Windows){
            var editor=candidate as MainWindow;
            if(editor!=null)editor.RestartFolderSearchForNewFile(fullPath);
        }
    }
    void RestartFolderSearchForNewFile(string fullPath){
        if(fileOpenClosed||!FolderSearchWanted()||!FolderTree.PathUnderFolder(fullPath,folderRootPath))return;
        CancelFolderSearchRun();StartFolderSearch();
    }
    void ResetFolderSearchLimits(){folderSearchResultLimit=folderSearchResultStep;folderSearchVisitLimit=folderSearchVisitStep;}
    void CancelFolderSearchRun(){
        folderSearchGeneration++;folderSearchRunning=false;
        if(folderSearchTimer!=null)folderSearchTimer.Stop();
        var cancellation=folderSearchCancellation;folderSearchCancellation=null;
        if(cancellation!=null)cancellation.Cancel();
    }
    void ClearFolderSearchResult(bool keepRows=false){
        folderSearchResult=null;CloseFolderSearchMenu();
        if(keepRows)return;
        if(folderSearchList!=null)folderSearchList.ItemsSource=null;
        UpdateFolderSearchView();
    }
    void InvalidateFolderSearch(){
        bool active=folderSearchCacheUsed||folderSearchResult!=null||folderSearchRunning||folderSearchTimer!=null&&folderSearchTimer.IsEnabled;
        ResetFolderSearch(active);
    }
    void ResetFolderSearch(bool clearCache){
        folderSearchCacheUsed=false;
        CancelFolderSearchRun();ResetFolderSearchLimits();ClearFolderSearchResult();
        if(clearCache)FolderTree.ClearSearchCache();
    }
    void SetFolderSearchQuery(string query){
        query=query??String.Empty;
        if(folderSearchQuery!=query){folderSearchQuery=query;ClearFolderSearchResult(keepRows:true);}
        CancelFolderSearchRun();ResetFolderSearchLimits();
        SyncFolderSearch();
    }
    void SyncFolderSearch(){
        if(!FolderSearchWanted()){InvalidateFolderSearch();return;}
        EnsureFolderSearchHost();
        UpdateFolderSearchView();
        if(CurrentFolderSearchResult()==null&&!folderSearchRunning&&!String.IsNullOrEmpty(folderRootPath)&&(folderSearchTimer==null||!folderSearchTimer.IsEnabled))ScheduleFolderSearch();
    }
    void ScheduleFolderSearch(){
        if(folderSearchTimer==null){
            folderSearchTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(180)};
            folderSearchTimer.Tick+=delegate{folderSearchTimer.Stop();StartFolderSearch();};
        }
        folderSearchTimer.Stop();folderSearchTimer.Start();
    }
    void StartFolderSearch(){
        string root=folderRootPath,query=folderSearchQuery;
        if(fileOpenClosed||String.IsNullOrEmpty(root)||query.Length==0||!FolderSearchWanted())return;
        var previous=folderSearchCancellation;if(previous!=null)previous.Cancel();
        var cancellation=new CancellationTokenSource();folderSearchCancellation=cancellation;
        int generation=++folderSearchGeneration;
        folderSearchRunning=true;folderSearchCacheUsed=true;UpdateFolderSearchView();
        RunFolderSearch(generation,cancellation,root,query,folderSearchResultLimit,folderSearchVisitLimit);
    }
    async void RunFolderSearch(int generation,CancellationTokenSource cancellation,string root,string query,int resultLimit,int visitLimit){
        FolderSearchResult result=null;
        try{result=await FolderTree.SearchAsync(root,query,resultLimit,visitLimit,FolderTree.FolderSearchMaxDepth,cancellation.Token);}
        catch(OperationCanceledException){}
        catch(Exception){result=new FolderSearchResult {Root=root,Query=query,ResultLimit=resultLimit,VisitLimit=visitLimit,Incomplete=true};}
        finally{if(folderSearchCancellation==cancellation)folderSearchCancellation=null;cancellation.Dispose();}
        if(result==null||result.Canceled||generation!=folderSearchGeneration||fileOpenClosed)return;
        if(!FolderSearchWanted()){folderSearchRunning=false;return;}
        ApplyFolderRowsSafely(root,delegate{ApplyFolderSearchResult(result);});
    }
    void ApplyFolderSearchResult(FolderSearchResult result){
        EnsureFolderSearchHost();
        folderSearchRunning=false;folderSearchResult=result;CloseFolderSearchMenu();
        string rootName=FolderTree.DisplayName(result.Root);
        foreach(var hit in result.Hits){
            hit.Subtitle=hit.Folder.Length==0?rootName:hit.Folder;hit.Query=result.Query;
            hit.Icon=FolderTree.IconGeometry(FolderTree.IsMarkdown(hit.Name)?FolderTreeIcon.Markdown:FolderTreeIcon.Text);
        }
        bool hadFocus=folderSearchList.IsKeyboardFocusWithin;
        folderSearchList.ItemsSource=result.Hits;
        UpdateFolderSearchView();
        if(hadFocus){
            if(result.Hits.Count>0)FocusSidebarSearchList(folderSearchList,folderSearchHost);
            else FocusSidebarSearchBox();
        }
    }
    void FolderSearchMore(){
        if(CurrentFolderSearchResult()==null||folderSearchRunning)return;
        folderSearchResultLimit=Math.Min(folderSearchResultLimit+folderSearchResultStep,FolderTree.FolderSearchResultCeiling);
        folderSearchVisitLimit=Math.Min(folderSearchVisitLimit+folderSearchVisitStep,FolderTree.FolderSearchVisitCeiling);
        if(folderSearchTimer!=null)folderSearchTimer.Stop();
        StartFolderSearch();
    }
    void UpdateFolderSearchView(){
        bool wanted=FolderSearchWanted();
        if(folderPanel!=null)folderPanel.IsEnabled=!wanted||folderSearchHost==null;
        if(folderSearchHost==null){SetSidebarSearchStatus(true,String.Empty);return;}
        folderSearchHost.Visibility=wanted?Visibility.Visible:Visibility.Collapsed;
        var result=wanted?CurrentFolderSearchResult():null;
        if(wanted){
            if(folderSearchList.FontFamily.Source!=family)folderSearchList.FontFamily=new FontFamily(family);
            folderSearchList.FontSize=FolderTree.RowFontSize(fontSize);
        }
        folderSearchEmpty.Visibility=result!=null&&result.Hits.Count==0&&!result.Incomplete?Visibility.Visible:Visibility.Collapsed;
        string notice=null;bool more=false;
        if(result!=null){
            if(result.ResultCapped){notice=String.Format(T("상위 {0}개 결과만 표시 중"),result.Hits.Count);more=result.ResultLimit<FolderTree.FolderSearchResultCeiling;}
            else if(result.VisitCapped){notice=T("검색 범위 상한에 도달해 일부 결과만 표시 중");more=result.VisitLimit<FolderTree.FolderSearchVisitCeiling;}
            else if(result.DepthLimited||result.Incomplete)notice=T("검색 범위 상한에 도달해 일부 결과만 표시 중");
        }
        folderSearchNotice.Visibility=notice==null?Visibility.Collapsed:Visibility.Visible;
        if(notice!=null){folderSearchNoticeText.Text=notice;folderSearchMoreButton.Visibility=more?Visibility.Visible:Visibility.Collapsed;folderSearchMoreButton.IsEnabled=!folderSearchRunning;}
        SetSidebarSearchStatus(true,result==null?String.Empty:String.Format(T("{0}건"),result.Hits.Count));
    }
    void EnsureFolderSearchHost(){
        if(folderSearchHost!=null)return;
        var list=new ListBox {BorderThickness=new Thickness(0),Padding=new Thickness(5,4,5,4),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        list.SetResourceReference(Control.BackgroundProperty,"Ribbon");list.SetResourceReference(Control.ForegroundProperty,"Ink");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        VirtualizingStackPanel.SetIsVirtualizing(list,true);VirtualizingStackPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(list,true);
        list.ItemTemplate=FolderSearchItemTemplate();list.ItemContainerStyle=FolderSearchItemStyle();
        list.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){
            if(args.ChangedButton!=System.Windows.Input.MouseButton.Left)return;
            var item=FolderSearchRowUnder(args.OriginalSource as DependencyObject);
            var hit=item==null?null:item.DataContext as FolderSearchHit;
            if(hit==null)return;
            args.Handled=true;
            if(!IsCurrentFolderSearchRow(hit)||args.ClickCount>1)return;
            item.IsSelected=true;LoadFile(hit.FullPath);
        };
        list.PreviewMouseRightButtonDown+=delegate(object sender,MouseButtonEventArgs args){
            var item=FolderSearchRowUnder(args.OriginalSource as DependencyObject);
            if(item==null)return;
            if(IsCurrentFolderSearchRow(item.DataContext))item.IsSelected=true;
            else args.Handled=true;
        };
        list.PreviewKeyDown+=delegate(object sender,KeyEventArgs args){
            if(args.Key==Key.Escape){args.Handled=true;CloseSidebarSearch();return;}
            var hit=list.SelectedItem as FolderSearchHit;
            if(args.Key==Key.Enter&&hit!=null){args.Handled=true;if(IsCurrentFolderSearchRow(hit))LoadFile(hit.FullPath);}
            else if(args.Key==Key.Up&&list.SelectedIndex<=0){args.Handled=true;FocusSidebarSearchBox();}
        };
        var menu=new ContextMenu();
        folderSearchRevealMenu=new MenuItem {Header=T("탐색기에서 보기")};folderSearchRevealMenu.Click+=delegate{if(IsCurrentFolderSearchRow(folderSearchMenuHit))FolderTreeReveal(folderSearchMenuHit.FullPath);};menu.Items.Add(folderSearchRevealMenu);
        folderSearchCopyMenu=new MenuItem {Header=T("경로 복사")};folderSearchCopyMenu.Click+=delegate{if(IsCurrentFolderSearchRow(folderSearchMenuHit))FolderTreeCopyPath(folderSearchMenuHit.FullPath);};menu.Items.Add(folderSearchCopyMenu);
        menu.Opened+=delegate{folderSearchRevealMenu.Header=T("탐색기에서 보기");folderSearchCopyMenu.Header=T("경로 복사");};
        list.ContextMenu=menu;
        list.ContextMenuOpening+=delegate(object sender,ContextMenuEventArgs args){
            var item=FolderSearchRowUnder(args.OriginalSource as DependencyObject);
            if(item==null&&args.CursorLeft==-1&&args.CursorTop==-1&&list.SelectedItem!=null)item=list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListBoxItem;
            var hit=item==null?null:item.DataContext as FolderSearchHit;
            folderSearchMenuHit=null;
            if(!IsCurrentFolderSearchRow(hit)){args.Handled=true;return;}
            folderSearchMenuHit=hit;ApplyMenuSkin(menu);menu.FontFamily=FontFamily;
        };
        folderSearchEmpty=new TextBlock {Text=T("일치하는 항목이 없습니다"),TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Margin=new Thickness(12,16,12,0),VerticalAlignment=VerticalAlignment.Top,Visibility=Visibility.Collapsed,IsHitTestVisible=false};
        folderSearchEmpty.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        folderSearchNoticeText=new FileSystemLabel {FontSize=12,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};folderSearchNoticeText.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        folderSearchMoreButton=new Button {Content=T(FolderSearchMoreText),Margin=new Thickness(8,0,0,0),MinHeight=22,Template=FolderTree.TextButtonTemplate(),Visibility=Visibility.Collapsed};
        folderSearchMoreButton.SetResourceReference(Control.ForegroundProperty,"Ink");folderSearchMoreButton.Click+=delegate{FolderSearchMore();};
        System.Windows.Automation.AutomationProperties.SetName(folderSearchMoreButton,T(FolderSearchMoreText));
        var noticeRow=new DockPanel {LastChildFill=true};DockPanel.SetDock(folderSearchMoreButton,Dock.Right);noticeRow.Children.Add(folderSearchMoreButton);noticeRow.Children.Add(folderSearchNoticeText);
        folderSearchNotice=new Border {Child=noticeRow,Padding=new Thickness(8,6,8,6),BorderThickness=new Thickness(0,1,0,0),Visibility=Visibility.Collapsed};
        folderSearchNotice.SetResourceReference(Border.BackgroundProperty,"Ribbon");folderSearchNotice.SetResourceReference(Border.BorderBrushProperty,"Line");Grid.SetRow(folderSearchNotice,1);
        var host=new Grid {Visibility=Visibility.Collapsed};host.SetResourceReference(Panel.BackgroundProperty,"Ribbon");
        host.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});host.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
        host.Children.Add(list);host.Children.Add(folderSearchEmpty);host.Children.Add(folderSearchNotice);
        folderSearchList=list;folderSearchHost=host;outlineBody.Children.Add(host);
        Closed+=delegate{CancelFolderSearchRun();FolderTree.ClearSearchCache();};
    }
    static DataTemplate folderSearchItemTemplate;
    static DataTemplate FolderSearchItemTemplate(){
        if(folderSearchItemTemplate!=null)return folderSearchItemTemplate;
        var template=new DataTemplate(typeof(FolderSearchHit));
        var row=new FrameworkElementFactory(typeof(DockPanel));row.SetBinding(FrameworkElement.ToolTipProperty,new Binding("FullPath"));
        var canvas=new FrameworkElementFactory(typeof(Canvas));canvas.SetValue(FrameworkElement.WidthProperty,14.0);canvas.SetValue(FrameworkElement.HeightProperty,14.0);canvas.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,7,0));canvas.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);canvas.SetValue(DockPanel.DockProperty,Dock.Left);
        var shape=new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));shape.SetBinding(System.Windows.Shapes.Path.DataProperty,new Binding("Icon"));shape.SetValue(Shape.StrokeThicknessProperty,1.1);shape.SetValue(Shape.StrokeStartLineCapProperty,PenLineCap.Round);shape.SetValue(Shape.StrokeEndLineCapProperty,PenLineCap.Round);shape.SetValue(Shape.StrokeLineJoinProperty,PenLineJoin.Round);shape.SetResourceReference(Shape.StrokeProperty,"Muted");
        canvas.AppendChild(shape);
        var stack=new FrameworkElementFactory(typeof(StackPanel));stack.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        var name=new FrameworkElementFactory(typeof(FileSystemLabel));name.SetBinding(SidebarHighlight.TextProperty,new Binding("Name"));name.SetBinding(SidebarHighlight.QueryProperty,new Binding("Query"));name.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);name.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        var subtitle=new FrameworkElementFactory(typeof(FileSystemLabel));subtitle.SetBinding(TextBlock.TextProperty,new Binding("Subtitle"));subtitle.SetValue(TextBlock.FontSizeProperty,12.0);subtitle.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);subtitle.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        stack.AppendChild(name);stack.AppendChild(subtitle);
        row.AppendChild(canvas);row.AppendChild(stack);template.VisualTree=row;
        folderSearchItemTemplate=template;return template;
    }
    static Style folderSearchItemStyle;
    static Style FolderSearchItemStyle(){
        if(folderSearchItemStyle==null){string xaml=@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'><Setter Property='Padding' Value='6,3'/><Setter Property='Margin' Value='0,1'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'><Border x:Name='Row' Background='Transparent' CornerRadius='4' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";folderSearchItemStyle=(Style)System.Windows.Markup.XamlReader.Parse(xaml);}
        return folderSearchItemStyle;
    }
    static ListBoxItem FolderSearchRowUnder(DependencyObject element){
        while(element!=null){
            var item=element as ListBoxItem;
            if(item!=null)return item;
            if(element is Visual){element=VisualTreeHelper.GetParent(element);continue;}
            element=LogicalTreeHelper.GetParent(element);
        }
        return null;
    }
    void OpenFirstFolderSearchHit(){
        var result=CurrentFolderSearchResult();
        if(result!=null&&result.Hits.Count>0)LoadFile(result.Hits[0].FullPath);
    }
    void FocusFolderSearchList(){
        if(folderSearchList==null||CurrentFolderSearchResult()==null)return;
        FocusSidebarSearchList(folderSearchList,folderSearchHost);
    }
    Button FolderIconButton(FolderTreeIcon kind,string tip,Action action){
        var button=new Button {Content=FolderTree.Icon(kind),Width=22,Height=22,MinWidth=22,MinHeight=22,Padding=new Thickness(0),Margin=new Thickness(2,0,0,0),ToolTip=T(tip)};
        button.Template=FolderTree.IconButtonTemplate();button.Click+=delegate{action();};
        System.Windows.Automation.AutomationProperties.SetName(button,T(tip));
        originalTips.Add(button,tip);originalNames.Add(button,tip);
        return button;
    }
    async void FolderTabPathChanged(){
        if(folderTree==null||!outlinePanelOpen||!outlineFilesTab||pendingFolderPick!=0)return;
        string current=path;
        if(Object.Equals(current,folderFollowPath))return;
        folderFollowPath=current;
        int generation=++folderFollowGeneration;
        if(folderManual||(folderCreatedOpenPath!=null&&(current.Length==0||String.Equals(current,folderCreatedOpenPath,StringComparison.OrdinalIgnoreCase)))){SelectOrRefreshFolderFile();return;}
        string reference=current;
        if(reference.Length==0)foreach(var state in documents){string candidate=state==activeDocument?path:state.Path;if(!String.IsNullOrEmpty(candidate)){reference=candidate;break;}}
        string root=await FolderTree.FolderFor(reference,recentFiles);
        if(fileOpenClosed||generation!=folderFollowGeneration||folderManual||!outlinePanelOpen||!outlineFilesTab||!Object.Equals(current,path)){if(generation==folderFollowGeneration)folderFollowPath=null;return;}
        if(String.IsNullOrEmpty(root)){folderFollowPath=null;return;}
        if(String.Equals(root,folderRootPath,StringComparison.OrdinalIgnoreCase)){SelectOrRefreshFolderFile();return;}
        RebuildFolderRoot(root,false,null,generation);
    }
    void FolderDocumentSaved(){
        if(folderTree==null||!outlinePanelOpen||!outlineFilesTab||pendingFolderPick!=0||!Object.Equals(path,folderFollowPath))return;
        SelectOrRefreshFolderFile(true);
    }
    void SetFolderRoot(string folder,bool keepExpanded){RebuildFolderRoot(folder,keepExpanded,null);}
    void RebuildFolderRoot(string folder,bool keepExpanded,string expandTo,int? followGeneration=null,bool manual=false,bool autoRefresh=false){RebuildFolderRootCore(folder,keepExpanded,expandTo,followGeneration,manual,autoRefresh,false);}
    async void RebuildFolderRootCore(string folder,bool keepExpanded,string expandTo,int? followGeneration,bool manual,bool autoRefresh,bool explicitRefresh){
        bool applied=false;
        try{
        if(folderTree==null||String.IsNullOrEmpty(folder)||(!manual&&pendingFolderPick!=0))return;
        string full;
        try{full=System.IO.Path.GetFullPath(folder);}catch(ArgumentException){return;}catch(NotSupportedException){return;}catch(System.IO.PathTooLongException){return;}catch(System.Security.SecurityException){return;}
        int request=++folderRootRequest;
        if(manual)pendingFolderPick=request;
        try{
            bool asynchronous=manual||FolderTree.MayUseNetwork(full);
            bool exists=asynchronous?await Task.Run(delegate{return Directory.Exists(full);}):Directory.Exists(full);
            var tree=folderTree;var newButton=folderNewButton;
            if(fileOpenClosed||request!=folderRootRequest||tree==null||newButton==null)return;
            if((asynchronous||followGeneration.HasValue)&&(!outlinePanelOpen||!outlineFilesTab))return;
            if(followGeneration.HasValue&&(followGeneration.Value!=folderFollowGeneration||folderManual||!Object.Equals(folderFollowPath,path)))return;
            if(!exists){
                if(explicitRefresh&&!manual&&SameFolderPath(full,folderRootPath)){
                    folderGeneration++;folderExpandOnLoad=null;
                    ResetFolderSearch(true);SetSelectedFolderEntry(null);tree.Items.Clear();newButton.IsEnabled=false;
                }
                return;
            }
            if(manual)folderManual=true;
            BeginFolderRootLoad(tree,newButton,full,keepExpanded,expandTo,autoRefresh);
            if(manual)folderFollowPath=path;
            applied=true;
        }catch(Exception error){ReportFolderFollowUpError("새로 고침",full,error);}
        finally{
            if(manual&&pendingFolderPick==request){
                pendingFolderPick=0;
                if(!applied)folderFollowPath=null;
                if(!fileOpenClosed)FolderTabPathChanged();
            }
        }
        }finally{if(!applied&&followGeneration.HasValue&&followGeneration.Value==folderFollowGeneration)folderFollowPath=null;}
    }
    void BeginFolderRootLoad(TreeView tree,Button newButton,string full,bool keepExpanded,string expandTo,bool autoRefresh){
        folderGeneration++;
        bool sameRoot=folderRootPath!=null&&SameFolderPath(full,folderRootPath);
        HashSet<string> previousExpand=keepExpanded&&folderExpandOnLoad!=null&&sameRoot?folderExpandOnLoad:null;
        folderRootPath=full;newButton.IsEnabled=true;
        if(!(autoRefresh&&sameRoot))ResetFolderSearch(true);
        SyncFolderSearch();
        if(folderName!=null){folderName.Text=FolderTree.DisplayName(full);folderName.ToolTip=full;folderName.FontSize=FolderTree.RowFontSize(fontSize);}
        folderExpandOnLoad=keepExpanded?FolderTree.ExpandedPaths(tree.Items):null;
        if(previousExpand!=null&&folderExpandOnLoad!=null)FolderTree.MergeUnmaterializedExpanded(folderExpandOnLoad,previousExpand,tree.Items);
        if(expandTo!=null&&folderExpandOnLoad!=null)FolderTree.AddExpansionBranch(folderExpandOnLoad,full,expandTo);
        int generation=folderGeneration;
        SetSelectedFolderEntry(null);
        tree.Items.Clear();tree.Items.Add(FolderPlaceholder());
        Task.Run<FolderTreeReadResult>(delegate{return FolderTree.ReadFolder(full);}).ContinueWith(delegate(Task<FolderTreeReadResult> task){
            FolderTreeReadResult result;
            try{result=task.Result;}catch(Exception){result=new FolderTreeReadResult();}
            try{Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{ApplyFolderRowsSafely(full,delegate{ApplyFolderRoot(generation,result);});}));}catch(InvalidOperationException){}
        });
    }
    void ApplyFolderRoot(int generation,FolderTreeReadResult result){
        if(fileOpenClosed||generation!=folderGeneration||folderTree==null)return;
        SetSelectedFolderEntry(null);
        folderTree.Items.Clear();
        FolderTreeFill(folderTree.Items,result);
        ApplyFolderExpansion(folderTree.Items);
        SelectCurrentFolderFile();
    }
    void ApplyFolderExpansion(IList items){
        if(folderExpandOnLoad==null||folderExpandOnLoad.Count==0)return;
        foreach(object child in items){
            var folder=FolderTreeEntry.FromRow(child);
            if(folder==null||!folder.IsFolder||!folderExpandOnLoad.Contains(folder.FullPath))continue;
            var node=child as TreeViewItem;
            if(node!=null)node.IsExpanded=true;else folder.Expanded=true;
        }
    }
    void FolderTreeFill(ItemCollection target,FolderTreeReadResult result){
        folderTree.FontFamily=FolderItemFont();
        folderTree.FontSize=FolderTree.RowFontSize(fontSize);
        AddFolderRows(target,result);
    }
    void AddFolderRows(IList target,FolderTreeReadResult result){
        bool direct=target is ItemCollection;
        bool onePage=result.Entries.Count*FolderTree.RowFontSize(fontSize)<=Math.Max(ActualHeight,MinHeight);
        foreach(FolderTreeEntry entry in result.Entries){
            if(direct&&(onePage||target.Count==0||!String.IsNullOrEmpty(path)&&String.Equals(entry.FullPath,path,StringComparison.OrdinalIgnoreCase))){
                target.Add(FolderItem(entry));
            }else{
                if(entry.IsFolder)entry.Open=openFolderNode;
                target.Add(entry);
            }
        }
        if(result.Capped)target.Add(FolderMoreItem());
    }
    sealed class FolderHeader : Grid {
        readonly Canvas icon;
        readonly FileSystemLabel label;
        public FolderHeader(){
            ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
            ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
            icon=(Canvas)FolderTree.Icon(FolderTreeIcon.Folder);icon.Margin=new Thickness(0,0,5,0);Children.Add(icon);
            label=new FileSystemLabel {VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            SetColumn(label,1);Children.Add(label);
            DataContextChanged+=delegate(object sender,DependencyPropertyChangedEventArgs args){
                var entry=args.NewValue as FolderTreeEntry;
                if(entry!=null)ShowEntry(entry);
            };
        }
        internal void ShowEntry(FolderTreeEntry entry){
            label.Text=entry.Name;
            icon.Visibility=entry.Interactive?Visibility.Visible:Visibility.Collapsed;
            label.SetResourceReference(TextBlock.ForegroundProperty,entry.Interactive?"Ink":"Muted");
            var kind=entry.IsFolder?FolderTreeIcon.Folder:FolderTree.IsMarkdown(entry.Name)?FolderTreeIcon.Markdown:FolderTreeIcon.Text;
            ((System.Windows.Shapes.Path)icon.Children[0]).Data=FolderTree.IconGeometry(kind);
        }
    }
    TreeViewItem FolderItem(FolderTreeEntry entry){
        var row=new FolderHeader {DataContext=entry};
        TextElement.SetFontFamily(row,FolderItemFont());
        TextElement.SetFontSize(row,FolderTree.RowFontSize(fontSize));
        var item=new TreeViewItem {Tag=entry,Header=row,ToolTip=entry.FullPath,Style=OutlineRowStyle(),Padding=new Thickness(0)};
        VirtualizingPanel.SetIsContainerVirtualizable(item,false);
        if(entry.IsFolder){
            item.ItemContainerStyle=folderNodeStyle;
            item.ItemTemplate=folderNodeTemplate;
            item.Items.Add(FolderPlaceholder());
            item.Expanded+=delegate(object sender,RoutedEventArgs args){if(args.OriginalSource==item)LoadFolderChildren(item,entry);};
        }
        return item;
    }
    FontFamily FolderItemFont(){if(folderItemFont==null||folderItemFont.Source!=family)folderItemFont=new FontFamily(family);return folderItemFont;}
    TreeViewItem FolderPlaceholder(){
        var text=new TextBlock {Text="…",FontSize=12,VerticalAlignment=VerticalAlignment.Center};text.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        return new TreeViewItem {Header=text,Style=OutlineRowStyle(),Padding=new Thickness(0),Focusable=false,IsHitTestVisible=false};
    }
    static readonly object FolderMoreTag=new object();
    static bool FolderListCut(IList rows){
        var last=rows.Count==0?null:rows[rows.Count-1] as TreeViewItem;
        return last!=null&&Object.ReferenceEquals(last.Tag,FolderMoreTag);
    }
    TreeViewItem FolderMoreItem(){
        var text=new TextBlock {Text=T("더 있음"),FontSize=12,VerticalAlignment=VerticalAlignment.Center};text.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        var item=new TreeViewItem {Header=text,Tag=FolderMoreTag,Style=OutlineRowStyle(),Padding=new Thickness(0),Focusable=false,IsHitTestVisible=false};
        VirtualizingPanel.SetIsContainerVirtualizable(item,false);
        return item;
    }
    void RefreshFolderMoreLabels(){
        if(folderTree==null)return;
        RefreshFolderMoreLabelsIn(folderTree.Items,T("더 있음"));
    }
    static void RefreshFolderMoreLabelsIn(IList rows,string label){
        if(rows==null)return;
        foreach(object row in rows){
            var item=row as TreeViewItem;
            if(item!=null&&Object.ReferenceEquals(item.Tag,FolderMoreTag)){
                var tb=item.Header as TextBlock;
                if(tb!=null&&tb.Text!=label)tb.Text=label;
                continue;
            }
            var folder=FolderTreeEntry.FromRow(row);
            if(folder!=null&&folder.IsFolder&&folder.Loaded)RefreshFolderMoreLabelsIn(FolderTreeEntry.ChildRows(row),label);
        }
    }
    void OpenFolderNode(FolderTreeEntry entry){LoadFolderChildren(null,entry);}
    void LoadFolderChildren(TreeViewItem item,FolderTreeEntry entry){
        if(entry==null||!entry.IsFolder||entry.Loading||entry.Loaded)return;
        entry.Loading=true;
        int generation=folderGeneration;
        string folder=entry.FullPath;
        Task.Run<FolderTreeReadResult>(delegate{return FolderTree.ReadFolder(folder);}).ContinueWith(delegate(Task<FolderTreeReadResult> task){
            FolderTreeReadResult result;
            try{result=task.Result;}catch(Exception){result=new FolderTreeReadResult();}
            try{Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{ApplyFolderRowsSafely(folder,delegate{ApplyFolderChildren(item,entry,generation,result);});}));}catch(InvalidOperationException){}
        });
    }
    void ApplyFolderChildren(TreeViewItem item,FolderTreeEntry entry,int generation,FolderTreeReadResult result){
        if(fileOpenClosed||generation!=folderGeneration)return;
        entry.Loading=false;
        if(!result.Completed)return;
        entry.Loaded=true;
        if(item!=null){
            item.Items.Clear();FolderTreeFill(item.Items,result);
            ApplyFolderExpansion(item.Items);
        }else{
            var rows=new List<object>(result.Entries.Count);
            AddFolderRows(rows,result);
            entry.SetRows(rows);
            ApplyFolderExpansion(rows);
        }
        if(folderTree!=null&&folderTree.SelectedItem==null)SelectCurrentFolderFile();
    }
    void RefreshFolderTab(){
        if(folderTree==null||String.IsNullOrEmpty(folderRootPath))return;
        RebuildFolderRootCore(folderRootPath,true,null,null,false,false,true);
    }
    void OpenFolderPicker(){
        if(DocumentActionBlocked)return;
        string picked=RunModalDialog(delegate{return FolderPicker.Pick(this,folderRootPath,T("폴더 열기"));});
        if(!DocumentActionBlocked&&!String.IsNullOrEmpty(picked))RebuildFolderRoot(picked,false,null,manual:true);
    }
    void FolderTreeClicked(MouseButtonEventArgs args){
        if(args.ChangedButton!=System.Windows.Input.MouseButton.Left)return;
        var item=FolderTreeRowUnder(args.OriginalSource as DependencyObject);
        if(item==null||folderTree==null)return;
        var entry=FolderTreeEntry.FromRow(item);
        if(entry==null)return;
        if(entry.IsFolder){
            if(args.ClickCount>1&&!FolderTreeOnExpander(args.OriginalSource as DependencyObject,item)){item.SetCurrentValue(TreeViewItem.IsExpandedProperty,!item.IsExpanded);args.Handled=true;}
            return;
        }
        if(args.ClickCount>1){args.Handled=true;return;}
        args.Handled=true;SetSelectedFolderEntry(item.DataContext as FolderTreeEntry);item.SetCurrentValue(TreeViewItem.IsSelectedProperty,true);LoadFile(entry.FullPath);
    }
    void FolderTreeKey(KeyEventArgs args){
        if(args.Key!=Key.Enter||folderTree==null)return;
        object row=folderTree.SelectedItem;
        var entry=FolderTreeEntry.FromRow(row);
        if(entry==null)return;
        args.Handled=true;
        if(entry.IsFolder){
            var item=row as TreeViewItem;
            if(item!=null)item.IsExpanded=!item.IsExpanded;else entry.Expanded=!entry.Expanded;
        }
        else LoadFile(entry.FullPath);
    }
    void FolderTreeMenuOpening(ContextMenuEventArgs args){
        object item=FolderTreeRowUnder(args.OriginalSource as DependencyObject);
        if(item==null&&args.CursorLeft==-1&&args.CursorTop==-1)item=folderTree.SelectedItem;
        if(!PrepareFolderTreeMenu(FolderTreeEntry.FromRow(item)))args.Handled=true;
    }
    bool PrepareFolderTreeMenu(FolderTreeEntry entry){
        folderMenuPath=entry==null?null:entry.FullPath;
        if(folderTree!=null&&folderTree.ContextMenu!=null){ApplyMenuSkin(folderTree.ContextMenu);folderTree.ContextMenu.FontFamily=FontFamily;}
        folderMenuCreateDir=FolderTree.CreateTargetDirectory(folderRootPath,entry);
        bool canCreate=!String.IsNullOrEmpty(folderMenuCreateDir)&&(entry!=null||(folderNewButton!=null&&folderNewButton.IsEnabled));
        folderNewMenu.Visibility=canCreate?Visibility.Visible:Visibility.Collapsed;
        folderRevealMenu.Visibility=folderCopyMenu.Visibility=folderMenuPath==null?Visibility.Collapsed:Visibility.Visible;
        return folderNewMenu.Visibility==Visibility.Visible||folderMenuPath!=null;
    }
    string FolderNewDocumentExtension(){return PlainText?".txt":".md";}
    string FolderNewDocumentName(string extension){return T("새 문서")+extension;}
    void CreateNewFileInFolder(string targetDir){
        if(DocumentActionBlocked)return;
        string root=folderRootPath;
        if(!String.IsNullOrEmpty(targetDir))RunAfterModalComposition(delegate{PromptForFolderFile(root,targetDir);});
    }
    async void PromptForFolderFile(string root,string targetDir){
        if(folderCreatingFile||fileOpenClosed||DocumentActionBlocked)return;
        folderCreatingFile=true;
        try{
            string extension=FolderNewDocumentExtension();
            string name=Input(T(FolderNewDocumentText),FolderNewDocumentName(extension));
            if(name!=null&&!fileOpenClosed&&!DocumentActionBlocked)await CreateAndOpenFolderFileAsync(root,targetDir,name,extension);
        }catch(ArgumentException){ReportFolderCreateError("이 이름은 파일 이름으로 쓸 수 없습니다.");}
        catch(UnauthorizedAccessException){ReportFolderCreateError("이 폴더에 파일을 만들 권한이 없습니다.");}
        catch(System.Security.SecurityException){ReportFolderCreateError("이 폴더에 파일을 만들 권한이 없습니다.");}
        catch(PathTooLongException){ReportFolderCreateError("파일 이름이나 폴더 경로가 너무 깁니다.");}
        catch(IOException error){
            int code=error.HResult&0xffff;
            ReportFolderCreateError(code==80||code==183?"같은 이름의 파일이 이미 있습니다.":"이 폴더에 파일을 만들 수 없습니다.");
        }finally{folderCreatingFile=false;}
    }
    void ReportFolderCreateError(string key){
        if(!fileOpenClosed&&!Program.IsSelfTest)RunModalDialog(delegate{MessageBox.Show(this,T(key),T(FolderNewDocumentText),MessageBoxButton.OK,MessageBoxImage.Warning);});
    }
    async Task CreateAndOpenFolderFileAsync(string root,string targetDir,string name,string extension){
        string full=await Task.Run(delegate{return FolderFileCreator.CreateNewDocument(targetDir,name,extension);});
        if(fileOpenClosed)return;
        bool keepRoot=String.Equals(root,folderRootPath,StringComparison.OrdinalIgnoreCase);
        if(keepRoot)RebuildFolderRoot(root,true,targetDir);
        RefreshFolderSearchAfterNewFile(full);
        try{
            MainWindow receiver=this;
            if(!openInTabs&&!CanReuseUntouchedBlankTab()){
                receiver=new MainWindow();receiver.SetOpenInTabs(false);receiver.Show();receiver.EnsureVisibleForeground();
            }
            if(keepRoot)folderCreatedOpenPath=full;
            await receiver.OpenFolderCreatedFileAsync(full);
        }catch(Exception error){ReportFolderFollowUpError(FolderNewDocumentText,full,error);}
        finally{if(keepRoot)folderCreatedOpenPath=null;}
    }
    void ApplyFolderRowsSafely(string full,Action apply){
        try{apply();}catch(Exception error){ReportFolderFollowUpError("새로 고침",full,error);}
    }
    void ReportFolderFollowUpError(string title,string full,Exception error){
        try{
            System.Diagnostics.Trace.TraceError("MDNote folder follow-up: {0}: {1}",full,error);
            if(!fileOpenClosed&&!Program.IsSelfTest)RunModalDialog(delegate{MessageBox.Show(this,full+"\n\n"+error.Message,T(title),MessageBoxButton.OK,MessageBoxImage.Warning);});
        }catch(Exception){}
    }
    async Task OpenFolderCreatedFileAsync(string full){
        if(fileOpenClosed)return;
        var operation=new FileOperation {Name=full,ForceEditing=true,Completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)};
        EnqueueFileOperation(operation);
        try{await operation.Completion.Task;}
        catch(Exception){}
    }
    void FolderTreeReveal(string target){
        if(String.IsNullOrEmpty(target))return;
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe","/select,\""+target+"\""){UseShellExecute=true});}catch(Exception){}
    }
    void FolderTreeCopyPath(string target){
        if(String.IsNullOrEmpty(target))return;
        ClipboardRetry.TrySetText(target);
    }
    void SelectOrRefreshFolderFile(bool resave=false){
        if(folderTree==null)return;
        string current=path;
        ClearStaleFolderSelection(current);
        if(String.IsNullOrEmpty(current)||String.IsNullOrEmpty(folderRootPath)||FindVisibleFolderItem(folderTree.Items,current)!=null){SelectCurrentFolderFile();return;}
        string directory;
        try{directory=System.IO.Path.GetDirectoryName(current);if(!FolderTree.IsShownFile(System.IO.Path.GetFileName(current)))return;}catch(ArgumentException){return;}catch(PathTooLongException){return;}
        if(String.IsNullOrEmpty(directory))return;
        IList rows=null;
        if(SameFolderPath(directory,folderRootPath))rows=folderTree.Items;
        else rows=FindExpandedFolderRows(folderTree.Items,directory);
        if(rows!=null&&!(resave&&FolderListCut(rows)))RebuildFolderRoot(folderRootPath,true,current,autoRefresh:true);
    }
    void ClearStaleFolderSelection(string current){
        if(selectedFolderEntry!=null&&(selectedFolderEntry.IsFolder||String.IsNullOrEmpty(current)||!String.Equals(selectedFolderEntry.FullPath,current,StringComparison.OrdinalIgnoreCase)))
            SetSelectedFolderEntry(null);
        var selected=folderTree.SelectedItem;if(selected==null)return;
        var entry=FolderTreeEntry.FromRow(selected);
        if(entry!=null&&!entry.IsFolder&&!String.IsNullOrEmpty(current)&&String.Equals(entry.FullPath,current,StringComparison.OrdinalIgnoreCase))return;
        var item=selected as TreeViewItem;
        if(item!=null)item.IsSelected=false;else if(entry!=null)entry.Selected=false;
    }
    void SetSelectedFolderEntry(FolderTreeEntry next){
        var previous=selectedFolderEntry;
        selectedFolderEntry=next;
        if(previous!=null&&!Object.ReferenceEquals(previous,next))previous.Selected=false;
    }
    static bool SameFolderPath(string a,string b){return String.Equals(a.TrimEnd(System.IO.Path.DirectorySeparatorChar),b.TrimEnd(System.IO.Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);}
    static IList FindExpandedFolderRows(IList items,string full){
        foreach(object row in items){
            var folder=FolderTreeEntry.FromRow(row);
            if(folder==null||!folder.IsFolder||!FolderTreeEntry.RowExpanded(row))continue;
            var children=FolderTreeEntry.ChildRows(row);
            if(SameFolderPath(folder.FullPath,full))return children;
            var found=FindExpandedFolderRows(children,full);if(found!=null)return found;
        }
        return null;
    }
    void SelectCurrentFolderFile(){
        if(folderTree==null)return;
        string current=path;
        if(String.IsNullOrEmpty(current))return;
        var row=FindVisibleFolderItem(folderTree.Items,current);
        if(row==null)return;
        var item=row as TreeViewItem;
        if(item!=null){SetSelectedFolderEntry(null);item.IsSelected=true;}
        else{
            var entry=(FolderTreeEntry)row;
            SetSelectedFolderEntry(entry);
            entry.Selected=true;
        }
    }
    static object FindVisibleFolderItem(IList items,string full){
        foreach(object row in items){
            var folder=FolderTreeEntry.FromRow(row);if(folder==null)continue;
            if(!folder.IsFolder&&String.Equals(folder.FullPath,full,StringComparison.OrdinalIgnoreCase))return row;
            if(folder.IsFolder&&FolderTreeEntry.RowExpanded(row)){var found=FindVisibleFolderItem(FolderTreeEntry.ChildRows(row),full);if(found!=null)return found;}
        }
        return null;
    }
    static TreeViewItem FolderTreeRowUnder(DependencyObject element){
        while(element!=null){
            var item=element as TreeViewItem;
            if(item!=null)return item;
            if(element is Visual){element=VisualTreeHelper.GetParent(element);continue;}
            element=LogicalTreeHelper.GetParent(element);
        }
        return null;
    }
    static bool FolderTreeOnExpander(DependencyObject element,TreeViewItem item){
        while(element!=null&&element!=item){
            if(element is System.Windows.Controls.Primitives.ToggleButton)return true;
            var visual=element as Visual;
            element=visual==null?null:VisualTreeHelper.GetParent(visual);
        }
        return false;
    }
}

internal enum FolderTreeIcon {Folder,Markdown,Text,Refresh,NewFile}

internal static class FolderFileCreator {
    internal static string CreateNewDocument(string dir,string inputName,string defaultExt){
        string name=DocumentFileName(inputName,defaultExt);
        string full=System.IO.Path.GetFullPath(System.IO.Path.Combine(dir,name));
        using(new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
        return full;
    }
    internal static string DocumentFileName(string inputName,string defaultExt){
        if(String.IsNullOrWhiteSpace(inputName)||inputName[0]==' '||inputName.EndsWith(".",StringComparison.Ordinal)||
           inputName.EndsWith(" ",StringComparison.Ordinal)||inputName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||
           IsReservedDevice(inputName))throw new ArgumentException("Invalid file name.");
        return FolderTree.IsShownFile(inputName)?inputName:inputName+defaultExt;
    }
    static bool IsReservedDevice(string name){
        int dot=name.IndexOf('.');
        string stem=(dot<0?name:name.Substring(0,dot)).TrimEnd(' ').ToUpperInvariant();
        switch(stem){
            case "CON":case "PRN":case "AUX":case "NUL":case "CONIN$":case "CONOUT$":return true;
        }
        return stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&
            "123456789¹²³".IndexOf(stem[3])>=0;
    }
}

internal sealed class FolderTreeEntry : INotifyPropertyChanged {
    internal string FullPath="";
    internal string Name="";
    internal bool IsFolder;
    internal bool Loaded;
    internal bool Loading;
    internal Action<FolderTreeEntry> Open;
    static readonly FolderTreeEntry waiting=new FolderTreeEntry {Name="…"};
    static readonly object[] pending={waiting};
    IList rows;
    bool expanded,selected;
    public event PropertyChangedEventHandler PropertyChanged;
    public string PathText {get{return FullPath;}}
    public string EntryName {get{return Name;}}
    public override string ToString(){return Name;}
    public bool Interactive {get{return this!=waiting;}}
    public IList Children {get{return IsFolder?rows??pending:null;}}
    public bool Expanded {
        get{return expanded;}
        set{
            if(expanded==value)return;
            expanded=value;Changed("Expanded");
            if(value&&Open!=null)Open(this);
        }
    }
    public bool Selected {
        get{return selected;}
        set{if(selected!=value){selected=value;Changed("Selected");}}
    }
    void Changed(string name){
        var changed=PropertyChanged;
        if(changed!=null)changed(this,new PropertyChangedEventArgs(name));
    }
    internal void SetRows(IList value){rows=value;Open=null;Changed("Children");}
    internal static FolderTreeEntry FromRow(object row){
        var item=row as TreeViewItem;
        var entry=item==null?row as FolderTreeEntry:item.Tag as FolderTreeEntry;
        return entry==waiting?null:entry;
    }
    internal static bool RowExpanded(object row){
        var item=row as TreeViewItem;
        return item!=null?item.IsExpanded:((FolderTreeEntry)row).Expanded;
    }
    internal static IList ChildRows(object row){
        var item=row as TreeViewItem;
        return item!=null?item.Items:((FolderTreeEntry)row).Children;
    }
}

internal sealed class FolderTreeReadResult {
    internal List<FolderTreeEntry> Entries=new List<FolderTreeEntry>();
    internal bool Capped,Completed;
}

internal sealed class FolderSearchHit {
    public string Name {get;internal set;}
    public string FullPath {get;internal set;}
    public string Subtitle {get;set;}
    public string Query {get;set;}
    public Geometry Icon {get;set;}
    internal string Folder="";
}

internal sealed class FolderSearchResult {
    internal string Root="",Query="";
    internal List<FolderSearchHit> Hits=new List<FolderSearchHit>();
    internal bool ResultCapped,VisitCapped,DepthLimited,Canceled,Incomplete;
    internal int ResultLimit,VisitLimit,Visited;
}

internal sealed class FolderSearchDirectory {
    internal string FullPath="",FullPathPrefix="",Relative="",RelativePrefix="";
    internal int Depth;
    internal static FolderSearchDirectory CreateRoot(string fullRoot){
        string prefix=fullRoot.Length>0&&(fullRoot[fullRoot.Length-1]=='\\'||fullRoot[fullRoot.Length-1]=='/')?fullRoot:fullRoot+"\\";
        return new FolderSearchDirectory {FullPath=fullRoot,FullPathPrefix=prefix};
    }
    internal static FolderSearchDirectory CreateChild(FolderSearchDirectory parent,string name){
        string full=parent.FullPathPrefix+name;
        string relative=parent.RelativePrefix.Length==0?name:parent.RelativePrefix+name;
        return new FolderSearchDirectory {FullPath=full,FullPathPrefix=full+"\\",Relative=relative,RelativePrefix=relative+"\\",Depth=parent.Depth+1};
    }
}

internal struct FolderSearchFileEntry {
    internal string Name;
    internal int DirAndFlags;
    internal int VisitOrder;
}

internal sealed class FolderSearchCache {
    internal string FullRoot="";
    internal int MaxDepth;
    internal List<FolderSearchDirectory> Dirs;
    internal List<FolderSearchFileEntry> Files;
    internal Queue<FolderSearchDirectory> PendingDirs;
    internal int IndexedVisited;
    internal int FirstDepthLimitVisitOrd;
    internal bool ScanComplete;
    internal bool PartialDirTruncated;
    internal bool HasMoreBeyondIndexed;
    internal static FolderSearchCache Create(string cacheKeyRoot,string fullRoot,int maxDepth,int maxVisited){
        int initialFiles=maxVisited>0&&maxVisited<256?maxVisited:256;
        var cache=new FolderSearchCache {
            FullRoot=cacheKeyRoot,
            MaxDepth=maxDepth,
            Dirs=new List<FolderSearchDirectory>(32),
            Files=new List<FolderSearchFileEntry>(initialFiles),
            PendingDirs=new Queue<FolderSearchDirectory>(32)
        };
        cache.PendingDirs.Enqueue(FolderSearchDirectory.CreateRoot(fullRoot));
        return cache;
    }
    internal bool CanServeWithoutScan(int maxVisited){
        if(ScanComplete)return true;
        if(IndexedVisited>maxVisited)return true;
        if(IndexedVisited==maxVisited&&HasMoreBeyondIndexed)return true;
        return false;
    }
    internal FolderSearchCache CloneForResume(){
        return new FolderSearchCache {
            FullRoot=FullRoot,
            MaxDepth=MaxDepth,
            Dirs=new List<FolderSearchDirectory>(Dirs),
            Files=new List<FolderSearchFileEntry>(Files),
            PendingDirs=PendingDirs==null?new Queue<FolderSearchDirectory>():new Queue<FolderSearchDirectory>(PendingDirs),
            IndexedVisited=IndexedVisited,
            FirstDepthLimitVisitOrd=FirstDepthLimitVisitOrd,
            ScanComplete=ScanComplete,
            PartialDirTruncated=PartialDirTruncated,
            HasMoreBeyondIndexed=HasMoreBeyondIndexed
        };
    }
}

internal struct FolderSearchQueryMatcher {
    internal string Query;
    internal char[] UpperAscii;
    internal char Q0Upper;
    internal char Q0Lower;
    internal bool Empty;
    internal bool NullQuery;
    internal bool UseFastAsciiForAll;
    internal bool UseFastAsciiForAsciiName;
    internal static FolderSearchQueryMatcher Create(string query){
        FolderSearchQueryMatcher m=new FolderSearchQueryMatcher();
        m.Query=query;
        if(query==null){m.NullQuery=true;return m;}
        if(query.Length==0){m.Empty=true;return m;}
        int len=query.Length;
        bool ascii=true,hasSpecial=false;
        for(int i=0;i<len;i++){
            char c=query[i];
            if(c>'\x7F'){ascii=false;break;}
            char u=(c>='a'&&c<='z')?(char)(c-32):c;
            if(u=='S'||u=='K')hasSpecial=true;
        }
        if(ascii){
            char[] upper=new char[len];
            for(int i=0;i<len;i++){
                char c=query[i];
                upper[i]=(c>='a'&&c<='z')?(char)(c-32):c;
            }
            m.UpperAscii=upper;
            m.Q0Upper=upper[0];
            m.Q0Lower=(upper[0]>='A'&&upper[0]<='Z')?(char)(upper[0]+32):upper[0];
            m.UseFastAsciiForAll=!hasSpecial;
            m.UseFastAsciiForAsciiName=true;
        }
        return m;
    }
    internal bool Matches(string name,bool isAsciiName){
        if(Empty)return true;
        if(NullQuery)return false;
        if(UseFastAsciiForAll||(UseFastAsciiForAsciiName&&isAsciiName))return ContainsAsciiIgnoreCase(name,UpperAscii,Q0Upper,Q0Lower);
        return name.IndexOf(Query,StringComparison.OrdinalIgnoreCase)>=0;
    }
    static bool ContainsAsciiIgnoreCase(string name,char[] upperQuery,char q0Upper,char q0Lower){
        int qLen=upperQuery.Length;
        int maxStart=name.Length-qLen;
        if(maxStart<0)return false;
        if(q0Upper==q0Lower){
            for(int i=0;i<=maxStart;i++){
                if(name[i]!=q0Upper)continue;
                int k=1;
                for(;k<qLen;k++){
                    char c=name[i+k];
                    if(c>='a'&&c<='z')c=(char)(c-32);
                    if(c!=upperQuery[k])break;
                }
                if(k==qLen)return true;
            }
        }else{
            for(int i=0;i<=maxStart;i++){
                char c0=name[i];
                if(c0!=q0Upper&&c0!=q0Lower)continue;
                int k=1;
                for(;k<qLen;k++){
                    char c=name[i+k];
                    if(c>='a'&&c<='z')c=(char)(c-32);
                    if(c!=upperQuery[k])break;
                }
                if(k==qLen)return true;
            }
        }
        return false;
    }
}

internal sealed class FolderSearchHitComparer : IComparer<FolderSearchHit> {
    internal static readonly FolderSearchHitComparer Instance=new FolderSearchHitComparer();
    public int Compare(FolderSearchHit left,FolderSearchHit right){
        int order=FolderNameComparer.Instance.Compare(left.Name,right.Name);
        return order!=0?order:String.Compare(left.Folder,right.Folder,StringComparison.OrdinalIgnoreCase);
    }
}

internal static class FolderTree {
    internal static double RowFontSize(double baseSize){return Math.Max(12,Math.Min(14,baseSize));}
    internal const int MaxEntries=2000;
    internal const uint FosPickFolders=0x20,FosForceFileSystem=0x40,FosPathMustExist=0x800;
    internal const uint SigdnFileSystemPath=0x80058000;
    static readonly FolderNameComparer NameComparer=FolderNameComparer.Instance;
    const int FindExInfoBasic=1,FindExSearchNameMatch=0,FindFirstExLargeFetch=2;
    const int FileAttrHiddenOrSystem=0x6,FileAttrDirectory=0x10,FileAttrReparsePoint=0x400;
    const uint ReparseTagNameSurrogate=0x20000000u;
    const int AsciiNameFlag=0x40000000,DirIndexMask=0x3FFFFFFF,PostCapDirBudget=2048;
    static readonly IntPtr InvalidHandleValue=new IntPtr(-1);
    static readonly object searchCacheLock=new object();
    static FolderSearchCache searchCache;
    static int searchCacheGeneration;

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern IntPtr FindFirstFileExW(string lpFileName,int fInfoLevelId,IntPtr lpFindFileData,int fSearchOp,IntPtr lpSearchFilter,int dwAdditionalFlags);
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    static extern bool FindNextFileW(IntPtr hFindFile,IntPtr lpFindFileData);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool FindClose(IntPtr hFindFile);

    static IntPtr OpenDirectorySearch(string prefix,IntPtr buffer,out int error){
        string pattern=prefix+"*";
        IntPtr handle=FindFirstFileExW(pattern,FindExInfoBasic,buffer,FindExSearchNameMatch,IntPtr.Zero,FindFirstExLargeFetch);
        error=handle==InvalidHandleValue?Marshal.GetLastWin32Error():0;
        if(error==87||error==50){
            handle=FindFirstFileExW(pattern,0,buffer,FindExSearchNameMatch,IntPtr.Zero,0);
            error=handle==InvalidHandleValue?Marshal.GetLastWin32Error():0;
        }
        return handle;
    }

    internal static bool IsMarkdown(string name){
        if(name==null)return false;
        int len=name.Length;
        if(len<3)return false;
        int last=name[len-1]|0x20;
        if(last=='d')return name[len-3]=='.'&&(name[len-2]|0x20)=='m';
        if(last=='n')return len>=9&&name[len-9]=='.'&&(name[len-8]|0x20)=='m'&&(name[len-7]|0x20)=='a'&&(name[len-6]|0x20)=='r'&&(name[len-5]|0x20)=='k'&&(name[len-4]|0x20)=='d'&&(name[len-3]|0x20)=='o'&&(name[len-2]|0x20)=='w';
        return false;
    }
    internal static bool IsShownFile(string name){
        if(name==null)return false;
        int len=name.Length;
        if(len<3)return false;
        int last=name[len-1]|0x20;
        if(last=='d')return name[len-3]=='.'&&(name[len-2]|0x20)=='m';
        if(last=='t')return len>=4&&name[len-4]=='.'&&(name[len-3]|0x20)=='t'&&(name[len-2]|0x20)=='x';
        if(last=='n')return len>=9&&name[len-9]=='.'&&(name[len-8]|0x20)=='m'&&(name[len-7]|0x20)=='a'&&(name[len-6]|0x20)=='r'&&(name[len-5]|0x20)=='k'&&(name[len-4]|0x20)=='d'&&(name[len-3]|0x20)=='o'&&(name[len-2]|0x20)=='w';
        return false;
    }
    static bool IsShownFile(char[] buf,int start,int length){
        if(length<3)return false;
        int end=start+length;
        int last=buf[end-1]|0x20;
        if(last=='d')return buf[end-3]=='.'&&(buf[end-2]|0x20)=='m';
        if(last=='t')return length>=4&&buf[end-4]=='.'&&(buf[end-3]|0x20)=='t'&&(buf[end-2]|0x20)=='x';
        if(last=='n')return length>=9&&buf[end-9]=='.'&&(buf[end-8]|0x20)=='m'&&(buf[end-7]|0x20)=='a'&&(buf[end-6]|0x20)=='r'&&(buf[end-5]|0x20)=='k'&&(buf[end-4]|0x20)=='d'&&(buf[end-3]|0x20)=='o'&&(buf[end-2]|0x20)=='w';
        return false;
    }
    internal const int FolderSearchResultStep=2000,FolderSearchVisitStep=10000,FolderSearchMaxDepth=12,FolderSearchResultCeiling=20000,FolderSearchVisitCeiling=100000;
    internal static readonly SemaphoreSlim SearchGate=new SemaphoreSlim(1,1);
    internal static void ClearSearchCache(){
        lock(searchCacheLock){
            searchCacheGeneration++;
            searchCache=null;
        }
    }
    internal static bool PathUnderFolder(string fullPath,string folder){
        if(String.IsNullOrEmpty(fullPath)||String.IsNullOrEmpty(folder))return false;
        return fullPath.StartsWith(folder.TrimEnd('\\','/')+"\\",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool ShouldSkipReparseDirectory(uint reparseTag){return reparseTag==0||(reparseTag&ReparseTagNameSurrogate)!=0;}
    internal static bool InvalidateSearchCacheForNewFile(string fullPath){
        bool alreadyIndexed;
        return InvalidateSearchCacheForNewFile(fullPath,out alreadyIndexed);
    }
    internal static bool InvalidateSearchCacheForNewFile(string fullPath,out bool alreadyIndexed){
        alreadyIndexed=false;
        if(String.IsNullOrEmpty(fullPath)||!IsShownFile(System.IO.Path.GetFileName(fullPath)))return false;
        lock(searchCacheLock){
            var cache=searchCache;
            if(cache==null){searchCacheGeneration++;return true;}
            if(!PathUnderFolder(fullPath,cache.FullRoot))return false;
            string name=System.IO.Path.GetFileName(fullPath);
            var files=cache.Files;var dirs=cache.Dirs;
            for(int i=0;i<files.Count;i++){
                FolderSearchFileEntry entry=files[i];
                if(String.Equals(entry.Name,name,StringComparison.OrdinalIgnoreCase)&&String.Equals(dirs[entry.DirAndFlags&DirIndexMask].FullPathPrefix+entry.Name,fullPath,StringComparison.OrdinalIgnoreCase)){alreadyIndexed=true;return false;}
            }
            searchCache=null;searchCacheGeneration++;
            return true;
        }
    }
    static void PublishSearchCache(FolderSearchCache cache,int expectedGeneration){
        lock(searchCacheLock){
            if(searchCacheGeneration==expectedGeneration)searchCache=cache;
        }
    }
    static string NormalizeCacheRoot(string fullRoot){
        if(fullRoot.Length>3){
            int end=fullRoot.Length;
            while(end>3&&(fullRoot[end-1]=='\\'||fullRoot[end-1]=='/'))end--;
            if(end!=fullRoot.Length)return fullRoot.Substring(0,end);
        }
        return fullRoot;
    }
    internal static async Task<FolderSearchResult> SearchAsync(string root,string query,int maxResults,int maxVisited,int maxDepth,CancellationToken token){
        await SearchGate.WaitAsync(token);
        try{return await Task.Run(delegate{return Search(root,query,maxResults,maxVisited,maxDepth,token);});}
        finally{SearchGate.Release();}
    }
    internal static FolderSearchResult Search(string root,string query,int maxResults,int maxVisited,int maxDepth,CancellationToken token){
        var result=new FolderSearchResult {Root=root,Query=query,ResultLimit=maxResults,VisitLimit=maxVisited};
        if(String.IsNullOrEmpty(root))return result;
        string fullRoot;
        try{fullRoot=System.IO.Path.GetFullPath(root);}
        catch(ArgumentException){return result;}
        catch(NotSupportedException){return result;}
        catch(PathTooLongException){return result;}
        catch(System.Security.SecurityException){return result;}
        string cacheKeyRoot=NormalizeCacheRoot(fullRoot);
        var matcher=FolderSearchQueryMatcher.Create(query);
        FolderSearchCache cached;
        int cacheGen;
        lock(searchCacheLock){
            cacheGen=searchCacheGeneration;
            cached=searchCache;
        }
        bool sameCache=cached!=null&&cached.MaxDepth==maxDepth&&String.Equals(cached.FullRoot,cacheKeyRoot,StringComparison.OrdinalIgnoreCase);
        if(sameCache&&cached.CanServeWithoutScan(maxVisited)){
            ReplayFromCache(result,cached,ref matcher,maxResults,maxVisited,token);
        }else if(sameCache&&!cached.PartialDirTruncated){
            if(!ReplayFromCache(result,cached,ref matcher,maxResults,maxVisited,token)){
                var resumed=cached.CloneForResume();
                bool valid=ScanDirectories(result,resumed,ref matcher,maxResults,maxVisited,maxDepth,token);
                if(valid&&!result.Canceled)PublishSearchCache(resumed,cacheGen);
            }
        }else{
            var fresh=FolderSearchCache.Create(cacheKeyRoot,fullRoot,maxDepth,maxVisited);
            bool valid=ScanDirectories(result,fresh,ref matcher,maxResults,maxVisited,maxDepth,token);
            if(valid&&!result.Canceled)PublishSearchCache(fresh,cacheGen);
        }
        if(result.Hits.Count>1)result.Hits.Sort(FolderSearchHitComparer.Instance);
        return result;
    }
    static bool ReplayFromCache(FolderSearchResult result,FolderSearchCache cache,ref FolderSearchQueryMatcher matcher,int maxResults,int maxVisited,CancellationToken token){
        if(cache.IndexedVisited==0&&cache.ScanComplete)return true;
        bool checkCancel=token.CanBeCanceled;
        if(checkCancel&&token.IsCancellationRequested){result.Canceled=true;return true;}
        if(maxVisited<=0){result.VisitCapped=true;return true;}
        var files=cache.Files;
        var dirs=cache.Dirs;
        int fileCount=files.Count;
        for(int i=0;i<fileCount;i++){
            FolderSearchFileEntry entry=files[i];
            if(entry.VisitOrder>maxVisited)break;
            if(checkCancel&&(i&255)==255&&token.IsCancellationRequested){result.Canceled=true;return true;}
            bool isAscii=(entry.DirAndFlags&AsciiNameFlag)!=0;
            if(!matcher.Matches(entry.Name,isAscii))continue;
            if(result.Hits.Count>=maxResults){
                result.ResultCapped=true;
                result.Visited=entry.VisitOrder;
                result.DepthLimited=cache.FirstDepthLimitVisitOrd>0&&cache.FirstDepthLimitVisitOrd<=entry.VisitOrder;
                return true;
            }
            FolderSearchDirectory dir=dirs[entry.DirAndFlags&DirIndexMask];
            result.Hits.Add(new FolderSearchHit {Name=entry.Name,FullPath=dir.FullPathPrefix+entry.Name,Folder=dir.Relative});
        }
        if(cache.IndexedVisited>maxVisited||(cache.IndexedVisited==maxVisited&&cache.HasMoreBeyondIndexed)){
            if(checkCancel&&token.IsCancellationRequested){result.Canceled=true;return true;}
            result.Visited=maxVisited;
            result.VisitCapped=true;
            result.DepthLimited=cache.FirstDepthLimitVisitOrd>0&&cache.FirstDepthLimitVisitOrd<=maxVisited;
            return true;
        }
        result.Visited=cache.IndexedVisited;
        result.DepthLimited=cache.FirstDepthLimitVisitOrd>0;
        return cache.ScanComplete;
    }
    static bool ScanDirectories(FolderSearchResult result,FolderSearchCache cache,ref FolderSearchQueryMatcher matcher,int maxResults,int maxVisited,int maxDepth,CancellationToken token){
        bool checkCancel=token.CanBeCanceled;
        bool resultDone=false;
        bool cacheRootValid=true;
        int postCapScanned=0;
        var pending=cache.PendingDirs;
        var dirs=cache.Dirs;
        var files=cache.Files;
        // WIN32_FIND_DATAW is 592 bytes: dwFileAttributes at chars [0..1], cFileName[260] at chars [22..281].
        char[] findBuf=new char[304];
        GCHandle pin=GCHandle.Alloc(findBuf,GCHandleType.Pinned);
        try{
            IntPtr findPtr=pin.AddrOfPinnedObject();
            while(pending.Count>0){
                if(resultDone)break;
                if(checkCancel&&token.IsCancellationRequested){
                    result.Canceled=true;
                    cache.PartialDirTruncated=true;
                    return false;
                }
                FolderSearchDirectory dir=pending.Dequeue();
                int err;
                IntPtr handle=OpenDirectorySearch(dir.FullPathPrefix,findPtr,out err);
                if(handle==InvalidHandleValue){
                    bool expectedSkip=dir.Depth==0?err==2:(err==2||err==3||err==5||err==123||err==206);
                    if(!expectedSkip){cacheRootValid=false;result.Incomplete=true;}
                    continue;
                }
                int dirIndex=dirs.Count;
                dirs.Add(dir);
                try{
                    do{
                        if(findBuf[22]=='.'){
                            char c1=findBuf[23];
                            if(c1=='\0'||(c1=='.'&&findBuf[24]=='\0'))continue;
                        }
                        if(checkCancel&&token.IsCancellationRequested){
                            if(!resultDone)result.Canceled=true;
                            cache.PartialDirTruncated=true;
                            return false;
                        }
                        if(cache.IndexedVisited>=maxVisited){
                            if(!resultDone)result.VisitCapped=true;
                            cache.HasMoreBeyondIndexed=true;
                            cache.PartialDirTruncated=true;
                            return cacheRootValid;
                        }
                        if(resultDone&&postCapScanned>=PostCapDirBudget){
                            cache.HasMoreBeyondIndexed=true;
                            cache.PartialDirTruncated=true;
                            return cacheRootValid;
                        }
                        cache.IndexedVisited++;
                        if(!resultDone)result.Visited=cache.IndexedVisited;
                        else postCapScanned++;
                        int attrs=(int)findBuf[0]|((int)findBuf[1]<<16);
                        if((attrs&FileAttrHiddenOrSystem)!=0)continue;
                        if((attrs&FileAttrDirectory)!=0){
                            if((attrs&FileAttrReparsePoint)!=0){
                                uint reparseTag=(uint)findBuf[18]|((uint)findBuf[19]<<16);
                                if(ShouldSkipReparseDirectory(reparseTag))continue;
                            }
                            if(dir.Depth>=maxDepth){
                                if(cache.FirstDepthLimitVisitOrd==0)cache.FirstDepthLimitVisitOrd=cache.IndexedVisited;
                                if(!resultDone)result.DepthLimited=true;
                                continue;
                            }
                            int dirNameEnd=22;
                            while(dirNameEnd<282&&findBuf[dirNameEnd]!='\0')dirNameEnd++;
                            string subName=new string(findBuf,22,dirNameEnd-22);
                            pending.Enqueue(FolderSearchDirectory.CreateChild(dir,subName));
                            continue;
                        }
                        int nameEnd=22;
                        int orChars=0;
                        while(nameEnd<282){
                            char ch=findBuf[nameEnd];
                            if(ch=='\0')break;
                            orChars|=ch;
                            nameEnd++;
                        }
                        int nameLen=nameEnd-22;
                        if(!IsShownFile(findBuf,22,nameLen))continue;
                        string fileName=new string(findBuf,22,nameLen);
                        bool isAsciiName=(orChars&~0x7F)==0;
                        files.Add(new FolderSearchFileEntry {Name=fileName,DirAndFlags=dirIndex|(isAsciiName?AsciiNameFlag:0),VisitOrder=cache.IndexedVisited});
                        if(!resultDone&&matcher.Matches(fileName,isAsciiName)){
                            if(result.Hits.Count>=maxResults){
                                result.ResultCapped=true;
                                resultDone=true;
                            }else{
                                result.Hits.Add(new FolderSearchHit {Name=fileName,FullPath=dir.FullPathPrefix+fileName,Folder=dir.Relative});
                            }
                        }
                    }while(FindNextFileW(handle,findPtr));
                    if(Marshal.GetLastWin32Error()!=18){cacheRootValid=false;result.Incomplete=true;}
                }finally{
                    FindClose(handle);
                }
            }
        }finally{
            pin.Free();
        }
        if(pending.Count==0&&!cache.PartialDirTruncated)cache.ScanComplete=true;
        return cacheRootValid;
    }
    internal static FolderTreeReadResult ReadFolder(string folder){
        var result=new FolderTreeReadResult();
        var folders=result.Entries;
        var files=new List<FolderTreeEntry>();
        try{
            string prefix=FolderSearchDirectory.CreateRoot(new DirectoryInfo(folder).FullName).FullPathPrefix;
            char[] data=new char[304];
            GCHandle pin=GCHandle.Alloc(data,GCHandleType.Pinned);
            try{
                IntPtr buffer=pin.AddrOfPinnedObject();
                int error;
                IntPtr handle=OpenDirectorySearch(prefix,buffer,out error);
                if(handle==InvalidHandleValue){result.Completed=error==2||error==18;return result;}
                try{
                    do{
                        if((data[0]&FileAttrHiddenOrSystem)!=0)continue;
                        if(data[22]=='.'&&(data[23]=='\0'||data[23]=='.'&&data[24]=='\0'))continue;
                        bool isFolder=(data[0]&FileAttrDirectory)!=0;
                        int end=22;
                        while(end<282&&data[end]!='\0')end++;
                        if(!isFolder&&!IsShownFile(data,22,end-22))continue;
                        if(folders.Count+files.Count>=MaxEntries){result.Capped=true;break;}
                        string name=new string(data,22,end-22);
                        (isFolder?folders:files).Add(new FolderTreeEntry {FullPath=prefix+name,Name=name,IsFolder=isFolder});
                    }while(FindNextFileW(handle,buffer));
                    result.Completed=result.Capped||Marshal.GetLastWin32Error()==18;
                }finally{FindClose(handle);}
            }finally{pin.Free();}
        }catch(UnauthorizedAccessException){}catch(IOException){}catch(System.Security.SecurityException){}catch(ArgumentException){}catch(NotSupportedException){}
        SortFolderEntries(folders);SortFolderEntries(files);
        folders.AddRange(files);
        return result;
    }
    static void SortFolderEntries(List<FolderTreeEntry> entries){
        for(int i=1;i<entries.Count;i++){
            if(NameComparer.Compare(entries[i-1].Name,entries[i].Name)<=0)continue;
            entries.Sort(delegate(FolderTreeEntry left,FolderTreeEntry right){return NameComparer.Compare(left.Name,right.Name);});
            return;
        }
    }
    internal static string DisplayName(string folder){
        try{var info=new DirectoryInfo(folder);string name=info.Name;return String.IsNullOrEmpty(name)?folder:name;}catch(ArgumentException){return folder;}catch(IOException){return folder;}catch(System.Security.SecurityException){return folder;}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint GetDriveTypeW(string root);
    internal static bool MayUseNetwork(string file){
        if(String.IsNullOrEmpty(file))return false;
        if(file.Length<3||file[1]!=':'||(file[2]!='\\'&&file[2]!='/'))return true;
        uint type=GetDriveTypeW(file.Substring(0,2)+"\\");
        return type==0||type==1||type==4;
    }
    internal static async Task<string> FolderFor(string file,List<string> recent){
        var candidates=recent==null?new List<string>():new List<string>(recent);
        candidates.Insert(0,file);
        foreach(string entry in candidates){
            string folder=MayUseNetwork(entry)?await Task.Run(delegate{return ExistingFolder(entry);}):ExistingFolder(entry);
            if(folder!=null)return folder;
        }
        string documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,Environment.SpecialFolderOption.DoNotVerify);
        if(!String.IsNullOrEmpty(documents)){
            bool exists=MayUseNetwork(documents)?await Task.Run(delegate{return Directory.Exists(documents);}):Directory.Exists(documents);
            if(exists)return documents;
        }
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile,Environment.SpecialFolderOption.DoNotVerify);
    }
    static string ExistingFolder(string file){
        if(String.IsNullOrEmpty(file))return null;
        try{
            if(!File.Exists(file))return null;
            string folder=System.IO.Path.GetDirectoryName(file);
            return folder!=null&&Directory.Exists(folder)?folder:null;
        }catch(ArgumentException){return null;}catch(NotSupportedException){return null;}catch(IOException){return null;}catch(System.Security.SecurityException){return null;}
    }
    internal static string CreateTargetDirectory(string root,FolderTreeEntry entry){
        if(entry==null)return root;
        return entry.IsFolder?entry.FullPath:ParentDirectoryOrNull(entry.FullPath);
    }
    static string ParentDirectoryOrNull(string path){
        try{return System.IO.Path.GetDirectoryName(path);}
        catch(PathTooLongException){return null;}catch(ArgumentException){return null;}catch(NotSupportedException){return null;}
    }
    internal static void AddExpansionBranch(HashSet<string> paths,string root,string target){
        char slash=System.IO.Path.DirectorySeparatorChar,alt=System.IO.Path.AltDirectorySeparatorChar;
        string rootPrefix=root.TrimEnd(slash,alt)+slash;
        for(string dir=target.TrimEnd(slash,alt);dir!=null&&dir.Length>rootPrefix.Length&&dir.StartsWith(rootPrefix,StringComparison.OrdinalIgnoreCase);dir=ParentDirectoryOrNull(dir))
            paths.Add(dir);
    }
    internal static HashSet<string> ExpandedPaths(ItemCollection items){
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddExpandedPaths(items,paths);
        return paths;
    }
    internal static void MergeUnmaterializedExpanded(HashSet<string> target,HashSet<string> previous,ItemCollection items){
        var materialized=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddMaterializedFolders(items,materialized);
        foreach(string path in previous)if(!materialized.Contains(path))target.Add(path);
    }
    static void AddMaterializedFolders(IList items,HashSet<string> paths){
        if(items==null)return;
        foreach(object row in items){
            var folder=FolderTreeEntry.FromRow(row);
            if(folder==null||!folder.IsFolder)continue;
            paths.Add(folder.FullPath);
            if(folder.Loaded)AddMaterializedFolders(FolderTreeEntry.ChildRows(row),paths);
        }
    }
    static void AddExpandedPaths(IList items,HashSet<string> paths){
        if(items==null)return;
        foreach(object row in items){
            var folder=FolderTreeEntry.FromRow(row);
            if(folder==null||!folder.IsFolder||!FolderTreeEntry.RowExpanded(row))continue;
            paths.Add(folder.FullPath);
            AddExpandedPaths(FolderTreeEntry.ChildRows(row),paths);
        }
    }
    static string IconData(FolderTreeIcon kind){
        switch(kind){
            case FolderTreeIcon.Markdown:return "M3 1.6 H8.1 L10.9 4.4 V12.4 H3 Z M8.1 1.6 V4.4 H10.9 M4.6 10.4 V6.8 L5.9 8.4 L7.2 6.8 V10.4";
            case FolderTreeIcon.Text:return "M3 1.6 H8.1 L10.9 4.4 V12.4 H3 Z M8.1 1.6 V4.4 H10.9 M4.8 6.4 H9.1 M4.8 8.4 H9.1 M4.8 10.4 H7.6";
            case FolderTreeIcon.Refresh:return "M11.7 5.4 A4.6 4.6 0 1 0 12.2 9.3 M11.7 2.3 V5.5 H8.5";
            case FolderTreeIcon.NewFile:return "M3 7 H11 M7 3 V11";
            default:return "M1.5 3.5 H5.2 L6.8 5.3 H12.5 V11.4 H1.5 Z";
        }
    }
    static readonly Dictionary<FolderTreeIcon,Geometry> iconGeometries=new Dictionary<FolderTreeIcon,Geometry>();
    internal static Geometry IconGeometry(FolderTreeIcon kind){
        Geometry geometry;
        if(!iconGeometries.TryGetValue(kind,out geometry)){geometry=Geometry.Parse(IconData(kind));geometry.Freeze();iconGeometries[kind]=geometry;}
        return geometry;
    }
    static ControlTemplate textButtonTemplate;
    internal static ControlTemplate TextButtonTemplate(){
        if(textButtonTemplate==null){string xaml=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='Surface' Background='{DynamicResource Paper}' BorderBrush='{DynamicResource ButtonLine}' BorderThickness='1' CornerRadius='4' Padding='8,2'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Pressed}'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='{DynamicResource SearchMuted}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";textButtonTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);}
        return textButtonTemplate;
    }
    internal static FrameworkElement Icon(FolderTreeIcon kind){
        var shape=new System.Windows.Shapes.Path {Data=IconGeometry(kind),StrokeThickness=1.1,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
        shape.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Muted");
        var canvas=new Canvas {Width=14,Height=14,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        canvas.Children.Add(shape);
        return canvas;
    }
    static ControlTemplate iconButtonTemplate;
    internal static ControlTemplate IconButtonTemplate(){
        if(iconButtonTemplate==null){string xaml=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='Surface' Background='Transparent' CornerRadius='4'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Pressed}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";iconButtonTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);}
        return iconButtonTemplate;
    }
}

internal sealed class FolderNameComparer : IComparer<string> {
    internal static readonly FolderNameComparer Instance=new FolderNameComparer();
    static int DigitValue(string value,int index){
        char c=value[index];
        return c<='\x7F'?(c>='0'&&c<='9'?c-'0':-1):CharUnicodeInfo.GetDecimalDigitValue(value,index);
    }
    static int DigitWidth(string value,int index){return Char.IsSurrogatePair(value,index)?2:1;}
    static int ReadDigitRun(string value,ref int index,out int significant){
        significant=-1;int length=0;
        while(index<value.Length){
            int digit=DigitValue(value,index);if(digit<0)break;
            if(significant<0&&digit!=0)significant=index;
            if(significant>=0)length++;
            index+=DigitWidth(value,index);
        }
        return length;
    }
    public int Compare(string left,string right){
        if(Object.ReferenceEquals(left,right))return 0;
        if(left==null)return right==null?0:-1;
        if(right==null)return 1;
        int leftLen=left.Length,rightLen=right.Length,i=0,j=0;
        while(i<leftLen&&j<rightLen){
            bool da=DigitValue(left,i)>=0,db=DigitValue(right,j)>=0;
            if(da!=db)return da?-1:1;
            if(da){
                int startA,startB;
                int lengthA=ReadDigitRun(left,ref i,out startA),lengthB=ReadDigitRun(right,ref j,out startB);
                if(lengthA!=lengthB)return lengthA<lengthB?-1:1;
                for(int k=0;k<lengthA;k++){
                    int a=DigitValue(left,startA),b=DigitValue(right,startB);
                    if(a!=b)return a<b?-1:1;
                    startA+=DigitWidth(left,startA);startB+=DigitWidth(right,startB);
                }
            }else{
                char a=left[i],b=right[j];
                if(a!=b){
                    char ca=a<='\x7F'?((a>='a'&&a<='z')?(char)(a-32):a):Char.ToUpperInvariant(a);
                    char cb=b<='\x7F'?((b>='a'&&b<='z')?(char)(b-32):b):Char.ToUpperInvariant(b);
                    if(ca!=cb)return ca<cb?-1:1;
                }
                i++;j++;
            }
        }
        int restA=leftLen-i,restB=rightLen-j;
        if(restA!=restB)return restA<restB?-1:1;
        return String.CompareOrdinal(left,right);
    }
}

internal static class FolderPicker {
    internal static string Pick(Window owner,string start,string title){
        IFileOpenDialog dialog=null;
        try{
            dialog=(IFileOpenDialog)new FolderOpenDialogCoClass();
            uint options=0;
            try{dialog.GetOptions(out options);}catch(Exception){options=0;}
            dialog.SetOptions(options|FolderTree.FosPickFolders|FolderTree.FosForceFileSystem|FolderTree.FosPathMustExist);
            try{dialog.SetTitle(title);}catch(Exception){}
            if(!String.IsNullOrEmpty(start)){
                IShellItem folder=CreateItem(start);
                if(folder!=null){try{dialog.SetFolder(folder);}catch(Exception){}try{Marshal.ReleaseComObject(folder);}catch(Exception){}}
            }
            IntPtr handle=IntPtr.Zero;
            if(owner!=null)handle=new System.Windows.Interop.WindowInteropHelper(owner).Handle;
            if(dialog.Show(handle)<0)return null;
            IShellItem result;
            if(dialog.GetResult(out result)<0||result==null)return null;
            string selected=ShellPath(result);
            try{Marshal.ReleaseComObject(result);}catch(Exception){}
            return selected;
        }catch(Exception){return null;}
        finally{if(dialog!=null)try{Marshal.ReleaseComObject(dialog);}catch(Exception){}}
    }
    static IShellItem CreateItem(string folder){
        try{
            Guid iid=ShellItemIid;
            IShellItem item;
            int hr=SHCreateItemFromParsingName(folder,IntPtr.Zero,ref iid,out item);
            return hr<0?null:item;
        }catch(Exception){return null;}
    }
    static string ShellPath(IShellItem item){
        if(item==null)return null;
        IntPtr pointer;
        if(item.GetDisplayName(FolderTree.SigdnFileSystemPath,out pointer)!=0||pointer==IntPtr.Zero)return null;
        try{return Marshal.PtrToStringUni(pointer);}finally{Marshal.FreeCoTaskMem(pointer);}
    }
    static readonly Guid ShellItemIid=new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string pszPath,IntPtr pbc,ref Guid riid,[MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
}

[ComImport,Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
internal class FolderOpenDialogCoClass { }

[ComImport,Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem {
    void BindToHandler(IntPtr pbc,ref Guid bhid,ref Guid riid,out IntPtr ppv);
    void GetParent(out IShellItem ppsi);
    [PreserveSig] int GetDisplayName(uint sigdnName,out IntPtr ppszName);
    void GetAttributes(uint sfgaoMask,out uint psfgaoAttribs);
    [PreserveSig] int Compare(IShellItem psi,uint hint,out int piOrder);
}

[ComImport,Guid("d57c7288-d4ad-4768-be02-9d969532d960"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOpenDialog {
    [PreserveSig] int Show(IntPtr parent);
    void SetFileTypes(uint cFileTypes,IntPtr rgFilterSpec);
    void SetFileTypeIndex(uint iFileType);
    void GetFileTypeIndex(out uint piFileType);
    void Advise(IntPtr pfde,out uint pdwCookie);
    void Unadvise(uint dwCookie);
    [PreserveSig] int SetOptions(uint fos);
    [PreserveSig] int GetOptions(out uint pfos);
    void SetDefaultFolder(IShellItem psi);
    void SetFolder(IShellItem psi);
    void GetFolder(out IShellItem ppsi);
    void GetCurrentSelection(out IShellItem ppsi);
    void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
    void GetFileName(out IntPtr pszName);
    void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
    void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
    void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
    [PreserveSig] int GetResult(out IShellItem ppsi);
    void AddPlace([MarshalAs(UnmanagedType.LPWStr)] string pszName,IShellItem psi,int fdap);
    void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
    void Close(int hr);
    void SetClientGuid(ref Guid guid);
    void ClearClientData();
    void SetFilter(IntPtr pFilter);
    void GetResults(out IntPtr ppenum);
    void GetSelectedItems(out IntPtr ppsai);
}
}
