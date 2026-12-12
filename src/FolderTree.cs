using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        buttons.Children.Add(FolderIconButton(FolderTreeIcon.Folder,"다른 폴더 열기",delegate{RunAfterCompositionOrNow(OpenFolderPicker);}));
        DockPanel.SetDock(nameRow,Dock.Top);panel.Children.Add(nameRow);
        folderTree=new TreeView {BorderThickness=new Thickness(0),Padding=new Thickness(5,2,5,7)};
        folderTree.SetResourceReference(Control.BackgroundProperty,"Ribbon");folderTree.SetResourceReference(Control.ForegroundProperty,"Ink");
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
        SelectOrRefreshFolderFile();
    }
    void SetFolderRoot(string folder,bool keepExpanded){RebuildFolderRoot(folder,keepExpanded,null);}
    async void RebuildFolderRoot(string folder,bool keepExpanded,string expandTo,int? followGeneration=null,bool manual=false){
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
            if(!exists||fileOpenClosed||request!=folderRootRequest||tree==null||newButton==null)return;
            if((asynchronous||followGeneration.HasValue)&&(!outlinePanelOpen||!outlineFilesTab))return;
            if(followGeneration.HasValue&&(followGeneration.Value!=folderFollowGeneration||folderManual||!Object.Equals(folderFollowPath,path)))return;
            if(manual)folderManual=true;
            BeginFolderRootLoad(tree,newButton,full,keepExpanded,expandTo);
            applied=true;
        }catch(Exception error){ReportFolderFollowUpError("새로 고침",full,error);}
        finally{
            if(manual&&pendingFolderPick==request){
                pendingFolderPick=0;
                folderFollowPath=null;
                if(!fileOpenClosed)FolderTabPathChanged();
            }
        }
        }finally{if(!applied&&followGeneration.HasValue&&followGeneration.Value==folderFollowGeneration)folderFollowPath=null;}
    }
    void BeginFolderRootLoad(TreeView tree,Button newButton,string full,bool keepExpanded,string expandTo){
        folderGeneration++;
        HashSet<string> previousExpand=keepExpanded&&folderExpandOnLoad!=null&&folderRootPath!=null&&SameFolderPath(full,folderRootPath)?folderExpandOnLoad:null;
        folderRootPath=full;newButton.IsEnabled=true;
        if(folderName!=null){folderName.Text=FolderTree.DisplayName(full);folderName.ToolTip=full;folderName.FontSize=FolderTree.RowFontSize(fontSize);}
        folderExpandOnLoad=keepExpanded?FolderTree.ExpandedPaths(tree.Items):null;
        if(previousExpand!=null&&folderExpandOnLoad!=null)FolderTree.MergeUnmaterializedExpanded(folderExpandOnLoad,previousExpand,tree.Items);
        if(expandTo!=null&&folderExpandOnLoad!=null)FolderTree.AddExpansionBranch(folderExpandOnLoad,full,expandTo);
        int generation=folderGeneration;
        tree.Items.Clear();tree.Items.Add(FolderPlaceholder());
        Task.Run<FolderTreeReadResult>(delegate{return FolderTree.ReadFolder(full);}).ContinueWith(delegate(Task<FolderTreeReadResult> task){
            FolderTreeReadResult result;
            try{result=task.Result;}catch(Exception){result=new FolderTreeReadResult();}
            try{Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{ApplyFolderRowsSafely(full,delegate{ApplyFolderRoot(generation,result);});}));}catch(InvalidOperationException){}
        });
    }
    void ApplyFolderRoot(int generation,FolderTreeReadResult result){
        if(fileOpenClosed||generation!=folderGeneration||folderTree==null)return;
        folderTree.Items.Clear();
        FolderTreeFill(folderTree.Items,result);
        ApplyFolderExpansion(folderTree.Items);
        SelectCurrentFolderFile();
    }
    void ApplyFolderExpansion(ItemCollection items){
        if(folderExpandOnLoad==null||folderExpandOnLoad.Count==0)return;
        foreach(object child in items){
            var node=child as TreeViewItem;if(node==null)continue;
            var folder=node.Tag as FolderTreeEntry;
            if(folder!=null&&folder.IsFolder&&folderExpandOnLoad.Contains(folder.FullPath))node.IsExpanded=true;
        }
    }
    void FolderTreeFill(ItemCollection target,FolderTreeReadResult result){
        foreach(FolderTreeEntry entry in result.Entries)target.Add(FolderItem(entry));
        if(result.Capped)target.Add(FolderMoreItem());
    }
    TreeViewItem FolderItem(FolderTreeEntry entry){
        var row=new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
        row.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
        FolderTreeIcon kind=entry.IsFolder?FolderTreeIcon.Folder:(FolderTree.IsMarkdown(entry.Name)?FolderTreeIcon.Markdown:FolderTreeIcon.Text);
        var icon=FolderTree.Icon(kind);icon.Margin=new Thickness(0,0,5,0);icon.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(icon);
        var label=new FileSystemLabel {Text=entry.Name,FontFamily=FolderItemFont(),FontSize=FolderTree.RowFontSize(fontSize),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        label.SetResourceReference(TextBlock.ForegroundProperty,"Ink");Grid.SetColumn(label,1);row.Children.Add(label);
        var item=new TreeViewItem {Header=row,ToolTip=entry.FullPath,Style=OutlineRowStyle(),Padding=new Thickness(0)};
        item.Tag=entry;
        if(entry.IsFolder){
            item.Items.Add(FolderPlaceholder());
            item.Expanded+=delegate{LoadFolderChildren(item,entry);};
        }
        return item;
    }
    FontFamily FolderItemFont(){if(folderItemFont==null||folderItemFont.Source!=family)folderItemFont=new FontFamily(family);return folderItemFont;}
    TreeViewItem FolderPlaceholder(){
        var text=new TextBlock {Text="…",FontSize=12,VerticalAlignment=VerticalAlignment.Center};text.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        return new TreeViewItem {Header=text,Style=OutlineRowStyle(),Padding=new Thickness(0),Focusable=false,IsHitTestVisible=false};
    }
    TreeViewItem FolderMoreItem(){
        var text=new TextBlock {Text=T("더 있음"),FontSize=12,VerticalAlignment=VerticalAlignment.Center};text.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        return new TreeViewItem {Header=text,Style=OutlineRowStyle(),Padding=new Thickness(0),Focusable=false,IsHitTestVisible=false};
    }
    void LoadFolderChildren(TreeViewItem item,FolderTreeEntry entry){
        if(item==null||entry==null||!entry.IsFolder||entry.Loading||entry.Loaded)return;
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
        if(fileOpenClosed||generation!=folderGeneration||item==null)return;
        entry.Loading=false;entry.Loaded=true;
        item.Items.Clear();FolderTreeFill(item.Items,result);
        ApplyFolderExpansion(item.Items);
        if(folderTree!=null&&folderTree.SelectedItem==null)SelectCurrentFolderFile();
    }
    void RefreshFolderTab(){
        if(folderTree==null||String.IsNullOrEmpty(folderRootPath))return;
        SetFolderRoot(folderRootPath,true);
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
        var entry=item.Tag as FolderTreeEntry;
        if(entry==null)return;
        if(entry.IsFolder){
            if(args.ClickCount>1&&!FolderTreeOnExpander(args.OriginalSource as DependencyObject,item)){item.IsExpanded=!item.IsExpanded;args.Handled=true;}
            return;
        }
        if(args.ClickCount>1){args.Handled=true;return;}
        args.Handled=true;item.IsSelected=true;LoadFile(entry.FullPath);
    }
    void FolderTreeKey(KeyEventArgs args){
        if(args.Key!=Key.Enter||folderTree==null)return;
        var item=folderTree.SelectedItem as TreeViewItem;
        if(item==null)return;
        var entry=item.Tag as FolderTreeEntry;
        if(entry==null)return;
        args.Handled=true;
        if(entry.IsFolder)item.IsExpanded=!item.IsExpanded;
        else LoadFile(entry.FullPath);
    }
    void FolderTreeMenuOpening(ContextMenuEventArgs args){
        var item=FolderTreeRowUnder(args.OriginalSource as DependencyObject);
        if(item==null&&args.CursorLeft==-1&&args.CursorTop==-1)item=folderTree.SelectedItem as TreeViewItem;
        if(!PrepareFolderTreeMenu(item==null?null:item.Tag as FolderTreeEntry))args.Handled=true;
    }
    bool PrepareFolderTreeMenu(FolderTreeEntry entry){
        folderMenuPath=entry==null?null:entry.FullPath;
        if(folderTree!=null&&folderTree.ContextMenu!=null){ApplyMenuSkin(folderTree.ContextMenu);folderTree.ContextMenu.FontFamily=FontFamily;}
        folderMenuCreateDir=FolderTree.CreateTargetDirectory(folderRootPath,entry);
        folderNewMenu.Visibility=String.IsNullOrEmpty(folderMenuCreateDir)?Visibility.Collapsed:Visibility.Visible;
        folderRevealMenu.Visibility=folderCopyMenu.Visibility=folderMenuPath==null?Visibility.Collapsed:Visibility.Visible;
        return folderNewMenu.Visibility==Visibility.Visible||folderMenuPath!=null;
    }
    string FolderNewDocumentExtension(){return PlainText?".txt":".md";}
    string FolderNewDocumentName(string extension){return T("새 문서")+extension;}
    void CreateNewFileInFolder(string targetDir){
        if(DocumentActionBlocked)return;
        string root=folderRootPath;
        if(!String.IsNullOrEmpty(targetDir))RunAfterCompositionOrNow(delegate{PromptForFolderFile(root,targetDir);});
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
    void SelectOrRefreshFolderFile(){
        if(folderTree==null)return;
        string current=path;
        ClearStaleFolderSelection(current);
        if(String.IsNullOrEmpty(current)||String.IsNullOrEmpty(folderRootPath)||FindVisibleFolderItem(folderTree.Items,current)!=null){SelectCurrentFolderFile();return;}
        string directory;
        try{directory=System.IO.Path.GetDirectoryName(current);}catch(ArgumentException){return;}catch(PathTooLongException){return;}
        if(String.IsNullOrEmpty(directory))return;
        if(SameFolderPath(directory,folderRootPath)||FindExpandedFolderItem(folderTree.Items,directory)!=null)RebuildFolderRoot(folderRootPath,true,current);
    }
    void ClearStaleFolderSelection(string current){
        var selected=folderTree.SelectedItem as TreeViewItem;if(selected==null)return;
        var entry=selected.Tag as FolderTreeEntry;
        if(entry!=null&&!entry.IsFolder&&!String.IsNullOrEmpty(current)&&String.Equals(entry.FullPath,current,StringComparison.OrdinalIgnoreCase))return;
        selected.IsSelected=false;
    }
    static bool SameFolderPath(string a,string b){return String.Equals(a.TrimEnd(System.IO.Path.DirectorySeparatorChar),b.TrimEnd(System.IO.Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);}
    static TreeViewItem FindExpandedFolderItem(ItemCollection items,string full){
        foreach(object entry in items){
            var item=entry as TreeViewItem;if(item==null||!item.IsExpanded)continue;
            var folder=item.Tag as FolderTreeEntry;if(folder==null||!folder.IsFolder)continue;
            if(SameFolderPath(folder.FullPath,full))return item;
            var found=FindExpandedFolderItem(item.Items,full);if(found!=null)return found;
        }
        return null;
    }
    void SelectCurrentFolderFile(){
        if(folderTree==null)return;
        string current=path;
        if(String.IsNullOrEmpty(current))return;
        var item=FindVisibleFolderItem(folderTree.Items,current);
        if(item!=null)item.IsSelected=true;
    }
    static TreeViewItem FindVisibleFolderItem(ItemCollection items,string full){
        foreach(object entry in items){
            var item=entry as TreeViewItem;if(item==null)continue;
            var folder=item.Tag as FolderTreeEntry;if(folder==null)continue;
            if(!folder.IsFolder&&String.Equals(folder.FullPath,full,StringComparison.OrdinalIgnoreCase))return item;
            if(folder.IsFolder&&item.IsExpanded){var found=FindVisibleFolderItem(item.Items,full);if(found!=null)return found;}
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

internal sealed class FolderTreeEntry {
    internal string FullPath="";
    internal string Name="";
    internal bool IsFolder;
    internal bool Loaded;
    internal bool Loading;
}

internal sealed class FolderTreeReadResult {
    internal List<FolderTreeEntry> Entries=new List<FolderTreeEntry>();
    internal bool Capped;
}

internal static class FolderTree {
    internal static double RowFontSize(double baseSize){return Math.Max(12,Math.Min(14,baseSize));}
    internal const int MaxEntries=2000;
    internal const uint FosPickFolders=0x20,FosForceFileSystem=0x40,FosPathMustExist=0x800;
    internal const uint SigdnFileSystemPath=0x80058000;
    static readonly FolderNameComparer NameComparer=FolderNameComparer.Instance;

    internal static bool IsMarkdown(string name){
        string extension=System.IO.Path.GetExtension(name);
        return String.Equals(extension,".md",StringComparison.OrdinalIgnoreCase)||String.Equals(extension,".markdown",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool IsShownFile(string name){
        return IsMarkdown(name)||String.Equals(System.IO.Path.GetExtension(name),".txt",StringComparison.OrdinalIgnoreCase);
    }
    internal static FolderTreeReadResult ReadFolder(string folder){
        var result=new FolderTreeReadResult();
        var folders=new List<FolderTreeEntry>();
        var files=new List<FolderTreeEntry>();
        try{
            var info=new DirectoryInfo(folder);
            int shown=0;
            foreach(FileSystemInfo child in info.EnumerateFileSystemInfos()){
                FileAttributes attributes;
                try{attributes=child.Attributes;}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                if((attributes&(FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                bool isFolder=(attributes&FileAttributes.Directory)!=0;
                if(!isFolder&&!IsShownFile(child.Name))continue;
                if(shown>=MaxEntries){result.Capped=true;break;}
                var entry=new FolderTreeEntry {FullPath=child.FullName,Name=child.Name,IsFolder=isFolder};
                if(isFolder)folders.Add(entry);else files.Add(entry);
                shown++;
            }
        }catch(UnauthorizedAccessException){}catch(IOException){}catch(System.Security.SecurityException){}catch(ArgumentException){}catch(NotSupportedException){}
        Comparison<FolderTreeEntry> byName=delegate(FolderTreeEntry left,FolderTreeEntry right){return NameComparer.Compare(left.Name,right.Name);};
        folders.Sort(byName);files.Sort(byName);
        result.Entries.AddRange(folders);result.Entries.AddRange(files);
        return result;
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
        return entry.IsFolder?entry.FullPath:System.IO.Path.GetDirectoryName(entry.FullPath);
    }
    internal static void AddExpansionBranch(HashSet<string> paths,string root,string target){
        char slash=System.IO.Path.DirectorySeparatorChar,alt=System.IO.Path.AltDirectorySeparatorChar;
        string rootPrefix=root.TrimEnd(slash,alt)+slash;
        for(string dir=target.TrimEnd(slash,alt);dir!=null&&dir.Length>rootPrefix.Length&&dir.StartsWith(rootPrefix,StringComparison.OrdinalIgnoreCase);dir=System.IO.Path.GetDirectoryName(dir))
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
    static void AddMaterializedFolders(ItemCollection items,HashSet<string> paths){
        if(items==null)return;
        foreach(object entry in items){
            var item=entry as TreeViewItem;if(item==null)continue;
            var folder=item.Tag as FolderTreeEntry;
            if(folder==null||!folder.IsFolder)continue;
            paths.Add(folder.FullPath);
            AddMaterializedFolders(item.Items,paths);
        }
    }
    static void AddExpandedPaths(ItemCollection items,HashSet<string> paths){
        if(items==null)return;
        foreach(object entry in items){
            var item=entry as TreeViewItem;if(item==null)continue;
            var folder=item.Tag as FolderTreeEntry;
            if(folder==null||!folder.IsFolder)continue;
            if(!item.IsExpanded)continue;
            paths.Add(folder.FullPath);
            AddExpandedPaths(item.Items,paths);
        }
    }
    internal static FrameworkElement Icon(FolderTreeIcon kind){
        string data;
        switch(kind){
            case FolderTreeIcon.Markdown:data="M3 1.6 H8.1 L10.9 4.4 V12.4 H3 Z M8.1 1.6 V4.4 H10.9 M4.6 10.4 V6.8 L5.9 8.4 L7.2 6.8 V10.4";break;
            case FolderTreeIcon.Text:data="M3 1.6 H8.1 L10.9 4.4 V12.4 H3 Z M8.1 1.6 V4.4 H10.9 M4.8 6.4 H9.1 M4.8 8.4 H9.1 M4.8 10.4 H7.6";break;
            case FolderTreeIcon.Refresh:data="M11.7 5.4 A4.6 4.6 0 1 0 12.2 9.3 M11.7 2.3 V5.5 H8.5";break;
            case FolderTreeIcon.NewFile:data="M3 7 H11 M7 3 V11";break;
            default:data="M1.5 3.5 H5.2 L6.8 5.3 H12.5 V11.4 H1.5 Z";break;
        }
        var shape=new System.Windows.Shapes.Path {Data=Geometry.Parse(data),StrokeThickness=1.1,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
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
    public int Compare(string left,string right){
        if(Object.ReferenceEquals(left,right))return 0;
        if(left==null)return right==null?0:-1;
        if(right==null)return 1;
        int i=0,j=0;
        while(i<left.Length&&j<right.Length){
            char a=left[i],b=right[j];
            if(Char.IsDigit(a)&&Char.IsDigit(b)){
                int startA=i,startB=j;
                while(i<left.Length&&Char.IsDigit(left[i]))i++;
                while(j<right.Length&&Char.IsDigit(right[j]))j++;
                int endA=i,endB=j;
                while(startA<endA-1&&left[startA]=='0')startA++;
                while(startB<endB-1&&right[startB]=='0')startB++;
                int lengthA=endA-startA,lengthB=endB-startB;
                if(lengthA!=lengthB)return lengthA<lengthB?-1:1;
                for(int k=0;k<lengthA;k++){char ca=left[startA+k],cb=right[startB+k];if(ca!=cb)return ca<cb?-1:1;}
            }else{
                char ca=Char.ToUpperInvariant(a),cb=Char.ToUpperInvariant(b);
                if(ca!=cb)return ca<cb?-1:1;
                i++;j++;
            }
        }
        int restA=left.Length-i,restB=right.Length-j;
        if(restA!=restB)return restA<restB?-1:1;
        return StringComparer.OrdinalIgnoreCase.Compare(left,right);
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
